using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static MeetingRooms.Tests.TestHelpers;
using static MeetingRooms.Tests.TimeHelpers;

namespace MeetingRooms.Tests.Suggestions;

/// <summary>Kiểm tra POST /suggestions qua HTTP: validate và các quy tắc của đặc tả Phần B.</summary>
public class SuggestionApiTests
{
    private static Task<HttpResponseMessage> Suggest(HttpClient c, DateTime from, DateTime to,
        int duration = 60, int[]? participants = null, int? minCapacity = null, int limit = 5) =>
        c.PostAsJsonAsync("/suggestions", new
        {
            participantIds = participants,
            durationMinutes = duration,
            searchFrom = WithOffset(from, 7),
            searchTo = WithOffset(to, 7),
            minCapacity,
            limit,
        });

    private static List<string> Starts(JsonElement body) =>
        body.EnumerateArray().Select(x => x.GetProperty("startTime").GetString()!).ToList();

    [Fact]
    public async Task ReturnsUtcTimes_OnTheRequestedGrid()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 0), Vn(monday.AddDays(4), 18));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var list = await Json(r);
        Assert.Equal(5, list.GetArrayLength());
        var first = list[0];
        Assert.Equal(Iso(Vn(monday, 8)), first.GetProperty("startTime").GetString());
        Assert.Equal(Iso(Vn(monday, 9)), first.GetProperty("endTime").GetString());
        Assert.EndsWith("Z", first.GetProperty("startTime").GetString());
        Assert.Equal("Danang", first.GetProperty("roomName").GetString()); // sức chứa nhỏ nhất
    }

    [Fact]
    public async Task ParticipantsAndCreator_BusyTimesAreSkipped()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);
        // An (người gọi) có họp 8–10; Admin (3) là người tham dự có họp 10–11
        await PostBooking(app.As(1), 1, Vn(monday, 8), Vn(monday, 10));
        await PostBooking(app.As(3), 2, Vn(monday, 10), Vn(monday, 11), participants: [2]);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), participants: [3], limit: 1);

        var first = (await Json(r))[0];
        Assert.Equal(Iso(Vn(monday, 11)), first.GetProperty("startTime").GetString());
    }

    [Fact]
    public async Task RoomBusy_FallsBackToAnotherRoom()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);
        await PostBooking(app.As(3), 3, Vn(monday, 8), Vn(monday, 9)); // Danang bận

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), limit: 1);

        var first = (await Json(r))[0];
        Assert.Equal("Hanoi", first.GetProperty("roomName").GetString());
        Assert.Equal(Iso(Vn(monday, 8)), first.GetProperty("startTime").GetString());
    }

    [Fact]
    public async Task MinCapacity_FiltersSmallRooms()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), minCapacity: 9, limit: 1);

        Assert.Equal("Saigon", (await Json(r))[0].GetProperty("roomName").GetString());
    }

    [Fact]
    public async Task NoRoomHasEnoughCapacity_ReturnsEmptyList()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), minCapacity: 50);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, (await Json(r)).GetArrayLength());
    }

    [Fact]
    public async Task PastSearchStart_IsClampedToNow()
    {
        using var app = new TestApp();
        var before = DateTime.UtcNow;

        var r = await Suggest(app.As(1), DateTime.UtcNow.AddDays(-3), DateTime.UtcNow.AddDays(3), limit: 3);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        foreach (var s in Starts(await Json(r)))
            Assert.True(DateTimeOffset.Parse(s).UtcDateTime >= before, $"suggestion {s} is in the past");
    }

    [Fact]
    public async Task Duration240_IsAccepted()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), duration: 240, limit: 1);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task WindowOfExactlyFourteenDays_IsAccepted()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 0), Vn(monday, 0).AddDays(14));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Theory]
    [InlineData(10, 5)]   // không phải bội số của 15
    [InlineData(20, 5)]
    [InlineData(255, 5)]  // quá 240
    [InlineData(0, 5)]
    [InlineData(60, 0)]   // limit ngoài 1–20
    [InlineData(60, 21)]
    public async Task InvalidDurationOrLimit_Returns400(int duration, int limit)
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), duration: duration, limit: limit);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task SearchToNotAfterSearchFrom_Returns400()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 18), Vn(monday, 8));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task WindowLongerThanFourteenDays_Returns400()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 0), Vn(monday, 0).AddDays(14).AddMinutes(1));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task UnknownParticipant_Returns400WithId()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), participants: [2, 999]);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("999", (await Json(r)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task NegativeMinCapacity_Returns400()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.As(1), Vn(monday, 8), Vn(monday, 18), minCapacity: -1);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task RequiresAuth()
    {
        using var app = new TestApp();
        var monday = VnMonday(2);

        var r = await Suggest(app.Anonymous(), Vn(monday, 8), Vn(monday, 18));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
