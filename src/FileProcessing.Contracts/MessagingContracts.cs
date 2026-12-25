namespace FileProcessing.Contracts;

public static class MessagingNames
{
    public const string JobsQueue = "fileprocessing.jobs";
}

public sealed record ProcessFileJobMessage(
    Guid JobId,
    Guid FileId,
    string ProcessingType,
    DateTimeOffset CreatedAt);
