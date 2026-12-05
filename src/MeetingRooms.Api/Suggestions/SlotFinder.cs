namespace MeetingRooms.Api.Suggestions;

/// <summary>Khoảng thời gian nửa mở [Start, End), theo UTC.</summary>
public readonly record struct Interval(DateTime Start, DateTime End);

/// <summary>Phòng ứng viên. Danh sách truyền vào <see cref="SlotFinder.Find"/> đã được sắp theo thứ tự ưu tiên.</summary>
public sealed record RoomCandidate(int Id, string Name);

public sealed record Slot(DateTime Start, DateTime End, RoomCandidate Room);

/// <summary>
/// Thuật toán gợi ý khung giờ họp. Không truy cập DB: nhận dữ liệu đã tải sẵn và chỉ tính toán.
///
/// Ý tưởng: quét thời điểm bắt đầu t tăng dần trên lưới 15 phút. Tại mỗi t:
///   1. Đẩy t vào giờ làm việc (08:00–18:00 giờ Việt Nam, thứ Hai–thứ Sáu).
///   2. Nếu một người tham dự bận trong [t, t+d) thì nhảy thẳng tới lúc khoảng bận đó kết thúc.
///   3. Duyệt phòng theo thứ tự (sức chứa nhỏ nhất, id nhỏ nhất); phòng đầu tiên trống
///      (tính cả 10 phút dọn phòng) là kết quả. Nếu không phòng nào trống thì nhảy tới thời điểm
///      sớm nhất mà một phòng hết bận.
/// Khoảng bận của mỗi phòng và của nhóm người tham dự được sắp xếp và gộp trước, nên mỗi danh sách
/// chỉ cần một con trỏ chạy một chiều (t chỉ tăng), không phải tìm lại từ đầu.
/// </summary>
public static class SlotFinder
{
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan CleaningGap = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    public static readonly TimeSpan WorkDayStart = TimeSpan.FromHours(8);
    public static readonly TimeSpan WorkDayEnd = TimeSpan.FromHours(18);

    /// <param name="earliestStart">Thời điểm bắt đầu sớm nhất được phép (đã tính max(searchFrom, now)).</param>
    /// <param name="latestEnd">Thời điểm kết thúc muộn nhất được phép (searchTo).</param>
    /// <param name="duration">Độ dài cuộc họp, bội số của 15 phút, tối đa 10 giờ.</param>
    /// <param name="limit">Số gợi ý tối đa.</param>
    /// <param name="rooms">Các phòng đủ sức chứa, đã sắp theo (sức chứa, id) tăng dần.</param>
    /// <param name="roomBookings">roomBookings[i] là các booking của rooms[i] (thứ tự tuỳ ý).</param>
    /// <param name="attendeeBusy">Mọi khoảng thời gian mà ít nhất một người tham dự đang bận.</param>
    public static List<Slot> Find(
        DateTime earliestStart,
        DateTime latestEnd,
        TimeSpan duration,
        int limit,
        IReadOnlyList<RoomCandidate> rooms,
        IReadOnlyList<IEnumerable<Interval>> roomBookings,
        IEnumerable<Interval> attendeeBusy)
    {
        if (duration <= TimeSpan.Zero || duration > WorkDayEnd - WorkDayStart || duration.Ticks % Step.Ticks != 0)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (rooms.Count != roomBookings.Count)
            throw new ArgumentException("Each room needs its own booking list", nameof(roomBookings));

        var result = new List<Slot>();
        if (rooms.Count == 0 || limit <= 0) return result;

        // Người tham dự được họp liên tiếp, không cần khoảng nghỉ; phòng cần 10 phút dọn trước và sau.
        var people = Merge(attendeeBusy, TimeSpan.Zero);
        var roomBusy = roomBookings.Select(b => Merge(b, CleaningGap)).ToArray();
        var peopleCursor = 0;
        var roomCursor = new int[rooms.Count];

        var t = CeilToStep(earliestStart);
        while (result.Count < limit)
        {
            t = NextWorkingStart(t, duration);
            var end = t + duration;
            if (end > latestEnd) break;

            if (FirstOverlap(people, ref peopleCursor, t, end) is { } busy)
            {
                // Mọi t' trong [t, busy.End) đều vẫn chồng lên khoảng bận này.
                t = CeilToStep(busy.End);
                continue;
            }

            var chosen = -1;
            var retryAt = DateTime.MaxValue;
            for (var i = 0; i < rooms.Count; i++)
            {
                if (FirstOverlap(roomBusy[i], ref roomCursor[i], t, end) is { } blocked)
                {
                    var next = CeilToStep(blocked.End);
                    if (next < retryAt) retryAt = next;
                }
                else
                {
                    chosen = i;
                    break;
                }
            }

            if (chosen < 0)
            {
                // Không phòng nào trống: phòng sớm hết bận nhất quyết định mốc thử tiếp theo.
                t = retryAt;
                continue;
            }

            result.Add(new Slot(t, end, rooms[chosen]));
            t = end; // gợi ý tiếp theo tìm từ lúc gợi ý trước kết thúc
        }

        return result;
    }

