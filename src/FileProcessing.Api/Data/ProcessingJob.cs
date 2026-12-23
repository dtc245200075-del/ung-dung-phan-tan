namespace FileProcessing.Api.Data;

public class ProcessingJob
{
    public Guid Id { get; set; }
    public Guid FileId { get; set; }
    public string ProcessingType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? ResultPath { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
