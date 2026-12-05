using System.Net;
using static MeetingRooms.Tests.TestHelpers;
using static MeetingRooms.Tests.TimeHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 7 (hiệu năng): ListBookingsAsync bị N+1, mỗi booking chạy thêm 3 câu SQL (room, owner, participants).
/// Với hàng trăm booking mỗi ngày là hàng trăm round-trip tới DB. Đặc tả mục 8.
/// </summary>
public class Bug07_ListBookingsQueryCountTests
{
    [Fact]
    public async Task ListBookings_UsesConstantNumberOfQueries()
    {
        using var app = new QueryCountingTestApp();
        var c = app.As(1);
        var day = FutureUtc(days: 3, hour: 0);
        for (var i = 0; i < 40; i++)
        {
            var start = day.AddMinutes(30 * i);
            InsertBooking(app, roomId: 1 + i % 5, userId: 1 + i % 3, start, start.AddMinutes(30), 1 + i % 3, 1 + (i + 1) % 3);
        }

        app.Commands.Reset();
        var r = await c.GetAsync($"/bookings?day={day:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(40, (await Json(r)).GetArrayLength());
        // 1 câu tra user (X-User-Id) + 1 câu lấy danh sách. Không phụ thuộc số booking.
        Assert.True(app.Commands.Count <= 3, $"Expected at most 3 SQL commands, got {app.Commands.Count}");
    }

    [Fact]
    public async Task ListBookings_ReturnsNamesAndParticipants()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc(days: 3, hour: 9);
        await PostBooking(c, 2, s, s.AddHours(1), participants: [3]);
        await PostBooking(app.As(2), 1, s, s.AddHours(1));

        var list = (await Json(await c.GetAsync($"/bookings?day={s:yyyy-MM-dd}"))).EnumerateArray().ToList();

        Assert.Equal(2, list.Count);
        var saigon = list.Single(b => b.GetProperty("roomId").GetInt32() == 2);
        Assert.Equal("Saigon", saigon.GetProperty("roomName").GetString());
        Assert.Equal("An", saigon.GetProperty("userName").GetString());
        Assert.Equal([1, 3], saigon.GetProperty("participantIds").EnumerateArray().Select(x => x.GetInt32()).Order());
        var hanoi = list.Single(b => b.GetProperty("roomId").GetInt32() == 1);
        Assert.Equal("Binh", hanoi.GetProperty("userName").GetString());
    }
}
