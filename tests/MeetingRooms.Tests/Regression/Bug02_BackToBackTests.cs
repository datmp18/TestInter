using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 2: FindConflictAsync dùng &lt;= và &gt;= nên hai lịch nối tiếp nhau (9:00–10:00 và 10:00–11:00)
/// bị coi là chồng lên nhau. Đặc tả mục 1 và 4: khoảng [start, end) là nửa mở.
/// </summary>
public class Bug02_BackToBackTests
{
    [Fact]
    public async Task BackToBack_AfterExisting_IsAllowed()
    {
        using var app = new TestApp();
        var s = FutureUtc(hour: 9);
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);

        var r = await PostBooking(app.As(2), 1, s.AddHours(1), s.AddHours(2));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task BackToBack_BeforeExisting_IsAllowed()
    {
        using var app = new TestApp();
        var s = FutureUtc(hour: 10);
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);

        var r = await PostBooking(app.As(2), 1, s.AddHours(-1), s);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Theory]
    [InlineData(-30, 30)]   // chồng phần đầu
    [InlineData(59, 120)]   // chồng 1 phút ở cuối
    [InlineData(10, 20)]    // nằm gọn bên trong
    [InlineData(-60, 120)]  // bao trùm
    public async Task RealOverlap_StillReturns409(int startOffsetMinutes, int endOffsetMinutes)
    {
        using var app = new TestApp();
        var s = FutureUtc(hour: 9);
        Assert.Equal(HttpStatusCode.Created, (await PostBooking(app.As(1), 1, s, s.AddHours(1))).StatusCode);

        var r = await PostBooking(app.As(2), 1, s.AddMinutes(startOffsetMinutes), s.AddMinutes(endOffsetMinutes));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }
}
