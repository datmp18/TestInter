# SUBMISSION: Meeting Room Booking API

Tài liệu này mô tả những gì đã làm, lý do, số đo và những chỗ còn thiếu. Mọi con số và tên test dưới đây đều lấy từ code và kết quả chạy thật trong repo.

Trạng thái: `dotnet test` → **84/84 pass** (Debug). Chạy lại ở Release cũng 84/84 pass.

---

## 1. Danh sách lỗi (Phần A)

Tìm được **8 lỗi** trên code gốc. Mỗi lỗi có một commit `Fix:` riêng, và test tái hiện lỗi được viết trước khi sửa. Trên code gốc, `dotnet test` cho 10 test cũ đều pass, và trong 23 test thêm vào có 15 test fail (đúng các test tái hiện lỗi). 8 test còn lại kiểm tra hành vi đã đúng sẵn, dùng để chắc là sửa không làm hỏng chỗ khác.

| # | Lỗi | Mục đặc tả | Commit | Test chính |
|---|---|---|---|---|
| 1 | Múi giờ: lưu sai giờ khi client gửi offset khác UTC | 5 | `0208e18` | `Bug01_UtcTests.*` |
| 2 | Lịch nối tiếp bị coi là trùng | 1, 4 | `bc46183` | `Bug02_BackToBackTests.*` |
| 3 | Không kiểm tra `endTime > startTime` | 2 | `3c0cce7` | `Bug03_TimeRangeValidationTests.*` |
| 4 | `participantIds` trùng hoặc chứa người tạo → 500 | 6 | `e188ebf` | `Bug04_ParticipantDedupTests.*` |
| 5 | Id người tham dự không tồn tại → 500 | 6 | `f1755d2` | `Bug05_UnknownParticipantTests.*` |
| 6 | **Bảo mật**: ai cũng huỷ được booking của người khác | 7 | `edd672a` | `Bug06_DeleteAuthorizationTests.*` |
| 7 | N+1 query ở `GET /bookings` | 8 | `a29c570` | `Bug07_ListBookingsQueryCountTests.*` |
| 8 | Race condition: kiểm tra trùng và INSERT không cùng transaction | 4 | `becd660` | `Bug08_ConcurrentCreateTests.*` |

### Lỗi 1: Múi giờ

- **Mô tả:** `BookingService.Normalize` dùng `DateTimeOffset.DateTime`, tức là giờ trên đồng hồ của offset client gửi lên, chứ không phải UTC. Ví dụ `09:00+07:00` (là `02:00Z`) bị lưu thành `09:00`. Ngoài ra, SQLite không giữ `DateTimeKind`, nên JSON trả về thiếu hậu tố `Z`.
- **Vì sao sai:** đặc tả mục 5 yêu cầu lưu và trả về theo UTC. Kiểm tra "không ở quá khứ" và kiểm tra chồng lịch cũng sai khi client dùng các offset khác nhau.
- **Cách phát hiện:** test `CreateBooking_WithOffset_IsStoredAndReturnedAsUtc` nhận về `2026-12-08T09:00:00`, kỳ vọng `2026-12-08T02:00:00Z`.
- **Cách sửa:** `Normalize` trả về `value.UtcDateTime`. Thêm `ValueConverter` trong `AppDbContext` để mọi cột `DateTime` đọc lên có `Kind = Utc`.
- **Lưu ý:** `GET /bookings?day=` nay hiểu `day` là ngày theo UTC, vì quy ước của hệ thống là UTC. Đây là quyết định của em, đặc tả không nói rõ.

### Lỗi 2: Lịch nối tiếp bị coi là trùng

- **Mô tả:** `FindConflictAsync` dùng `StartTime <= end AND EndTime >= start`, nên `[9:00, 10:00)` và `[10:00, 11:00)` bị báo trùng.
- **Vì sao sai:** khoảng thời gian là nửa mở `[start, end)` (mục 1, 4). Hai khoảng chồng nhau khi và chỉ khi `a < d` và `c < b`.
- **Cách phát hiện:** test `BackToBack_AfterExisting_IsAllowed` trả 409 thay vì 201.
- **Cách sửa:** đổi thành `<` và `>`. Có thêm `RealOverlap_StillReturns409` với 4 trường hợp chồng thật để đảm bảo sửa không làm lỏng kiểm tra.

