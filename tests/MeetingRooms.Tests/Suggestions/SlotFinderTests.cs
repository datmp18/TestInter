using MeetingRooms.Api.Suggestions;

namespace MeetingRooms.Tests.Suggestions;

/// <summary>Test thuần thuật toán, không đụng DB. Mốc 14/12/2026 là thứ Hai.</summary>
public class SlotFinderTests
{
    private static readonly RoomCandidate Hanoi = new(1, "Hanoi");
    private static readonly RoomCandidate Saigon = new(2, "Saigon");

    private static DateTime At(int day, int hour, int minute = 0) =>
        new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-7); // giờ VN -> UTC

    private static Interval Iv(DateTime s, DateTime e) => new(s, e);

    private static List<Slot> Find(DateTime from, DateTime to, int minutes, int limit,
        IReadOnlyList<RoomCandidate>? rooms = null,
        IReadOnlyList<IEnumerable<Interval>>? roomBusy = null,
        IEnumerable<Interval>? people = null)
    {
        rooms ??= [Hanoi];
        roomBusy ??= rooms.Select(_ => (IEnumerable<Interval>)[]).ToList();
        return SlotFinder.Find(from, to, TimeSpan.FromMinutes(minutes), limit, rooms, roomBusy, people ?? []);
    }

    [Fact]
    public void StartsAtOpeningTime()
    {
        var s = Find(At(14, 0), At(15, 0), 60, 1);

        Assert.Equal(At(14, 8), s.Single().Start);
    }

    [Fact]
    public void SnapsUpToQuarterHour()
    {
        var s = Find(At(14, 9, 7), At(15, 0), 60, 1);

        Assert.Equal(At(14, 9, 15), s.Single().Start);
    }

    [Fact]
    public void SkipsWeekend()
    {
        // Thứ Bảy 12/12 và Chủ Nhật 13/12 không có giờ làm việc
        var s = Find(At(12, 9), At(14, 18), 60, 1);

        Assert.Equal(At(14, 8), s.Single().Start);
    }

    [Fact]
    public void SlotEndingAtClosingTimeIsValid()
    {
        var s = Find(At(14, 17), At(14, 18), 60, 1);

        Assert.Equal(At(14, 17), s.Single().Start);
        Assert.Equal(At(14, 18), s.Single().End);
    }

    [Fact]
    public void SlotCrossingClosingTimeIsRejected()
    {
        // 17:30–18:30 không hợp lệ, phải sang 8:00 hôm sau
        var s = Find(At(14, 17, 30), At(16, 18), 60, 1);

        Assert.Equal(At(15, 8), s.Single().Start);
    }

    [Fact]
    public void ParticipantBusy_SkipsPastBusyBlock()
    {
        var s = Find(At(14, 8), At(14, 18), 60, 1, people: [Iv(At(14, 8), At(14, 10))]);

        Assert.Equal(At(14, 10), s.Single().Start);
    }

    [Fact]
    public void ParticipantsMayBackToBack()
    {
        var s = Find(At(14, 8), At(14, 18), 60, 1, people: [Iv(At(14, 8), At(14, 9))]);

        Assert.Equal(At(14, 9), s.Single().Start);
    }

    [Fact]
    public void Room_NeedsTenMinutesCleaningAfterBooking()
    {
        // Phòng bận 8:00–9:00 nên sớm nhất là 9:10, làm tròn lên 9:15
        var s = Find(At(14, 8), At(14, 18), 60, 1,
            roomBusy: [[Iv(At(14, 8), At(14, 9))]]);

        Assert.Equal(At(14, 9, 15), s.Single().Start);
    }

    [Fact]
    public void Room_CleaningGapAppliesBeforeBookingToo()
    {
        // Phòng bận từ 9:00; slot 60 phút phải kết thúc trước 8:50 nên không dùng được 8:00 (kết thúc 9:00)
        var s = Find(At(14, 8), At(14, 18), 60, 1,
            roomBusy: [[Iv(At(14, 9), At(14, 10))]]);

        Assert.Equal(At(14, 10, 15), s.Single().Start);
    }

    [Fact]
    public void ConsecutiveSuggestions_StartAtPreviousEnd()
    {
        var s = Find(At(14, 8), At(14, 18), 60, 3);

        Assert.Equal([At(14, 8), At(14, 9), At(14, 10)], s.Select(x => x.Start));
    }

    [Fact]
    public void FirstRoomBusy_FallsBackToNextRoom()
    {
        var s = Find(At(14, 8), At(14, 18), 60, 1,
            rooms: [Hanoi, Saigon],
            roomBusy: [[Iv(At(14, 8), At(14, 9))], []]);

        Assert.Equal(Saigon, s.Single().Room);
        Assert.Equal(At(14, 8), s.Single().Start);
    }

    [Fact]
    public void AllRoomsBusy_JumpsToEarliestRelease()
    {
        // Hanoi bận đến 10:00, Saigon chỉ đến 9:00 -> Saigon trống từ 9:10, làm tròn 9:15
        var s = Find(At(14, 8), At(14, 18), 60, 1,
            rooms: [Hanoi, Saigon],
            roomBusy: [[Iv(At(14, 8), At(14, 10))], [Iv(At(14, 8), At(14, 9))]]);

        Assert.Equal(Saigon, s.Single().Room);
        Assert.Equal(At(14, 9, 15), s.Single().Start);
    }

    [Fact]
    public void FirstFreeRoomInGivenOrderWins()
    {
        var s = Find(At(14, 8), At(14, 18), 60, 1, rooms: [Hanoi, Saigon]);

        Assert.Equal(Hanoi, s.Single().Room);
    }

    [Fact]
    public void WindowEnd_ExcludesSlotsThatEndLater()
    {
        var s = Find(At(14, 8), At(14, 9), 60, 5);

        Assert.Single(s);
    }

    [Fact]
    public void FullDuration_240Minutes_Works()
    {
        var s = Find(At(14, 8), At(14, 18), 240, 2);

        Assert.Equal([At(14, 8), At(14, 12)], s.Select(x => x.Start));
    }

    [Fact]
    public void NoRooms_ReturnsEmpty()
    {
        var s = SlotFinder.Find(At(14, 8), At(14, 18), TimeSpan.FromHours(1), 5,
            Array.Empty<RoomCandidate>(), Array.Empty<IEnumerable<Interval>>(), []);

        Assert.Empty(s);
    }

    [Fact]
    public void WindowTooShort_ReturnsEmpty()
    {
        Assert.Empty(Find(At(14, 17, 30), At(14, 18), 60, 5));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(0)]
    [InlineData(615)]  // quá 10 giờ
    public void InvalidDuration_Throws(int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Find(At(14, 8), At(14, 18), minutes, 1));
    }

    [Fact]
    public void Merge_CombinesOverlappingAndTouchingIntervals()
    {
        var merged = SlotFinder.Merge(
            [Iv(At(14, 9), At(14, 10)), Iv(At(14, 8), At(14, 9)), Iv(At(14, 11), At(14, 12))],
            TimeSpan.Zero);

        Assert.Equal([Iv(At(14, 8), At(14, 10)), Iv(At(14, 11), At(14, 12))], merged);
    }

    [Fact]
    public void Merge_PadsEachInterval()
    {
        var merged = SlotFinder.Merge([Iv(At(14, 8), At(14, 9))], TimeSpan.FromMinutes(10));

        Assert.Equal([Iv(At(14, 7, 50), At(14, 9, 10))], merged);
    }
}
