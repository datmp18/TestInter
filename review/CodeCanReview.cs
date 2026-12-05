// Code cần review (Phần D). File này KHÔNG nằm trong project, không cần build hay sửa.
// Chỉ cần viết nhận xét review vào SUBMISSION.md.
//
// Chức năng: tìm kiếm booking theo tiêu đề và huỷ hàng loạt.

using Microsoft.Data.Sqlite;

public static class BookingTools
{
    private const string DbPassword = "admin@123";
    private static readonly List<string> SearchHistory = new();

    public static List<object[]> SearchBookings(string keyword, int? roomId = null)
    {
        var conn = new SqliteConnection("Data Source=booking.db");
        conn.Open();
        var sql = $"SELECT * FROM bookings WHERE Title LIKE '%{keyword}%'";
        if (roomId != null)
            sql += $" AND RoomId = {roomId}";
        SearchHistory.Add(keyword);

        var cmd = new SqliteCommand(sql, conn);
        var reader = cmd.ExecuteReader();
        var rows = new List<object[]>();
        while (reader.Read())
        {
            var row = new object[reader.FieldCount];
            reader.GetValues(row);
            rows.Add(row);
        }
        return rows;
    }

    public static async Task<int> CancelMany(User user, List<int> bookingIds)
    {
        var conn = new SqliteConnection("Data Source=booking.db");
        conn.Open();
        var tx = conn.BeginTransaction();
        int cancelled = 0;
        foreach (var id in bookingIds)
        {
            try
            {
                var owner = (long)new SqliteCommand($"SELECT UserId FROM bookings WHERE Id = {id}", conn, tx).ExecuteScalar();
                if (owner == user.Id || user.IsAdmin)
                {
                    new SqliteCommand($"DELETE FROM bookings WHERE Id = {id}", conn, tx).ExecuteNonQuery();
                    cancelled++;
                }
            }
            catch { }
        }
        return cancelled;
    }
}