### Lỗi 3: Không kiểm tra thứ tự thời gian

- **Mô tả:** `endTime` bằng hoặc trước `startTime` vẫn được lưu.
- **Vì sao sai:** mục 2.
- **Sửa:** trả 400 `endTime must be after startTime`.
- **Test:** `EndEqualsStart_Returns400`, `EndBeforeStart_Returns400`.

### Lỗi 4: Người tham dự trùng hoặc có người tạo

- **Mô tả:** nếu `participantIds` là `[1, 2, 2]` (1 là người tạo) thì hai `BookingParticipant` cùng khoá `(BookingId, UserId)` được thêm vào. EF Core ném `InvalidOperationException`, API trả 500.
- **Vì sao sai:** mục 6 yêu cầu tự loại trùng.
- **Sửa:** `ResolveAttendeesAsync` tạo tập hợp `Distinct` gồm người tạo và `participantIds`.
- **Test:** `DuplicateParticipantsAndCreator_AreDeduplicated`, `CreatorIsAlwaysAParticipant`.

### Lỗi 5: Id người tham dự không tồn tại

- **Mô tả:** `participantIds: [2, 999]` vi phạm khoá ngoại khi `SaveChanges`, trả 500.
- **Vì sao sai:** mục 6 yêu cầu trả 4xx kèm thông báo rõ ràng.
- **Sửa:** kiểm tra tất cả id trong một truy vấn trước khi ghi, trả 400 `Unknown participant id(s): 999`. Không ghi gì vào DB.
- **Test:** `UnknownParticipant_Returns4xxWithMessage_AndSavesNothing`.

### Lỗi 6: Huỷ booking không kiểm tra quyền (bảo mật)

- **Mô tả:** `DeleteBookingAsync` không kiểm tra người gọi. Bất kỳ ai có `X-User-Id` đều xoá được booking của người khác.
- **Vì sao sai:** mục 7 chỉ cho người tạo hoặc admin.
- **Sửa:** trả 403 nếu không phải người tạo và không phải admin.
- **Test:** `OtherUser_CannotDelete_Returns403`, `Participant_WhoIsNotCreator_CannotDelete` (người tham dự không có quyền huỷ). Hai test giữ hành vi `Admin_CanDelete` và `DeleteUnknownBooking_Returns404` đã đúng từ trước.

### Lỗi 7: N+1 ở `GET /bookings`

- **Mô tả:** `ToDtoAsync` chạy 3 truy vấn cho mỗi booking (phòng, người tạo, người tham dự). Với 300 booking là hơn 900 truy vấn.
- **Vì sao sai:** mục 8 yêu cầu chạy hiệu quả cho màn hình lịch hàng trăm booking mỗi ngày.
- **Cách phát hiện:** test đếm SQL qua `DbCommandInterceptor`. Kết quả trước khi sửa: 49 truy vấn cho 40 booking.
- **Cách sửa:** một truy vấn `Select` chiếu thẳng sang DTO, kèm index `StartTime` cho bộ lọc theo ngày. `POST /bookings` dựng response từ dữ liệu đã có trong bộ nhớ.
- **Test:** `ListBookings_UsesConstantNumberOfQueries` (tối đa 3 câu SQL, không phụ thuộc số booking), `ListBookings_ReturnsNamesAndParticipants`.

### Lỗi 8: Race condition khi đặt cùng phòng, cùng giờ

- **Mô tả:** kiểm tra trùng và `INSERT` không nằm trong cùng transaction. 12 request song song cho cùng phòng và cùng giờ đều được tạo thành công.
- **Vì sao sai:** mục 4 (không được có hai booking chồng nhau).
- **Sửa:** bọc kiểm tra và INSERT trong một transaction `Serializable`. Với SQLite, `Microsoft.Data.Sqlite` ánh xạ `Serializable` thành `BEGIN IMMEDIATE`: đã kiểm chứng bằng hai kết nối, khi một transaction `Serializable` đang mở thì kết nối thứ hai chạy `BEGIN IMMEDIATE` nhận `database is locked`. Test đồng thời cho kết quả đúng: 12 request, 1 thành công, 11 trả 409.
- **Test:** `ConcurrentCreates_SameRoomSameTime_OnlyOneSucceeds`.

