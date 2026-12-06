---
name: de05-graphql-client-queries
description: Thêm vào Console Client của Đề tài 05 bước gửi các truy vấn GraphQL tới POST /graphql với các tập trường khác nhau và in kết quả. Dùng sau khi API đã có endpoint /graphql.
---

# Client gửi truy vấn GraphQL - Đề tài 05

## Use this skill when
- Đã có `POST /graphql` trên File API và cần minh họa Client chọn trường theo màn hình.

## Do not use this skill when
- Cần thay luồng REST/SignalR hiện có của Client (giữ nguyên, chỉ thêm bước mới).

## Instructions
1. Thêm bước mới ở **cuối** luồng Client hiện có (sau khi đã tạo job bằng REST để có dữ liệu).
2. Viết hàm `SendGraphqlQueryAsync(HttpClient http, string title, string query)`: in tiêu đề, in truy vấn, `POST /graphql` với `GraphqlRequest(query)`, đọc `GraphqlResponse`; nếu không thành công in `Loi {mã}: {errors}` rồi return; nếu thành công in `Data` dạng JSON thụt lề (`JsonSerializer` với `WriteIndented = true`).
3. Gửi lần lượt ba truy vấn (dùng chuỗi nhiều dòng `"""`):
   - "Truy van gon cho danh sach job": `query { jobs { id status } }`
   - "Truy van cho bang theo doi job": `query { jobs { id fileName processingType status createdAt } }`
   - "Truy van loi co chu dich": một truy vấn có trường không hỗ trợ (ví dụ `owner`) để quan sát `400` và nội dung lỗi.
4. Khai báo trong Client: `record GraphqlRequest(string Query)` và `record GraphqlResponse(JsonElement? Data, string[]? Errors)`.
5. Dùng lại `HttpClient` hiện có; không thêm thư viện GraphQL phía client.

## Kiểm tra
- Phản hồi truy vấn 1 chỉ có `id` và `status`; truy vấn 2 có thêm `fileName`, `processingType`, `createdAt`; truy vấn 3 in lỗi 400.
