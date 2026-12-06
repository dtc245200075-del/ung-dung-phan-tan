---
name: de05-report-signalr-section
description: Viết mục báo cáo Đề tài 05 về giao tiếp thời gian thực bằng SignalR (Chương 3) - cơ chế, thiết kế hub và nhóm, so sánh với polling, kết quả và hạn chế. Dùng sau khi có output chạy thật.
---

# Soạn nội dung báo cáo phần SignalR - Đề tài 05

## Use this skill when
- Cần viết nội dung báo cáo cho phần SignalR (phần mở rộng, không bắt buộc).

## Nguyên tắc
- Tiếng Việt, văn phong báo cáo kỹ thuật, bám đúng code trong repo; chỗ cần ảnh để `[Ảnh chụp: ...]`; không bịa output.
- Ghi rõ đây là nội dung mở rộng; hệ thống chỉ dùng REST vẫn đủ chức năng chính.

## Instructions
Đầu ra là `docs/bao-cao-phan-signalr.md`, gồm:
1. **Cơ chế giao tiếp phân tán**: SignalR là cơ chế đẩy dữ liệu từ API về Client, đứng cạnh REST đồng bộ. So sánh với thăm dò định kỳ (số yêu cầu qua mạng, độ trễ).
2. **Thiết kế thành phần**: `JobHub.WatchJob`, nhóm `job:{id}` (chỉ client theo dõi job đó nhận thông báo), `IHubContext` (phát thông điệp từ ngoài hub), thông điệp `JobStatusMessage`; sơ đồ trình tự: mở kết nối -> REST tạo job -> WatchJob -> đẩy Processing -> đẩy Completed -> đọc lại bằng REST.
3. **Kết quả**: output Client thật (dán nguyên văn từ lần chạy).
4. **Đánh giá và hạn chế**: trạng thái đang được mô phỏng bằng `Task.Delay`; khi có Worker và RabbitMQ thì nguồn trạng thái đổi nhưng kênh SignalR giữ nguyên. `WithAutomaticReconnect` chưa đảm bảo nhận đủ thông báo (chạy Client khi API chưa chạy để quan sát), nên cần đọc lại trạng thái bằng REST.