### Các thay đổi khác

- Ticket #42 thêm giới hạn 3 booking còn hiệu lực cho mỗi người tạo (xem mục 3).
- Đã thêm index: `(RoomId, EndTime, StartTime)`, `(UserId, EndTime)`, `StartTime`, `BookingParticipant(UserId)`. Xem mục 2 và mục 7 về việc `EnsureCreated` không cập nhật DB cũ.

---

## 2. Thuật toán gợi ý (Phần B)

### Ý tưởng chính

Thuật toán nằm trong `src/MeetingRooms.Api/Suggestions/SlotFinder.cs`, là hàm thuần không đụng DB. `BookingService.SuggestSlotsAsync` chỉ tải dữ liệu cần thiết rồi gọi hàm này.

1. Tải về:
   - booking của các phòng đủ sức chứa, có `EndTime > searchFrom - 10 phút`;
   - khoảng bận của người tham dự (booking do họ tạo, và booking họ tham gia), chồng lên cửa sổ.
2. Gộp các khoảng bận: nới đệm 10 phút với phòng (không nới với người), sắp xếp rồi gộp các khoảng chồng hoặc chạm nhau.
3. Quét thời điểm bắt đầu `t` tăng dần trên lưới 15 phút, chỉ trong giờ làm việc (08:00–18:00 UTC+7, thứ Hai–thứ Sáu):
   - nếu người tham dự bận trong `[t, t+d)`: nhảy `t` tới cuối khoảng bận;
   - nếu không, duyệt các phòng theo thứ tự `(sức chứa, id)` và chọn phòng đầu tiên trống;
   - nếu không phòng nào trống: nhảy `t` tới thời điểm sớm nhất mà một phòng được giải phóng;
   - nếu chọn được phòng: thêm gợi ý, rồi đặt `t = end` của gợi ý đó.
4. Dừng khi đủ `limit` gợi ý hoặc `t + d > searchTo`.

Mỗi con trỏ (một cho người tham dự, một cho từng phòng) chỉ tiến về phía trước, vì `t` chỉ tăng. Nhờ vậy không phải tìm lại từ đầu.

### Độ phức tạp

Ký hiệu: `N` là tổng số booking trong DB, `R` là số phòng ứng viên (đủ sức chứa), `M` là số khoảng bận được tải về, `T` là số mốc 15 phút trong cửa sổ (tối đa 14 × 96 = 1344, nhưng chỉ các mốc trong giờ làm việc được xét, khoảng 400 mốc cho 10 ngày làm việc).

| Thành phần | Thời gian | Bộ nhớ |
|---|---|---|
| Truy vấn DB (có index) | O(log N + M) | — |
| Sắp xếp và gộp khoảng bận | O(M log M) | O(M) |
| Vòng lặp quét `t` | O(T · R) trong trường hợp xấu nhất | O(R) con trỏ |
| Tổng | **O(M log M + T · R)** | **O(M + R + limit)** |

Trong đó `M ≤ N`. Đây là số booking ứng viên trong vùng ảnh hưởng, không phải toàn bộ lịch sử, vì index `(RoomId, EndTime)` và `(UserId, EndTime)` chỉ seek vào phần chưa kết thúc.

### Hiệu năng đã đo

Cấu hình thử: 100 phòng, 250 000 booking lịch sử (đã kết thúc từ năm 2000 đến 2014), cửa sổ tìm kiếm 14 ngày, `durationMinutes = 60`, `limit = 5`. Các test nằm trong `SuggestionPerformanceTests`. Máy: laptop Windows 11 của em, SQLite in-memory.

| Ca | Số booking tương lai trong cửa sổ | Release | Debug | Mục tiêu 0,5 s |
|---|---|---|---|---|
| Thưa: 1 booking 30 phút mỗi 4 giờ | ~8 400 | 43 ms | 84 ms | **Đạt** |
| Dày: mọi phòng kín 9 ngày đầu, gợi ý ở ngày thứ 10 | 43 200 | 459 ms | 469 ms | Đạt (sát ngưỡng) |
| Kín hoàn toàn 14 ngày, không có gợi ý | 67 200 | 559 ms | 749 ms | **Chưa đạt** |

