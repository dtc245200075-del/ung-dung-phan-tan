---
name: de05-signalr-client
description: Cập nhật Console Client của Đề tài 05 theo Chương 3 - mở kết nối SignalR, tạo job bằng REST, đăng ký WatchJob, nhận JobStatusChanged, đọc lại trạng thái cuối bằng REST. Dùng sau khi File API đã có hub.
---

# Console Client nhận thông báo SignalR - Đề tài 05 (Chương 3)

## Use this skill when
- Đã có hub `/hubs/jobs` trên File API (skill `de05-signalr-job-hub`) và cần Client nhận trạng thái job không cần polling.

## Do not use this skill when
- Cần Web App client, retry nâng cao, giao diện, hoặc các phần ngoài Chương 3.

## Phạm vi
`HubConnectionBuilder`, `WithUrl`, `WithAutomaticReconnect`, `On<T>`, `StartAsync`, `InvokeAsync("WatchJob", ...)`, `TaskCompletionSource`, `Task.WhenAny` kèm thời gian chờ, đọc lại trạng thái cuối bằng REST.

## Instructions
1. Thêm gói: `dotnet add src/FileProcessing.Client package Microsoft.AspNetCore.SignalR.Client --version 10.0.0`.
2. Địa chỉ API: `args.Length > 0 ? args[0].TrimEnd('/') : "http://localhost:5000"`; `HttpClient` có `BaseAddress`, dùng với `using var`.
3. Kết nối hub: `new HubConnectionBuilder().WithUrl($"{apiBaseUrl}/hubs/jobs").WithAutomaticReconnect().Build()`.
4. Đăng ký `connection.On<JobStatusMessage>("JobStatusChanged", ...)`: in `JobId`, `Status`, giờ cập nhật; khi `Completed` hoặc `Failed` thì hoàn tất `TaskCompletionSource`. Khi `Failed` in cảnh báo riêng.
5. Thứ tự (quan trọng, đúng chương): mở kết nối SignalR -> REST tạo job -> `InvokeAsync("WatchJob", job.Id.ToString())` -> chờ thông báo.
6. Chờ bằng `Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(10)))`; nếu quá hạn in thông báo hết thời gian chờ.
7. Cuối cùng gọi `GET /jobs/{id}` bằng REST và in trạng thái đọc lại (đây là cách lấy trạng thái cuối nếu lỡ thông báo).
8. Kiểm tra `StatusCode` trước khi đọc body như Chương 2; dùng lại `PrintApiErrorAsync`.
9. Khai báo `record JobStatusMessage(Guid JobId, string Status, DateTimeOffset UpdatedAt)` trong Client.
10. Bắt lỗi kết nối khi API chưa chạy và in thông báo gọn.

## Kiểm tra
- Output có dạng: "Da ket noi SignalR", "Da tao job", trạng thái REST ban đầu `Pending`, hai thông báo `Processing` và `Completed`, trạng thái đọc lại bằng REST là `Completed`.
