using MeetingRooms.Api.Data;

namespace MeetingRooms.Api;

/// <summary>
/// Xác thực giản lược cho bài test: client gửi header <c>X-User-Id</c>.
/// (Hệ thống thật sẽ dùng JWT/OAuth; ở đây không cần quan tâm phần này.)
/// </summary>
public static class CurrentUser
{
    public static async Task<User?> GetAsync(HttpContext http, AppDbContext db)
    {
        if (!http.Request.Headers.TryGetValue("X-User-Id", out var raw) || !int.TryParse(raw.ToString(), out var id))
            return null;
        return await db.Users.FindAsync(id);
    }
}
