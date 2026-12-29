using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FileProcessing.Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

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
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly IConfiguration _configuration;
    private readonly ILogger<Worker> _logger;

    public Worker(
        IOptions<RabbitMqOptions> rabbitOptions,
        IConfiguration configuration,
        ILogger<Worker> logger)
    {
        _rabbitOptions = rabbitOptions.Value;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hostName = _configuration["RabbitMq:HostName"] ?? _rabbitOptions.HostName;

        _logger.LogInformation(
            "FileProcessing.Worker starting. RabbitMq={HostName}:{Port}, JobsQueue={JobsQueue}, EventsExchange={EventsExchange}",
            hostName,
            _rabbitOptions.Port,
            MessagingNames.JobsQueue,
            MessagingNames.JobEventsExchange);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeQueueAsync(hostName, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Chua ket noi duoc RabbitMQ tai {HostName}:{Port}. Thu lai sau 5 giay...",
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

    private async Task ConsumeQueueAsync(string hostName, CancellationToken stoppingToken)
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

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
            await HandleMessageAsync(channel, eventArgs, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: MessagingNames.JobsQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation(
            "Worker da ket noi RabbitMQ ({HostName}:{Port}), lang nghe queue {JobsQueue}.",
            hostName,
            _rabbitOptions.Port,
            MessagingNames.JobsQueue);

        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    private async Task HandleMessageAsync(
        IChannel channel,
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
            _logger.LogError(ex, "Thong diep job khong hop le (JSON loi). Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        if (message is null || message.JobId == Guid.Empty)
        {
            _logger.LogError("Thong diep job rong hoac thieu JobId. Payload={Payload}", payload);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        try
        {
            var processingEvent = new JobStatusChangedEvent(
                Guid.NewGuid(),
                EventRoutingKeys.JobProcessing,
                message.JobId,
                "Processing",
                null,
                null,
                "1.0",
                DateTimeOffset.UtcNow);

            await PublishJobEventAsync(channel, processingEvent, stoppingToken);

            // Mô phỏng xử lý tệp; sẽ thay bằng thao tác xử lý tệp thật.
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);

            var resultPath = $"simulated/{message.JobId}";
            var completedEvent = new JobStatusChangedEvent(
                Guid.NewGuid(),
                EventRoutingKeys.JobCompleted,
                message.JobId,
                "Completed",
                resultPath,
                null,
                "1.0",
                DateTimeOffset.UtcNow);

            await PublishJobEventAsync(channel, completedEvent, stoppingToken);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);

            Console.WriteLine($"Da xu ly job {message.JobId} ({message.ProcessingType})");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Worker bị dừng đột ngột giữa chừng: không ack và không phát job.failed để RabbitMQ giao lại job.
        }
        catch (Exception ex) when (IsBrokerException(ex))
        {
            _logger.LogWarning(
                ex,
                "Loi broker khi phat su kien cho Job {JobId}. Tra lai hang doi (requeue: true).",
                message.JobId);

            try
            {
                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None);
            }
            catch
            {
                // Kênh đã đóng: RabbitMQ sẽ tự giao lại thông điệp chưa ack.
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Loi xu ly Job {JobId} ({ProcessingType}). Phat su kien job.failed.",
                message.JobId,
                message.ProcessingType);

            try
            {
                var failedEvent = new JobStatusChangedEvent(
                    Guid.NewGuid(),
                    EventRoutingKeys.JobFailed,
                    message.JobId,
                    "Failed",
                    null,
                    ex.Message,
                    "1.0",
                    DateTimeOffset.UtcNow);

                await PublishJobEventAsync(channel, failedEvent, CancellationToken.None);
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None);
            }
            catch (Exception publishEx)
            {
                _logger.LogWarning(
                    publishEx,
                    "Khong phat duoc su kien job.failed cho Job {JobId}. Tra lai hang doi.",
                    message.JobId);

                try
                {
                    await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None);
                }
                catch
                {
                    // Kênh đã đóng.
                }
            }
        }
    }

    private async Task PublishJobEventAsync(
        IChannel channel,
        JobStatusChangedEvent jobEvent,
        CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(jobEvent);
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = jobEvent.EventId.ToString(),
            Type = jobEvent.EventType,
            Persistent = true
        };

        await channel.BasicPublishAsync(
            exchange: MessagingNames.JobEventsExchange,
            routingKey: jobEvent.EventType,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Published event {EventType} (EventId={EventId}) for Job {JobId}",
            jobEvent.EventType,
            jobEvent.EventId,
            jobEvent.JobId);
    }

    private static bool IsBrokerException(Exception ex) =>
        ex is RabbitMQClientException
        or IOException
        or SocketException;
}
