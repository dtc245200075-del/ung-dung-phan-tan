using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using FileProcessing.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var routingPattern = args.Length > 0 ? args[0] : "job.#";
var hostName = Environment.GetEnvironmentVariable("RabbitMq__HostName") ?? "localhost";
var port = int.TryParse(Environment.GetEnvironmentVariable("RabbitMq__Port"), out var parsedPort) ? parsedPort : 5672;
var userName = Environment.GetEnvironmentVariable("RabbitMq__UserName") ?? "guest";
var password = Environment.GetEnvironmentVariable("RabbitMq__Password") ?? "guest";

var jsonOptions = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true
};

// Kho khử trùng lặp EventId lưu trong bộ nhớ, mất khi Audit dừng.
var processedEvents = new ConcurrentDictionary<Guid, byte>();
var statsLock = new object();
var processingCount = 0;
var completedCount = 0;
var failedCount = 0;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

Console.WriteLine($"FileProcessing.Audit starting (RabbitMq={hostName}:{port}, Binding={routingPattern})");

while (!cts.IsCancellationRequested)
{
    try
    {
        var factory = new ConnectionFactory
        {
            HostName = hostName,
            Port = port,
            UserName = userName,
            Password = password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
        };

        await using var connection = await factory.CreateConnectionAsync(cts.Token);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cts.Token);

        await channel.ExchangeDeclareAsync(
            exchange: MessagingNames.JobEventsExchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cts.Token);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.AuditQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cts.Token);

        await channel.QueueBindAsync(
            queue: MessagingNames.AuditQueue,
            exchange: MessagingNames.JobEventsExchange,
            routingKey: routingPattern,
            arguments: null,
            cancellationToken: cts.Token);

        var disconnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, _) =>
        {
            disconnectedTcs.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
            JobStatusChangedEvent? jobEvent;
            try
            {
                jobEvent = JsonSerializer.Deserialize<JobStatusChangedEvent>(payload, jsonOptions);
            }
            catch (JsonException)
            {
                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: cts.Token);
                return;
            }

            if (jobEvent is null || jobEvent.EventId == Guid.Empty || jobEvent.JobId == Guid.Empty)
            {
                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: cts.Token);
                return;
            }

            if (!processedEvents.TryAdd(jobEvent.EventId, 0))
            {
                Console.WriteLine($"Bo qua trung lap: {jobEvent.EventId}");
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: cts.Token);
                return;
            }

            Console.WriteLine($"[{jobEvent.OccurredAt.LocalDateTime:HH:mm:ss}] job {jobEvent.JobId} -> {jobEvent.Status} ({jobEvent.EventType} v{jobEvent.Version})");

            lock (statsLock)
            {
                switch (jobEvent.Status)
                {
                    case "Processing":
                        processingCount++;
                        break;
                    case "Completed":
                        completedCount++;
                        break;
                    case "Failed":
                        failedCount++;
                        break;
                }

                Console.WriteLine($"Thong ke: Processing={processingCount}, Completed={completedCount}, Failed={failedCount}");
            }

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: cts.Token);
        };

        await channel.BasicConsumeAsync(
            queue: MessagingNames.AuditQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cts.Token);

        Console.WriteLine($"Da ket noi RabbitMQ, lang nghe queue {MessagingNames.AuditQueue} voi mau '{routingPattern}'.");

        using var reg = cts.Token.Register(() => disconnectedTcs.TrySetCanceled(cts.Token));
        await disconnectedTcs.Task;
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        break;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Chua ket noi duoc RabbitMQ ({ex.Message}). Thu lai sau 5 giay...");
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            break;
        }
    }
}
