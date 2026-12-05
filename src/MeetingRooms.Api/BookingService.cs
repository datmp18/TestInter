using System.Data;
using System.Data.Common;
using MeetingRooms.Api.Data;
using MeetingRooms.Api.Suggestions;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Api;

public class BookingService(AppDbContext db)
{
    /// <summary>Ticket #42: số booking còn hiệu lực tối đa một người được giữ với vai trò người tạo.</summary>
    public const int MaxActiveBookingsPerOrganizer = 3;

    private static DateTime NowUtc() => DateTime.UtcNow;

    /// <summary>
    /// Chuẩn hoá thời gian từ request để lưu vào DB: đổi về UTC (Kind = Utc).
    /// Lưu ý: <c>DateTimeOffset.DateTime</c> là giờ "trên đồng hồ" của offset gửi lên, không phải UTC.
    /// </summary>
    public static DateTime Normalize(DateTimeOffset value) => value.UtcDateTime;

    /// <summary>
    /// Tìm booking chồng lên khoảng nửa mở [start, end) trong cùng phòng.
    /// Hai khoảng [a, b) và [c, d) chồng nhau khi và chỉ khi a &lt; d và c &lt; b,
    /// nên hai lịch nối tiếp (9:00–10:00 và 10:00–11:00) không bị coi là trùng.
    /// </summary>
    public Task<Booking?> FindConflictAsync(int roomId, DateTime start, DateTime end) =>
        db.Bookings
            .Where(b => b.RoomId == roomId && b.StartTime < end && b.EndTime > start)
            .FirstOrDefaultAsync();