Ca "kín hoàn toàn" là một trường hợp cực đoan: mỗi phòng có 48 booking mỗi ngày, liên tiếp không có khoảng trống. Em giữ nó trong test để đo, với chốt an toàn 2 giây, và không hạ mục tiêu để cho qua.

**Đã thử và đo trong quá trình tối ưu:**

- Lần đầu: 1230 ms. Nguyên nhân: SQLite chọn index `(RoomId, StartTime)` có sẵn cho điều kiện `StartTime < ?`, nên quét toàn bộ lịch sử của từng phòng. Phát hiện bằng `EXPLAIN QUERY PLAN`.
- Đổi sang `(RoomId, EndTime)`: còn 786 ms.
- Đọc bằng ADO.NET thay vì EF: chi phí EF materialize khoảng 9 µs mỗi dòng, ADO.NET khoảng 4 µs. Xuống 552 ms.
- Đưa `StartTime` vào index để thành covering index: không cải thiện rõ, số đo dao động 500–700 ms.

Phần còn lại là chi phí đọc 67 000 dòng từ SQLite. Để vượt mục tiêu ở ca này cần thay đổi cách lưu trữ (thời gian dưới dạng số nguyên) hoặc gộp khoảng bận ngay trong SQL. Em chưa làm.

### Trường hợp biên đã tính

- Khung kết thúc đúng 18:00 hợp lệ; khung 17:30–18:30 bị loại và nhảy sang 08:00 hôm sau (`SlotCrossingClosingTimeIsRejected`).
- Thứ Bảy và Chủ Nhật được bỏ qua (`SkipsWeekend`).
- `searchFrom` 09:07 được làm tròn lên 09:15 (`SnapsUpToQuarterHour`).
- `searchFrom` ở quá khứ được kẹp về thời điểm hiện tại (`PastSearchStart_IsClampedToNow`).
- Phòng bận 9:00–10:00 thì sớm nhất là 10:15 (đệm 10 phút rồi làm tròn). Test `Room_NeedsTenMinutesCleaningAfterBooking`.
- Người tham dự có thể họp nối tiếp, không cần nghỉ (`ParticipantsMayBackToBack`).
- Người tạo là người tham dự: lịch của họ được tính là bận (`ParticipantsAndCreator_BusyTimesAreSkipped`).
- Không phòng nào đủ sức chứa thì trả `[]` (`NoRoomHasEnoughCapacity_ReturnsEmptyList`).
- Cửa sổ dài đúng 14 ngày được chấp nhận, 14 ngày và 1 phút bị 400 (`WindowOfExactlyFourteenDays_IsAccepted`, `WindowLongerThanFourteenDays_Returns400`).
- `durationMinutes = 240` được chấp nhận, 255 và 20 bị 400.
- Gợi ý liên tiếp không chồng nhau: gợi ý sau bắt đầu đúng bằng kết thúc gợi ý trước (`ConsecutiveSuggestions_StartAtPreviousEnd`).
- Thứ tự phòng: ưu tiên sức chứa nhỏ nhất, rồi id nhỏ nhất (`FirstFreeRoomInGivenOrderWins` và thứ tự truy vấn trong `SuggestSlotsAsync`).

---

## 3. Quyết định cho Ticket #42

**Ticket:** "Gần đây có vài người giữ phòng họp quá nhiều, làm ảnh hưởng tới người khác. Hãy giới hạn để một người không thể chiếm phòng quá nhiều."

**Cách hiểu:** "chiếm phòng" nghĩa là giữ nhiều lịch đặt đang có hiệu lực, không phải tổng số giờ trong một ngày. Người giữ lịch là người tạo booking. Người tham dự không giữ phòng.

**Quy tắc đã chọn:** một người (không phải admin) chỉ được có **tối đa 3 booking còn hiệu lực** do mình tạo, tức là booking có `EndTime > bây giờ`. Lần tạo thứ 4 trả **422** `You can hold at most 3 active bookings; cancel one before booking another`. Hằng số `MaxActiveBookingsPerOrganizer` nằm trong `BookingService`, dễ chỉnh.

