using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests;

public class BookingTests
{
    [Fact]
    public async Task ListRooms()
    {
        using var app = new TestApp();
        var r = await app.Anonymous().GetAsync("/rooms");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(5, (await Json(r)).GetArrayLength());
    }

    [Fact]
    public async Task RequiresAuth()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        var r = await PostBooking(app.Anonymous(), 1, s, s.AddHours(1));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task CreateBooking_Success()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        var r = await PostBooking(app.As(1), 1, s, s.AddHours(1));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await Json(r);
        Assert.Equal("Hanoi", body.GetProperty("roomName").GetString());
        Assert.Equal("An", body.GetProperty("userName").GetString());
    }

    [Fact]
    public async Task CreateBooking_WithParticipants()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        var r = await PostBooking(app.As(1), 2, s, s.AddHours(1), participants: new[] { 2 });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var ids = (await Json(r)).GetProperty("participantIds").EnumerateArray().Select(x => x.GetInt32()).Order().ToArray();
        Assert.Equal(new[] { 1, 2 }, ids);
    }

    [Fact]
    public async Task CreateBooking_UnknownRoom()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        var r = await PostBooking(app.As(1), 999, s, s.AddHours(1));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Overlap_Returns409()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);
        var r = await PostBooking(app.As(2), 1, s.AddMinutes(30), s.AddMinutes(90));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task SameTime_DifferentRoom_Ok()
    {
        using var app = new TestApp();
        var s = FutureUtc();
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(2), 2, s, s.AddHours(1))).StatusCode);
    }

    [Fact]
    public async Task CannotBook_FarPast()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: -30);
        var r = await PostBooking(app.As(1), 1, s, s.AddHours(1));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ListBookings_ByDay()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var day1 = FutureUtc(days: 2);
        var day2 = FutureUtc(days: 3);
        await PostBooking(c, 1, day1, day1.AddHours(1));
        await PostBooking(c, 1, day2, day2.AddHours(1));

        var r = await c.GetAsync($"/bookings?day={day1:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, (await Json(r)).GetArrayLength());
    }

    [Fact]
    public async Task Owner_CanDelete()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc();
        var id = (await Json(await PostBooking(c, 1, s, s.AddHours(1)))).GetProperty("id").GetInt32();
        var r = await c.DeleteAsync($"/bookings/{id}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }
}
