using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FileUploadService.Services.Progress;
using FileUploadService.Services.Queue;
using FileUploadService.Services.Scanning;
using FileUploadService.Services.Shared;
using FileUploadService.Services.Status;
using FileUploadService.Services.Storage;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services;

/// <summary>
/// Owns the full processing pipeline for one dequeued upload:
/// virus scan → blob upload (or quarantine on threat) → status transitions → message ack.
/// Separates pipeline logic from the dequeue loop in <see cref="FileUploadWorker"/>.
/// </summary>
public interface IUploadFileProcessor
{
    Task ProcessAsync(QueueMessage<QueuedFileUpload> message, CancellationToken cancellationToken);
}

public sealed class UploadFileProcessor : IUploadFileProcessor, IAsyncDisposable
{
    private static readonly HashSet<string> _imageContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/gif", "image/webp", "image/bmp", "image/tiff"
    };

    private readonly IFileUploadStatusStore _statusStore;
    private readonly IAzureBlobStorageService _blobService;
    private readonly IVirusScanService _virusScanService;
    private readonly IUploadProgressNotifier _notifier;
    private readonly ILogger<UploadFileProcessor> _logger;
    private readonly FileExtensionContentTypeProvider _contentTypeProvider = new();
    private readonly ServiceBusSender? _topicSender;

    public UploadFileProcessor(
        IFileUploadStatusStore statusStore,
        IAzureBlobStorageService blobService,
        IVirusScanService virusScanService,
        IUploadProgressNotifier notifier,
        ILogger<UploadFileProcessor> logger,
        IOptions<ServiceBusOptions> serviceBusOptions)
    {
        _statusStore = statusStore;
        _blobService = blobService;
        _virusScanService = virusScanService;
        _notifier = notifier;
        _logger = logger;

        var opts = serviceBusOptions.Value;
        if (!string.IsNullOrEmpty(opts.ConnectionString) && !string.IsNullOrEmpty(opts.TopicName))
        {
            var client = new ServiceBusClient(opts.ConnectionString);
            _topicSender = client.CreateSender(opts.TopicName);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_topicSender is not null)
            await _topicSender.DisposeAsync();
    }

    public async Task ProcessAsync(QueueMessage<QueuedFileUpload> message, CancellationToken cancellationToken)
    {
        var upload = message.Payload;
        try
        {
            _notifier.Notify(_statusStore.MarkProcessing(upload.Id));

            var extension = Path.GetExtension(upload.OriginalFileName);
            var blobName = $"{upload.Id}{extension}";

            if (!_contentTypeProvider.TryGetContentType(upload.OriginalFileName, out var contentType))
                contentType = "application/octet-stream"; // fallback for unknown extensions

            await using var stream = File.OpenRead(upload.QueuedPath);

            var scanningStatus = _statusStore.MarkScanning(upload.Id);
            _notifier.Notify(scanningStatus);
            await using var progressStream = new Scanning.ProgressTrackingStream(stream, upload.Length,
                pct => _notifier.Notify(scanningStatus with { ScanProgress = pct }));
            var scanResult = await _virusScanService.ScanAsync(progressStream, cancellationToken);

            if (!scanResult.IsClean)
            {
                stream.Position = 0; // reset after scan consumed the stream
                await _blobService.QuarantineAsync(stream, Path.GetFileName(upload.QueuedPath), cancellationToken); // preserve evidence — don't delete without quarantining
                File.Delete(upload.QueuedPath);
                _notifier.Notify(_statusStore.MarkFailed(upload.Id, $"Virus detected: {scanResult.ThreatName}"));
                _logger.LogWarning("Virus detected in upload {UploadId}: {ThreatName}", upload.Id, scanResult.ThreatName);
                await message.AckAsync(cancellationToken);
                return;
            }

            stream.Position = 0; // reset after scan consumed the stream
            await _blobService.UploadAsync(stream, blobName, contentType, cancellationToken);

            File.Delete(upload.QueuedPath);
            _notifier.Notify(_statusStore.MarkCompleted(upload.Id, blobName));
            await message.AckAsync(cancellationToken);

            if (_topicSender is not null)
            {
                var isImage = _imageContentTypes.Contains(contentType);
                var eventJson = JsonSerializer.Serialize(new
                {
                    Id = upload.Id,
                    BlobName = blobName,
                    ContentType = contentType,
                    IsImage = isImage
                });
                await _topicSender.SendMessageAsync(new ServiceBusMessage(eventJson), CancellationToken.None);
            }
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
