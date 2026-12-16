using FileProcessing.Api.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);

// Cổng 5000 (HTTP/1.1) và 5001 (HTTP/2) được ghi cứng chỉ để chạy cục bộ (không TLS).
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(5000, listenOptions => listenOptions.Protocols = HttpProtocols.Http1);
    options.ListenAnyIP(5001, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
});

// Dữ liệu lưu tạm trong bộ nhớ (List<T>), sẽ mất khi ứng dụng dừng.
var jobStore = new JobStore();
var files = new List<FileDto>();
var graphqlExecutor = new JobGraphqlExecutor(jobStore.Jobs, files, jobStore.SyncLock);

builder.Services.AddSingleton(jobStore);
builder.Services.AddSignalR();
builder.Services.AddGrpc();

var app = builder.Build();

var validProcessingTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "Convert",
    "Thumbnail",
    "Compress"
};

// GET / - Kiểm tra trạng thái hoạt động của dịch vụ
app.MapGet("/", () => Results.Ok(new
{
    service = "FileProcessing.Api",
    status = "running",
    graphqlEndpoint = "/graphql",
    grpcEndpoint = "http://localhost:5001"
}));

// 1) POST /files - Đăng ký một tệp cần xử lý (không upload nhị phân)
app.MapPost("/files", (CreateFileRequest request) =>
{
    var fileName = request.FileName?.Trim() ?? string.Empty;
    var contentType = string.IsNullOrWhiteSpace(request.ContentType)
        ? "application/octet-stream"
        : request.ContentType.Trim();

    if (string.IsNullOrWhiteSpace(fileName) || request.Size <= 0)
    {
        return Results.BadRequest(new ApiError(
            "INVALID_FILE",
            "Tên tệp không được rỗng và kích thước phải lớn hơn 0."));
    }

    var file = new FileDto(
        Guid.NewGuid(),
        fileName,
        contentType,
        request.Size,
        DateTimeOffset.UtcNow);

    lock (jobStore.SyncLock)
    {
        files.Add(file);
    }

    return Results.Created($"/files/{file.Id}", file);
});

// 2) POST /jobs - Tạo job xử lý cho một tệp
app.MapPost("/jobs", (CreateJobRequest request) =>
{
    bool fileExists;
    lock (jobStore.SyncLock)
    {
        fileExists = files.Any(f => f.Id == request.FileId);
    }

    if (!fileExists)
    {
        return Results.NotFound(new ApiError(
            "FILE_NOT_FOUND",
            "Không tìm thấy tệp với mã đã cung cấp."));
    }

    var processingType = request.ProcessingType?.Trim() ?? string.Empty;
    var matchedType = validProcessingTypes.FirstOrDefault(t => t.Equals(processingType, StringComparison.OrdinalIgnoreCase));
    if (matchedType is null)
    {
        return Results.BadRequest(new ApiError(
            "INVALID_PROCESSING_TYPE",
            "Loại xử lý không hợp lệ. Chỉ chấp nhận: Convert, Thumbnail, Compress."));
    }

    var now = DateTimeOffset.UtcNow;
    var job = new JobDto(
        Guid.NewGuid(),
        request.FileId,
        matchedType,
        "Pending",
        null,
        null,
        now,
        now);

    lock (jobStore.SyncLock)
    {
        jobStore.Jobs.Add(job);
    }

    return Results.Created($"/jobs/{job.Id}", job);
});

// 3) GET /jobs/{jobId:guid} - Lấy thông tin chi tiết một job
app.MapGet("/jobs/{jobId:guid}", (Guid jobId) =>
{
    JobDto? job;
    lock (jobStore.SyncLock)
    {
        job = jobStore.Jobs.FirstOrDefault(j => j.Id == jobId);
    }

    if (job is null)
    {
        return Results.NotFound(new ApiError(
            "JOB_NOT_FOUND",
            "Không tìm thấy job với mã đã cung cấp."));
    }

    return Results.Ok(job);
});

// 4) GET /jobs - Lấy toàn bộ danh sách job
app.MapGet("/jobs", () =>
{
    List<JobDto> snapshot;
    lock (jobStore.SyncLock)
    {
        snapshot = [.. jobStore.Jobs];
    }

    return Results.Ok(snapshot);
});

