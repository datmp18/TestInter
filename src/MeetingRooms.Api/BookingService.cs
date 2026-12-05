using MeetingRooms.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace MeetingRooms.Api;

public class BookingService(AppDbContext db)
{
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
        // đồng thời có thể cùng thấy "phòng trống" rồi cùng ghi. Với SQLite, BeginTransaction mặc định
        // là BEGIN IMMEDIATE: lấy khoá ghi ngay từ đầu nên các transaction ghi chạy tuần tự.
        await using var tx = await db.Database.BeginTransactionAsync();

        if (await FindConflictAsync(room.Id, start, end) is not null)
            throw new BookingException(409, "Room is already booked for this time");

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
    /// TODO (Phần B): gợi ý khung giờ họp, theo đặc tả trong README.
    /// </summary>
    public Task<List<SuggestionDto>> SuggestSlotsAsync(User user, SuggestionRequest req) =>
        throw new BookingException(501, "Not implemented yet");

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
