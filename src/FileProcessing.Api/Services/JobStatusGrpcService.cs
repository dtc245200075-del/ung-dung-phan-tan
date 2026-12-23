using FileProcessing.Api.Data;
using FileProcessing.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.SignalR;

namespace FileProcessing.Api.Services;

public sealed class JobStatusGrpcService : JobStatusService.JobStatusServiceBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<JobHub> _hubContext;

    public JobStatusGrpcService(AppDbContext db, IHubContext<JobHub> hubContext)
    {
        _db = db;
        _hubContext = hubContext;
    }

    public override async Task<UpdateJobStatusReply> UpdateJobStatus(
        UpdateJobStatusRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.JobId?.Trim(), out var jobId))
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "job_id khong phai la Guid hop le."));
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (status is not ("Processing" or "Completed" or "Failed"))
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Trang thai khong hop le. Chi chap nhan: Processing, Completed, Failed."));
        }

        var resultPath = string.IsNullOrWhiteSpace(request.ResultPath) ? null : request.ResultPath.Trim();
        if (status == "Completed" && resultPath is null)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Trang thai Completed bat buoc phai co result_path."));
        }

        var errorMessage = string.IsNullOrWhiteSpace(request.ErrorMessage) ? null : request.ErrorMessage.Trim();
        if (status == "Failed" && errorMessage is null)
        {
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
            throw new RpcException(new Status(
                StatusCode.Internal,
                $"Loi he thong khi cap nhat trang thai job: {ex.Message}"));
        }
    }
}
