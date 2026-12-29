namespace FileProcessing.Contracts;

public static class MessagingNames
{
    public const string JobsQueue = "fileprocessing.jobs";
    public const string JobEventsExchange = "fileprocessing.events";
    public const string ApiJobEventsQueue = "fileprocessing.api.job-events";
    public const string AuditQueue = "fileprocessing.audit.job-events";
}

public static class EventRoutingKeys
{
    public const string JobProcessing = "job.processing";
    public const string JobCompleted = "job.completed";
    public const string JobFailed = "job.failed";
}

public sealed record ProcessFileJobMessage(
    Guid JobId,
    Guid FileId,
    string ProcessingType,
    DateTimeOffset CreatedAt);

public sealed record JobStatusChangedEvent(
    Guid EventId,
    string EventType,
    Guid JobId,
    string Status,
    string? ResultPath,
    string? ErrorMessage,
    string Version,
    DateTimeOffset OccurredAt);
