# Đề tài 05: Hệ thống xử lý tệp bất đồng bộ

Hệ thống minh họa kiến trúc ứng dụng phân tán sử dụng **.NET 10**, kết hợp đa giao thức (**REST**, **SignalR**, **GraphQL**, **gRPC**), hàng đợi thông điệp **RabbitMQ**, lưu trữ **SQLite** và triển khai qua **Docker Compose**.

---

## 1. Kiến trúc hệ thống

```text
                       REST / SignalR / GraphQL (5000)
  +--------+       <------------------------------------>       +--------------------+
  | Client |                                                    | FileProcessing.Api |
  +--------+                                                    +--------------------+
                                                                    |            ^
                             Publish job (RabbitMQ: 5672)           |            | gRPC UpdateJobStatus
                             Queue: file.processing.jobs            v            | (HTTP/2: 5001)
  +--------+       +----------------------------------->    +----------+    +---------------------+
  | SQLite | <---- | Shared Volumes (/data/db, /data/storage) | RabbitMQ | -> | FileProcessing.Worker|
  +--------+       +----------------------------------->    +----------+    +---------------------+
                                                                                 |
                                                                                 v
                                                                           File Storage
```

### Luồng xử lý chính
1. **Đăng ký & tạo job (REST)**: Client gửi `POST /files` để đăng ký metadata tệp và `POST /jobs` để tạo job trạng thái `Pending` vào **SQLite**.
2. **Đẩy hàng đợi (RabbitMQ)**: `FileProcessing.Api` đẩy thông điệp `JobQueueMessage` vào queue bền vững `file.processing.jobs`.
3. **Xử lý bất đồng bộ (Worker)**: `FileProcessing.Worker` nhận thông điệp từ RabbitMQ (`BasicQos` prefetch = 1, ack/nack thủ công), thực hiện mô phỏng `Convert` / `Thumbnail` / `Compress` và ghi tệp kết quả vào thư mục `Storage:OutputPath`.
4. **Cập nhật trạng thái (gRPC -> SQLite & SignalR)**: Worker báo trạng thái (`Processing` -> `Completed` hoặc `Failed`) về API qua **gRPC** (`JobStatusService`); API cập nhật **SQLite** và phát thông báo thời gian thực `JobStatusChanged` qua **SignalR** tới các client đang theo dõi.
5. **Truy vấn tổng hợp (GraphQL)**: Client có thể đọc danh sách job theo đúng các trường cần hiển thị qua `POST /graphql`.

---

## 2. Cấu trúc thư mục chính

```text
.
├── FileProcessing.slnx
├── docker-compose.yml              # Khởi chạy rabbitmq, api, worker qua Docker network
├── .dockerignore
├── docs/
│   ├── api-contract.md             # Hợp đồng RESTful API
│   └── graphql-schema.md           # Lược đồ SDL và truy vấn mẫu GraphQL
└── src/
    ├── FileProcessing.Api/         # Minimal API (REST, SignalR, GraphQL, gRPC Server, EF Core SQLite)
    │   ├── Data/                   # AppDbContext, FileRecord, ProcessingJob
    │   ├── Protos/jobstatus.proto  # Hợp đồng gRPC nội bộ
    │   ├── Services/               # JobStatusGrpcService, RabbitMqJobPublisher
    │   ├── JobGraphqlExecutor.cs
    │   ├── appsettings.json
    │   ├── Dockerfile
    │   └── Program.cs
    ├── FileProcessing.Worker/      # BackgroundService tiêu thụ RabbitMQ & báo gRPC
    │   ├── FileProcessorService.cs # Xử lý tệp (Convert, Thumbnail, Compress)
    │   ├── Worker.cs
    │   ├── appsettings.json
    │   ├── Dockerfile
    │   └── Program.cs
    └── FileProcessing.Client/      # Console Client minh họa REST, SignalR, GraphQL, gRPC
        └── Program.cs
```

---

## 3. Danh sách Endpoint & Cổng mặc định

### Cổng mặc định
| Thành phần | Cổng | Giao thức / Mục đích |
|---|---|---|
| `FileProcessing.Api` | `5000` | HTTP/1.1 — REST, SignalR Hub, GraphQL |
| `FileProcessing.Api` | `5001` | HTTP/2 — gRPC (`JobStatusService`) |
| `RabbitMQ` | `5672` | AMQP — Trao đổi message giữa API và Worker |
| `RabbitMQ` | `15672` | HTTP — RabbitMQ Management UI (Docker: `fileproc` / `fileproc123`) |

### 5 API REST tối thiểu
| Phương thức | Endpoint | Chức năng |
|---|---|---|
| `POST` | `/files` | Đăng ký thông tin tệp cần xử lý (`201 Created` / `400 INVALID_FILE`) |
| `POST` | `/jobs` | Tạo job trạng thái `Pending` và đẩy vào RabbitMQ (`201 Created` / `400` / `404` / `503`) |
| `GET` | `/jobs/{jobId:guid}` | Tra cứu chi tiết trạng thái một job (`200 OK` / `404 JOB_NOT_FOUND`) |
| `GET` | `/jobs` | Lấy toàn bộ danh sách job (`200 OK`) |
| `GET` | `/files/{fileId:guid}/result` | Lấy kết quả job `Completed` mới nhất của tệp (`200 OK` / `404`) |

### Các kênh & Endpoint bổ sung
| Kênh | Địa chỉ / Hợp đồng | Chức năng |
|---|---|---|
| Kiểm tra dịch vụ | `GET /` | Trả trạng thái dịch vụ cùng đường dẫn `/graphql` và gRPC |
| SignalR Hub | `/hubs/jobs` | Phương thức `WatchJob(jobId)`; đẩy sự kiện `JobStatusChanged` theo nhóm `job:{id}` |
| GraphQL (chỉ đọc) | `POST /graphql` | Truy vấn `query { jobs { ... } }` chọn các trường cần dùng (chi tiết trong `docs/graphql-schema.md`) |
| gRPC Server | `JobStatusService.UpdateJobStatus` | Nhận báo cáo `Processing` / `Completed` / `Failed` từ Worker qua HTTP/2 (cổng `5001`) |

---

## 4. Hướng dẫn cài đặt, build và chạy hệ thống

### Yêu cầu môi trường
- [.NET 10 SDK](https://dotnet.microsoft.com/) (để build giải pháp hoặc chạy Console Client)
- [Docker & Docker Compose](https://www.docker.com/) (để chạy toàn bộ hệ thống gồm RabbitMQ, API, Worker)

### Build toàn bộ solution
```powershell
dotnet build FileProcessing.slnx
```

### Chạy toàn bộ hệ thống bằng Docker Compose
```powershell
docker compose up --build
```
- API REST/SignalR/GraphQL sẵn sàng tại: `http://localhost:5000`
- API gRPC sẵn sàng tại: `http://localhost:5001`
- RabbitMQ Management UI: `http://localhost:15672` (tài khoản mặc định trong `docker-compose.yml`: `fileproc` / `fileproc123`)

Dừng hệ thống:
```powershell
docker compose down
```

### Kiểm tra nhanh API & chạy Console Client
Kiểm tra dịch vụ API đang hoạt động:
```powershell
Invoke-RestMethod -Uri http://localhost:5000/
```

Chạy Console Client:
```powershell
dotnet run --project src/FileProcessing.Client -- http://localhost:5000 http://localhost:5001
```
