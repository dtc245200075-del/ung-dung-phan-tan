---
name: de05-api-contract
description: Thiết kế và ghi lại hợp đồng RESTful API (endpoint, DTO, mã trạng thái, mã lỗi) cho Đề tài 05 - Hệ thống xử lý tệp bất đồng bộ. Dùng đầu tiên, trước khi viết code File API hoặc Client.
---

# Thiết kế hợp đồng API - Đề tài 05

## Use this skill when
- Cần chốt endpoint, DTO, mã trạng thái, mã lỗi cho File API của Đề tài 05.
- Cần tạo hoặc cập nhật tài liệu `docs/api-contract.md` trong repository.

## Do not use this skill when
- Đang viết code RabbitMQ, Worker, Dockerfile (thuộc các phần khác).

## Ràng buộc từ đề (không được đổi)
Đúng 5 endpoint tối thiểu:

```text
POST /files
POST /jobs
GET  /jobs/{id}
GET  /jobs
GET  /files/{id}/result
```
Trạng thái job: `Pending`, `Processing`, `Completed`, `Failed`.
Yêu cầu kỹ thuật: C#, .NET 10, ASP.NET Core Minimal API. Giữ nguyên `POST /jobs` (không đổi thành `POST /files/{id}/jobs`).

## Nguyên tắc thiết kế (từ Chương 2 RESTful API)
- URI biểu diễn tài nguyên (`files`, `jobs`), phương thức HTTP diễn đạt thao tác.
- Mã trạng thái HTTP là một phần của hợp đồng; client phải kiểm tra trước khi đọc body.
- DTO tách khỏi mô hình lưu trữ; request chỉ chứa dữ liệu client được phép gửi.
- Lỗi trả về thống nhất bằng `ApiError(Code, Message)`.
- Lọc, phân trang dùng chuỗi truy vấn; định danh tài nguyên dùng đường dẫn.
- Stateless: trạng thái job nằm trong Database, không nằm trong bộ nhớ process.

## Instructions
1. Tạo `docs/api-contract.md` gồm bảng: phương thức, URI, request DTO, response DTO, mã thành công, mã lỗi.
2. Dùng hợp đồng mặc định dưới đây, chỉ chỉnh khi người dùng yêu cầu.
3. Hỏi người dùng (một lần) nếu chưa rõ: chọn thao tác xử lý nào (Convert, Thumbnail, Compress), và `POST /jobs` trả `202` hay `201`. Nếu không có câu trả lời, dùng `202`.
4. Không tự thêm endpoint ngoài 5 endpoint trên (trừ `GET /` và `GET /health` nếu cần kiểm tra nhanh).

### Hợp đồng mặc định

| Phương thức + URI | Request | Thành công | Lỗi |
|---|---|---|---|
| `POST /files` | multipart/form-data, trường `file` | `201` + `FileDto`, header `Location: /files/{id}` | `400 INVALID_FILE` |
| `POST /jobs` | `CreateJobRequest(FileId, ProcessingType)` | `202` + `JobDto`, header `Location: /jobs/{id}` | `400 INVALID_PROCESSING_TYPE`, `404 FILE_NOT_FOUND` |
| `GET /jobs/{id:guid}` | - | `200` + `JobDto` | `404 JOB_NOT_FOUND` |
| `GET /jobs?status=&page=&pageSize=` | query | `200` + `PagedResult<JobDto>` | `400 INVALID_QUERY` |
| `GET /files/{id:guid}/result` | - | `200` + nội dung tệp kết quả | `404 FILE_NOT_FOUND`, `404 JOB_NOT_FOUND`, `409 RESULT_NOT_READY` |

### DTO mặc định
```csharp
public enum JobStatus { Pending, Processing, Completed, Failed }
public enum ProcessingType { Convert, Thumbnail, Compress }

public record FileDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset UploadedAt);
public record CreateJobRequest(Guid FileId, ProcessingType ProcessingType);
public record JobDto(Guid Id, Guid FileId, ProcessingType ProcessingType, JobStatus Status,
    string? ResultPath, string? ErrorMessage, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
public record ApiError(string Code, string Message);
```

### Quy ước
- `GET /files/{id}/result` lấy job `Completed` mới nhất của file; nếu có job nhưng chưa `Completed` thì `409 RESULT_NOT_READY`; nếu job `Failed` thì `409 RESULT_NOT_READY` kèm `Message` nêu lý do.
- `page` mặc định 1, `pageSize` mặc định 10, tối đa 100.
- Mã lỗi viết hoa, dùng dấu gạch dưới.
