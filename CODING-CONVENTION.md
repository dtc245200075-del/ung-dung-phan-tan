# Coding Convention - Đề tài 05: Hệ thống xử lý tệp bất đồng bộ

> Học phần: **Phát triển ứng dụng phân tán**
> Tài liệu tổng hợp từ `HUONG-DAN-CHUNG.md` và `05-he-thong-xu-ly-tep-bat-dong-bo.md`.
> Quy ước: mục đánh dấu **[Bắt buộc]** xuất phát trực tiếp từ yêu cầu của đề; mục đánh dấu **[Khuyến nghị]** là quy ước bổ sung để code nhất quán; mục **[Mở rộng]** là phần không bắt buộc.

---

## 1. Công nghệ và nền tảng

| Hạng mục | Quy định | Mức độ |
|---|---|---|
| Ngôn ngữ | C# | Bắt buộc |
| Nền tảng | .NET 10 | Bắt buộc |
| API | ASP.NET Core Minimal API | Bắt buộc |
| Message broker | RabbitMQ | Bắt buộc |
| Client | Console App hoặc Web App | Bắt buộc |
| Cơ sở dữ liệu | Tự chọn, phù hợp bài toán (ví dụ PostgreSQL, SQL Server, SQLite) | Bắt buộc phải chọn và giải thích trong báo cáo |
| Quản lý mã nguồn | Git, đẩy lên GitHub | Bắt buộc |
| Đóng gói | Docker, Docker Compose | Bắt buộc |

---

## 2. Kiến trúc và cấu trúc solution

Kiến trúc tối thiểu:

```text
Client -> File API -> RabbitMQ -> Processing Worker -> File Storage
             |                         |
             +------> Database <-------+
```

### 2.1. Nguyên tắc [Bắt buộc]

- Các service được tổ chức và **chạy độc lập** (File API và Processing Worker là hai process/container riêng).
- API chỉ **tiếp nhận yêu cầu và đưa job vào hàng đợi**, không xử lý tệp trực tiếp trong request.
- Worker nhận job từ RabbitMQ, xử lý ở nền và cập nhật trạng thái vào Database.
- Các container giao tiếp với nhau qua **Docker network và service name**, không dùng `localhost` giữa các container.

### 2.2. Cấu trúc thư mục đề xuất [Khuyến nghị]

```text
/
├── src/
│   ├── FileProcessing.Api/          # Minimal API
│   │   ├── Endpoints/
│   │   ├── Contracts/               # Request/Response DTO
│   │   ├── Dockerfile
│   │   └── Program.cs
│   ├── FileProcessing.Worker/       # Processing Worker (Background service)
│   │   ├── Consumers/
│   │   ├── Processors/              # Convert / Thumbnail / Compress
│   │   ├── Dockerfile
│   │   └── Program.cs
│   ├── FileProcessing.Shared/       # Message contract, enum, model dùng chung
│   └── FileProcessing.Client/       # Console App hoặc Web App
├── tests/
├── docker-compose.yml
├── .env.example
├── .gitignore
└── README.md
```

- Mỗi service .NET có **Dockerfile riêng** đặt trong thư mục project của service đó **[Bắt buộc]**.
- Code dùng chung giữa API và Worker (message contract, enum trạng thái) đặt trong project `Shared`; không copy-paste giữa hai service **[Khuyến nghị]**.

---

## 3. Quy ước đặt tên C#

| Đối tượng | Quy ước | Ví dụ |
|---|---|---|
| Namespace, class, record, struct, enum, method, property | `PascalCase` | `JobService`, `CreateJobAsync`, `JobStatus` |
| Interface | `I` + `PascalCase` | `IJobRepository`, `IFileStorage` |
| Biến cục bộ, tham số | `camelCase` | `jobId`, `fileName` |
| Field private | `_camelCase` | `_logger`, `_channel` |
| Hằng số | `PascalCase` | `DefaultQueueName` |
| Phương thức async | Hậu tố `Async` | `PublishJobAsync` |
| File | Trùng tên type chính, một type chính mỗi file | `JobStatus.cs` |
| Project/Namespace | `FileProcessing.<Thành phần>` | `FileProcessing.Worker` |

