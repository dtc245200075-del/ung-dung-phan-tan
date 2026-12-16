---
name: de05-grpc-job-status-server
description: Thêm dịch vụ gRPC JobStatusService vào File API của Đề tài 05 để thành phần xử lý (Worker) báo trạng thái job về API, kèm hợp đồng .proto, cấu hình Kestrel HTTP/2 và mã lỗi chuẩn. Dùng sau khi REST và SignalR đã chạy.
---

# gRPC server nhận trạng thái job - Đề tài 05

## Use this skill when
- Cần một kênh nội bộ có hợp đồng chặt chẽ để thành phần xử lý báo trạng thái job (`Processing`, `Completed`, `Failed`) về File API; API cập nhật dữ liệu rồi đẩy thông báo SignalR.

## Do not use this skill when
- Cần RabbitMQ, project Worker thật, streaming RPC, thủ tục RPC khác, TLS, xác thực, interceptor, retry, Docker, database, logging.

## Hợp đồng `src/FileProcessing.Api/Protos/jobstatus.proto`
```proto
syntax = "proto3";
option csharp_namespace = "FileProcessing.Rpc";
package fileprocessing.jobstatus;

service JobStatusService {
  rpc UpdateJobStatus (UpdateJobStatusRequest) returns (UpdateJobStatusReply);
}
message UpdateJobStatusRequest {
  string job_id = 1;
  string status = 2;        // Processing | Completed | Failed
  string result_path = 3;   // bắt buộc khi Completed
  string error_message = 4; // bắt buộc khi Failed
}
message UpdateJobStatusReply {
  string job_id = 1;
  string status = 2;
  string updated_at = 3;    // ISO 8601
}
```
Số thứ tự trường là định danh nhị phân: không đổi sau khi đã dùng.

## Instructions
1. Cài gói `Grpc.AspNetCore` (bản mới nhất tương thích .NET 10). Trong `.csproj`: `<Protobuf Include="Protos\jobstatus.proto" GrpcServices="Server" />`.
2. `Program.cs`: `builder.Services.AddGrpc();` và `app.MapGrpcService<JobStatusGrpcService>();`.
3. Kestrel cần hai cổng vì HTTP/2 không thương lượng được trên kết nối không TLS: `builder.WebHost.ConfigureKestrel(o => { o.ListenAnyIP(5000, l => l.Protocols = HttpProtocols.Http1); o.ListenAnyIP(5001, l => l.Protocols = HttpProtocols.Http2); });` Cổng 5000 cho REST, SignalR, GraphQL; cổng 5001 chỉ cho gRPC. Ghi comment: cổng ghi cứng chỉ để chạy cục bộ. Không dùng `--urls` khi chạy.
4. Chuyển khai báo danh sách `jobs` và đối tượng `lock` lên trước `builder.Build()`, gói trong một `sealed class JobStore` (jobs, lock) đăng ký singleton để cả endpoint lẫn gRPC service dùng chung.
5. `Services/JobStatusGrpcService.cs`: lớp kế thừa `JobStatusService.JobStatusServiceBase`, ghi đè `UpdateJobStatus`, nhận `JobStore` và `IHubContext<JobHub>` qua constructor. Tái dùng hàm cập nhật trạng thái đã có (mở rộng để nhận `resultPath`, `errorMessage` và kiểm tra chuyển trạng thái trong `lock`) rồi gửi `JobStatusChanged` qua SignalR như cũ.
6. Mã lỗi, ném bằng `RpcException(new Status(StatusCode.X, "mô tả"))`:
   - `job_id` không phải Guid, `status` ngoài tập cho phép, `Completed` thiếu `result_path`, `Failed` thiếu `error_message`, hoặc chuyển trạng thái không hợp lệ: `InvalidArgument`.
   - Không có job: `NotFound`.
   - Lỗi bất ngờ khi cập nhật: `Internal`.
   - Chuyển trạng thái hợp lệ chỉ gồm: `Pending -> Processing`, `Processing -> Completed`, `Processing -> Failed`.
7. Bỏ `SimulateProcessingAsync` và lời gọi nó ở `POST /jobs`: từ đây trạng thái do thành phần xử lý báo qua gRPC. `POST /jobs` vẫn trả `201 Created` với `Pending`. Giữ nguyên mọi hợp đồng REST, GraphQL và hub SignalR.
8. Thêm `grpcEndpoint` vào JSON của `GET /`.

## Kiểm tra
- `dotnet build` thành công (mã sinh tự động từ `.proto` được tạo khi biên dịch).
- API khởi động nghe cả hai cổng 5000 và 5001; REST và SignalR vẫn hoạt động.
