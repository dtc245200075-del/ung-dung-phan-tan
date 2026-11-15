# Hợp đồng RESTful API - Đề tài 05: Hệ thống xử lý tệp bất đồng bộ (Chương 2)

Tài liệu hợp đồng API phục vụ phạm vi Chương 2: "Xây dựng RESTful API cho tương tác máy khách-máy chủ".
Hệ thống sử dụng ASP.NET Core Minimal API trên nền tảng .NET 10. Dữ liệu được lưu tạm trong bộ nhớ (`List<T>`).

---

## 1. Nguyên tắc chung

- **Giao thức và định dạng**: HTTP/1.1 hoặc HTTP/2, nội dung trao đổi qua JSON (`application/json`).
- **Định danh tài nguyên**: Sử dụng `Guid` (UUID v4) cho `FileId` và `JobId`.
- **Mã trạng thái HTTP**:
  - `200 OK`: Truy vấn thành công.
  - `201 Created`: Tạo mới tài nguyên thành công kèm header `Location`.
  - `400 Bad Request`: Dữ liệu gửi lên không hợp lệ (`ApiError`).
  - `404 Not Found`: Không tìm thấy tài nguyên hoặc kết quả chưa sẵn sàng (`ApiError`).
- **Định dạng lỗi thống nhất**:
  ```json
  {
    "code": "ERROR_CODE",
    "message": "Mô tả chi tiết lỗi"
  }
  ```
- **Trạng thái Job**: Chuỗi gồm 4 giá trị `Pending`, `Processing`, `Completed`, `Failed`. Job mới tạo luôn có trạng thái `Pending`.
- **Loại xử lý hợp lệ (ProcessingType)**: `Convert`, `Thumbnail`, `Compress`.

---

## 2. Bảng tổng hợp Endpoint

| Phương thức | URI | Request Body | Mã thành công | Mã lỗi | Mô tả |
|---|---|---|---|---|---|
| `GET` | `/` | Không | `200 OK` | - | Kiểm tra trạng thái hoạt động của dịch vụ |
| `POST` | `/files` | `CreateFileRequest` (JSON) | `201 Created` | `400 INVALID_FILE` | Đăng ký thông tin tệp cần xử lý |
| `POST` | `/jobs` | `CreateJobRequest` (JSON) | `201 Created` | `400 INVALID_PROCESSING_TYPE`<br>`404 FILE_NOT_FOUND` | Tạo job xử lý cho một tệp |
| `GET` | `/jobs/{jobId:guid}` | Không | `200 OK` | `404 JOB_NOT_FOUND` | Tra cứu thông tin và trạng thái một job |
| `GET` | `/jobs` | Không | `200 OK` | - | Lấy danh sách tất cả các job |
| `GET` | `/files/{fileId:guid}/result` | Không | `200 OK` | `404 FILE_NOT_FOUND`<br>`404 RESULT_NOT_READY` | Lấy kết quả xử lý của tệp |

---

## 3. Chi tiết các Endpoint

### 3.1. `GET /` - Kiểm tra dịch vụ
- **Mô tả**: Trả về trạng thái hoạt động của File API.
- **Phản hồi thành công**:
  - Mã: `200 OK`
  - Body:
    ```json
    {
      "service": "FileProcessing.Api",
      "status": "running"
    }
    ```

---

### 3.2. `POST /files` - Đăng ký tệp
- **Mô tả**: Đăng ký thông tin metadata của một tệp cần xử lý (không upload nhị phân).
- **Request Body**: `CreateFileRequest`
  ```json
  {
    "fileName": "sample.jpg",
    "contentType": "image/jpeg",
    "size": 1048576
  }
  ```
- **Xác thực dữ liệu**:
  - `fileName`: Không được rỗng hoặc chỉ chứa khoảng trắng.
  - `size`: Phải lớn hơn 0.
- **Phản hồi thành công**:
  - Mã: `201 Created`
  - Header: `Location: /files/{id}`
  - Body: `FileDto`
    ```json
    {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "fileName": "sample.jpg",
      "contentType": "image/jpeg",
      "size": 1048576,
      "uploadedAt": "2026-11-15T11:00:00+07:00"
    }
    ```
