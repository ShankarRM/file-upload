using FileUploadService.Services.Progress;
using FileUploadService.Services.Queue;
using FileUploadService.Services.Scanning;
using FileUploadService.Services.Status;
using FileUploadService.Services.Storage;
using Microsoft.AspNetCore.StaticFiles;

namespace FileUploadService.Services;

public sealed class FileUploadWorker : BackgroundService
{
    private readonly IFileUploadQueue _queue;
    private readonly IFileUploadStatusStore _statusStore;
    private readonly IAzureBlobStorageService _blobService;
    private readonly IVirusScanService _virusScanService;
    private readonly IUploadProgressNotifier _notifier;
    private readonly ILogger<FileUploadWorker> _logger;
    private readonly FileExtensionContentTypeProvider _contentTypeProvider = new();

    public FileUploadWorker(
        IFileUploadQueue queue,
        IFileUploadStatusStore statusStore,
        IAzureBlobStorageService blobService,
        IVirusScanService virusScanService,
        IUploadProgressNotifier notifier,
        ILogger<FileUploadWorker> logger)
    {
        _queue = queue;
        _statusStore = statusStore;
        _blobService = blobService;
        _virusScanService = virusScanService;
        _notifier = notifier;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            await foreach (var message in _queue.DequeueAllAsync(stoppingToken))
            {
                await ProcessAsync(message, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }

    private async Task ProcessAsync(QueueMessage<QueuedFileUpload> message, CancellationToken cancellationToken)
    {
        var upload = message.Payload;
        try
        {
            _notifier.Notify(_statusStore.MarkProcessing(upload.Id));

            var extension = Path.GetExtension(upload.OriginalFileName);
            var blobName = $"{upload.Id}{extension}";

            if (!_contentTypeProvider.TryGetContentType(upload.OriginalFileName, out var contentType))
                contentType = "application/octet-stream";

            await using var stream = File.OpenRead(upload.QueuedPath);

            _notifier.Notify(_statusStore.MarkScanning(upload.Id));
            var scanResult = await _virusScanService.ScanAsync(stream, cancellationToken);

            if (!scanResult.IsClean)
            {
                stream.Position = 0;
                await _blobService.QuarantineAsync(stream, Path.GetFileName(upload.QueuedPath), cancellationToken);
                File.Delete(upload.QueuedPath);
                _notifier.Notify(_statusStore.MarkFailed(upload.Id, $"Virus detected: {scanResult.ThreatName}"));
                _logger.LogWarning("Virus detected in upload {UploadId}: {ThreatName}", upload.Id, scanResult.ThreatName);
                await message.AckAsync(cancellationToken);
                return;
            }

            stream.Position = 0;
            await _blobService.UploadAsync(stream, blobName, contentType, cancellationToken);

            File.Delete(upload.QueuedPath);
            _notifier.Notify(_statusStore.MarkCompleted(upload.Id, blobName));
            await message.AckAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process uploaded file {UploadId}.", upload.Id);
            _notifier.Notify(_statusStore.MarkFailed(upload.Id, ex.Message));
            // Do not ack — Service Bus will redeliver after lock expiry.
        }
    }
}
