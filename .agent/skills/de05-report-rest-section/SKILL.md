---
name: de05-report-rest-section
description: Viết các mục trong quyển báo cáo Đề tài 05 liên quan đến RESTful API (hợp đồng API, thiết kế File API và Client, giao tiếp đồng bộ so với bất đồng bộ, kết quả). Dùng khi cần soạn nội dung báo cáo phần REST.
---

# Soạn nội dung báo cáo phần RESTful API - Đề tài 05

## Use this skill when
- Cần viết hoặc chỉnh nội dung báo cáo cho phần File API và Client (kiến thức Chương 2).

## Do not use this skill when
- Viết phần RabbitMQ, Worker, Docker của báo cáo (phần khác).

## Nguyên tắc
- Viết tiếng Việt, văn phong báo cáo kỹ thuật, bám đúng code và `docs/api-contract.md` trong repo; không mô tả chức năng chưa có.
- Không bịa kết quả chạy hay ảnh chụp: chỗ cần ảnh để placeholder dạng `[Ảnh chụp: ...]` và nhờ người dùng bổ sung.

## Instructions
Soạn lần lượt các mục sau (đầu ra là file Markdown, ví dụ `docs/bao-cao-phan-rest.md`):

1. **Phân tích yêu cầu và thiết kế**: bảng hợp đồng API (phương thức, URI, request/response DTO, mã thành công, mã lỗi); giải thích vì sao URI là danh từ (`files`, `jobs`), vì sao dùng `GET` cho tra cứu và `POST` cho tạo.
2. **Thiết kế thành phần**:
   - File API: chia endpoint, DTO tách khỏi entity, validate đầu vào, lưu trạng thái ở Database (stateless).
   - Client: luồng gọi API, kiểm tra mã trạng thái, xử lý `ApiError`, polling.
   - Giải thích `POST /jobs` trả `202 Accepted` (xử lý bất đồng bộ) khác với `201 Created` trong ví dụ giáo trình (xử lý đồng bộ).
3. **Cơ chế giao tiếp phân tán**: Client ↔ File API dùng REST đồng bộ (yêu cầu-phản hồi); File API → Worker dùng RabbitMQ bất đồng bộ. Nêu lý do chọn từng cơ chế. Có thể kèm sơ đồ bằng Mermaid.
4. **Triển khai**: lệnh `dotnet build/run`, cách truyền địa chỉ API (`args[0]` hoặc `API_BASE_URL`), cấu hình qua biến môi trường.
5. **Kết quả và đánh giá**: bảng các tình huống đã thử (thành công, 400, 404, 409) với output thực tế lấy từ lần chạy; nhận xét hạn chế (ví dụ: dùng polling thay vì thông báo thời gian thực) và hướng mở rộng.
6. Nhận xét nên có: tuyến cha-con `POST /files/{fileId}/jobs` đúng tinh thần RESTful hơn, nhưng đề cố định `POST /jobs` nên được giữ nguyên.
