---
name: de05-rest-console-client
description: Viết Console Client dùng HttpClient gọi File API của Đề tài 05, kiểm tra mã trạng thái, đọc ApiError và theo dõi job đến khi hoàn tất. Dùng khi viết hoặc sửa project FileProcessing.Client.
---

# Console Client gọi REST API - Đề tài 05

## Use this skill when
- Viết hoặc sửa project `FileProcessing.Client` (Console App) để minh họa luồng gọi API.

## Do not use this skill when
- Client là Web App (dùng `IHttpClientFactory` và áp dụng cùng nguyên tắc xử lý phản hồi).
- Viết phía server (dùng `de05-file-api-minimal-api`).

## Điều kiện đầu vào
- Đọc `docs/api-contract.md` để dùng đúng URI, DTO, mã lỗi. DTO của client khai báo lại bằng `record`, hoặc dùng chung project `Shared` nếu repo đã có.

## Instructions
1. Địa chỉ API lấy theo thứ tự: tham số dòng lệnh `args[0]` -> biến môi trường `API_BASE_URL` -> mặc định `http://localhost:5000`. Không hard-code cố định.
2. Khởi tạo `HttpClient` với `BaseAddress`, đặt `Timeout` hợp lý, dùng trong phạm vi `using`.
3. Luồng minh họa, mỗi bước in ra console rõ ràng:
   1. `POST /files` upload một tệp mẫu (`MultipartFormDataContent`); nếu khác `201` thì in `ApiError` và dừng.
   2. `POST /jobs` với `FileId` vừa nhận; kiểm tra `202`; lấy `Location` hoặc `Id` để tra job.
   3. Polling `GET /jobs/{id}` (mỗi 1-2 giây, có giới hạn thời gian tối đa) cho đến `Completed` hoặc `Failed`; in từng lần đổi trạng thái.
   4. Khi `Completed`: `GET /files/{id}/result` và lưu kết quả ra đĩa; in đường dẫn.
   5. Quan sát lỗi có chủ đích: gửi `POST /jobs` với `ProcessingType` sai (kỳ vọng `400`) và `GET /jobs/{guid-không-tồn-tại}` (kỳ vọng `404`); in mã trạng thái và `ApiError`.
4. Luôn kiểm tra `StatusCode` trước khi `ReadFromJsonAsync`; viết một hàm dùng chung `PrintApiErrorAsync(HttpResponseMessage)` đọc `ApiError`.
5. Bắt `HttpRequestException` (API chưa chạy, mất kết nối) và in thông báo dễ hiểu; không để chương trình văng exception chưa xử lý.
6. Dùng `async/await` và `CancellationToken`; không dùng `.Result` hoặc `.Wait()`.
7. Output mong đợi dùng làm ảnh chụp cho báo cáo: luồng thành công, 400, 404 và 409 (gọi `result` khi job chưa xong).

## Kiểm tra trước khi kết thúc
- `dotnet build` thành công; chạy được với API đang chạy và báo lỗi gọn khi API tắt.
- Ghi lệnh chạy client vào `README.md`.