- Tên phải rõ nghĩa, viết bằng **tiếng Anh**, không viết tắt khó hiểu (`jobRepo` chấp nhận được, `jr` thì không) **[Khuyến nghị]**.
- Bật `<Nullable>enable</Nullable>` và `<ImplicitUsings>enable</ImplicitUsings>` trong `.csproj`; xử lý cảnh báo nullable, không tắt bằng `!` bừa bãi **[Khuyến nghị]**.

---

## 4. Quy ước định dạng code

- Thụt lề **4 dấu cách**, không dùng tab.
- Dấu ngoặc nhọn `{` xuống dòng riêng (Allman style).
- Dùng **file-scoped namespace**: `namespace FileProcessing.Api;`
- Mỗi dòng một câu lệnh; một dòng không quá khoảng 120 ký tự.
- Sắp xếp `using` theo thứ tự: `System.*` trước, sau đó các thư viện bên thứ ba, cuối cùng là namespace của dự án; xóa `using` thừa.
- Dùng `var` khi kiểu hiển nhiên từ vế phải; ghi kiểu tường minh khi không rõ ràng.
- Thêm file `.editorconfig` vào repository để mọi thành viên dùng chung quy tắc format **[Khuyến nghị]**.

---

## 5. Quy ước thiết kế API (Minimal API)

### 5.1. Endpoint tối thiểu [Bắt buộc]

```text
POST /files               # Gửi tệp hoặc đăng ký tệp cần xử lý
POST /jobs                # Tạo job xử lý
GET  /jobs/{id}           # Tra cứu trạng thái một job
GET  /jobs                # Danh sách job
GET  /files/{id}/result   # Tải / truy cập kết quả đã xử lý
```

### 5.2. Quy ước chung [Khuyến nghị]

- Tách endpoint ra khỏi `Program.cs` bằng extension method hoặc `MapGroup`, ví dụ `app.MapJobEndpoints();`.
- Dùng **DTO** (`record`) riêng cho request/response; không trả trực tiếp entity của database.
- Dùng mã HTTP đúng ngữ nghĩa:
  - `201 Created` khi tạo file/job thành công (kèm `Location` hoặc id).
  - `202 Accepted` có thể dùng khi job được nhận và sẽ xử lý bất đồng bộ.
  - `200 OK` khi truy vấn thành công.
  - `400 Bad Request` khi dữ liệu không hợp lệ.
  - `404 Not Found` khi không có file/job.
  - `409 Conflict` khi kết quả chưa sẵn sàng hoặc trạng thái không cho phép thao tác (tùy thiết kế).
- Lỗi trả về theo định dạng thống nhất (`ProblemDetails`).
- Validate đầu vào ở tầng API: kích thước tệp, định dạng tệp, loại xử lý hợp lệ.
- URL dùng chữ thường, danh từ số nhiều (`/files`, `/jobs`).

---

## 6. Mô hình dữ liệu và trạng thái job

Dữ liệu tối thiểu gồm: **thông tin tệp, loại xử lý, job, trạng thái, kết quả** **[Bắt buộc]**.

### 6.1. Trạng thái job [Bắt buộc]

```csharp
public enum JobStatus
{
    Pending,
    Processing,
    Completed,
    Failed
}
```

Luồng chuyển trạng thái hợp lệ:

```text
Pending -> Processing -> Completed
                    \-> Failed
```

- Job được tạo với trạng thái ban đầu `Pending`.
- Worker chuyển sang `Processing` khi bắt đầu xử lý, `Completed` khi thành công, `Failed` khi lỗi.
- Không cho phép chuyển trạng thái ngược hoặc nhảy bậc ngoài luồng trên.
- Lưu thêm thời gian tạo/cập nhật, thông báo lỗi (khi `Failed`) và đường dẫn/thông tin kết quả **[Khuyến nghị]**.

### 6.2. Thao tác xử lý [Bắt buộc chọn tối thiểu 1]

