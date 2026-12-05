using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 5: participantIds chứa id người dùng không tồn tại thì vỡ khoá ngoại khi SaveChanges và API
/// trả 500. Đặc tả mục 6: phải trả 4xx kèm thông báo rõ ràng.
/// </summary>
public class Bug05_UnknownParticipantTests
{
    [Fact]
    public async Task UnknownParticipant_Returns4xxWithMessage_AndSavesNothing()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var s = FutureUtc();

        var r = await PostBooking(c, 1, s, s.AddHours(1), participants: [2, 999]);

        Assert.InRange((int)r.StatusCode, 400, 499);
        Assert.Contains("999", (await Json(r)).GetProperty("error").GetString());
        var list = await Json(await c.GetAsync("/bookings"));
        Assert.Equal(0, list.GetArrayLength());
    }
}
