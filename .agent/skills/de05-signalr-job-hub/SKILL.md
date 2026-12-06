---
name: de05-signalr-job-hub
description: Thêm SignalR hub vào File API của Đề tài 05 theo Chương 3 - hub /hubs/jobs, nhóm job:{id}, IHubContext đẩy trạng thái job. Dùng sau khi File API REST (Chương 2) đã chạy được.
---

# SignalR hub cho File API - Đề tài 05 (Chương 3)

## Use this skill when
- Đã có project `FileProcessing.Api` (REST theo Chương 2) và cần đẩy trạng thái job về Client theo thời gian thực.

## Do not use this skill when
- Chưa có File API REST: làm phần Chương 2 trước.
- Cần RabbitMQ, Worker, Docker, database, logging, xác thực (ngoài phạm vi Chương 3).

## Phạm vi (chỉ những gì Chương 3 nhắc đến)
`AddSignalR`, `MapHub`, hub nhỏ chỉ quản lý đăng ký theo dõi, nhóm theo tài nguyên, `IHubContext<T>` phát thông điệp từ ngoài hub, thông điệp trạng thái, khóa (`lock`) khi nhiều tác vụ cùng đọc và ghi danh sách trong bộ nhớ.
Không thêm: backplane, xác thực hub, streaming, nhiều hub, retry, cấu hình nâng cao.

## Tên và hợp đồng (giữ đúng)
- Hub: `JobHub`, tuyến `/hubs/jobs`.
- Phương thức hub duy nhất: `WatchJob(string jobId)` đưa `Context.ConnectionId` vào nhóm `job:{id}`.
- Tên nhóm: `JobGroups.ForJob(Guid)` và `JobGroups.ForJob(string)` trả `job:{id}`.
- Sự kiện đẩy về client: `JobStatusChanged`, kiểu `JobStatusMessage(Guid JobId, string Status, DateTimeOffset UpdatedAt)`.
- Trạng thái dùng chuỗi `Pending`, `Processing`, `Completed`, `Failed`.

## Instructions
1. `builder.Services.AddSignalR();` trước `builder.Build()`; `app.MapHub<JobHub>("/hubs/jobs");` trước `app.Run();`.
2. `JobHub : Hub` chỉ có `WatchJob`; không đặt nghiệp vụ trong hub. Nghiệp vụ tạo và đọc job vẫn ở REST (đúng tinh thần chương: REST tạo và đọc tài nguyên, SignalR đẩy thay đổi trạng thái).
3. Viết hàm `UpdateJobStatusAsync(jobId, status, jobs, jobsLock, hubContext)`: cập nhật job trong danh sách (dùng `with { Status = ..., UpdatedAt = ... }` trong `lock`), sau đó tạo `JobStatusMessage` và gọi `hubContext.Clients.Group(JobGroups.ForJob(jobId)).SendAsync("JobStatusChanged", message)`. Hàm này là cầu nối giữa dữ liệu REST và kênh thời gian thực.
4. Mọi chỗ đọc hoặc ghi danh sách `jobs` (kể cả endpoint REST đã có từ Chương 2) phải dùng chung một đối tượng `lock`, vì có tác vụ nền cập nhật cùng lúc.
5. `POST /jobs`: sau khi tạo job `Pending` và thêm vào danh sách (trong `lock`), khởi động `_ = SimulateProcessingAsync(...)` rồi vẫn trả `Created` như cũ.
6. `SimulateProcessingAsync` mô phỏng bằng `Task.Delay`, đúng như ví dụ chương: sau 1 giây cập nhật `Processing`; sau 2 giây nữa cập nhật `Completed` (đồng thời gán `ResultPath` giả, ví dụ `simulated/{jobId}`). Đặt comment rõ: đây là mô phỏng tạm; khi có Worker thật, nguồn cập nhật trạng thái sẽ thay đổi nhưng `UpdateJobStatusAsync` và kênh SignalR giữ nguyên. Không viết Worker hay RabbitMQ ở đây.
7. Các endpoint REST từ Chương 2 giữ nguyên hợp đồng; chỉ thêm `lock`.

## Kiểm tra
- `dotnet build` thành công.
- Chạy API; gọi `POST /jobs` rồi `GET /jobs/{id}` sau 4 giây phải thấy `Completed` (đọc lại bằng REST).
