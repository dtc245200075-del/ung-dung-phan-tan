---
name: de05-file-api-minimal-api
description: Cài đặt File API bằng ASP.NET Core Minimal API (.NET 10) cho Đề tài 05, theo hợp đồng trong docs/api-contract.md. Dùng khi viết hoặc sửa các endpoint /files và /jobs.
---

# Cài đặt File API (Minimal API) - Đề tài 05

## Use this skill when
- Viết hoặc sửa project `FileProcessing.Api`: endpoint, DTO, validate, mã trạng thái, lưu file và job.

## Do not use this skill when
- Viết consumer/Worker, cấu hình RabbitMQ thật, Dockerfile, docker-compose (phần khác).
- Chưa có hợp đồng API: hãy dùng skill `de05-api-contract` trước.

## Điều kiện đầu vào
- Đọc `docs/api-contract.md`. Nếu chưa có, dừng và yêu cầu tạo bằng skill `de05-api-contract`.
- Hỏi người dùng loại database nếu chưa chọn (đề cho sinh viên tự chọn). Nếu không có câu trả lời, dùng EF Core với SQLite để chạy được ngay.

## Instructions
1. Project: ASP.NET Core Minimal API, `net10.0`, bật `Nullable` và `ImplicitUsings`.
2. Tổ chức code:
   ```text
   FileProcessing.Api/
     Program.cs                 # chỉ cấu hình DI và gọi MapXxxEndpoints()
     Endpoints/FileEndpoints.cs # MapGroup("/files")
     Endpoints/JobEndpoints.cs  # MapGroup("/jobs")
     Contracts/                 # DTO, enum, ApiError
     Data/                      # DbContext, entity
     Storage/IFileStorage.cs    # lưu và đọc tệp trên đĩa
     Messaging/IJobPublisher.cs # interface đẩy job vào hàng đợi
   ```
3. Entity trong Data tách khỏi DTO; map thủ công sang DTO ở biên API. Khóa chính `Guid`.
4. Endpoint:
   - `POST /files`: nhận `IFormFile`, kiểm tra không rỗng và giới hạn kích thước, lưu qua `IFileStorage`, lưu metadata, trả `Results.Created($"/files/{id}", dto)`. Với `IFormFile` trong Minimal API cần `.DisableAntiforgery()` trên endpoint này.
   - `POST /jobs`: validate `FileId` tồn tại (404) và `ProcessingType` hợp lệ (400); tạo job `Pending`; lưu DB; gọi `IJobPublisher.PublishAsync`; trả `Results.Accepted($"/jobs/{id}", dto)`.
   - `GET /jobs/{id:guid}`, `GET /jobs` (lọc `status`, phân trang), `GET /files/{id:guid}/result` theo bảng lỗi trong hợp đồng.
5. `IJobPublisher`: ở phần này chỉ định nghĩa interface và đăng ký một cài đặt tạm ghi log. Cài đặt RabbitMQ thật thuộc phần khác; không viết ở đây.
6. Nếu publish thất bại sau khi đã lưu job: đánh dấu job `Failed` với `ErrorMessage` rõ ràng và trả `503` kèm `ApiError`; không để job `Pending` mà không có message.
7. Lỗi trả bằng `Results.NotFound(new ApiError(code, message))` / `Results.BadRequest(...)`; dùng đúng mã trong hợp đồng.
8. Trả file kết quả bằng `Results.File(stream, contentType, fileName)`; không đọc cả file lớn vào bộ nhớ.
9. Cấu hình (connection string, đường dẫn lưu tệp, URL) đọc từ `IConfiguration`/`IOptions<T>` và biến môi trường (`ConnectionStrings__Default`, `Storage__RootPath`); không hard-code.
10. Logging bằng `ILogger<T>` với message template, luôn kèm `JobId`/`FileId`: nhận file, tạo job `Pending`, publish thành công hoặc thất bại.
11. Không lưu danh sách trong `List<T>` ở bộ nhớ (khác ví dụ trong giáo trình): dữ liệu phải ở Database để Worker cùng đọc và ghi.

## Kiểm tra trước khi kết thúc
- `dotnet build` không lỗi, không cảnh báo nullable.
- Chạy API và thử bằng file `.http` hoặc `curl`: tạo file, tạo job (202), tra job, gọi sai để thấy 400 và 404, gọi `result` khi job chưa xong để thấy 409.
- Ghi lại lệnh chạy và các lệnh thử vào `README.md`.