    /// <summary>
    /// Trong danh sách khoảng đã sắp xếp và rời nhau, trả về khoảng đầu tiên chồng lên [start, end), nếu có.
    /// Con trỏ được đẩy qua các khoảng kết thúc trước <paramref name="start"/>; vì start chỉ tăng nên
    /// không bao giờ phải lùi lại.
    /// </summary>
    private static Interval? FirstOverlap(List<Interval> intervals, ref int cursor, DateTime start, DateTime end)
    {
        while (cursor < intervals.Count && intervals[cursor].End <= start) cursor++;
        return cursor < intervals.Count && intervals[cursor].Start < end ? intervals[cursor] : null;
    }

    /// <summary>Nới mỗi khoảng thêm <paramref name="pad"/> ở hai đầu, sắp xếp rồi gộp các khoảng chồng/chạm nhau.</summary>
    public static List<Interval> Merge(IEnumerable<Interval> source, TimeSpan pad)
    {
        var sorted = source
            .Where(i => i.End > i.Start)
            .Select(i => new Interval(i.Start - pad, i.End + pad))
            .OrderBy(i => i.Start)
            .ToList();

        var merged = new List<Interval>(sorted.Count);
        foreach (var i in sorted)
        {
            if (merged.Count > 0 && i.Start <= merged[^1].End)
            {
                if (i.End > merged[^1].End) merged[^1] = merged[^1] with { End = i.End };
            }
            else
            {
                merged.Add(i);
            }
        }
        return merged;
    }

    /// <summary>Làm tròn lên mốc 15 phút gần nhất (:00, :15, :30, :45). Giờ Việt Nam lệch UTC số giờ chẵn nên lưới là một.</summary>
    public static DateTime CeilToStep(DateTime t)
    {
        var remainder = t.Ticks % Step.Ticks;
        return DateTime.SpecifyKind(remainder == 0 ? t : t.AddTicks(Step.Ticks - remainder), DateTimeKind.Utc);
    }

    /// <summary>
    /// Thời điểm bắt đầu sớm nhất ≥ <paramref name="t"/> sao cho [start, start + duration) nằm trọn trong
    /// giờ làm việc của một ngày thứ Hai–thứ Sáu (08:00–18:00, UTC+7). <paramref name="t"/> phải nằm trên lưới 15 phút.
    /// </summary>
    public static DateTime NextWorkingStart(DateTime t, TimeSpan duration)
    {
        while (true)
        {
            var local = t + VietnamOffset; // giờ "trên đồng hồ" ở Việt Nam
            var open = local.Date + WorkDayStart;
            var close = local.Date + WorkDayEnd;

            if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || local + duration > close)
                t = local.Date.AddDays(1) + WorkDayStart - VietnamOffset; // 08:00 ngày hôm sau
            else if (local < open)
                t = open - VietnamOffset;
            else
                return DateTime.SpecifyKind(t, DateTimeKind.Utc);
        }
    }
}