**Các phương án đã cân nhắc:**

| Phương án | Ưu | Nhược |
|---|---|---|
| A. Giới hạn số booking còn hiệu lực (đã chọn) | Đơn giản, dễ giải thích, trực tiếp chặn việc "giữ" lịch trong tương lai | Không giới hạn tổng giờ: một người vẫn có thể giữ 3 phòng dài mỗi tuần |
| B. Giới hạn tổng giờ mỗi ngày hoặc mỗi tuần | Công bằng hơn về thời lượng | Phức tạp hơn, phải quyết định múi giờ và tuần bắt đầu từ ngày nào |
| C. Giới hạn thời lượng mỗi booking | Rất dễ kiểm tra | Không ngăn được việc đặt nhiều booking ngắn để chiếm nhiều phòng |
| D. Giới hạn số phòng khác nhau trong một khung giờ | Đúng với nghĩa "chiếm phòng" | Cần thêm thời điểm và cách đếm phức tạp; giới hạn "trong khung giờ" còn mơ hồ |

**Vì sao chọn A:** nó chặn đúng hành vi mà ticket mô tả (giữ quá nhiều lịch cùng lúc), dễ kiểm chứng và dễ giải thích cho Product Owner. Nó là điểm xuất phát, không phải đáp án cuối cùng.

**Chi tiết triển khai:**

- Đếm nằm trong transaction đặt phòng, nên hai request đồng thời không cùng vượt giới hạn.
- Admin được miễn.
- Người tham dự không bị tính.
- Booking đã kết thúc không được tính (`EndedBookings_AreNotCounted`).
- Huỷ một booking thì giải phóng một chỗ (`CancellingOne_FreesASlot`).
- Gợi ý (`POST /suggestions`) không bị giới hạn, vì gợi ý chưa phải booking.

Test: `Ticket42_ActiveBookingLimitTests` (7 test).

**Điều còn mở:** Product Owner nên xác nhận con số 3, và có muốn thêm giới hạn theo tổng giờ không.

---

## 4. Kết quả review Phần D

File `review/CodeCanReview.cs` không nằm trong project, em **chưa build và chưa chạy** nó. Nhận xét dưới đây dựa trên đọc code. Các vấn đề được xếp theo mức độ nghiêm trọng, mỗi vấn đề có cách sửa.

**Nghiêm trọng (critical)**

1. **SQL injection.** `SearchBookings` ghép trực tiếp `keyword` và `roomId` vào chuỗi SQL: `$"... LIKE '%{keyword}%'"`. Keyword như `' OR 1=1 --` sẽ đọc được toàn bộ bảng, hoặc phá câu lệnh. `CancelMany` cũng ghép `{id}` vào SQL.
   **Sửa:** dùng tham số `@kw`, `@roomId`, `@id`. Với danh sách id, dùng tham số cho từng phần tử hoặc một câu `DELETE ... WHERE Id IN (...)` với tham số.

2. **Mật khẩu viết cứng trong source.** `private const string DbPassword = "admin@123";`. Dù không dùng, chuỗi này vẫn nằm trong lịch sử git và phải coi là đã lộ.
   **Sửa:** xoá. Đổi mật khẩu nếu nó từng được dùng thật. Lấy cấu hình từ `IConfiguration` hoặc user secrets.

**Quan trọng (high)**

3. **Transaction không bao giờ được commit.** `CancelMany` mở `tx` rồi trả về `cancelled`, nhưng không gọi `tx.Commit()`. Khi `tx` bị huỷ, mọi lệnh DELETE bị rollback. Hàm báo đã huỷ N booking nhưng không có gì được lưu.
   **Sửa:** gọi `tx.Commit()` và rollback khi lỗi.

4. **Rò rỉ kết nối.** `SearchBookings` và `CancelMany` tạo `SqliteConnection` mới mỗi lần và không dispose. `SqliteCommand`, `reader` và `tx` cũng không dispose.
   **Sửa:** dùng `await using` cho connection, command, reader và transaction. Tốt hơn là dùng `AppDbContext` đã đăng ký trong DI.

