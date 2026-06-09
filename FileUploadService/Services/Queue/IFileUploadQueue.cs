namespace FileUploadService.Services.Queue;

public interface IFileUploadQueue
{
    ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken);

    IAsyncEnumerable<QueueMessage<QueuedFileUpload>> DequeueAllAsync(CancellationToken cancellationToken);
}
