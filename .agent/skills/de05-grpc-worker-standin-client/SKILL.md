---
name: de05-grpc-worker-standin-client
description: Thêm phía máy khách gRPC vào Console Client của Đề tài 05 để giả lập Worker báo trạng thái job qua gRPC, kèm deadline, hủy yêu cầu và kiểm tra mã lỗi RpcException. Dùng sau khi File API đã có JobStatusService.
---

# gRPC client giả lập Worker - Đề tài 05

## Use this skill when
- File API đã có `JobStatusService` và cần chứng minh luồng: REST tạo job -> gRPC báo trạng thái -> SignalR đẩy về Client -> REST đọc lại.

## Do not use this skill when
- Cần tạo project Worker thật hay consumer RabbitMQ (phần khác). Skill này chỉ đặt mã gọi gRPC vào Client như bản giả lập tạm.

## Instructions
1. Client dùng chung đúng một hợp đồng với server, không sao chép và không tạo project Shared: `<Protobuf Include="..\FileProcessing.Api\Protos\jobstatus.proto" GrpcServices="Client" Link="Protos\jobstatus.proto" />`. Cài `Grpc.Net.Client`, `Google.Protobuf`, `Grpc.Tools`.
2. Địa chỉ: REST/SignalR lấy từ `args[0]` (mặc định `http://localhost:5000`); gRPC lấy từ `args[1]` (mặc định `http://localhost:5001`). Không ghi cứng ở nơi khác.
3. Tạo `GrpcChannel.ForAddress(grpcAddress)` và `new JobStatusService.JobStatusServiceClient(channel)`, dùng trong phạm vi `using`.
4. Viết hàm riêng `StandInWorkerReportAsync(client, jobId, cancellationToken)` (comment: giả lập tạm; khi có Worker thật, mã này chuyển sang Worker): gọi `UpdateJobStatusAsync` với `Processing`, chờ 1 giây, rồi `Completed` với `ResultPath = $"simulated/{jobId}"`. Mọi lời gọi có `deadline: DateTime.UtcNow.AddSeconds(5)` và truyền `cancellationToken`.
5. Chèn vào luồng hiện có ngay sau `WatchJob` và trước bước chờ thông báo SignalR; các bước REST, SignalR, GraphQL còn lại giữ nguyên.
6. Bọc lời gọi gRPC trong `try/catch (RpcException ex)` và in `ex.StatusCode` cùng `ex.Status.Detail`.
7. Thêm bước quan sát lỗi có chủ đích, mỗi trường hợp in mã trạng thái kỳ vọng:
   - job không tồn tại (Guid ngẫu nhiên): `NotFound`;
   - `status` không hợp lệ hoặc chuyển ngược (ví dụ `Completed -> Processing` trên job vừa xong): `InvalidArgument`;
   - `deadline: DateTime.UtcNow.AddMilliseconds(-1)`: `DeadlineExceeded`;
   - `CancellationTokenSource` đã `Cancel()` trước khi gọi: `Cancelled`.
8. Không thêm streaming, thủ tục RPC khác, retry hay thư viện khác.

## Kiểm tra
- `dotnet build` cả solution thành công.
- Output Client: trạng thái REST ban đầu `Pending`, hai thông báo SignalR `Processing` rồi `Completed`, trạng thái đọc lại bằng REST là `Completed`, và bốn mã lỗi gRPC như trên.
