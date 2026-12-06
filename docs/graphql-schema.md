# Tài liệu Lược đồ GraphQL (chỉ đọc) - Đề tài 05

Tài liệu này mô tả hợp đồng của endpoint `POST /graphql` dùng để đọc tổng hợp thông tin job theo các trường được chọn, bổ sung bên cạnh kênh REST chính.

---

## 1. Lược đồ SDL

```graphql
type Job {
  id: ID!
  fileId: ID!
  fileName: String!
  processingType: String!
  status: String!
  resultPath: String
  errorMessage: String
  createdAt: String!
  updatedAt: String!
}

type Query {
  jobs: [Job!]!
}
```

### Ý nghĩa ký hiệu trong SDL

- **Dấu `!` (non-null)**: Trường luôn có giá trị hợp lệ và không bao giờ trả về `null` (ví dụ `id: ID!`, `status: String!`).
- **`[Job!]!`**: Danh sách `jobs` luôn là một mảng không `null` (trả về `[]` nếu chưa có job nào) và mỗi phần tử `Job` trong mảng đều không `null`.
- **`resultPath` và `errorMessage` không có `!`**: Hai trường này cho phép `null`, vì `resultPath` chỉ có giá trị khi job đạt `Completed` và `errorMessage` chỉ có khi job ở trạng thái `Failed`.
- **`fileName`**: Được ghép từ danh sách tệp (`files`) theo `fileId`, giúp Client lấy tên tệp trong cùng một truy vấn mà không cần gọi thêm endpoint REST khác.
- **`createdAt` và `updatedAt`**: Trả về chuỗi thời gian chuẩn ISO 8601 (`ToString("O")`).

---

## 2. Hai truy vấn mẫu theo màn hình sử dụng

### 2.1. Danh sách gọn (`id`, `status`)
Phù hợp cho danh sách rút gọn hoặc kiểm tra nhanh trạng thái các job:

```graphql
query {
  jobs {
    id
    status
  }
}
```

### 2.2. Bảng theo dõi job (`id`, `fileName`, `processingType`, `status`, `createdAt`)
Phù hợp cho màn hình bảng tổng hợp hiển thị đầy đủ thông tin nghiệp vụ cần thiết chỉ với một request duy nhất:

```graphql
query {
  jobs {
    id
    fileName
    processingType
    status
    createdAt
  }
}
```

---

## 3. Giới hạn hiện tại của bộ thực thi (`JobGraphqlExecutor`)

- **Chỉ hỗ trợ đọc danh sách `jobs`**: Truy vấn bắt buộc phải có dạng `query { jobs { <các trường> } }`.
- **So sánh phân biệt hoa thường**: Tên trường phải khớp chính xác các trường trong `SupportedJobFields` (`id`, `fileId`, `fileName`, `processingType`, `status`, `resultPath`, `errorMessage`, `createdAt`, `updatedAt`).
- **Không hỗ trợ**: Mutation, Subscription, tham số truy vấn (lọc/phân trang), trường lồng nhau, DataLoader, hay introspection (`__schema`, `__type`).
- **Xử lý lỗi (`400 Bad Request`)**:
  - Truy vấn rỗng hoặc chỉ chứa khoảng trắng -> `errors: ["Truy van GraphQL khong duoc rong."]`.
  - Truy vấn không khớp cấu trúc -> `errors: ["Truy van can co dang: query { jobs { id status } }."]`.
  - Có trường ngoài danh sách hỗ trợ -> `errors: ["Truong khong ho tro: <tên trường>."]`.
- **Ghi chú kỹ thuật**: Hiện dùng bộ thực thi tối giản bằng biểu thức chính quy trên dữ liệu lưu tạm trong bộ nhớ (`List<T>`); không dùng cho sản xuất và có thể thay thế bằng thư viện GraphQL đầy đủ mà không đổi hợp đồng endpoint.

---

## 4. Khi nào dùng REST, khi nào dùng GraphQL trong dự án

| Nhu cầu tương tác | Kênh sử dụng | Endpoint / Cách dùng | Lý do lựa chọn |
|---|---|---|---|
| Đăng ký tệp mới | **REST** | `POST /files` | Thao tác ghi tài nguyên, trả về `201 Created` kèm header `Location` và `ApiError` rõ ràng. |
| Tạo job xử lý mới | **REST** | `POST /jobs` | Thao tác ghi tài nguyên, kiểm tra hợp lệ `FileId` / `ProcessingType` và kích hoạt xử lý bất đồng bộ. |
| Tra cứu chi tiết 1 job | **REST** | `GET /jobs/{jobId}` | Truy xuất một tài nguyên định danh theo `Guid` (`404 JOB_NOT_FOUND` nếu không có). |
| Lấy kết quả xử lý của tệp | **REST** | `GET /files/{fileId}/result` | Kiểm tra điều kiện hoàn tất (`404 RESULT_NOT_READY`) và trả về đường dẫn kết quả. |
| Đọc bảng tổng hợp job (chọn đúng trường cần hiển thị) | **GraphQL** | `POST /graphql` | Chỉ lấy các trường màn hình cần (như `fileName` ghép sẵn), tránh dư thừa dữ liệu hoặc gọi nhiều request REST. |
| Nhận trạng thái thay đổi tức thì | **SignalR** | Hub `/hubs/jobs` | Server chủ động đẩy `JobStatusChanged` khi job đổi trạng thái, thay cho polling. |