5. **Bỏ qua toàn bộ tầng nghiệp vụ.** Hàm huỷ hàng loạt xoá thẳng bằng SQL, nên không đi qua `BookingService`, không có kiểm tra thời gian, không có ghi log, và phụ thuộc vào việc xoá `booking_participants` có được cascade hay không.
   **Sửa:** gọi `BookingService.DeleteBookingAsync` cho từng id, hoặc viết hàm nghiệp vụ dùng chung.

6. **Đường dẫn DB viết cứng và không đồng nhất.** `"Data Source=booking.db"` là đường dẫn tương đối theo thư mục làm việc, khác với `Program.cs` (dùng `ConnectionStrings:Default`). Hai nơi có thể trỏ tới hai file khác nhau.
   **Sửa:** lấy connection string từ cấu hình, dùng chung một nguồn.

**Trung bình (medium)**

7. **Bộ nhớ tăng vô hạn và không an toàn luồng.** `SearchHistory` là `static List<string>`: mọi keyword tìm kiếm được giữ mãi mãi. `List<T>` không thread-safe, nên gọi song song có thể hỏng dữ liệu. Lịch sử tìm kiếm cũng là dữ liệu riêng tư của người dùng.
   **Sửa:** bỏ hẳn, hoặc giới hạn kích thước và đưa vào log có thời hạn lưu.

8. **Lộ dữ liệu giữa người dùng.** `SearchBookings` không nhận người gọi, nên bất kỳ ai cũng tìm được tiêu đề booking của mọi người, kể cả booking riêng tư.
   **Sửa:** thêm tham số `User` và lọc theo quyền, giống các endpoint khác.

9. **`SELECT *` trả về `object[]`.** Mất kiểu dữ liệu, phụ thuộc thứ tự cột, và lộ các cột nội bộ.
   **Sửa:** chiếu sang DTO có kiểu rõ ràng.

10. **Không escape ký tự đặc biệt của `LIKE`.** `%` và `_` trong keyword được coi là wildcard. Ngoài ra `LIKE` của SQLite chỉ không phân biệt hoa thường với ASCII, không đúng với tiếng Việt.
    **Sửa:** escape bằng `ESCAPE '\'`, hoặc chuẩn hoá chữ hoa thường ở tầng ứng dụng. Ngoài ra, `keyword` là `null` bị nội suy thành chuỗi rỗng, nên `LIKE '%%'` khớp mọi dòng. Cần kiểm tra `null` và từ chối keyword rỗng.

11. **N+1 khi huỷ hàng loạt.** Mỗi id là một cặp SELECT và DELETE.
    **Sửa:** một câu DELETE có điều kiện quyền, hoặc tải một lần rồi kiểm tra trong bộ nhớ.

**Nhẹ (low)**

12. **`catch { }` nuốt mọi lỗi.** Lỗi kết nối, lỗi cú pháp đều bị bỏ qua, và kết quả `cancelled` không phản ánh thực tế.
    **Sửa:** chỉ bắt lỗi cụ thể, ghi log, và báo số lượng thất bại.

13. **`ExecuteScalar()` có thể trả `null`.** `(long)...` trên giá trị `null` ném `InvalidCastException`, và bị `catch` nuốt. Booking không tồn tại bị xử lý như lỗi ngẫu nhiên.
    **Sửa:** kiểm tra `null` tường minh.

14. **`CancelMany` là `async` nhưng không có `await`.** Gây hiểu nhầm, và có thể dẫn tới việc không đợi kết quả.

15. **File không compile trong project.** `User` không được `using MeetingRooms.Api.Data;`. Đây là file mẫu, nên không ảnh hưởng build, nhưng cần sửa nếu đưa vào project.

---

## 5. Nhật ký dùng AI

**Có dùng AI.** Trợ lý là Claude (Claude Code), chạy trong terminal, làm việc trực tiếp trên repo: đọc code, viết test, chạy `dotnet test`, sửa code và commit.

**Các yêu cầu chính đã đưa cho AI (tóm tắt):**

