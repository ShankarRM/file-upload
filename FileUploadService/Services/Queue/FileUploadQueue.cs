using System.Threading.Channels;
using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Queue;

public sealed class FileUploadQueue : IFileUploadQueue
{
    private readonly Channel<QueuedFileUpload> _channel;

    public FileUploadQueue(IOptions<FileUploadOptions> options)
    {
        var capacity = Math.Max(1, options.Value.ChannelCapacity);
        _channel = Channel.CreateBounded<QueuedFileUpload>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // block producer when full — no silent drops
            SingleReader = true,                    // one worker reads; skips read-side sync overhead
            SingleWriter = false                    // many HTTP threads write concurrently
        });
    }

    public ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
    {
        return _channel.Writer.WriteAsync(upload, cancellationToken);
    }

    public async IAsyncEnumerable<QueueMessage<QueuedFileUpload>> DequeueAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var upload in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return new QueueMessage<QueuedFileUpload>(upload, _ => ValueTask.CompletedTask); // no-op ack — in-memory, nothing to acknowledge
        }
    }
}
