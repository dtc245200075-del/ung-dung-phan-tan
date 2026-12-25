using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace FileProcessing.Api.Services;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string QueueName { get; set; } = "file.processing.jobs";
}

public sealed record JobQueueMessage(
    Guid JobId,
    Guid FileId,
    string FileName,
    string ProcessingType);

public sealed class RabbitMqJobPublisher
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqJobPublisher> _logger;

    public RabbitMqJobPublisher(
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqJobPublisher> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task PublishAsync(
        JobQueueMessage message,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password
            };

            await using var connection = await factory.CreateConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: _options.QueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken);

            var payload = JsonSerializer.Serialize(message);
            var body = Encoding.UTF8.GetBytes(payload);
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json"
            };

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: _options.QueueName,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "Published job {JobId} (FileId {FileId}, ProcessingType={ProcessingType}) to RabbitMQ queue {QueueName}",
                message.JobId,
                message.FileId,
                message.ProcessingType,
                _options.QueueName);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to publish job {JobId} (FileId {FileId}) to RabbitMQ queue {QueueName} at {HostName}:{Port}",
                message.JobId,
                message.FileId,
                _options.QueueName,
                _options.HostName,
                _options.Port);
            throw;
        }
    }
}
