# Bài test Intern C#: Meeting Room Booking API

Chào bạn,

Đây là một API đặt phòng họp viết bằng ASP.NET Core (Minimal API) và Entity Framework Core. Code build được và các test hiện có đều pass, nhưng hệ thống **vẫn còn lỗi**, và còn **một tính năng quan trọng chưa được làm**. Bạn hãy làm việc với codebase này như khi được giao ticket trong một dự án thật.

**Bạn được phép dùng AI** (ChatGPT, Claude, Copilot, Cursor...) và bất kỳ tài liệu nào. Chúng tôi không chấm việc bạn có tự gõ từng dòng hay không. Chúng tôi chấm việc **code có đúng không, có nhanh không, và bạn có hiểu, giải thích được những gì mình nộp không**.

- **Thời gian gợi ý:** 4–6 tiếng. Bạn có **4 ngày** kể từ khi nhận đề.
- **Hình thức nộp:** repo GitHub để private, vào **Settings → Collaborators** và mời tài khoản [`mor-huongnguyenvan`](https://github.com/mor-huongnguyenvan) vào xem. Sau đó gửi link repo qua email. **Bắt buộc commit theo từng bước**, ví dụ mỗi lỗi một commit. Chúng tôi có xem lịch sử commit. Một commit duy nhất chứa toàn bộ bài sẽ bị trừ điểm.

---

## 1. Chạy dự án

Yêu cầu [.NET SDK 10](https://dotnet.microsoft.com/download).

```bash
dotnet build
dotnet test                                   # chạy test
dotnet run --project src/MeetingRooms.Api     # API chạy ở http://localhost:5000
```

File [src/MeetingRooms.Api/MeetingRooms.Api.http](src/MeetingRooms.Api/MeetingRooms.Api.http) có sẵn các request mẫu, gửi được bằng Visual Studio, Rider hoặc extension REST Client của VS Code.

Xác thực đã được giản lược: client gửi header `X-User-Id`. Dữ liệu mẫu có sẵn:

| User id | Tên | Vai trò |
|---|---|---|
| 1 | An | Nhân viên |
| 2 | Binh | Nhân viên |
| 3 | Admin | Quản trị viên |

| Room id | Tên | Sức chứa |
|---|---|---|
| 1 | Hanoi | 6 |
| 2 | Saigon | 10 |
| 3 | Danang | 4 |
| 4 | Hue | 8 |
| 5 | Cantho | 12 |

> ⚠️ **Không đổi tên** các class entity, `DbSet`, tên bảng, endpoint, field JSON đang có, cũng như class `TestApp` và `TestHelpers` trong project test. Bài của bạn sẽ được chấm bằng một bộ test tự động dùng đúng các tên này. Bạn được thêm mới thoải mái.

## 2. Nghiệp vụ đặt phòng (đặc tả)

1. Người dùng đặt một phòng trong khoảng thời gian `[startTime, endTime)`.
2. Thời điểm kết thúc phải **sau** thời điểm bắt đầu.
3. Không được đặt lịch bắt đầu trong quá khứ.
4. Một phòng không được có hai booking chồng lên nhau. Hai lịch **nối tiếp nhau** là hợp lệ, ví dụ 9:00–10:00 và 10:00–11:00.
5. Client luôn gửi thời gian kèm múi giờ, ví dụ `2026-12-10T09:00:00+07:00` hoặc `...Z`. Hệ thống **lưu và trả về theo UTC**.
6. Người tạo booking **luôn là người tham dự**. `participantIds` có thể chứa id trùng lặp hoặc chứa chính người tạo, khi đó hệ thống tự loại trùng. Nếu có id người dùng không tồn tại thì trả về lỗi 4xx kèm thông báo rõ ràng.
7. Chỉ **người tạo booking** hoặc **admin** mới được huỷ booking đó.
8. API `GET /bookings` dùng cho màn hình lịch có hàng trăm booking mỗi ngày, nên phải chạy hiệu quả.
9. Khi tạo booking, hệ thống **không** kiểm tra xem người tham dự có đang bận hay không. Đây là quy định có chủ ý, bạn **không cần** sửa.

## 3. Nhiệm vụ

### Phần A: Tìm và sửa lỗi

Code hiện tại vi phạm đặc tả ở mục 2 ở **nhiều chỗ**, gồm cả lỗi logic, bảo mật và hiệu năng. Với mỗi lỗi:
- Viết một **test tái hiện lỗi**. Test này phải fail trên code gốc.
- Sửa code để test pass, và các test cũ vẫn pass.

### Phần B: Gợi ý khung giờ họp, `POST /suggestions` (phần chính)

Endpoint đã có sẵn khung, DTO và hàm `BookingService.SuggestSlotsAsync()`, nhưng hiện chỉ trả về lỗi 501. Bạn cần cài đặt nó.

**Request:**
```json
{
  "participantIds": [2, 5],
  "durationMinutes": 60,
  "searchFrom": "2026-12-14T08:00:00+07:00",
  "searchTo":   "2026-12-18T18:00:00+07:00",
  "minCapacity": 8,
  "limit": 5
}
```

**Response:** danh sách `[{ "startTime", "endTime", "roomId", "roomName" }]`, thời gian theo UTC.

**Quy tắc:**

1. **Người tham dự** gồm người gọi API (`X-User-Id`) và `participantIds`, đã loại trùng.
2. **Tất cả người tham dự phải rảnh.** Một người được coi là bận nếu họ là người tạo **hoặc** là người tham dự của một booking có thời gian chồng lên khung giờ đang xét.
3. **Giờ làm việc:** từ 08:00 đến 18:00 **theo giờ Việt Nam (UTC+7)**, từ thứ Hai đến thứ Sáu. Một khung giờ phải nằm trọn trong giờ làm việc của một ngày. Ví dụ khung 17:00–18:00 là hợp lệ, khung 17:30–18:30 thì không.
4. **Bước nhảy 15 phút:** giờ bắt đầu phải rơi vào phút :00, :15, :30 hoặc :45. Ví dụ nếu `searchFrom` là 09:07 thì mốc sớm nhất có thể là 09:15.
5. Khung giờ phải nằm trọn trong `[searchFrom, searchTo]` và không được ở quá khứ.
6. **Sức chứa:** phòng phải chứa được ít nhất `max(số người tham dự, minCapacity)` người. `minCapacity` là tham số không bắt buộc.
7. **Thời gian dọn phòng:** phòng cần **ít nhất 10 phút trống** trước và sau mỗi booking. Ví dụ phòng có lịch 9:00–10:00 thì khung sớm nhất sau đó là 10:10, và vì bước nhảy 15 phút nên thực tế là 10:15. Quy tắc này chỉ áp dụng cho **phòng**. Người tham dự có thể họp liên tiếp nhau mà không cần nghỉ.
8. **Chọn phòng:** trong các phòng thoả mãn, chọn phòng có **sức chứa nhỏ nhất**. Nếu bằng nhau thì chọn phòng có **id nhỏ hơn**.
9. **Thứ tự kết quả:** lấy khung hợp lệ **sớm nhất**. Gợi ý tiếp theo được tìm bắt đầu từ thời điểm **kết thúc** của gợi ý trước, nên các gợi ý không chồng lên nhau. Lặp lại cho đến khi đủ `limit` gợi ý hoặc hết cửa sổ tìm kiếm. Không có khung nào thì trả về `[]`.
10. **Validate,** trả về 400 hoặc 422 nếu vi phạm:
    - `durationMinutes` là bội số của 15 và nằm trong khoảng 15–240.
    - `limit` nằm trong khoảng 1–20.
    - `searchTo` phải sau `searchFrom`.
    - Cửa sổ tìm kiếm dài **tối đa 14 ngày**.
    - Người tham dự không tồn tại thì trả về 4xx.

**Yêu cầu hiệu năng:** hệ thống thật có khoảng **100 phòng** và **hàng trăm nghìn booking**, phần lớn là lịch sử. Với cửa sổ 14 ngày, endpoint phải trả kết quả **dưới 0,5 giây** trên laptop thông thường, kể cả khi phải quét gần hết cửa sổ mới tìm được chỗ trống. Bài làm sẽ được chạy với một bộ dữ liệu lớn mà bạn không được xem trước. Hãy tự tạo dữ liệu lớn để thử.

### Phần C: Ticket từ Product Owner

> **Ticket #42:** Gần đây có vài người giữ phòng họp quá nhiều, làm ảnh hưởng tới người khác. Hãy giới hạn để một người không thể chiếm phòng quá nhiều.

Ticket này **cố tình viết mơ hồ**. Không có ai để hỏi lại, nên bạn tự đưa ra quyết định hợp lý, cài đặt nó, rồi giải thích trong `SUBMISSION.md`.

### Phần D: Review code

File [review/CodeCanReview.cs](review/CodeCanReview.cs) là code một bạn intern khác nhờ AI viết, và bạn ấy muốn merge vào dự án. File này không nằm trong project nào, nên không cần build. Hãy viết nhận xét review vào `SUBMISSION.md`: liệt kê các vấn đề, **xếp theo mức độ nghiêm trọng**, kèm cách sửa. **Không cần** sửa file này.

### Phần E: Viết `SUBMISSION.md`

Tạo file `SUBMISSION.md` ở thư mục gốc, gồm:

1. **Danh sách lỗi** đã tìm thấy. Mỗi lỗi ghi: mô tả, vì sao sai, cách phát hiện, cách sửa, và tên test tương ứng.
2. **Thuật toán gợi ý:**
   - Mô tả ý tưởng chính.
   - **Độ phức tạp thời gian và bộ nhớ**, theo số booking `N`, số phòng `R` và số mốc thời gian `T`.
   - Bạn đã kiểm tra hiệu năng thế nào, với dữ liệu bao lớn và mất bao lâu.
   - Những trường hợp biên bạn đã tính tới.
3. **Quyết định cho Ticket #42:** bạn hiểu yêu cầu thế nào, đã cân nhắc những phương án nào, chọn phương án nào và vì sao.
4. **Kết quả review** cho Phần D.
5. **Nhật ký dùng AI:**
   - Các prompt chính bạn đã dùng.
   - **Ít nhất hai chỗ AI trả lời sai hoặc chưa đủ** mà bạn phải tự phát hiện và sửa.
   - Nếu không dùng AI thì ghi rõ là không dùng.
6. **Câu hỏi mở,** trả lời ngắn gọn dựa trên code **của chính bạn**:
   - Nếu hai người gọi `POST /bookings` cho cùng một phòng, cùng một giờ, vào **cùng một mili-giây**, thì chuyện gì xảy ra với code của bạn? Bạn sẽ khắc phục thế nào khi chạy trên SQL Server hoặc PostgreSQL?
   - Nếu số phòng tăng lên 10.000, phần nào trong thuật toán gợi ý của bạn sẽ chậm nhất? Bạn sẽ cải tiến ra sao?
7. Những gì bạn **chưa kịp làm**.

## 4. Chúng tôi đánh giá điều gì

- Độ đúng của Phần A và Phần B, chấm bằng bộ test tự động riêng có nhiều trường hợp biên. **Hãy đọc kỹ đặc tả.**
- Hiệu năng của Phần B trên dữ liệu lớn.
- Chất lượng test bạn tự viết, code dễ đọc, lịch sử commit.
- Độ nhất quán giữa `SUBMISSION.md` và code thật. Ví dụ, độ phức tạp bạn ghi phải khớp với code bạn viết.
- Cách bạn ra quyết định khi yêu cầu mơ hồ, và cách bạn kiểm soát AI.

Sau khi chấm, chúng tôi có thể gửi cho bạn **một yêu cầu thay đổi nhỏ** để làm trong khoảng 1–2 tiếng.

Chúc bạn làm bài tốt!
