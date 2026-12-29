using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using FileProcessing.Api.Data;
using FileProcessing.Contracts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FileProcessing.Api.Services;

public sealed class JobEventsSubscriber : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // Kho khử trùng lặp EventId lưu trong bộ nhớ, sẽ mất khi API khởi động lại.
    private readonly ConcurrentDictionary<Guid, byte> _processedEvents = new();

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<JobHub> _hubContext;
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly IConfiguration _configuration;
    private readonly ILogger<JobEventsSubscriber> _logger;

    public JobEventsSubscriber(
        IServiceScopeFactory scopeFactory,
        IHubContext<JobHub> hubContext,
        IOptions<RabbitMqOptions> rabbitOptions,
        IConfiguration configuration,
        ILogger<JobEventsSubscriber> logger)
    {
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _rabbitOptions = rabbitOptions.Value;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hostName = _configuration["RabbitMq:HostName"] ?? _rabbitOptions.HostName;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeEventsAsync(hostName, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "JobEventsSubscriber chua ket noi duoc RabbitMQ tai {HostName}:{Port}. Thu lai sau 5 giay...",
                    hostName,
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
    }

    private async Task ConsumeEventsAsync(string hostName, CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = hostName,
            Port = _rabbitOptions.Port,
            UserName = _rabbitOptions.UserName,
            Password = _rabbitOptions.Password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: MessagingNames.JobEventsExchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.ApiJobEventsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: MessagingNames.ApiJobEventsQueue,
            exchange: MessagingNames.JobEventsExchange,
            routingKey: "job.*",
            arguments: null,
            cancellationToken: stoppingToken);

        var disconnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, args) =>
        {
            _logger.LogWarning("JobEventsSubscriber RabbitMQ connection shut down: {ReplyText}", args.ReplyText);
            disconnectedTcs.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
            await HandleEventAsync(channel, eventArgs, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: MessagingNames.ApiJobEventsQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation(
            "JobEventsSubscriber da ket noi RabbitMQ, dang ky queue {QueueName} (binding: job.*)",
            MessagingNames.ApiJobEventsQueue);

        using var stopRegistration = stoppingToken.Register(() => disconnectedTcs.TrySetCanceled(stoppingToken));
        await disconnectedTcs.Task;
    }

    private async Task HandleEventAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken stoppingToken)
    {
        var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
        JobStatusChangedEvent? jobEvent;
        try
        {
            jobEvent = JsonSerializer.Deserialize<JobStatusChangedEvent>(payload, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Su kien trang thai job khong hop le (JSON loi). Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        if (jobEvent is null || jobEvent.EventId == Guid.Empty || jobEvent.JobId == Guid.Empty)
        {
            _logger.LogError("Su kien trang thai job rong hoac thieu dinh danh. Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        if (!_processedEvents.TryAdd(jobEvent.EventId, 0))
        {
            Console.WriteLine($"Bo qua trung lap: EventId={jobEvent.EventId}, JobId={jobEvent.JobId}");
            _logger.LogInformation(
                "Bo qua trung lap EventId {EventId} cho Job {JobId}",
                jobEvent.EventId,
                jobEvent.JobId);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var (found, invalidTransition, currentStatus, _) = await JobStatusUpdater.UpdateJobStatusAsync(
                db,
                _hubContext,
                _logger,
                jobEvent.JobId,
                jobEvent.Status,
                jobEvent.ResultPath,
                jobEvent.ErrorMessage);

            if (!found || invalidTransition)
            {
                var reason = !found
                    ? "khong tim thay job"
                    : $"chuyen trang thai khong hop le ({currentStatus} -> {jobEvent.Status})";
                Console.WriteLine($"Bo qua su kien {jobEvent.EventType} cho Job {jobEvent.JobId}: {reason}.");
                _logger.LogWarning(
                    "Bo qua su kien {EventType} (EventId={EventId}) cho Job {JobId}: {Reason}",
                    jobEvent.EventType,
                    jobEvent.EventId,
                    jobEvent.JobId,
                    reason);
            }

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _processedEvents.TryRemove(jobEvent.EventId, out _);
            _logger.LogError(
                ex,
                "Loi xu ly su kien {EventType} (EventId={EventId}) cho Job {JobId}. Requeue.",
                jobEvent.EventType,
                jobEvent.EventId,
                jobEvent.JobId);

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None);
        }
    }
}
