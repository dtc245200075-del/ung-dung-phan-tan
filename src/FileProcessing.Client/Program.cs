using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FileProcessing.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var apiBaseUrl = (args.Length > 0 ? args[0] : "http://localhost:5000").TrimEnd('/');
var grpcAddress = (args.Length > 1 ? args[1] : "http://localhost:5001").TrimEnd('/');

using var httpClient = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };
using var grpcChannel = GrpcChannel.ForAddress(grpcAddress);
var grpcClient = new JobStatusService.JobStatusServiceClient(grpcChannel);

Console.WriteLine($"=== BẮT ĐẦU CLIENT (REST/SignalR/GraphQL: {apiBaseUrl} | gRPC: {grpcAddress}) ===\n");

try
{
    // a. Mở kết nối SignalR tới /hubs/jobs trước khi tạo job
    await using var connection = new HubConnectionBuilder()
        .WithUrl($"{apiBaseUrl}/hubs/jobs")
        .WithAutomaticReconnect()
        .Build();

    var completionSource = new TaskCompletionSource<JobStatusMessage>(
        TaskCreationOptions.RunContinuationsAsynchronously);

    connection.On<JobStatusMessage>("JobStatusChanged", message =>
    {
        Console.WriteLine($"[SignalR] JobId: {message.JobId}, Status: {message.Status}, UpdatedAt: {message.UpdatedAt:HH:mm:ss}");

        if (message.Status == "Failed")
        {
            Console.WriteLine($"[Cảnh báo] Job {message.JobId} thất bại (Failed)!");
            completionSource.TrySetResult(message);
        }
        else if (message.Status == "Completed")
        {
            completionSource.TrySetResult(message);
        }
    });

    await connection.StartAsync();
    Console.WriteLine("Da ket noi SignalR.");

    // b. Tạo file và job bằng REST, luôn kiểm tra StatusCode trước khi đọc body
    Console.WriteLine("\n1. Gửi POST /files (đăng ký tệp mẫu):");
    var newFile = new CreateFileRequest(
        "report_2026.docx",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        1048576);

    var createFileResponse = await httpClient.PostAsJsonAsync("/files", newFile);
    if (createFileResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createFileResponse);
        return;
    }

    var fileDto = await createFileResponse.Content.ReadFromJsonAsync<FileDto>();
    Console.WriteLine($"   201 Created -> FileId: {fileDto!.Id}, FileName: {fileDto.FileName}, Size: {fileDto.Size} bytes");

    Console.WriteLine("\n2. Gửi POST /jobs (tạo job Thumbnail):");
    var createJobResponse = await httpClient.PostAsJsonAsync("/jobs", new CreateJobRequest(fileDto.Id, "Thumbnail"));
    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createJobResponse);
        return;
    }

    var jobDto = await createJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   Da tao job -> JobId: {jobDto!.Id}, Status ban dau: {jobDto.Status}");

    // c. Đăng ký theo dõi đúng job vừa tạo qua SignalR
    Console.WriteLine($"\n3. Gọi WatchJob({jobDto.Id}) trên hub:");
    await connection.InvokeAsync("WatchJob", jobDto.Id.ToString());
    Console.WriteLine($"   Đã đăng ký theo dõi nhóm job:{jobDto.Id}");

    // d. Giả lập tạm Worker báo trạng thái qua gRPC
    Console.WriteLine("\n4. Giả lập Worker báo trạng thái qua gRPC:");
    await StandInWorkerReportAsync(grpcClient, jobDto.Id, CancellationToken.None);

    // e. Chờ thông báo thời gian thực từ SignalR tối đa 10 giây
    Console.WriteLine("\n5. Đang chờ thông báo trạng thái từ SignalR (tối đa 10 giây)...");
    var timeoutTask = Task.Delay(TimeSpan.FromSeconds(10));
    var finishedTask = await Task.WhenAny(completionSource.Task, timeoutTask);
    if (finishedTask == timeoutTask)
    {
        Console.WriteLine("   Hết thời gian chờ thông báo SignalR (10 giây).");
    }

    // f. Đọc lại trạng thái cuối bằng REST (cách lấy trạng thái nếu lỡ thông báo)
    Console.WriteLine($"\n6. Gửi GET /jobs/{jobDto.Id} (đọc lại trạng thái cuối bằng REST):");
    var getJobResponse = await httpClient.GetAsync($"/jobs/{jobDto.Id}");
    if (!getJobResponse.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(getJobResponse);
        return;
    }

    var finalJob = await getJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   200 OK -> JobId: {finalJob!.Id}, Status cuoi: {finalJob.Status}, ResultPath: {finalJob.ResultPath}");

    // g. Quan sát các mã lỗi gRPC có chủ đích
    Console.WriteLine("\n7. Quan sát các mã lỗi gRPC (RpcException):");

    await ObserveGrpcErrorAsync(
        "Job khong ton tai (ky vong: NotFound)",
        () => grpcClient.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = Guid.NewGuid().ToString(),
                Status = "Processing"
            },
            deadline: DateTime.UtcNow.AddSeconds(5)).ResponseAsync);

    await ObserveGrpcErrorAsync(
        "Chuyen nguoc trang thai Completed -> Processing (ky vong: InvalidArgument)",
        () => grpcClient.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = jobDto.Id.ToString(),
                Status = "Processing"
            },
            deadline: DateTime.UtcNow.AddSeconds(5)).ResponseAsync);

    await ObserveGrpcErrorAsync(
        "Deadline da het han (ky vong: DeadlineExceeded)",
        () => grpcClient.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = jobDto.Id.ToString(),
                Status = "Processing"
            },
            deadline: DateTime.UtcNow.AddMilliseconds(-1)).ResponseAsync);

    using var cancelledCts = new CancellationTokenSource();
    cancelledCts.Cancel();
    await ObserveGrpcErrorAsync(
        "Token da huy truoc khi goi (ky vong: Cancelled)",
        () => grpcClient.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = jobDto.Id.ToString(),
                Status = "Processing"
            },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: cancelledCts.Token).ResponseAsync);

    // h. Truy vấn đọc tổng hợp job qua GraphQL (chọn đúng trường cần dùng)
    Console.WriteLine("\n8. Gửi các truy vấn GraphQL tới POST /graphql:");

    await SendGraphqlQueryAsync(
        httpClient,
        "Truy van gon cho danh sach job",
        """
        query {
          jobs {
            id
            status
          }
        }
        """);

    await SendGraphqlQueryAsync(
        httpClient,
        "Truy van cho bang theo doi job",
        """
        query {
          jobs {
            id
            fileName
            processingType
            status
            createdAt
          }
        }
        """);

    await SendGraphqlQueryAsync(
        httpClient,
        "Truy van loi co chu dich",
        """
        query {
          jobs {
            id
            owner
          }
        }
        """);
}
catch (HttpRequestException ex)
{
    Console.WriteLine($"Lỗi kết nối tới API ({apiBaseUrl}): {ex.Message}");
    Console.WriteLine("Vui lòng kiểm tra xem FileProcessing.Api đã được khởi chạy chưa.");
}
catch (RpcException ex)
{
    Console.WriteLine($"Lỗi gRPC ({grpcAddress}): {ex.StatusCode} - {ex.Status.Detail}");
}

