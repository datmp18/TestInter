using System.Net;
using static MeetingRooms.Tests.TestHelpers;
using static MeetingRooms.Tests.TimeHelpers;

namespace MeetingRooms.Tests.Tickets;

/// <summary>
/// Ticket #42: một người không được giữ quá nhiều phòng. Quy tắc đã chọn: tối đa 3 booking còn hiệu lực
/// (chưa kết thúc) do chính người đó tạo. Admin được miễn. Người tham dự không bị tính.
/// </summary>
public class Ticket42_ActiveBookingLimitTests
{
    [Fact]
    public async Task ThirdActiveBooking_IsAllowed()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc(days: 5);

        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Created, (await PostBooking(c, 1 + i, s, s.AddHours(1))).StatusCode);
        var third = await PostBooking(c, 3, s, s.AddHours(1));

        Assert.Equal(HttpStatusCode.Created, third.StatusCode);
    }

    [Fact]
    public async Task FourthActiveBooking_Returns422()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc(days: 5);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Created, (await PostBooking(c, 1 + i, s, s.AddHours(1))).StatusCode);

        var fourth = await PostBooking(c, 4, s, s.AddHours(1));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, fourth.StatusCode);
        Assert.Contains("3", (await Json(fourth)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task CancellingOne_FreesASlot()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc(days: 5);
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
            ids.Add((await Json(await PostBooking(c, 1 + i, s, s.AddHours(1)))).GetProperty("id").GetInt32());
        await c.DeleteAsync($"/bookings/{ids[0]}");

        var r = await PostBooking(c, 4, s, s.AddHours(1));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task BookingsOfOthers_AreNotCounted()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: 5);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(2), 1 + i, s, s.AddHours(1))).StatusCode);

        // An chỉ tạo booking đầu tiên, dù Binh đã tạo 3 booking khác
        var r = await PostBooking(app.As(1), 4, s, s.AddHours(1), participants: [2]);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task EndedBookings_AreNotCounted()
    {
        using var app = new TestApp();
        _ = app.As(1); // khởi động host để EnsureCreated tạo bảng trước khi ghi dữ liệu trực tiếp
        var past = FutureUtc(days: -10);
        for (var i = 0; i < 3; i++)
            InsertBooking(app, roomId: 1 + i, userId: 1, past.AddHours(i), past.AddHours(i + 1));
        var s = FutureUtc(days: 5);

        var r = await PostBooking(app.As(1), 4, s, s.AddHours(1));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task Admin_IsExempt()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: 5);
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(3), 1 + i, s, s.AddHours(1))).StatusCode);
    }

    [Fact]
    public async Task ParticipantRole_IsNotCounted()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: 5);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(2), 1 + i, s, s.AddHours(1), participants: [1])).StatusCode);

        var r = await PostBooking(app.As(3), 4, s, s.AddHours(1), participants: [1]);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }
}
