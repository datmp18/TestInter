namespace MeetingRooms.Api;

public class BookingException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public IResult ToResult() => Results.Json(new { error = Message }, statusCode: StatusCode);
}
