using Microsoft.Extensions.Options;

namespace FileProcessing.Worker;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string InputPath { get; set; } = "storage/inputs";
    public string OutputPath { get; set; } = "storage/results";
}

public sealed class FileProcessorService
{
    private readonly StorageOptions _storageOptions;
    private readonly ILogger<FileProcessorService> _logger;

    public FileProcessorService(
        IOptions<StorageOptions> storageOptions,
        ILogger<FileProcessorService> logger)
    {
        _storageOptions = storageOptions.Value;
        _logger = logger;
    }

    public void EnsureStorageDirectories()
    {
        Directory.CreateDirectory(_storageOptions.InputPath);
        Directory.CreateDirectory(_storageOptions.OutputPath);

        _logger.LogInformation(
            "Initialized storage directories. InputPath={InputPath}, OutputPath={OutputPath}",
            _storageOptions.InputPath,
            _storageOptions.OutputPath);
    }

    public async Task<string> ProcessAsync(
        Guid jobId,
        Guid fileId,
        string fileName,
        string processingType,
        CancellationToken cancellationToken = default)
    {
        var (normalizedType, outputSuffix, delayMs) = processingType.Trim().ToLowerInvariant() switch
        {
            "convert" => ("Convert", "converted.txt", 1500),
            "thumbnail" => ("Thumbnail", "thumbnail.txt", 1000),
            "compress" => ("Compress", "compressed.txt", 1200),
            _ => throw new ArgumentException(
                $"Unsupported processing type '{processingType}'. Allowed values: Convert, Thumbnail, Compress.",
                nameof(processingType))
        };

        _logger.LogInformation(
            "Starting file processing for Job {JobId} (FileId {FileId}, FileName={FileName}, ProcessingType={ProcessingType})",
            jobId,
            fileId,
            fileName,
            normalizedType);

        // Mô phỏng thời gian xử lý tệp trước khi xuất tệp kết quả vào thư mục cấu hình.
        await Task.Delay(delayMs, cancellationToken);

        Directory.CreateDirectory(_storageOptions.OutputPath);

        var outputFileName = $"{jobId}_{outputSuffix}";
        var outputPath = Path.Combine(_storageOptions.OutputPath, outputFileName);
        var content = $"""
            JobId: {jobId}
            FileId: {fileId}
            SourceFileName: {fileName}
            ProcessingType: {normalizedType}
            ProcessedAtUtc: {DateTimeOffset.UtcNow:O}
            """;

        await File.WriteAllTextAsync(outputPath, content, cancellationToken);

        _logger.LogInformation(
            "Completed file processing for Job {JobId} (FileId {FileId}, ProcessingType={ProcessingType}, OutputPath={OutputPath})",
            jobId,
            fileId,
            normalizedType,
            outputPath);

        return outputPath;
    }
}
