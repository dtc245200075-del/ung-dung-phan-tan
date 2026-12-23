using FileProcessing.Api.Data;
using FileProcessing.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.SignalR;

namespace FileProcessing.Api.Services;

public sealed class JobStatusGrpcService : JobStatusService.JobStatusServiceBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<JobHub> _hubContext;
    private readonly ILogger<JobStatusGrpcService> _logger;

    public JobStatusGrpcService(
        AppDbContext db,
        IHubContext<JobHub> hubContext,
        ILogger<JobStatusGrpcService> logger)
    {
        _db = db;
        _hubContext = hubContext;
        _logger = logger;
    }

    public override async Task<UpdateJobStatusReply> UpdateJobStatus(
        UpdateJobStatusRequest request,
        ServerCallContext context)
    {
        _logger.LogInformation(
            "gRPC UpdateJobStatus received for JobId {JobId} -> Status {Status}",
            request.JobId,
            request.Status);

        if (!Guid.TryParse(request.JobId?.Trim(), out var jobId))
        {
            _logger.LogWarning("gRPC UpdateJobStatus rejected invalid JobId {JobId}", request.JobId);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "job_id khong phai la Guid hop le."));
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (status is not ("Processing" or "Completed" or "Failed"))
        {
            _logger.LogWarning(
                "gRPC UpdateJobStatus rejected invalid Status {Status} for JobId {JobId}",
                status,
                jobId);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Trang thai khong hop le. Chi chap nhan: Processing, Completed, Failed."));
        }

        var resultPath = string.IsNullOrWhiteSpace(request.ResultPath) ? null : request.ResultPath.Trim();
        if (status == "Completed" && resultPath is null)
        {
            _logger.LogWarning(
                "gRPC UpdateJobStatus rejected Completed without ResultPath for JobId {JobId}",
                jobId);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Trang thai Completed bat buoc phai co result_path."));
        }

        var errorMessage = string.IsNullOrWhiteSpace(request.ErrorMessage) ? null : request.ErrorMessage.Trim();
        if (status == "Failed" && errorMessage is null)
        {
            _logger.LogWarning(
                "gRPC UpdateJobStatus rejected Failed without ErrorMessage for JobId {JobId}",
                jobId);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Trang thai Failed bat buoc phai co error_message."));
        }

        try
        {
            var (found, invalidTransition, currentStatus, updatedJob) =
                await JobStatusUpdater.UpdateJobStatusAsync(
                    _db,
                    _hubContext,
                    _logger,
                    jobId,
                    status,
                    resultPath,
                    errorMessage);

            if (!found)
            {
                throw new RpcException(new Status(
                    StatusCode.NotFound,
                    $"Khong tim thay job {jobId}."));
            }

            if (invalidTransition || updatedJob is null)
            {
                throw new RpcException(new Status(
                    StatusCode.InvalidArgument,
                    $"Chuyen trang thai khong hop le: {currentStatus} -> {status}."));
            }

            _logger.LogInformation(
                "gRPC UpdateJobStatus succeeded for JobId {JobId} (FileId {FileId}) with Status {Status}",
                updatedJob.Id,
                updatedJob.FileId,
                updatedJob.Status);

            return new UpdateJobStatusReply
            {
                JobId = updatedJob.Id.ToString(),
                Status = updatedJob.Status,
                UpdatedAt = updatedJob.UpdatedAt.ToString("O")
            };
        }
        catch (RpcException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Unexpected error while updating JobId {JobId} to Status {Status} via gRPC",
                jobId,
                status);
            throw new RpcException(new Status(
                StatusCode.Internal,
                $"Loi he thong khi cap nhat trang thai job: {ex.Message}"));
        }
    }
}
