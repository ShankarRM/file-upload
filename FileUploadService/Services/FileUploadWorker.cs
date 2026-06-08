using FileUploadService.Services.Queue;
using FileUploadService.Services.Status;
using FileUploadService.Services.Storage;
using Microsoft.AspNetCore.StaticFiles;

namespace FileUploadService.Services;

public sealed class FileUploadWorker : BackgroundService
{
    private readonly IFileUploadQueue _queue;
    private readonly IFileUploadStatusStore _statusStore;
    private readonly IAzureBlobStorageService _blobService;
    private readonly ILogger<FileUploadWorker> _logger;
    private readonly FileExtensionContentTypeProvider _contentTypeProvider = new();

    public FileUploadWorker(
        IFileUploadQueue queue,
        IFileUploadStatusStore statusStore,
        IAzureBlobStorageService blobService,
        ILogger<FileUploadWorker> logger)
    {
        _queue = queue;
        _statusStore = statusStore;
        _blobService = blobService;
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
            var blobName = $"{upload.Id}{extension}";

            if (!_contentTypeProvider.TryGetContentType(upload.OriginalFileName, out var contentType))
                contentType = "application/octet-stream";

            await using var stream = File.OpenRead(upload.QueuedPath);
            await _blobService.UploadAsync(stream, blobName, contentType, cancellationToken);

            File.Delete(upload.QueuedPath);
            _statusStore.MarkCompleted(upload.Id, blobName);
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
}
