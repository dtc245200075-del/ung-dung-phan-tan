---
name: de05-rabbitmq-worker
description: Tạo FileProcessing.Worker cho Đề tài 05 - consumer RabbitMQ với ack/nack thủ công, báo trạng thái job về File API qua gRPC, tự phục hồi kết nối; đồng thời gỡ phần giả lập Worker khỏi Client. Dùng sau skill de05-rabbitmq-job-producer.
---

# Worker xử lý nền - Đề tài 05

## Use this skill when
- Cần tiến trình nền độc lập nhận job từ RabbitMQ, xử lý và báo trạng thái `Processing`, `Completed`, `Failed`.

## Do not use this skill when
- Cần xử lý tệp thật, lưu tệp, database, dead-letter queue, notification worker, Docker Compose (phần khác).

## Instructions
1. Tạo project console `src/FileProcessing.Worker` (net10.0), thêm vào `FileProcessing.slnx`. Tham chiếu `FileProcessing.Contracts`; cài `RabbitMQ.Client` 7, `Grpc.Net.Client`, `Google.Protobuf`, `Grpc.Tools`; dùng chung hợp đồng: `<Protobuf Include="..\FileProcessing.Api\Protos\jobstatus.proto" GrpcServices="Client" Link="Protos\jobstatus.proto" />`.
2. Cấu hình từ biến môi trường: `RabbitMq__HostName` (mặc định `localhost`), `Api__GrpcAddress` (mặc định `http://localhost:5001`). Không ghi cứng ở chỗ khác.
3. Kết nối: `ConnectionFactory` có `AutomaticRecoveryEnabled = true`, `NetworkRecoveryInterval = 10s`. Khi khởi động mà broker chưa sẵn sàng, thử lại mỗi 5 giây cho tới khi kết nối được (in thông báo). Tạo một `IConnection` và một `IChannel` dùng suốt đời tiến trình.
4. Khai báo hàng đợi giống producer (`durable: true, exclusive: false, autoDelete: false`); `BasicQosAsync(0, 1, false)` để mỗi worker chỉ giữ một thông điệp chưa ack, giúp các worker cạnh tranh công bằng.
5. Consumer `AsyncEventingBasicConsumer`, `BasicConsumeAsync(autoAck: false)`. Trong `ReceivedAsync`:
   - giải mã JSON thành `ProcessFileJobMessage`; `null` hoặc lỗi giải mã: `BasicNackAsync(requeue: false)` rồi return;
   - gọi gRPC `UpdateJobStatus` với `Processing`;
   - mô phỏng xử lý bằng `Task.Delay(TimeSpan.FromSeconds(2))` (comment: sẽ thay bằng thao tác xử lý tệp thật);
   - gọi gRPC `Completed` với `ResultPath = $"simulated/{jobId}"`;
   - `BasicAckAsync` chỉ sau khi báo `Completed` thành công;
   - in một dòng cho mỗi job: `Da xu ly job {id} ({type})`.
6. Mọi lời gọi gRPC có `deadline: DateTime.UtcNow.AddSeconds(5)`. Phân loại lỗi `RpcException`:
   - `Unavailable` hoặc `DeadlineExceeded` (lỗi tạm thời): `BasicNackAsync(requeue: true)`;
   - `NotFound`, `InvalidArgument` (job không tồn tại hoặc đã xong, giao lại vô ích): `BasicNackAsync(requeue: false)`;
   - lỗi khác khi xử lý: cố gắng báo `Failed` kèm `ErrorMessage` qua gRPC rồi `ack`.
7. Không bắt `Ctrl+C` và không đóng êm: giữ tiến trình bằng `await Task.Delay(Timeout.InfiniteTimeSpan)`; khi bị dừng giữa chừng, thông điệp chưa ack được RabbitMQ giao lại.
8. Gỡ phần giả lập Worker khỏi `FileProcessing.Client`: xóa `StandInWorkerReportAsync` và lời gọi nó. Giữ kết nối SignalR, `WatchJob`, bước chờ, đọc lại bằng REST và các bước quan sát lỗi gRPC. Sửa kiểm tra mã trả về của `POST /jobs` thành `202 Accepted`.
9. Tạo `scripts/send-jobs.ps1` nhận tham số số lượng `N`: đăng ký một tệp bằng `POST /files`, rồi gọi `POST /jobs` N lần và in `jobId` và trạng thái; dùng để kiểm thử nhiều worker và tình huống dừng worker.

## Kiểm tra
- `dotnet build` cả solution thành công.
- Output Worker: `Da xu ly job ...` cho mỗi job; trạng thái cuối trên REST là `Completed`.
