namespace MeetingRooms.Api.Data;

public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsAdmin { get; set; }
}

public class Room
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Capacity { get; set; }
}

public class Booking
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public int UserId { get; set; } // người tạo (organizer)
    public User? User { get; set; }
    public string Title { get; set; } = "";

    // Quy ước: lưu theo giờ UTC
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public DateTime CreatedAt { get; set; }

    // Người tham dự, luôn bao gồm cả người tạo
    public List<BookingParticipant> Participants { get; set; } = [];
}

public class BookingParticipant
{
    public int BookingId { get; set; }
    public Booking? Booking { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
}