// 5) GET /files/{fileId:guid}/result - Lấy kết quả xử lý của tệp
app.MapGet("/files/{fileId:guid}/result", (Guid fileId) =>
{
    bool fileExists;
    JobDto? latestCompletedJob;
    lock (jobStore.SyncLock)
    {
        fileExists = files.Any(f => f.Id == fileId);
        latestCompletedJob = fileExists
            ? jobStore.Jobs
                .Where(j => j.FileId == fileId && j.Status == "Completed")
                .OrderByDescending(j => j.UpdatedAt)
                .FirstOrDefault()
            : null;
    }

    if (!fileExists)
    {
        return Results.NotFound(new ApiError(
            "FILE_NOT_FOUND",
            "Không tìm thấy tệp với mã đã cung cấp."));
    }

    if (latestCompletedJob is null)
    {
        return Results.NotFound(new ApiError(
            "RESULT_NOT_READY",
            "Kết quả xử lý chưa sẵn sàng hoặc chưa có job nào hoàn thành cho tệp này."));
    }

    return Results.Ok(new FileResultDto(
        fileId,
        latestCompletedJob.Id,
        latestCompletedJob.ResultPath ?? string.Empty));
});

// 6) POST /graphql - Truy vấn đọc danh sách job theo các trường được chọn
app.MapPost("/graphql", (GraphqlRequest request) =>
{
    var response = graphqlExecutor.Execute(request.Query);
    return response.HasErrors ? Results.BadRequest(response) : Results.Ok(response);
});

app.MapHub<JobHub>("/hubs/jobs");
app.MapGrpcService<JobStatusGrpcService>();

app.Run();

public sealed class JobStore
{
    public List<JobDto> Jobs { get; } = [];
    public object SyncLock { get; } = new();
}

public static class JobStatusUpdater
{
    public static async Task<(bool Found, bool InvalidTransition, string? CurrentStatus, JobDto? UpdatedJob)> UpdateJobStatusAsync(
        JobStore jobStore,
        IHubContext<JobHub> hubContext,
        Guid jobId,
        string status,
        string? resultPath,
        string? errorMessage)
    {
        JobDto? updatedJob = null;
        JobStatusMessage? message = null;

        lock (jobStore.SyncLock)
        {
            var index = jobStore.Jobs.FindIndex(j => j.Id == jobId);
            if (index < 0)
            {
                return (false, false, null, null);
            }

            var current = jobStore.Jobs[index];
            var isValidTransition = (current.Status, status) switch
            {
                ("Pending", "Processing") => true,
                ("Processing", "Completed") => true,
                ("Processing", "Failed") => true,
                _ => false
            };

            if (!isValidTransition)
            {
                return (true, true, current.Status, null);
            }

            var updatedAt = DateTimeOffset.UtcNow;
            updatedJob = current with
            {
                Status = status,
                ResultPath = status == "Completed" ? resultPath : current.ResultPath,
                ErrorMessage = status == "Failed" ? errorMessage : current.ErrorMessage,
                UpdatedAt = updatedAt
            };

            jobStore.Jobs[index] = updatedJob;
            message = new JobStatusMessage(jobId, status, updatedAt);
        }

        await hubContext.Clients
            .Group(JobGroups.ForJob(jobId))
            .SendAsync("JobStatusChanged", message);

        return (true, false, null, updatedJob);
    }
}

public class JobHub : Hub
{
    public Task WatchJob(string jobId)
        => Groups.AddToGroupAsync(Context.ConnectionId, JobGroups.ForJob(jobId));
}

public static class JobGroups
{
    public static string ForJob(Guid jobId) => $"job:{jobId}";
    public static string ForJob(string jobId) => $"job:{jobId}";
}

// DTO records
public record CreateFileRequest(string FileName, string ContentType, long Size);
public record FileDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset UploadedAt);
public record CreateJobRequest(Guid FileId, string ProcessingType);
public record JobDto(Guid Id, Guid FileId, string ProcessingType, string Status, string? ResultPath, string? ErrorMessage, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public record FileResultDto(Guid FileId, Guid JobId, string ResultPath);
public record ApiError(string Code, string Message);
public record JobStatusMessage(Guid JobId, string Status, DateTimeOffset UpdatedAt);
public record GraphqlRequest(string Query);
