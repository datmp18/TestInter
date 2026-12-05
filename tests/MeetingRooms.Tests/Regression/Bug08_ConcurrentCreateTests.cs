using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 8 (race condition): kiểm tra trùng lịch và INSERT không nằm trong cùng một transaction,
/// nên nhiều request đồng thời cho cùng phòng, cùng giờ có thể cùng lọt qua bước kiểm tra.
/// </summary>
public class Bug08_ConcurrentCreateTests
{
    [Fact]
    public async Task ConcurrentCreates_SameRoomSameTime_OnlyOneSucceeds()
    {
        using var app = new TestApp();
        var s = FutureUtc(days: 4);
        var clients = Enumerable.Range(0, 12).Select(i => app.As(1 + i % 3)).ToArray();

        var responses = await Task.WhenAll(clients.Select(c => PostBooking(c, 1, s, s.AddHours(1))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }
}
