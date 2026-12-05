using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MeetingRooms.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingParticipant> BookingParticipants => Set<BookingParticipant>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite không lưu DateTimeKind, đọc lên luôn là Unspecified và JSON trả về thiếu "Z".
        // Quy ước của hệ thống là UTC, nên mọi cột DateTime được đánh dấu UTC khi đọc
        // và được đổi về UTC khi ghi (phòng trường hợp ai đó truyền giờ Local).
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<User>().ToTable("users");
        m.Entity<User>().HasIndex(u => u.Email).IsUnique();

        m.Entity<Room>().ToTable("rooms");
        m.Entity<Room>().HasIndex(r => r.Name).IsUnique();

        m.Entity<Booking>().ToTable("bookings");
        m.Entity<Booking>().HasIndex(b => new { b.RoomId, b.StartTime });
        // GET /bookings?day=... lọc theo StartTime trên mọi phòng
        m.Entity<Booking>().HasIndex(b => b.StartTime);
        m.Entity<Booking>()
            .HasOne(b => b.Room).WithMany().HasForeignKey(b => b.RoomId);
        m.Entity<Booking>()
            .HasOne(b => b.User).WithMany().HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        m.Entity<BookingParticipant>().ToTable("booking_participants");
        m.Entity<BookingParticipant>().HasKey(p => new { p.BookingId, p.UserId });
        m.Entity<BookingParticipant>()
            .HasOne(p => p.Booking).WithMany(b => b.Participants).HasForeignKey(p => p.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
        m.Entity<BookingParticipant>()
            .HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
