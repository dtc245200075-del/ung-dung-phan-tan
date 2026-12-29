using FileProcessing.Api.Data;
using FileProcessing.Api.Services;
using FileProcessing.Contracts;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var http1Port = builder.Configuration.GetValue<int?>("Ports:Http1") ?? 5000;
var http2Port = builder.Configuration.GetValue<int?>("Ports:Http2") ?? 5001;

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(http1Port, listenOptions => listenOptions.Protocols = HttpProtocols.Http1);
    options.ListenAnyIP(http2Port, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqJobPublisher>();
builder.Services.AddHostedService<JobEventsSubscriber>();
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
    grpcEndpoint = $"http://localhost:{http2Port}"
}));

// 1) POST /files - Đăng ký một tệp cần xử lý (không upload nhị phân)
app.MapPost("/files", async (CreateFileRequest request, AppDbContext db, ILogger<Program> logger) =>
{
    var fileName = request.FileName?.Trim() ?? string.Empty;
    var contentType = string.IsNullOrWhiteSpace(request.ContentType)
        ? "application/octet-stream"
        : request.ContentType.Trim();

    if (string.IsNullOrWhiteSpace(fileName) || request.Size <= 0)
    {
        logger.LogWarning(
            "Rejected invalid file registration: FileName={FileName}, Size={Size}",
            fileName,
            request.Size);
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

    logger.LogInformation(
        "Registered file {FileId} ({FileName}, {ContentType}, {Size} bytes)",
        entity.Id,
        entity.FileName,
        entity.ContentType,
        entity.Size);

    var dto = new FileDto(
        entity.Id,
        entity.FileName,
        entity.ContentType,
        entity.Size,
        entity.UploadedAt);

    return Results.Created($"/files/{dto.Id}", dto);
});

// 2) POST /jobs - Tạo job xử lý cho một tệp và đẩy message vào RabbitMQ
app.MapPost("/jobs", async (
    CreateJobRequest request,
    AppDbContext db,
    RabbitMqJobPublisher jobPublisher,
    IHubContext<JobHub> hubContext,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    var fileExists = await db.Files
        .AsNoTracking()
        .AnyAsync(f => f.Id == request.FileId, cancellationToken);

    if (!fileExists)
    {
        logger.LogWarning("Cannot create job because FileId {FileId} was not found", request.FileId);
        return Results.NotFound(new ApiError(
            "FILE_NOT_FOUND",
            "Không tìm thấy tệp với mã đã cung cấp."));
    }

    var processingType = request.ProcessingType?.Trim() ?? string.Empty;
    var matchedType = validProcessingTypes.FirstOrDefault(t => t.Equals(processingType, StringComparison.OrdinalIgnoreCase));
    if (matchedType is null)
    {
        logger.LogWarning(
            "Rejected invalid ProcessingType {ProcessingType} for FileId {FileId}",
            processingType,
            request.FileId);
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
    await db.SaveChangesAsync(cancellationToken);

    logger.LogInformation(
        "Created job {JobId} for FileId {FileId} (ProcessingType={ProcessingType}, Status={Status})",
        entity.Id,
        entity.FileId,
        entity.ProcessingType,
        entity.Status);

    try
    {
        await jobPublisher.PublishAsync(
            new ProcessFileJobMessage(entity.Id, entity.FileId, entity.ProcessingType, entity.CreatedAt),
            cancellationToken);
    }
    catch (Exception ex)
    {
        const string failureMessage = "Khong gui duoc vao hang doi.";
        await JobStatusUpdater.UpdateJobStatusAsync(
            db,
            hubContext,
            logger,
            entity.Id,
            "Failed",
            resultPath: null,
            errorMessage: failureMessage);

        logger.LogError(
            ex,
            "Marked Job {JobId} (FileId {FileId}) as Failed because publishing to RabbitMQ failed",
            entity.Id,
            entity.FileId);

        return Results.Json(
            new ApiError("QUEUE_UNAVAILABLE", failureMessage),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var dto = ToJobDto(entity);
    return Results.Accepted($"/jobs/{dto.Id}", dto);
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
app.MapGet("/files/{fileId:guid}/result", async (Guid fileId, AppDbContext db, ILogger<Program> logger) =>
{
    var fileExists = await db.Files
        .AsNoTracking()
        .AnyAsync(f => f.Id == fileId);

    if (!fileExists)
    {
        logger.LogWarning("Result lookup failed because FileId {FileId} was not found", fileId);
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
        logger.LogInformation("Result not ready yet for FileId {FileId}", fileId);
        return Results.NotFound(new ApiError(
            "RESULT_NOT_READY",
            "Kết quả xử lý chưa sẵn sàng hoặc chưa có job nào hoàn thành cho tệp này."));
    }

    logger.LogInformation(
        "Returned result for FileId {FileId} from JobId {JobId} (ResultPath={ResultPath})",
        fileId,
        latestCompletedJob.Id,
        latestCompletedJob.ResultPath);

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
        ILogger logger,
        Guid jobId,
        string status,
        string? resultPath,
        string? errorMessage)
    {
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId);
        if (job is null)
        {
            logger.LogWarning("Job {JobId} not found when attempting status update to {Status}", jobId, status);
            return (false, false, null, null);
        }

        var previousStatus = job.Status;
        var isValidTransition = (previousStatus, status) switch
        {
            ("Pending", "Processing") => true,
            ("Pending", "Failed") => true,
            ("Processing", "Processing") => true,
            ("Processing", "Completed") => true,
            ("Processing", "Failed") => true,
            _ => false
        };

        if (!isValidTransition)
        {
            logger.LogWarning(
                "Rejected invalid transition for Job {JobId} (FileId {FileId}): {PreviousStatus} -> {Status}",
                job.Id,
                job.FileId,
                previousStatus,
                status);
            return (true, true, previousStatus, null);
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

        logger.LogInformation(
            "Job {JobId} (FileId {FileId}) status changed: {PreviousStatus} -> {Status}",
            job.Id,
            job.FileId,
            previousStatus,
            status);

        await hubContext.Clients
            .Group(JobGroups.ForJob(jobId))
            .SendAsync("JobStatusChanged", new JobStatusMessage(jobId, status, updatedAt));

        logger.LogInformation(
            "Pushed SignalR JobStatusChanged for Job {JobId} (FileId {FileId}, Status={Status})",
            job.Id,
            job.FileId,
            status);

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