Worker thực hiện **một thao tác xử lý tệp cụ thể** (chuyển đổi định dạng, tạo thumbnail hoặc nén tệp). Mỗi thao tác nên là một class riêng cài đặt chung interface (ví dụ `IFileProcessor`) để dễ mở rộng **[Khuyến nghị]**.

### 6.3. Quy ước database [Khuyến nghị]

- Tên bảng/cột nhất quán một kiểu (ví dụ `snake_case` hoặc theo convention của EF Core).
- Dùng khóa chính kiểu `Guid` cho `File` và `Job`.
- Dùng migration (nếu dùng EF Core) và có cách khởi tạo schema tự động khi chạy `docker compose up`.
- Không lưu nội dung tệp lớn trực tiếp trong database; lưu tệp ở File Storage và chỉ lưu đường dẫn.

---

## 7. Quy ước RabbitMQ và xử lý bất đồng bộ

### 7.1. Quy tắc bắt buộc về luồng [Bắt buộc]

1. API tạo job với trạng thái `Pending`.
2. API đưa message vào RabbitMQ.
3. Worker nhận message và xử lý.
4. Worker cập nhật trạng thái và lưu kết quả.

### 7.2. Quy ước triển khai [Khuyến nghị]

- Tên exchange/queue/routing key đặt trong cấu hình hoặc hằng số tập trung, dạng chữ thường có dấu chấm, ví dụ `file.processing.jobs`.
- Message là **JSON**, chứa tối thiểu: `JobId`, `FileId`, `ProcessingType`; không nhúng nội dung tệp vào message.
- Khai báo queue và message **durable**, message **persistent** để không mất job khi broker khởi động lại.
- Dùng **manual acknowledgement**: chỉ `ack` sau khi xử lý và cập nhật trạng thái xong; `nack` khi lỗi.
- Cấu hình `prefetch` hợp lý để Worker không nhận quá nhiều job cùng lúc.
- Publish và consume dùng `async/await`; không chặn thread bằng `.Result`/`.Wait()`.
- Worker chạy dưới dạng `BackgroundService`/`IHostedService`.

### 7.3. Khả năng phục hồi [Bắt buộc]

Hệ thống phải tiếp tục hoạt động hoặc phục hồi hợp lý khi một thành phần tạm dừng:

- Có cơ chế **kết nối lại RabbitMQ** (retry khi khởi động và khi mất kết nối) ở cả API và Worker.
- Khi Worker tạm dừng, job vẫn nằm trong queue và được xử lý khi Worker chạy lại.
- Trong `docker-compose.yml` dùng `depends_on` kèm `healthcheck` và/hoặc `restart: unless-stopped` để các service chờ nhau hợp lý.
- Nếu publish thất bại sau khi đã tạo job, phải có cách xử lý nhất quán (ví dụ đánh dấu `Failed` hoặc thử lại), không để job `Pending` mãi mà không có message.

---

## 8. Cấu hình và biến môi trường [Bắt buộc]

Các cấu hình phụ thuộc môi trường **phải tách khỏi mã nguồn**, gồm: connection string, địa chỉ message broker, URL service, port.

- Đọc cấu hình qua `appsettings.json` + biến môi trường (`IConfiguration`, `IOptions<T>`); không hard-code giá trị trong code.
- Biến môi trường dùng dấu `__` để biểu diễn cấp lồng nhau, ví dụ `ConnectionStrings__Default`, `RabbitMq__Host`.
- Không commit thông tin nhạy cảm (mật khẩu, token) lên GitHub; cung cấp file `.env.example` làm mẫu và thêm `.env` vào `.gitignore`.
- Trong container, địa chỉ broker và database dùng **service name** (ví dụ `rabbitmq`, `db`), không dùng `localhost`.

Ví dụ biến môi trường:

```text
ConnectionStrings__Default=Host=db;Database=fileprocessing;Username=app;Password=changeme
RabbitMq__Host=rabbitmq
RabbitMq__Port=5672
Storage__RootPath=/data/files
```

---

