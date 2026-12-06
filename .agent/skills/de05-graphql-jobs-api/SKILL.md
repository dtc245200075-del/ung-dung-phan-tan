---
name: de05-graphql-jobs-api
description: Thêm endpoint POST /graphql chỉ đọc cho File API của Đề tài 05, cho phép Client chọn trường của job (id, status, fileName...). Dùng sau khi REST (và SignalR nếu có) đã chạy ổn; REST vẫn là kênh chính.
---

# GraphQL chỉ đọc cho job - Đề tài 05

## Use this skill when
- Muốn một màn hình tổng hợp (ví dụ bảng theo dõi job) lấy đúng các trường cần dùng qua một endpoint duy nhất, bên cạnh REST.

## Do not use this skill when
- Cần thay thế hoặc sửa các endpoint REST của đề (5 endpoint giữ nguyên).
- Cần tạo/sửa dữ liệu qua GraphQL (không có mutation), subscription, tham số truy vấn, trường lồng nhau, DataLoader, xác thực.

## Nguyên tắc thiết kế
- Một endpoint duy nhất `POST /graphql`, body JSON `GraphqlRequest(string Query)`.
- Server kiểm soát hợp đồng dữ liệu: client chỉ được chọn trong danh sách trường được hỗ trợ; không cho đọc tùy ý dữ liệu trong bộ nhớ.
- GraphQL chỉ dùng để đọc. Tạo file, tạo job, tải kết quả vẫn qua REST.

## Hợp đồng
- Truy vấn duy nhất được hỗ trợ: `query { jobs { <trường...> } }`.
- Trường được hỗ trợ (`SupportedJobFields`): `id`, `fileId`, `fileName`, `processingType`, `status`, `resultPath`, `errorMessage`, `createdAt`, `updatedAt`.
- `fileName` lấy từ danh sách file theo `FileId` (cho phép Client lấy tên tệp mà không phải gọi thêm endpoint).
- Thời gian trả về dạng chuỗi ISO 8601 (`ToString("O")`).
- Phản hồi: `GraphqlResponse(Dictionary<string, object?>? Data, string[]? Errors)`.
  - Hợp lệ: `200 OK` + `{ "data": { "jobs": [ ... ] } }`; mỗi job chỉ chứa các khóa đã được yêu cầu, theo thứ tự yêu cầu.
  - Truy vấn rỗng, sai dạng hoặc có trường không hỗ trợ: `400 BadRequest` + mảng `errors`.

## Instructions
1. Tạo một file `JobGraphqlExecutor.cs` trong project API, chứa `sealed class JobGraphqlExecutor` và `GraphqlResponse`. Đây là bộ thực thi tối giản dùng biểu thức chính quy, chỉ đủ cho hợp đồng trên; ghi comment đầu class: không dùng cho sản xuất, một thư viện GraphQL thật (lược đồ có kiểu, bộ phân giải, kiểm tra truy vấn, giới hạn độ sâu và độ phức tạp) sẽ thay thế lớp này; giữ nó tách biệt để thay được.
2. `Execute(string? query)`:
   - rỗng hoặc chỉ khoảng trắng: lỗi "Truy van GraphQL khong duoc rong.";
   - chuẩn hóa khoảng trắng, dùng regex lấy danh sách trường trong `jobs { ... }`; không khớp: lỗi "Truy van can co dang: query { jobs { id status } }.";
   - so sánh với `SupportedJobFields` (so sánh phân biệt hoa thường); có trường lạ: lỗi "Truong khong ho tro: a, b.";
   - tạo từng job chỉ với các trường được yêu cầu (`switch` theo tên trường).
3. Đồng bộ: executor nhận danh sách `jobs`, `files` và đối tượng `lock` đang dùng chung. Sao chép (snapshot) cả hai danh sách trong `lock`, sau đó mới xử lý bên ngoài `lock`. Nếu thao tác thêm vào danh sách `files` ở `POST /files` chưa nằm trong `lock`, bọc nó vào cùng `lock` (thay đổi tối thiểu để tránh đọc lúc đang ghi).
4. Endpoint: `app.MapPost("/graphql", (GraphqlRequest request) => { var response = executor.Execute(request.Query); return response.HasErrors ? Results.BadRequest(response) : Results.Ok(response); });` Executor tạo một lần khi khởi động.
5. Không đổi hợp đồng REST hiện có, không đổi hub SignalR.

## Kiểm tra
- `dotnet build` thành công.
- Gọi `POST /graphql` với `query { jobs { id status } }` trả 200 và mỗi job chỉ có `id`, `status`.
- Gọi với trường lạ (ví dụ `owner`) trả 400 kèm `errors`.
