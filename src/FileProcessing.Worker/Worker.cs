using Microsoft.Extensions.Options;

namespace FileProcessing.Worker;

public sealed class Worker : BackgroundService
{
    private readonly FileProcessorService _fileProcessor;
    private readonly StorageOptions _storageOptions;
    private readonly ILogger<Worker> _logger;

    public Worker(
        FileProcessorService fileProcessor,
        IOptions<StorageOptions> storageOptions,
        ILogger<Worker> logger)
    {
        _fileProcessor = fileProcessor;
        _storageOptions = storageOptions.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "FileProcessing.Worker starting. InputPath={InputPath}, OutputPath={OutputPath}",
            _storageOptions.InputPath,
            _storageOptions.OutputPath);

        _fileProcessor.EnsureStorageDirectories();

        _logger.LogInformation("FileProcessing.Worker is ready and waiting for stop signal.");

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("FileProcessing.Worker is stopping gracefully.");
        }
    }
}
