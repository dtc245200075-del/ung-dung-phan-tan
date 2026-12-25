---
name: de05-rabbitmq-job-producer
description: Biến File API của Đề tài 05 thành producer RabbitMQ - POST /jobs lưu job Pending, đẩy thông điệp vào hàng đợi bền vững rồi trả 202 Accepted. Gồm project Contracts dùng chung và publisher dùng kết nối lâu dài. Dùng trước skill de05-rabbitmq-worker.
---

# Producer RabbitMQ trong File API - Đề tài 05

## Use this skill when
- File API cần giao việc xử lý tệp cho tiến trình nền qua RabbitMQ thay vì tự xử lý trong request.

## Do not use this skill when
- Cần fanout/topic/headers exchange, dead-letter queue, độ ưu tiên thông điệp, database, xử lý tệp thật, Docker Compose (phần khác).

## Instructions
1. Tạo project class library `src/FileProcessing.Contracts` (net10.0), thêm vào `FileProcessing.slnx`, API và Worker cùng tham chiếu:
   ```csharp
   namespace FileProcessing.Contracts;
   public static class MessagingNames { public const string JobsQueue = "fileprocessing.jobs"; }
   public sealed record ProcessFileJobMessage(Guid JobId, Guid FileId, string ProcessingType, DateTimeOffset CreatedAt);
   ```
   Thông điệp chỉ mang dữ liệu tối thiểu, không nhúng nội dung tệp.
2. Cài `RabbitMQ.Client` phiên bản 7 vào API. Địa chỉ broker lấy từ `configuration["RabbitMq:HostName"] ?? "localhost"` (biến môi trường `RabbitMq__HostName`), không ghi cứng.
3. `RabbitMqPublisher` (singleton, `IAsyncDisposable`): kết nối dùng lâu dài, kênh dùng ngắn hạn.
   - Tạo `IConnection` lười (lần publish đầu), bảo vệ bằng `SemaphoreSlim`, để API vẫn khởi động được khi broker chưa chạy.
   - `ConnectionFactory { HostName, AutomaticRecoveryEnabled = true, NetworkRecoveryInterval = TimeSpan.FromSeconds(10) }`.
   - Mỗi lần gửi: tạo kênh mới bằng `await using`, `QueueDeclareAsync(MessagingNames.JobsQueue, durable: true, exclusive: false, autoDelete: false, arguments: null)`, tuần tự hóa JSON UTF-8, `BasicProperties { ContentType = "application/json", MessageId = jobId, Persistent = true }`, `BasicPublishAsync(exchange: string.Empty, routingKey: MessagingNames.JobsQueue, ...)`.
   - Truyền `CancellationToken` vào mọi lời gọi.
4. `POST /jobs`: giữ nguyên validate (404 `FILE_NOT_FOUND`, 400 `INVALID_PROCESSING_TYPE`). Thứ tự bắt buộc: tạo job `Pending` và thêm vào danh sách (trong `lock`) **trước**, rồi mới publish. Thành công trả `Results.Accepted($"/jobs/{id}", jobDto)` (đổi từ `201` sang `202`).
5. Không publish được (broker không kết nối): đánh dấu job `Failed` với `ErrorMessage = "Khong gui duoc vao hang doi."` (gửi cả thông báo SignalR) và trả `503` với `ApiError("QUEUE_UNAVAILABLE", ...)`. Không để job `Pending` mà không có thông điệp.
6. Bảng chuyển trạng thái của hàm cập nhật trạng thái dùng chung (REST/SignalR/gRPC) nay gồm: `Pending -> Processing`, `Pending -> Failed`, `Processing -> Processing` (lặp lại coi là thành công, để thông điệp bị giao lại không làm job kẹt), `Processing -> Completed`, `Processing -> Failed`. Các chuyển khác vẫn là `InvalidArgument` ở gRPC.
7. Nếu có `docs/api-contract.md`, sửa dòng `POST /jobs` thành `202 Accepted`.
8. Giữ nguyên SignalR, GraphQL, gRPC, các endpoint REST còn lại.

## Kiểm tra
- `dotnet build` thành công.
- Khi RabbitMQ đang chạy: `POST /jobs` trả `202` ngay, job `Pending`, thông điệp xuất hiện trong hàng đợi `fileprocessing.jobs` (giao diện quản lý cổng 15672).
- Khi RabbitMQ tắt: `POST /jobs` trả `503` và job chuyển `Failed`.
