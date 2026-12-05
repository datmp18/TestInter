using System.Net;
using static MeetingRooms.Tests.TestHelpers;

namespace MeetingRooms.Tests.Regression;

/// <summary>
/// Lỗi 4: participantIds không được loại trùng. Nếu chứa id trùng hoặc chứa chính người tạo thì
/// EF Core báo lỗi trùng khoá (BookingId, UserId) và API trả 500. Đặc tả mục 6.
/// </summary>
public class Bug04_ParticipantDedupTests
{
    [Fact]
    public async Task DuplicateParticipantsAndCreator_AreDeduplicated()
    {
        using var app = new TestApp();
        var s = FutureUtc();

        var r = await PostBooking(app.As(1), 1, s, s.AddHours(1), participants: [1, 2, 2, 1]);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var ids = (await Json(r)).GetProperty("participantIds").EnumerateArray().Select(x => x.GetInt32()).Order();
        Assert.Equal([1, 2], ids);
    }

    [Fact]
    public async Task CreatorIsAlwaysAParticipant()
    {
        using var app = new TestApp();
        var s = FutureUtc();

        var r = await PostBooking(app.As(2), 1, s, s.AddHours(1), participants: [3]);

        var ids = (await Json(r)).GetProperty("participantIds").EnumerateArray().Select(x => x.GetInt32()).Order();
        Assert.Equal([2, 3], ids);
    }
}
