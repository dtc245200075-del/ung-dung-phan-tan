using System.Text;
using System.Text.Json;
using FileProcessing.Contracts;
using FileProcessing.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FileProcessing.Worker;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string QueueName { get; set; } = MessagingNames.JobsQueue;
}

public sealed class Worker : BackgroundService
{
    private readonly FileProcessorService _fileProcessor;
    private readonly StorageOptions _storageOptions;
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly IConfiguration _configuration;
    private readonly ILogger<Worker> _logger;

    public Worker(
        FileProcessorService fileProcessor,
        IOptions<StorageOptions> storageOptions,
        IOptions<RabbitMqOptions> rabbitOptions,
        IConfiguration configuration,
        ILogger<Worker> logger)
    {
        _fileProcessor = fileProcessor;
        _storageOptions = storageOptions.Value;
        _rabbitOptions = rabbitOptions.Value;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var apiGrpcUrl = _configuration["ApiGrpcUrl"]
            ?? _configuration["Api:GrpcAddress"]
            ?? "http://localhost:5001";

        _logger.LogInformation(
            "FileProcessing.Worker starting. InputPath={InputPath}, OutputPath={OutputPath}, RabbitMq={HostName}:{Port}, Queue={QueueName}, ApiGrpcUrl={ApiGrpcUrl}",
            _storageOptions.InputPath,
            _storageOptions.OutputPath,
            _rabbitOptions.HostName,
            _rabbitOptions.Port,
            MessagingNames.JobsQueue,
            apiGrpcUrl);

        _fileProcessor.EnsureStorageDirectories();

        using var grpcChannel = GrpcChannel.ForAddress(apiGrpcUrl);
        var grpcClient = new JobStatusService.JobStatusServiceClient(grpcChannel);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeQueueAsync(grpcClient, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "RabbitMQ connection error at {HostName}:{Port}. Retrying in 5 seconds...",
                    _rabbitOptions.HostName,
                    _rabbitOptions.Port);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        _logger.LogInformation("FileProcessing.Worker stopped.");
    }

    private async Task ConsumeQueueAsync(
        JobStatusService.JobStatusServiceClient grpcClient,
        CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbitOptions.HostName,
            Port = _rabbitOptions.Port,
            UserName = _rabbitOptions.UserName,
            Password = _rabbitOptions.Password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.JobsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(
            prefetchSize: 0,
            prefetchCount: 1,
            global: false,
            cancellationToken: stoppingToken);

        var disconnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, args) =>
        {
            _logger.LogWarning("RabbitMQ connection shut down: {ReplyText}", args.ReplyText);
            disconnectedTcs.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
            await HandleMessageAsync(channel, grpcClient, eventArgs, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: MessagingNames.JobsQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation(
            "Connected to RabbitMQ queue {QueueName}. Waiting for job messages...",
            MessagingNames.JobsQueue);

        using var stopRegistration = stoppingToken.Register(() => disconnectedTcs.TrySetCanceled(stoppingToken));
        await disconnectedTcs.Task;
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        JobStatusService.JobStatusServiceClient grpcClient,
        BasicDeliverEventArgs eventArgs,
        CancellationToken stoppingToken)
    {
        var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
        ProcessFileJobMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<ProcessFileJobMessage>(payload);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Invalid JSON job message received. Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        if (message is null || message.JobId == Guid.Empty)
        {
            _logger.LogError("Empty or malformed job message received. Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        _logger.LogInformation(
            "Received job {JobId} (FileId {FileId}, ProcessingType={ProcessingType}, CreatedAt={CreatedAt}) from RabbitMQ",
            message.JobId,
            message.FileId,
            message.ProcessingType,
            message.CreatedAt);

        try
        {
            await ReportStatusAsync(
                grpcClient,
                message.JobId,
                "Processing",
                resultPath: null,
                errorMessage: null,
                stoppingToken);

            var outputPath = await _fileProcessor.ProcessAsync(
                message.JobId,
                message.FileId,
                message.FileId.ToString(),
                message.ProcessingType,
                stoppingToken);

            var normalizedResultPath = outputPath.Replace('\\', '/');

            await ReportStatusAsync(
                grpcClient,
                message.JobId,
                "Completed",
                resultPath: normalizedResultPath,
                errorMessage: null,
                stoppingToken);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);

            _logger.LogInformation(
                "Da xu ly job {JobId} ({ProcessingType}). ResultPath={ResultPath}",
                message.JobId,
                message.ProcessingType,
                normalizedResultPath);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            _logger.LogWarning(
                ex,
                "Temporary gRPC error ({StatusCode}) while reporting Job {JobId}. Requeueing message.",
                ex.StatusCode,
                message.JobId);

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: stoppingToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            _logger.LogWarning(
                ex,
                "Non-retryable gRPC error ({StatusCode}) for Job {JobId}. Discarding message.",
                ex.StatusCode,
                message.JobId);

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(
                ex,
                "Processing failed for Job {JobId} (FileId {FileId}). Reporting Failed status.",
                message.JobId,
                message.FileId);

            try
            {
                await ReportStatusAsync(
                    grpcClient,
                    message.JobId,
                    "Failed",
                    resultPath: null,
                    errorMessage: ex.Message,
                    CancellationToken.None);
            }
            catch (Exception reportEx)
            {
                _logger.LogError(
                    reportEx,
                    "Failed to report Failed status for Job {JobId} via gRPC",
                    message.JobId);
            }

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
        }
    }

    private async Task ReportStatusAsync(
        JobStatusService.JobStatusServiceClient grpcClient,
        Guid jobId,
        string status,
        string? resultPath,
        string? errorMessage,
        CancellationToken cancellationToken)
    {
        var request = new UpdateJobStatusRequest
        {
            JobId = jobId.ToString(),
            Status = status,
            ResultPath = resultPath ?? string.Empty,
            ErrorMessage = errorMessage ?? string.Empty
        };

        await grpcClient.UpdateJobStatusAsync(
            request,
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Reported status {Status} for Job {JobId} to API via gRPC",
            status,
            jobId);
    }
}
