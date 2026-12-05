using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;
using static MeetingRooms.Tests.TestHelpers;
using static MeetingRooms.Tests.TimeHelpers;

namespace MeetingRooms.Tests.Suggestions;

/// <summary>
/// Dữ liệu lớn: 100 phòng, 250 000 booking lịch sử (đã kết thúc từ năm 2000–2014) và lịch tương lai trong cửa sổ 14 ngày.
/// Dữ liệu tạo bằng SQL đệ quy để seed nhanh.
/// </summary>
public class SuggestionPerformanceTests
{
    private const int RoomCount = 100;
    private const int HistoryBookings = 250_000;
    private const int SlotsPerDay = 48; // 30 phút

    /// <summary>Mục tiêu của đề bài.</summary>
    private static readonly TimeSpan Target = TimeSpan.FromMilliseconds(500);

    /// <summary>Chốt an toàn cho ca dày đặc, xem SUBMISSION.md mục "Hiệu năng".</summary>
    private static readonly TimeSpan DenseGuard = TimeSpan.FromSeconds(2);

    private readonly ITestOutputHelper _output;

    public SuggestionPerformanceTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Realistic_SparseCalendar_MeetsTarget()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var monday = VnMonday(3);
        var from = Vn(monday, 0);
        // Mỗi phòng có 1 booking 30 phút mỗi 4 giờ trong 14 ngày (48 booking/phòng/14 ngày ... 6 booking mỗi ngày).
        SeedData(app, from, busyDays: 14, slotStride: 8);

        await Suggest(c, from, from.AddHours(1)); // khởi động, không tính vào kết quả
        var sw = Stopwatch.StartNew();
        var r = await Suggest(c, from, from.AddDays(14));
        sw.Stop();

        _output.WriteLine($"Sparse 14-day window, {HistoryBookings:N0} history + ~8,400 future bookings: {sw.ElapsedMilliseconds} ms");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var first = (await Json(r))[0];
        // Danang (sức chứa 4, id nhỏ nhất) bận 8:00–8:30, đệm dọn 10 phút nên sớm nhất là 8:40 -> làm tròn 8:45
        Assert.Equal(Iso(Vn(monday, 8, 45)), first.GetProperty("startTime").GetString());
        Assert.Equal("Danang", first.GetProperty("roomName").GetString());
        Assert.True(sw.Elapsed < Target, $"Took {sw.ElapsedMilliseconds} ms, target {Target.TotalMilliseconds} ms");
    }

    [Fact]
    public async Task Dense_ScansNineDays_ReachesLastOpenDay()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var monday = VnMonday(3);
        var from = Vn(monday, 0);
        // Mọi phòng kín từ thứ Hai đến hết thứ Ba tuần thứ hai (43 200 booking tương lai). Slot đầu tiên là thứ Tư 8:00.
        SeedData(app, from, busyDays: 9, slotStride: 1);
        var wednesday = monday.AddDays(9);

        await Suggest(c, from, from.AddHours(1));
        var sw = Stopwatch.StartNew();
        var r = await Suggest(c, from, from.AddDays(14));
        sw.Stop();

        _output.WriteLine($"Dense 14-day window, 43,200 future bookings: {sw.ElapsedMilliseconds} ms (target {Target.TotalMilliseconds} ms)");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var list = (await Json(r)).EnumerateArray().ToList();
        Assert.Equal(5, list.Count);
        Assert.Equal(Iso(Vn(wednesday, 8)), list[0].GetProperty("startTime").GetString());
        Assert.Equal("Danang", list[0].GetProperty("roomName").GetString());
        Assert.True(sw.Elapsed < DenseGuard, $"Took {sw.ElapsedMilliseconds} ms, guard {DenseGuard.TotalMilliseconds} ms");
    }

    [Fact]
    public async Task Dense_FullyBooked_ReturnsEmpty()
    {
        using var app = new TestApp();
        var c = app.As(1);
        var monday = VnMonday(3);
        var from = Vn(monday, 0);
        // Mọi phòng kín suốt 14 ngày: 67 200 booking tương lai, không có chỗ trống nào.
        SeedData(app, from, busyDays: 14, slotStride: 1);

        await Suggest(c, from, from.AddHours(1));
        var sw = Stopwatch.StartNew();
        var r = await Suggest(c, from, from.AddDays(14), limit: 20);
        sw.Stop();

        _output.WriteLine($"Fully booked 14-day window, 67,200 future bookings: {sw.ElapsedMilliseconds} ms (target {Target.TotalMilliseconds} ms)");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, (await Json(r)).GetArrayLength());
        Assert.True(sw.Elapsed < DenseGuard, $"Took {sw.ElapsedMilliseconds} ms, guard {DenseGuard.TotalMilliseconds} ms");
    }

    private static Task<HttpResponseMessage> Suggest(HttpClient c, DateTime from, DateTime to, int limit = 5) =>
        c.PostAsJsonAsync("/suggestions", new
        {
            participantIds = (int[]?)null,
            durationMinutes = 60,
            searchFrom = WithOffset(from, 7),
            searchTo = WithOffset(to, 7),
            minCapacity = (int?)null,
            limit,
        });

    /// <summary>
    /// Thêm phòng 6–100. Với mỗi phòng và mỗi slot 30 phút s = 0, stride, 2·stride, ... trong busyDays ngày đầu
    /// của cửa sổ, tạo một booking 30 phút. Thêm 250 000 booking lịch sử đã kết thúc từ năm 2000.
    /// </summary>
    private static void SeedData(TestApp app, DateTime from, int busyDays, int slotStride)
    {
        // Tạo sẵn client để EnsureCreated chạy trước khi ghi dữ liệu
        using var _ = app.As(1);
        using var conn = new SqliteConnection(app.ConnectionString);
        conn.Open();
        Exec(conn, """
            WITH RECURSIVE seq(n) AS (SELECT 6 UNION ALL SELECT n + 1 FROM seq WHERE n < 100)
            INSERT INTO rooms (Id, Name, Capacity) SELECT n, 'Room ' || n, 4 + n % 12 FROM seq;
            """);

        var busyTotal = RoomCount * (busyDays * SlotsPerDay / slotStride);
        Exec(conn, """
            WITH RECURSIVE seq(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM seq WHERE n < @total - 1)
            INSERT INTO bookings (RoomId, UserId, Title, StartTime, EndTime, CreatedAt)
            SELECT n % 100 + 1, 2, 'Busy',
                   datetime(@from, '+' || (((n / 100) * @stride) * 30) || ' minutes') || '.000000',
                   datetime(@from, '+' || (((n / 100) * @stride) * 30 + 30) || ' minutes') || '.000000',
                   @from || '.000000'
            FROM seq;
            """,
            ("@total", busyTotal),
            ("@stride", slotStride),
            ("@from", from.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));

        Exec(conn, $"""
            WITH RECURSIVE seq(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM seq WHERE n < {HistoryBookings - 1})
            INSERT INTO bookings (RoomId, UserId, Title, StartTime, EndTime, CreatedAt)
            SELECT n % 100 + 1, 2, 'History',
                   datetime('2000-01-01 00:00:00', '+' || (n * 30) || ' minutes') || '.000000',
                   datetime('2000-01-01 00:00:00', '+' || (n * 30 + 30) || ' minutes') || '.000000',
                   '2000-01-01 00:00:00.000000'
            FROM seq;
            """);
    }

    private static void Exec(SqliteConnection conn, string sql, params (string, object)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }
}
