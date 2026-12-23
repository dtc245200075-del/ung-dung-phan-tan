using FileProcessing.Api.Data;
using FileProcessing.Api.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Cổng 5000 (HTTP/1.1) và 5001 (HTTP/2) được ghi cứng chỉ để chạy cục bộ (không TLS).
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(5000, listenOptions => listenOptions.Protocols = HttpProtocols.Http1);
    options.ListenAnyIP(5001, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddScoped<JobGraphqlExecutor>();
builder.Services.AddSignalR();
builder.Services.AddGrpc();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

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
app.MapPost("/files", async (CreateFileRequest request, AppDbContext db) =>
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

    var entity = new FileRecord
    {
        Id = Guid.NewGuid(),
        FileName = fileName,
        ContentType = contentType,
        Size = request.Size,
        UploadedAt = DateTimeOffset.UtcNow
    };

    db.Files.Add(entity);
    await db.SaveChangesAsync();

    var dto = new FileDto(
        entity.Id,
        entity.FileName,
        entity.ContentType,
        entity.Size,
        entity.UploadedAt);

    return Results.Created($"/files/{dto.Id}", dto);
});

// 2) POST /jobs - Tạo job xử lý cho một tệp
app.MapPost("/jobs", async (CreateJobRequest request, AppDbContext db) =>
{
    var fileExists = await db.Files.AnyAsync(f => f.Id == request.FileId);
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
    var entity = new ProcessingJob
    {
        Id = Guid.NewGuid(),
        FileId = request.FileId,
        ProcessingType = matchedType,
        Status = "Pending",
        ResultPath = null,
        ErrorMessage = null,
        CreatedAt = now,
        UpdatedAt = now
    };

    db.Jobs.Add(entity);
    await db.SaveChangesAsync();

    var dto = ToJobDto(entity);
    return Results.Created($"/jobs/{dto.Id}", dto);
});

// 3) GET /jobs/{jobId:guid} - Lấy thông tin chi tiết một job
app.MapGet("/jobs/{jobId:guid}", async (Guid jobId, AppDbContext db) =>
{
    var entity = await db.Jobs
        .AsNoTracking()
        .FirstOrDefaultAsync(j => j.Id == jobId);

    if (entity is null)
    {
        return Results.NotFound(new ApiError(
            "JOB_NOT_FOUND",
            "Không tìm thấy job với mã đã cung cấp."));
    }

    return Results.Ok(ToJobDto(entity));
});

// 4) GET /jobs - Lấy toàn bộ danh sách job
app.MapGet("/jobs", async (AppDbContext db) =>
{
    var entities = await db.Jobs
        .AsNoTracking()
        .ToListAsync();

    return Results.Ok(entities.Select(ToJobDto).ToList());
});

// 5) GET /files/{fileId:guid}/result - Lấy kết quả xử lý của tệp
app.MapGet("/files/{fileId:guid}/result", async (Guid fileId, AppDbContext db) =>
{
    var fileExists = await db.Files
        .AsNoTracking()
        .AnyAsync(f => f.Id == fileId);

    if (!fileExists)
    {
        return Results.NotFound(new ApiError(
            "FILE_NOT_FOUND",
            "Không tìm thấy tệp với mã đã cung cấp."));
    }

    var completedJobs = await db.Jobs
        .AsNoTracking()
        .Where(j => j.FileId == fileId && j.Status == "Completed")
        .ToListAsync();

    var latestCompletedJob = completedJobs
        .OrderByDescending(j => j.UpdatedAt)
        .FirstOrDefault();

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
app.MapPost("/graphql", async (
    GraphqlRequest request,
    JobGraphqlExecutor executor,
    CancellationToken cancellationToken) =>
{
    var response = await executor.ExecuteAsync(request.Query, cancellationToken);
    return response.HasErrors ? Results.BadRequest(response) : Results.Ok(response);
});

app.MapHub<JobHub>("/hubs/jobs");
app.MapGrpcService<JobStatusGrpcService>();

app.Run();

static JobDto ToJobDto(ProcessingJob job) =>
    new(
        job.Id,
        job.FileId,
        job.ProcessingType,
        job.Status,
        job.ResultPath,
        job.ErrorMessage,
        job.CreatedAt,
        job.UpdatedAt);

public static class JobStatusUpdater
{
    public static async Task<(bool Found, bool InvalidTransition, string? CurrentStatus, JobDto? UpdatedJob)> UpdateJobStatusAsync(
        AppDbContext db,
        IHubContext<JobHub> hubContext,
        Guid jobId,
        string status,
        string? resultPath,
        string? errorMessage)
    {
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId);
        if (job is null)
        {
            return (false, false, null, null);
        }

        var isValidTransition = (job.Status, status) switch
        {
            ("Pending", "Processing") => true,
            ("Processing", "Completed") => true,
            ("Processing", "Failed") => true,
            _ => false
        };

        if (!isValidTransition)
        {
            return (true, true, job.Status, null);
        }

        var updatedAt = DateTimeOffset.UtcNow;
        job.Status = status;
        if (status == "Completed")
        {
            job.ResultPath = resultPath;
        }
        else if (status == "Failed")
        {
            job.ErrorMessage = errorMessage;
        }
        job.UpdatedAt = updatedAt;

        await db.SaveChangesAsync();

        await hubContext.Clients
            .Group(JobGroups.ForJob(jobId))
            .SendAsync("JobStatusChanged", new JobStatusMessage(jobId, status, updatedAt));

        var updatedDto = new JobDto(
            job.Id,
            job.FileId,
            job.ProcessingType,
            job.Status,
            job.ResultPath,
            job.ErrorMessage,
            job.CreatedAt,
            job.UpdatedAt);

        return (true, false, null, updatedDto);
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
