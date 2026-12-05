using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRooms.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MeetingRooms.Tests;

/// <summary>
/// Chạy API trong bộ nhớ, mỗi instance dùng một database SQLite in-memory riêng.
/// </summary>
public class TestApp : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _keepAlive;

    public string ConnectionString { get; }

    public TestApp()
    {
        ConnectionString = $"Data Source=mr_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        // Giữ một kết nối mở để database in-memory không bị xoá giữa các request
        _keepAlive = new SqliteConnection(ConnectionString);
        _keepAlive.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString,
            }));
    }

    public HttpClient As(int userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", userId.ToString(CultureInfo.InvariantCulture));
        return client;
    }

    public HttpClient Anonymous() => CreateClient();

    public AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ConnectionString).Options);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _keepAlive.Dispose();
    }
}

public static class TestHelpers
{
    /// <summary>Một mốc thời gian trong tương lai, theo UTC.</summary>
    public static DateTime FutureUtc(int days = 2, int hour = 9, int minute = 0) =>
        DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(days).AddHours(hour).AddMinutes(minute), DateTimeKind.Utc);

    public static string Iso(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static Task<HttpResponseMessage> PostBooking(
        HttpClient client, int roomId, DateTime start, DateTime end, int[]? participants = null, string title = "Meeting") =>
        PostBooking(client, roomId, Iso(start), Iso(end), participants, title);

    public static Task<HttpResponseMessage> PostBooking(
        HttpClient client, int roomId, string start, string end, int[]? participants = null, string title = "Meeting") =>
        client.PostAsJsonAsync("/bookings", new
        {
            roomId,
            title,
            startTime = start,
            endTime = end,
            participantIds = participants,
        });

    public static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();
}