1. Đọc README và toàn bộ codebase, liệt kê các điểm vi phạm đặc tả, mỗi điểm kèm test tái hiện.
2. Viết test tái hiện lỗi trước, chạy để xác nhận fail trên code gốc, rồi mới sửa.
3. Cài đặt `SuggestSlotsAsync` theo đặc tả Phần B, kèm test thuần cho thuật toán và test API.
4. Viết test hiệu năng với khoảng 250 000 booking và 100 phòng, đo thời gian và tối ưu.
5. Đề xuất và cài đặt quyết định cho Ticket #42.
6. Đọc `review/CodeCanReview.cs` và liệt kê vấn đề theo mức độ nghiêm trọng.

**Những chỗ AI trả lời sai hoặc chưa đủ, và em phải tự phát hiện:**

1. **Lần sửa múi giờ đầu tiên chưa đủ.** AI chỉ đổi `Normalize` sang `UtcDateTime`. Test vẫn fail vì SQLite không giữ `DateTimeKind`, nên response thiếu `Z`. Phải thêm `ValueConverter`. Em phát hiện qua test `CreateBooking_WithOffset_IsStoredAndReturnedAsUtc` chạy lại.

2. **Giả định index sẽ được dùng là sai.** AI thêm index `(RoomId, EndTime)` và kỳ vọng SQLite dùng nó. Thực tế SQLite chọn index `(RoomId, StartTime)` có sẵn và quét cả lịch sử. Phát hiện bằng đo thời gian (1230 ms, vượt xa mục tiêu) rồi `EXPLAIN QUERY PLAN`. Sửa bằng cách bỏ index cũ.

3. **AI đưa ra khẳng định chưa kiểm chứng về transaction.** Comment ban đầu ghi `BeginTransactionAsync()` mặc định là `BEGIN IMMEDIATE` trên SQLite. Em không kiểm chứng điều đó, nên đổi sang yêu cầu `IsolationLevel.Serializable` tường minh, và ghi rõ trong comment là đây là cách ánh xạ của driver.

4. **AI viết test sai kỳ vọng.** Test `InvalidDuration_Throws` ban đầu truyền 255 và kỳ vọng thuật toán từ chối. Nhưng giới hạn 240 phút nằm ở API, thuật toán chỉ giới hạn 10 giờ. Em sửa test để kiểm tra giới hạn của đúng tầng (615 phút) và giữ giới hạn 240 ở test API.

5. **AI gọi tên kiểu không tồn tại.** Trong đoạn đọc ADO.NET, AI viết `SqliteParameterLike` (không có thật), build báo lỗi. Sửa bằng `DbCommand.CreateParameter()` để không phụ thuộc vào SQLite.

6. **Test khởi tạo sai thứ tự.** Test Ticket #42 gọi `InsertBooking` trước khi host chạy, nên bảng chưa được tạo. Sửa bằng cách tạo client trước để `EnsureCreated` chạy.

---

## 6. Câu hỏi mở

### Hai người gọi `POST /bookings` cho cùng phòng, cùng giờ, cùng mili-giây

Với code hiện tại, hai request đi vào cùng một transaction `Serializable`:

- Trên **SQLite**, chỉ một transaction ghi được giữ khoá tại một thời điểm. Request thứ hai chờ, sau đó thấy booking của request thứ nhất và trả **409**. Không phụ thuộc vào thời gian: việc kiểm tra và việc ghi được thực hiện bên trong cùng một khoá. Test `ConcurrentCreates_SameRoomSameTime_OnlyOneSucceeds` cho kết quả đúng với 12 request song song.

- Trên **SQL Server** hoặc **PostgreSQL**, `Serializable` vẫn có thể lỗi serialization hoặc deadlock khi hai transaction cùng đọc rồi cùng ghi. Em sẽ làm như sau:
  - **PostgreSQL:** dùng ràng buộc loại trừ ở DB: `EXCLUDE USING gist (room_id WITH =, tstzrange(start_utc, end_utc, '[)') WITH &&)` (cần extension `btree_gist`). Đây là cách mạnh nhất vì DB tự đảm bảo, không phụ thuộc vào code. Bắt lỗi vi phạm ràng buộc và trả 409.
  - **SQL Server:** khoá dòng phòng trong transaction, ví dụ `SELECT ... FROM rooms WITH (UPDLOCK, ROWLOCK) WHERE Id = @id`. Các đặt phòng cùng phòng được xếp hàng. Kết hợp với bắt lỗi deadlock và thử lại một lần.
  - Bất kể DB nào: thêm **retry** khi gặp lỗi serialization hoặc deadlock, vì transaction có thể bị huỷ.