## 9. Docker và Docker Compose [Bắt buộc]

- Mỗi service .NET có **Dockerfile riêng**; nên dùng multi-stage build (`sdk` để build, `aspnet`/`runtime` để chạy) **[Khuyến nghị]**.
- Có `docker-compose.yml` ở thư mục gốc, khởi chạy **toàn bộ hệ thống** bằng một lệnh `docker compose up --build`, gồm tối thiểu: File API, Processing Worker, RabbitMQ, Database (và Client nếu là Web App).
- Các service nằm chung một Docker network, gọi nhau bằng service name.
- File Storage dùng **volume** dùng chung (hoặc cơ chế tương đương) để API và Worker cùng truy cập được tệp.
- Cổng (port) và cấu hình truyền qua `environment`/`env_file`, không viết cứng trong image.
- Có `.dockerignore` để loại `bin/`, `obj/`, `.git/`.

---

## 10. Logging [Bắt buộc]

Hệ thống phải có logging đủ để **theo dõi luồng xử lý qua các thành phần chính**.

- Dùng `ILogger<T>` của .NET; không dùng `Console.WriteLine` cho log nghiệp vụ.
- Dùng **message template** thay vì nối chuỗi: `_logger.LogInformation("Job {JobId} chuyển sang {Status}", jobId, status);`
- Dùng đúng mức log: `Information` cho sự kiện chính, `Warning` cho tình huống bất thường có thể phục hồi, `Error` kèm exception cho lỗi, `Debug` cho chi tiết kỹ thuật.
- Các điểm cần log tối thiểu:
  - API: nhận yêu cầu tạo file/job, tạo job `Pending`, publish message thành công/thất bại.
  - Worker: nhận message, bắt đầu xử lý (`Processing`), hoàn thành (`Completed`), lỗi (`Failed`), `ack`/`nack`.
  - Kết nối RabbitMQ/Database: mất kết nối, kết nối lại.
- Mọi log liên quan job nên có `JobId` (và `FileId`) để lần theo luồng giữa API và Worker.
- Không log dữ liệu nhạy cảm (mật khẩu, connection string đầy đủ).

---

## 11. Xử lý lỗi

- Chỉ `catch` những exception có thể xử lý; luôn log exception kèm ngữ cảnh (`JobId`).
- Không "nuốt lỗi" (catch rỗng).
- Lỗi trong Worker phải được ghi nhận vào job (`Failed` + thông báo lỗi), không làm sập toàn bộ Worker vì một job lỗi.
- API không để lộ stack trace cho client; trả `ProblemDetails` rõ ràng.
- Dùng `CancellationToken` cho các thao tác async dài (xử lý tệp, truy vấn DB, consume message) **[Khuyến nghị]**.

---

## 12. Quản lý mã nguồn với Git [Bắt buộc]

- Toàn bộ mã nguồn upload lên **GitHub**, gồm project, file cấu hình, Dockerfile, `docker-compose.yml` và mọi thành phần cần để triển khai lại hệ thống.
- Repository phải có **lịch sử commit thể hiện quá trình thực hiện**: commit nhỏ, thường xuyên, không dồn một commit lớn vào cuối.
- Mã nguồn trên máy khi thi phải **trùng với phiên bản trên GitHub**.
- Thêm `.gitignore` chuẩn cho .NET (`bin/`, `obj/`, `.vs/`, `.env`...).

### 12.1. Quy ước commit message [Khuyến nghị]

Dùng định dạng `<type>: <mô tả ngắn>` (Conventional Commits):

| Type | Ý nghĩa |
|---|---|
| `feat` | Thêm chức năng mới |
| `fix` | Sửa lỗi |
| `docs` | Cập nhật tài liệu/README/báo cáo |
| `refactor` | Cấu trúc lại code, không đổi hành vi |
| `chore` | Cấu hình, Docker, build, phụ thuộc |
| `test` | Thêm/sửa kiểm thử |

Ví dụ:

```text
feat: thêm endpoint POST /jobs và publish message lên RabbitMQ
fix: cập nhật trạng thái Failed khi Worker xử lý lỗi
chore: thêm Dockerfile và docker-compose cho toàn bộ service
```

