namespace MeetingRooms.Api;

public record RoomDto(int Id, string Name, int Capacity);

public class BookingCreateRequest
{
    public int RoomId { get; init; }
    public string Title { get; init; } = "";
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public List<int>? ParticipantIds { get; init; }
}

public record BookingDto(
    int Id,
    int RoomId,
    string RoomName,
    int UserId,
    string UserName,
    string Title,
    DateTime StartTime,
    DateTime EndTime,
    List<int> ParticipantIds);

public class SuggestionRequest
{
    public List<int>? ParticipantIds { get; init; }
    public int DurationMinutes { get; init; }
    public DateTimeOffset SearchFrom { get; init; }
    public DateTimeOffset SearchTo { get; init; }
    public int? MinCapacity { get; init; }
    public int Limit { get; init; } = 5;
}

public record SuggestionDto(DateTime StartTime, DateTime EndTime, int RoomId, string RoomName);
