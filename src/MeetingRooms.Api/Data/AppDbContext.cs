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
        // (RoomId, EndTime, StartTime) thay cho (RoomId, StartTime): điều kiện chồng lịch StartTime < end AND EndTime > start
        // và truy vấn gợi ý đều seek được theo EndTime, nên không phải quét toàn bộ lịch sử của phòng.
        // Nếu giữ (RoomId, StartTime), SQLite chọn nó cho truy vấn gợi ý và quét cả lịch đã kết thúc.
        // StartTime nằm trong index để truy vấn gợi ý là covering index, không phải tra bảng chính cho từng dòng.
        m.Entity<Booking>().HasIndex(b => new { b.RoomId, b.EndTime, b.StartTime });
        m.Entity<Booking>().HasIndex(b => new { b.UserId, b.EndTime });
        // GET /bookings?day=... lọc theo StartTime trên mọi phòng
        m.Entity<Booking>().HasIndex(b => b.StartTime);
        m.Entity<Booking>()
            .HasOne(b => b.Room).WithMany().HasForeignKey(b => b.RoomId);
        m.Entity<Booking>()
            .HasOne(b => b.User).WithMany().HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        m.Entity<BookingParticipant>().ToTable("booking_participants");
        m.Entity<BookingParticipant>().HasKey(p => new { p.BookingId, p.UserId });
        m.Entity<BookingParticipant>().HasIndex(p => p.UserId);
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
