using FileUploadService.Services.Queue;
using FileUploadService.Services.Shared;
using FileUploadService.Services.Status;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services;

public sealed class FileUploadWorker : BackgroundService
{
    private readonly IFileUploadQueue _queue;
    private readonly IFileUploadStatusStore _statusStore;
    private readonly FileUploadOptions _options;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<FileUploadWorker> _logger;

    public FileUploadWorker(
        IFileUploadQueue queue,
        IFileUploadStatusStore statusStore,
        IOptions<FileUploadOptions> options,
        IWebHostEnvironment environment,
        ILogger<FileUploadWorker> logger)
    {
        _queue = queue;
        _statusStore = statusStore;
        _options = options.Value;
        _environment = environment;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            await foreach (var upload in _queue.DequeueAllAsync(stoppingToken))
            {
                await ProcessAsync(upload, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }

    private async Task ProcessAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
    {
        try
        {
            _statusStore.MarkProcessing(upload.Id);

            var extension = Path.GetExtension(upload.OriginalFileName);
            var storedName = $"{upload.Id}{extension}";
            var storedPath = Path.Combine(ResolvePath(_options.StoragePath), storedName);

            Directory.CreateDirectory(Path.GetDirectoryName(storedPath)!);
            File.Move(upload.QueuedPath, storedPath, overwrite: false);

            _statusStore.MarkCompleted(upload.Id, storedName);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process uploaded file {UploadId}.", upload.Id);
            _statusStore.MarkFailed(upload.Id, ex.Message);
        }
    }

    private string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(_environment.ContentRootPath, path);
}
