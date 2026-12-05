using System.Net;
using static MeetingRooms.Tests.TestHelpers;
using static MeetingRooms.Tests.TimeHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 1: BookingService.Normalize dùng DateTimeOffset.DateTime (giờ "trên đồng hồ" của offset gửi lên)
/// thay vì đổi sang UTC. Đặc tả mục 5: lưu và trả về theo UTC.
/// </summary>
public class Bug01_UtcTests
{
    [Fact]
    public async Task CreateBooking_WithOffset_IsStoredAndReturnedAsUtc()
    {
        using var app = new TestApp();
        var startUtc = FutureUtc(days: 3, hour: 2); // 09:00 giờ Việt Nam

        var r = await PostBooking(app.As(1), 1, WithOffset(startUtc, 7), WithOffset(startUtc.AddHours(1), 7));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await Json(r);
        Assert.Equal(Iso(startUtc), body.GetProperty("startTime").GetString());
        Assert.Equal(Iso(startUtc.AddHours(1)), body.GetProperty("endTime").GetString());
    }

    [Fact]
    public async Task ListBookings_ReturnsTimesInUtc()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var startUtc = FutureUtc(days: 3, hour: 2);
        await PostBooking(c, 1, WithOffset(startUtc, 7), WithOffset(startUtc.AddHours(1), 7));

        var r = await c.GetAsync($"/bookings?day={startUtc:yyyy-MM-dd}");

        var item = Assert.Single((await Json(r)).EnumerateArray());
        Assert.Equal(Iso(startUtc), item.GetProperty("startTime").GetString());
        Assert.Equal(Iso(startUtc.AddHours(1)), item.GetProperty("endTime").GetString());
    }

    [Fact]
    public async Task Overlap_SameInstantWithDifferentOffsets_Returns409()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: 3, hour: 2);
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);

        // Cùng khoảng thời gian, nhưng viết theo giờ Việt Nam
        var r = await PostBooking(app.As(2), 1, WithOffset(s.AddMinutes(30), 7), WithOffset(s.AddMinutes(90), 7));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task CannotBook_RecentPast_WrittenWithPositiveOffset()
    {
        using var app = new TestApp();
        var startUtc = DateTime.UtcNow.AddHours(-2);

        var r = await PostBooking(app.As(1), 1, WithOffset(startUtc, 7), WithOffset(startUtc.AddHours(1), 7));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task CanBook_NearFuture_WrittenWithNegativeOffset()
    {
        using var app = new TestApp();
        var startUtc = DateTime.UtcNow.AddHours(2);

        var r = await PostBooking(app.As(1), 1, WithOffset(startUtc, -5), WithOffset(startUtc.AddHours(1), -5));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }
}
