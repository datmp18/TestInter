using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 3: không kiểm tra endTime &gt; startTime. Đặc tả mục 2.
/// </summary>
public class Bug03_TimeRangeValidationTests
{
    [Fact]
    public async Task EndEqualsStart_Returns400()
    {
        using var app = new TestApp();
        var s = FutureUtc();

        var r = await PostBooking(app.As(1), 1, s, s);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task EndBeforeStart_Returns400()
    {
        using var app = new TestApp();
        var s = FutureUtc();

        var r = await PostBooking(app.As(1), 1, s, s.AddMinutes(-30));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