    public async Task<BookingDto> CreateBookingAsync(User user, BookingCreateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Title) || req.Title.Length > 200)
            throw new BookingException(400, "Title is required (max 200 characters)");

        var room = await db.Rooms.FindAsync(req.RoomId)
                   ?? throw new BookingException(404, "Room not found");

        var start = Normalize(req.StartTime);
        var end = Normalize(req.EndTime);

        if (end <= start)
            throw new BookingException(400, "endTime must be after startTime");

        if (start < NowUtc())
            throw new BookingException(400, "Cannot book in the past");

        var attendeeIds = await ResolveAttendeesAsync(user, req.ParticipantIds);

        // Kiểm tra trùng lịch và INSERT phải nằm trong cùng một transaction, nếu không hai request
        // đồng thời có thể cùng thấy "phòng trống" rồi cùng ghi. Yêu cầu Serializable: với SQLite,
        // Microsoft.Data.Sqlite map mức này thành BEGIN IMMEDIATE (khoá ghi ngay từ đầu).
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        if (await FindConflictAsync(room.Id, start, end) is not null)
            throw new BookingException(409, "Room is already booked for this time");

        // Ticket #42: đếm trong cùng transaction để hai request đồng thời không cùng vượt giới hạn.
        var activeAsOrganizer = await db.Bookings.CountAsync(b => b.UserId == user.Id && b.EndTime > NowUtc());
        if (activeAsOrganizer >= MaxActiveBookingsPerOrganizer && !user.IsAdmin)
            throw new BookingException(422,
                $"You can hold at most {MaxActiveBookingsPerOrganizer} active bookings; cancel one before booking another");

        var booking = new Booking
        {
            RoomId = room.Id,
            UserId = user.Id,
            Title = req.Title,
            StartTime = start,
            EndTime = end,
            CreatedAt = NowUtc(),
        };
        foreach (var uid in attendeeIds)
            booking.Participants.Add(new BookingParticipant { UserId = uid });

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        // Đã có đủ dữ liệu trong bộ nhớ, không cần query lại room/user/participants.
        return new BookingDto(
            booking.Id, room.Id, room.Name, user.Id, user.Name,
            booking.Title, booking.StartTime, booking.EndTime, attendeeIds);
    }

    /// <summary>
    /// Một câu SQL duy nhất (JOIN rooms, users, booking_participants) thay vì 3 câu cho mỗi booking (N+1).
    /// Lọc theo ngày dùng index trên StartTime; lọc theo phòng + ngày dùng index (RoomId, StartTime).
    /// </summary>
    public async Task<List<BookingDto>> ListBookingsAsync(DateOnly? day, int? roomId)
    {
        var query = db.Bookings.AsNoTracking();
        if (day is not null)
        {
            // "day" là ngày theo UTC, nhất quán với quy ước lưu/trả về UTC của hệ thống.
            var dayStart = DateTime.SpecifyKind(day.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            var dayEnd = dayStart.AddDays(1);
            query = query.Where(b => b.StartTime >= dayStart && b.StartTime < dayEnd);
        }
        if (roomId is not null)
            query = query.Where(b => b.RoomId == roomId);

        return await query
            .OrderBy(b => b.StartTime).ThenBy(b => b.Id)
            .Select(b => new BookingDto(
                b.Id, b.RoomId, b.Room!.Name, b.UserId, b.User!.Name,
                b.Title, b.StartTime, b.EndTime,
                b.Participants.OrderBy(p => p.UserId).Select(p => p.UserId).ToList()))
            .ToListAsync();
    }

    public async Task DeleteBookingAsync(int bookingId, User user)
    {
        var booking = await db.Bookings.FindAsync(bookingId)
                      ?? throw new BookingException(404, "Booking not found");
        if (booking.UserId != user.Id && !user.IsAdmin)
            throw new BookingException(403, "Only the creator of the booking or an admin can cancel it");
        db.Bookings.Remove(booking);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Gợi ý khung giờ họp (đặc tả Phần B). Chỉ có 3 truy vấn DB, toàn bộ tính toán nằm trong
    /// <see cref="SlotFinder"/> trên dữ liệu đã tải vào bộ nhớ, chỉ gồm booking trong cửa sổ tìm kiếm.
    /// </summary>
    public async Task<List<SuggestionDto>> SuggestSlotsAsync(User user, SuggestionRequest req)
    {
        if (req.DurationMinutes % 15 != 0 || req.DurationMinutes < 15 || req.DurationMinutes > 240)
            throw new BookingException(400, "durationMinutes must be a multiple of 15 between 15 and 240");
        if (req.Limit < 1 || req.Limit > 20)
            throw new BookingException(400, "limit must be between 1 and 20");
        if (req.SearchTo <= req.SearchFrom)
            throw new BookingException(400, "searchTo must be after searchFrom");
        if (req.SearchTo - req.SearchFrom > TimeSpan.FromDays(14))
            throw new BookingException(400, "The search window can be at most 14 days");
        if (req.MinCapacity is < 0)
            throw new BookingException(400, "minCapacity must not be negative");

        var attendeeIds = await ResolveAttendeesAsync(user, req.ParticipantIds);
        var needed = Math.Max(attendeeIds.Count, req.MinCapacity ?? 0);

        // Phòng đủ sức chứa, sắp theo (sức chứa, id) để chọn phòng nhỏ nhất, id nhỏ nhất trước.
        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.Capacity >= needed)
            .OrderBy(r => r.Capacity).ThenBy(r => r.Id)
            .Select(r => new RoomCandidate(r.Id, r.Name))
            .ToListAsync();
        if (rooms.Count == 0) return [];

        var earliest = Normalize(req.SearchFrom) > NowUtc() ? Normalize(req.SearchFrom) : NowUtc();
        var latest = Normalize(req.SearchTo);
        if (earliest >= latest) return [];

        // Booking của phòng có thể lệch 10 phút (dọn phòng) ra ngoài cửa sổ. Chỉ lọc theo EndTime để dùng index
        // (RoomId, EndTime); booking bắt đầu sau cửa sổ không ảnh hưởng vì thuật toán dừng ở latest.
        var padFrom = earliest - SlotFinder.CleaningGap;
        var roomIds = rooms.Select(r => r.Id).ToList();
        var roomRows = await LoadRoomBookingsAsync(roomIds, padFrom);

        // Người tham dự bận nếu họ là người tạo hoặc là người tham dự của booking chồng lên cửa sổ.
        var asCreator = await db.Bookings.AsNoTracking()
            .Where(b => attendeeIds.Contains(b.UserId) && b.EndTime > earliest && b.StartTime < latest)
            .Select(b => new { b.StartTime, b.EndTime })
            .ToListAsync();
        var asParticipant = await db.BookingParticipants.AsNoTracking()
            .Where(p => attendeeIds.Contains(p.UserId) && p.Booking!.EndTime > earliest && p.Booking.StartTime < latest)
            .Select(p => new { p.Booking!.StartTime, p.Booking.EndTime })
            .ToListAsync();
        var attendeeBusy = asCreator.Concat(asParticipant).Select(x => new Interval(x.StartTime, x.EndTime));

        var byRoom = roomRows.ToLookup(x => x.RoomId, x => x.Span);
        var roomBookings = rooms
            .Select(r => (IReadOnlyList<Interval>)byRoom[r.Id].ToList())
            .ToList();

        var slots = SlotFinder.Find(
            earliest,
            latest,
            TimeSpan.FromMinutes(req.DurationMinutes),
            req.Limit,
            rooms,
            roomBookings,
            attendeeBusy);

        return slots.Select(s => new SuggestionDto(s.Start, s.End, s.Room.Id, s.Room.Name)).ToList();
    }

    /// <summary>
    /// Booking của các phòng có EndTime &gt; after. Đây là truy vấn nóng (có thể hàng chục nghìn dòng)
    /// nên đọc trực tiếp bằng ADO.NET qua connection của EF để tránh chi phí materialize từng dòng của EF
    /// (đo được: EF ~9 µs/dòng, ADO.NET ~4 µs/dòng trên 67 000 dòng).
    /// </summary>
    private async Task<List<(int RoomId, Interval Span)>> LoadRoomBookingsAsync(IReadOnlyList<int> roomIds, DateTime after)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State == ConnectionState.Closed;
        if (wasClosed) await connection.OpenAsync();
        try
        {
            using var cmd = connection.CreateCommand();
            var placeholders = new string[roomIds.Count];
            for (var i = 0; i < roomIds.Count; i++)
            {
                placeholders[i] = "@room" + i;
                AddParameter(cmd, placeholders[i], roomIds[i]);
            }
            cmd.CommandText =
                $"SELECT RoomId, StartTime, EndTime FROM bookings WHERE RoomId IN ({string.Join(", ", placeholders)}) AND EndTime > @after";
            AddParameter(cmd, "@after", after);

            using var reader = await cmd.ExecuteReaderAsync();
            var rows = new List<(int RoomId, Interval Span)>();
            while (await reader.ReadAsync())
            {
                var span = new Interval(
                    DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc),
                    DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc));
                rows.Add((reader.GetInt32(0), span));
            }
            return rows;
        }
        finally
        {
            if (wasClosed) await connection.CloseAsync();
        }
    }

    private static void AddParameter(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    /// <summary>
    /// Người tham dự = người gọi API + participantIds, đã loại trùng và sắp xếp tăng dần.
    /// Trả 400 nếu có id người dùng không tồn tại (thay vì để vỡ khoá ngoại thành lỗi 500).
    /// </summary>
    private async Task<List<int>> ResolveAttendeesAsync(User user, IEnumerable<int>? participantIds)
    {
        var ids = (participantIds ?? []).Append(user.Id).Distinct().Order().ToList();
        var others = ids.Where(id => id != user.Id).ToList();
        if (others.Count == 0) return ids;

        var existing = await db.Users.Where(u => others.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var unknown = others.Except(existing).ToList();
        if (unknown.Count > 0)
            throw new BookingException(400, $"Unknown participant id(s): {string.Join(", ", unknown)}");
        return ids;
    }
}
