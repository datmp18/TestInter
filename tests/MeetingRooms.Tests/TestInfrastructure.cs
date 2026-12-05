using System.Data.Common;
using System.Globalization;
using MeetingRooms.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRooms.Tests;

/// <summary>Đếm số lệnh SQL mà API gửi xuống database (dùng để bắt lỗi N+1).</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return ValueTask.FromResult(result);
    }
}

/// <summary>TestApp có gắn bộ đếm lệnh SQL.</summary>
public class QueryCountingTestApp : TestApp
{
    public CommandCounter Commands { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(Commands)));
    }
}

public static class TimeHelpers
{
    /// <summary>Biểu diễn một thời điểm UTC dưới dạng ISO 8601 kèm offset, ví dụ 2026-12-10T09:00:00+07:00.</summary>
    public static string WithOffset(DateTime utc, int offsetHours) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc))
            .ToOffset(TimeSpan.FromHours(offsetHours))
            .ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>Giờ địa phương Việt Nam (UTC+7) của một ngày, đổi sang thời điểm UTC.</summary>
    public static DateTime Vn(DateTime localDay, int hour, int minute = 0) =>
        new DateTime(localDay.Year, localDay.Month, localDay.Day, hour, minute, 0, DateTimeKind.Utc).AddHours(-7);

    /// <summary>Thứ Hai (theo giờ Việt Nam) cách đây ít nhất một tuần. weeksAhead=2 là thứ Hai của tuần thứ 2 kể từ tuần sau.</summary>
    public static DateTime VnMonday(int weeksAhead)
    {
        var today = DateTime.UtcNow.AddHours(7).Date;
        var daysToMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        if (daysToMonday == 0) daysToMonday = 7;
        return today.AddDays(daysToMonday + 7 * (weeksAhead - 1));
    }

    /// <summary>Thêm thẳng một booking vào DB (bỏ qua API), dùng để dựng dữ liệu.</summary>
    public static int InsertBooking(TestApp app, int roomId, int userId, DateTime startUtc, DateTime endUtc,
        params int[] participantIds)
    {
        using var db = app.NewDb();
        var booking = new Booking
        {
            RoomId = roomId,
            UserId = userId,
            Title = "Seeded",
            StartTime = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc),
            EndTime = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc),
            CreatedAt = DateTime.UtcNow,
        };
        foreach (var uid in participantIds)
            booking.Participants.Add(new BookingParticipant { UserId = uid });
        db.Bookings.Add(booking);
        db.SaveChanges();
        return booking.Id;
    }
}
