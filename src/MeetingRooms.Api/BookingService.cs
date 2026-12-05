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

        var attendeeIds = Attendees(user, req.ParticipantIds);
        foreach (var uid in attendeeIds)
            booking.Participants.Add(new BookingParticipant { UserId = uid });

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return await ToDtoAsync(booking);
    }

    public async Task<List<BookingDto>> ListBookingsAsync(DateOnly? day, int? roomId)
    {
        var query = db.Bookings.AsQueryable();
        if (day is not null)
        {
            var dayStart = day.Value.ToDateTime(TimeOnly.MinValue);
            var dayEnd = dayStart.AddDays(1);
            query = query.Where(b => b.StartTime >= dayStart && b.StartTime < dayEnd);
        }
        if (roomId is not null)
            query = query.Where(b => b.RoomId == roomId);

        var bookings = await query.OrderBy(b => b.StartTime).ToListAsync();

        var result = new List<BookingDto>();
        foreach (var b in bookings)
            result.Add(await ToDtoAsync(b));
        return result;
    }

    public async Task DeleteBookingAsync(int bookingId, User user)
    {
        var booking = await db.Bookings.FindAsync(bookingId)
                      ?? throw new BookingException(404, "Booking not found");
        db.Bookings.Remove(booking);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// TODO (Phần B): gợi ý khung giờ họp, theo đặc tả trong README.
    /// </summary>
    public Task<List<SuggestionDto>> SuggestSlotsAsync(User user, SuggestionRequest req) =>
        throw new BookingException(501, "Not implemented yet");

    /// <summary>Người tham dự = người gọi API + participantIds, đã loại trùng và sắp xếp tăng dần.</summary>
    private static List<int> Attendees(User user, IEnumerable<int>? participantIds) =>
        (participantIds ?? []).Append(user.Id).Distinct().Order().ToList();

    private async Task<BookingDto> ToDtoAsync(Booking b)
    {
        var room = await db.Rooms.FindAsync(b.RoomId);
        var owner = await db.Users.FindAsync(b.UserId);
        var participantIds = await db.BookingParticipants
            .Where(p => p.BookingId == b.Id)
            .Select(p => p.UserId)
            .ToListAsync();

        return new BookingDto(
            b.Id, b.RoomId, room!.Name, b.UserId, owner!.Name,
            b.Title, b.StartTime, b.EndTime, participantIds);
    }
}