### 12.2. Quy ước nhánh [Khuyến nghị]

- `main`: bản ổn định, luôn chạy được bằng `docker compose up`.
- `feature/<tên-chức-năng>`: phát triển từng chức năng, merge vào `main` khi hoàn thành.

---

## 13. Tài liệu và sản phẩm nộp [Bắt buộc]

- **Quyển báo cáo**: bài toán, phân tích yêu cầu, kiến trúc, thiết kế các thành phần, cơ chế giao tiếp phân tán đã dùng, cách triển khai, kết quả, đánh giá. Sơ đồ kiến trúc và hình minh họa có thể đưa thẳng vào báo cáo.
- **`README.md`** gồm: giới thiệu hệ thống, sơ đồ kiến trúc, yêu cầu môi trường, hướng dẫn cài đặt - build - chạy (`docker compose up --build`), danh sách API, ví dụ gọi API.
- Khi thi: mang máy cá nhân đã cài sẵn môi trường, có khả năng **tự khởi chạy hệ thống, minh họa chức năng chính và giải thích cách các thành phần giao tiếp**.
- Comment trong code: chỉ giải thích **lý do** (why) cho đoạn khó hiểu; dùng XML doc (`///`) cho public API quan trọng **[Khuyến nghị]**.

---

## 14. Yêu cầu mở rộng [Mở rộng - không bắt buộc]

Chỉ thực hiện **sau khi** đã hoàn thành đầy đủ yêu cầu bắt buộc và hệ thống chạy đúng. Gợi ý phù hợp với đề tài:

- **Retry và dead-letter queue**: thử lại job lỗi, đẩy job lỗi nhiều lần vào DLQ.
- **Idempotent consumer**: Worker xử lý lặp lại cùng một message không gây kết quả sai/trùng.
- **Correlation ID**: gắn một mã xuyên suốt từ request API đến message và log của Worker.
- **Health check**: endpoint `/health` cho API và Worker, dùng trong `healthcheck` của Compose.
- **Structured logging**: log dạng JSON (ví dụ Serilog).
- **Authentication/authorization**: bảo vệ API, giới hạn truy cập file/job theo người dùng.
- **Service mở rộng**: subscriber thống kê, audit hoặc thông báo khi job hoàn thành.

---

## 15. Checklist trước khi nộp / thi

- [ ] Dự án dùng C#, .NET 10, Minimal API.
- [ ] Đủ 5 endpoint tối thiểu: `POST /files`, `POST /jobs`, `GET /jobs/{id}`, `GET /jobs`, `GET /files/{id}/result`.
- [ ] Job có đủ 4 trạng thái `Pending`, `Processing`, `Completed`, `Failed` và chuyển đúng luồng.
- [ ] API đưa job vào RabbitMQ; Worker xử lý ở nền, lưu kết quả và cập nhật trạng thái.
- [ ] Worker thực hiện ít nhất một thao tác xử lý tệp cụ thể.
- [ ] Mỗi service .NET có Dockerfile riêng; `docker-compose.yml` chạy được toàn bộ hệ thống.
- [ ] Các container giao tiếp qua Docker network và service name.
- [ ] Cấu hình (connection string, broker, URL, port) tách khỏi mã nguồn; không commit bí mật.
- [ ] Logging theo dõi được luồng API -> RabbitMQ -> Worker.
- [ ] Hệ thống phục hồi hợp lý khi RabbitMQ/Worker/DB tạm dừng rồi chạy lại.
- [ ] Mã nguồn trên GitHub đầy đủ, có lịch sử commit; máy thi trùng phiên bản GitHub.
- [ ] Có `README.md` hướng dẫn cài đặt, build, chạy.
- [ ] Có quyển báo cáo đầy đủ (sơ đồ kiến trúc, thiết kế, triển khai, đánh giá).
- [ ] (Tùy chọn) Retry/DLQ, idempotent consumer, correlation ID, health check, structured logging, auth.