Lưu ý: em không dựa vào thời gian của request (`CreatedAt`) để phân xử, vì hai request có thể có cùng mili-giây.

### Nếu số phòng tăng lên 10 000, phần nào chậm nhất và sẽ cải tiến ra sao?

Hai phần chậm nhất:

1. **Truyền danh sách id phòng vào `IN (...)`.** Với 100 phòng thì ổn, nhưng với 10 000 phòng, danh sách tham số sẽ vượt giới hạn: SQL Server cho tối đa 2100 tham số. Cách sửa: không gửi danh sách id, mà join với bảng phòng đã lọc sức chứa, hoặc dùng bảng tạm (TVP trên SQL Server).

2. **Vòng lặp quét duyệt mọi phòng ở mỗi bước.** Độ phức tạp là O(T · R). Với R = 10 000 và T ≈ 400, là 4 triệu phép kiểm tra cho một lần tìm kiếm, và tải về nhiều dữ liệu hơn nhiều.

**Cải tiến em sẽ làm, theo thứ tự:**

- **Sweep line với hàng đợi ưu tiên theo (sức chứa, id):** sắp xếp các sự kiện bắt đầu và kết thúc booking theo thời gian. Khi một phòng trở nên trống, đưa nó vào heap; khi một phòng bận, lấy nó ra. Độ phức tạp còn O((M + T) log R), không còn phụ thuộc vào việc quét mọi phòng.
- **Phân nhóm phòng theo sức chứa:** tìm phòng nhỏ nhất đủ điều kiện mà không duyệt các phòng quá nhỏ.
- **Bảng cache khoảng trống theo phòng:** lưu các khoảng trống đã tính, xoá cache của phòng khi có booking mới. Phù hợp khi đọc nhiều hơn ghi.
- **Tính toán trong DB:** với đủ dữ liệu, gộp khoảng bận bằng window function (`LAG` và `MAX` lũy tích) để chỉ tải về các khoảng đã gộp.

---

## 7. Những gì chưa kịp làm

- **Mục tiêu 0,5 giây cho ca kín hoàn toàn 14 ngày** (67 200 booking tương lai): đo được 559 ms ở Release và 749 ms ở Debug. Hướng xử lý đã nêu ở mục 2 và mục 6.
- **Migration.** `Program.cs` gọi `EnsureCreated()`, nên DB đã tồn tại sẽ **không** được thêm index mới. Muốn có index trên DB cũ, cần xoá `booking.db` hoặc dùng EF migrations. Em chưa thêm migration.
- **Xác thực thật.** Vẫn dùng header `X-User-Id` như đề bài.
- **Test đồng thời cho Ticket #42.** Mới kiểm tra logic trong transaction, chưa có test nhiều request song song cho giới hạn 3 booking.
- **Gợi ý với nhiều người tham dự.** Mới kiểm tra với 1–2 người. Chưa đo với hàng trăm người.
- **Quy tắc dọn phòng cho `POST /bookings`.** Đặc tả ghi 10 phút dọn phòng trong phần gợi ý (mục 7), và mục 2 không nhắc tới. Em chỉ áp dụng cho gợi ý. Nếu đặc tả muốn áp dụng cho cả đặt phòng thường, cần sửa `FindConflictAsync`.
- **Gợi ý liên tiếp cùng phòng.** Hai gợi ý 9:00–10:00 và 10:00–11:00 cùng phòng là hợp lệ theo đặc tả, vì gợi ý chưa phải booking. Nếu người dùng đặt cả hai, booking thứ hai nối tiếp booking thứ nhất, hợp lệ theo lỗi 2 đã sửa, nhưng không có khoảng dọn 10 phút.
- **Review Phần D chưa được chạy**, chỉ đọc code.
- **Repo chưa được đẩy lên GitHub.** Hiện repo chỉ có local. Cần tạo repo private và mời collaborator theo đề bài.
