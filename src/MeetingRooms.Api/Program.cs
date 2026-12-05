using MeetingRooms.Api;
using MeetingRooms.Api.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                           ?? "Data Source=booking.db";
    options.UseSqlite(connectionString);
});
builder.Services.AddScoped<BookingService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    Seed.Run(db);
}

app.MapGet("/rooms", async (AppDbContext db) =>
    await db.Rooms.OrderBy(r => r.Id)
        .Select(r => new RoomDto(r.Id, r.Name, r.Capacity))
        .ToListAsync());

app.MapPost("/bookings", async (BookingCreateRequest req, HttpContext http, AppDbContext db, BookingService svc) =>
{
    var user = await CurrentUser.GetAsync(http, db);
    if (user is null) return Results.Unauthorized();
    try
    {
        var dto = await svc.CreateBookingAsync(user, req);
        return Results.Created($"/bookings/{dto.Id}", dto);
    }
    catch (BookingException e)
    {
        return e.ToResult();
    }
});

app.MapGet("/bookings", async (DateOnly? day, int? roomId, HttpContext http, AppDbContext db, BookingService svc) =>
{
    var user = await CurrentUser.GetAsync(http, db);
    if (user is null) return Results.Unauthorized();
    return Results.Ok(await svc.ListBookingsAsync(day, roomId));
});

app.MapDelete("/bookings/{id:int}", async (int id, HttpContext http, AppDbContext db, BookingService svc) =>
{
    var user = await CurrentUser.GetAsync(http, db);
    if (user is null) return Results.Unauthorized();
    try
    {
        await svc.DeleteBookingAsync(id, user);
        return Results.NoContent();
    }
    catch (BookingException e)
    {
        return e.ToResult();
    }
});

app.MapPost("/suggestions", async (SuggestionRequest req, HttpContext http, AppDbContext db, BookingService svc) =>
{
    var user = await CurrentUser.GetAsync(http, db);
    if (user is null) return Results.Unauthorized();
    try
    {
        return Results.Ok(await svc.SuggestSlotsAsync(user, req));
    }
    catch (BookingException e)
    {
        return e.ToResult();
    }
});

app.Run();

public partial class Program { }
