namespace FileUploadService.Services.Queue;

/// <summary>
/// Abstracts the backing transport (in-process channel or Service Bus) that carries
/// <see cref="QueuedFileUpload"/> messages from the HTTP layer to the background worker.
/// Enqueue via <see cref="QueueAsync"/>; consume as an async stream via <see cref="DequeueAllAsync"/>.
/// </summary>
public interface IFileUploadQueue
{
    ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken);

    IAsyncEnumerable<QueueMessage<QueuedFileUpload>> DequeueAllAsync(CancellationToken cancellationToken);
}
