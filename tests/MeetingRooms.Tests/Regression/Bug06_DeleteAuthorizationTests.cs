using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 6 (bảo mật): DELETE /bookings/{id} không kiểm tra quyền, ai cũng xoá được booking của người khác.
/// Đặc tả mục 7: chỉ người tạo hoặc admin.
/// </summary>
public class Bug06_DeleteAuthorizationTests
{
    private static async Task<int> CreateAsUser1(TestApp app, int[]? participants = null)
    {
        var s = FutureUtc();
        var r = await PostBooking(app.As(1), 1, s, s.AddHours(1), participants);
        return (await Json(r)).GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task OtherUser_CannotDelete_Returns403()
    {
        using var app = new TestApp();
        var id = await CreateAsUser1(app);

        var r = await app.As(2).DeleteAsync($"/bookings/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(1, (await Json(await app.As(1).GetAsync("/bookings"))).GetArrayLength());
    }

    [Fact]
    public async Task Participant_WhoIsNotCreator_CannotDelete()
    {
        using var app = new TestApp();
        var id = await CreateAsUser1(app, participants: [2]);

        var r = await app.As(2).DeleteAsync($"/bookings/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Admin_CanDelete()
    {
        using var app = new TestApp();
        var id = await CreateAsUser1(app);

        var r = await app.As(3).DeleteAsync($"/bookings/{id}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(0, (await Json(await app.As(1).GetAsync("/bookings"))).GetArrayLength());
    }

    [Fact]
    public async Task DeleteUnknownBooking_Returns404()
    {
        using var app = new TestApp();

        var r = await app.As(3).DeleteAsync("/bookings/12345");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