- **Phản hồi lỗi**:
  - `400 Bad Request`:
    ```json
    {
      "code": "INVALID_FILE",
      "message": "Tên tệp không được rỗng và kích thước phải lớn hơn 0."
    }
    ```

---

### 3.3. `POST /jobs` - Tạo job xử lý
- **Mô tả**: Tạo một job yêu cầu xử lý tệp. Job mới luôn ở trạng thái `Pending`.
- **Request Body**: `CreateJobRequest`
  ```json
  {
    "fileId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
    "processingType": "Thumbnail"
  }
  ```
- **Xác thực dữ liệu**:
  - `fileId`: Phải tồn tại trong danh sách tệp đã đăng ký.
  - `processingType`: Phải thuộc một trong 3 loại: `Convert`, `Thumbnail`, `Compress`.
- **Phản hồi thành công**:
  - Mã: `201 Created`
  - Header: `Location: /jobs/{id}`
  - Body: `JobDto`
    ```json
    {
      "id": "7ca64e52-8245-4235-9014-411a7a242c73",
      "fileId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "processingType": "Thumbnail",
      "status": "Pending",
      "resultPath": null,
      "errorMessage": null,
      "createdAt": "2026-11-15T11:01:00+07:00",
      "updatedAt": "2026-11-15T11:01:00+07:00"
    }
    ```
- **Phản hồi lỗi**:
  - `404 Not Found`: Khi không tìm thấy `fileId`.
    ```json
    {
      "code": "FILE_NOT_FOUND",
      "message": "Không tìm thấy tệp với mã đã cung cấp."
    }
    ```
  - `400 Bad Request`: Khi `processingType` không hợp lệ.
    ```json
    {
      "code": "INVALID_PROCESSING_TYPE",
      "message": "Loại xử lý không hợp lệ. Chỉ chấp nhận: Convert, Thumbnail, Compress."
    }
    ```

---

### 3.4. `GET /jobs/{jobId:guid}` - Tra cứu thông tin job
- **Mô tả**: Lấy thông tin chi tiết của một job theo `jobId`.
- **Phản hồi thành công**:
  - Mã: `200 OK`
  - Body: `JobDto`
- **Phản hồi lỗi**:
  - `404 Not Found`:
    ```json
    {
      "code": "JOB_NOT_FOUND",
      "message": "Không tìm thấy job với mã đã cung cấp."
    }
    ```

---

### 3.5. `GET /jobs` - Lấy danh sách job
- **Mô tả**: Trả về toàn bộ danh sách các job hiện có trong hệ thống (không lọc, không phân trang).
- **Phản hồi thành công**:
  - Mã: `200 OK`
  - Body: `JobDto[]`

---

### 3.6. `GET /files/{fileId:guid}/result` - Lấy kết quả xử lý
- **Mô tả**: Lấy kết quả từ job `Completed` mới nhất của file.
- **Phản hồi thành công**:
  - Mã: `200 OK`
  - Body: `FileResultDto`
    ```json
    {
      "fileId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "jobId": "7ca64e52-8245-4235-9014-411a7a242c73",
      "resultPath": "/storage/results/sample_thumb.jpg"
    }
    ```
- **Phản hồi lỗi**:
  - `404 Not Found` (không tìm thấy file):
    ```json
    {
      "code": "FILE_NOT_FOUND",
      "message": "Không tìm thấy tệp với mã đã cung cấp."
    }
    ```
  - `404 Not Found` (chưa có job hoàn thành):
    ```json
    {
      "code": "RESULT_NOT_READY",
      "message": "Kết quả xử lý chưa sẵn sàng hoặc chưa có job nào hoàn thành cho tệp này."
    }
    ```

---

## 4. Định nghĩa Mô hình DTO (C# Record)

```csharp
public record CreateFileRequest(string FileName, string ContentType, long Size);

public record FileDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset UploadedAt);

public record CreateJobRequest(Guid FileId, string ProcessingType);

public record JobDto(
    Guid Id,
    Guid FileId,
    string ProcessingType,
    string Status,
    string? ResultPath,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record FileResultDto(Guid FileId, Guid JobId, string ResultPath);

public record ApiError(string Code, string Message);
```

