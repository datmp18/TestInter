namespace MeetingRooms.Api.Data;

public static class Seed
{
    public static void Run(AppDbContext db)
    {
        if (db.Users.Any()) return;

        db.Users.AddRange(
            new User { Id = 1, Name = "An", Email = "an@example.com" },
            new User { Id = 2, Name = "Binh", Email = "binh@example.com" },
            new User { Id = 3, Name = "Admin", Email = "admin@example.com", IsAdmin = true });

        db.Rooms.AddRange(
            new Room { Id = 1, Name = "Hanoi", Capacity = 6 },
            new Room { Id = 2, Name = "Saigon", Capacity = 10 },
            new Room { Id = 3, Name = "Danang", Capacity = 4 },
            new Room { Id = 4, Name = "Hue", Capacity = 8 },
            new Room { Id = 5, Name = "Cantho", Capacity = 12 });

        db.SaveChanges();
    }
}