Console.WriteLine("\n=== HOÀN TẤT CLIENT ===");

// Giả lập tạm cho Worker; khi có Worker thật, mã gọi gRPC này sẽ chuyển sang project Worker.
static async Task StandInWorkerReportAsync(
    JobStatusService.JobStatusServiceClient client,
    Guid jobId,
    CancellationToken cancellationToken)
{
    try
    {
        var processingReply = await client.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = jobId.ToString(),
                Status = "Processing"
            },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: cancellationToken);

        Console.WriteLine($"   [gRPC Worker] Đã báo {processingReply.Status} lúc {processingReply.UpdatedAt}");

        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);

        var completedReply = await client.UpdateJobStatusAsync(
            new UpdateJobStatusRequest
            {
                JobId = jobId.ToString(),
                Status = "Completed",
                ResultPath = $"simulated/{jobId}"
            },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: cancellationToken);

        Console.WriteLine($"   [gRPC Worker] Đã báo {completedReply.Status} lúc {completedReply.UpdatedAt}");
    }
    catch (RpcException ex)
    {
        Console.WriteLine($"   [gRPC Worker] Lỗi RpcException: {ex.StatusCode} - {ex.Status.Detail}");
    }
}

static async Task ObserveGrpcErrorAsync(string label, Func<Task<UpdateJobStatusReply>> call)
{
    try
    {
        await call();
        Console.WriteLine($"   - {label}: Không phát sinh lỗi.");
    }
    catch (RpcException ex)
    {
        Console.WriteLine($"   - {label} -> {ex.StatusCode}: {ex.Status.Detail}");
    }
}

static async Task SendGraphqlQueryAsync(HttpClient http, string title, string query)
{
    Console.WriteLine($"\n--- {title} ---");
    Console.WriteLine(query);

    var response = await http.PostAsJsonAsync("/graphql", new GraphqlRequest(query));
    var graphqlResponse = await response.Content.ReadFromJsonAsync<GraphqlResponse>();

    if (!response.IsSuccessStatusCode || graphqlResponse?.Errors is { Length: > 0 })
    {
        var errorsText = graphqlResponse?.Errors is { Length: > 0 }
            ? string.Join("; ", graphqlResponse.Errors)
            : response.ReasonPhrase ?? "Loi khong xac dinh.";
        Console.WriteLine($"Loi {(int)response.StatusCode}: {errorsText}");
        return;
    }

    var formattedJson = JsonSerializer.Serialize(
        graphqlResponse?.Data,
        new JsonSerializerOptions { WriteIndented = true });
    Console.WriteLine(formattedJson);
}

static async Task PrintApiErrorAsync(HttpResponseMessage response)
{
    var error = await response.Content.ReadFromJsonAsync<ApiError>();
    if (error is not null)
    {
        Console.WriteLine($"{error.Code}: {error.Message}");
    }
    else
    {
        Console.WriteLine($"{(int)response.StatusCode}: {response.ReasonPhrase}");
    }
}

// DTO records
record CreateFileRequest(string FileName, string ContentType, long Size);
record FileDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset UploadedAt);
record CreateJobRequest(Guid FileId, string ProcessingType);
record JobDto(Guid Id, Guid FileId, string ProcessingType, string Status, string? ResultPath, string? ErrorMessage, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
record FileResultDto(Guid FileId, Guid JobId, string ResultPath);
record ApiError(string Code, string Message);
record JobStatusMessage(Guid JobId, string Status, DateTimeOffset UpdatedAt);
record GraphqlRequest(string Query);
record GraphqlResponse(JsonElement? Data, string[]? Errors);
