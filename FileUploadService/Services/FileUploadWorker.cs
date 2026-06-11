using FileUploadService.Services.Queue;

namespace FileUploadService.Services;

// Thin dequeue loop — pulls messages from the queue and delegates all processing to IUploadFileProcessor.
// Intentionally owns no processing logic; adding steps belongs in UploadFileProcessor, not here.
public sealed class FileUploadWorker : BackgroundService
{
    private readonly IFileUploadQueue _queue;
    private readonly IUploadFileProcessor _processor;

    /// <param name="queue">
    /// Transport abstraction. Produces an async stream of <see cref="QueuedFileUpload"/> messages;
    /// backed by an in-process <see cref="System.Threading.Channels.Channel{T}"/> locally
    /// or Azure Service Bus in production.
    /// </param>
    /// <param name="processor">
    /// Runs the full pipeline for each message: virus scan → blob upload/quarantine →
    /// status update → ack. Keeping this logic here (not in the worker) lets the dequeue
    /// loop stay trivial and lets the pipeline be tested or swapped independently.
    /// </param>
    public FileUploadWorker(IFileUploadQueue queue, IUploadFileProcessor processor)
    {
        _queue = queue;
        _processor = processor;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield immediately so the host can finish starting other services before this loop begins.
        await Task.Yield();

        try
        {
            await foreach (var message in _queue.DequeueAllAsync(stoppingToken))
            {
                await _processor.ProcessAsync(message, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }
}
