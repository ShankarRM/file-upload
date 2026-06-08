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
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
    {
        return _channel.Writer.WriteAsync(upload, cancellationToken);
    }

    public IAsyncEnumerable<QueuedFileUpload> DequeueAllAsync(CancellationToken cancellationToken)
    {
        return _channel.Reader.ReadAllAsync(cancellationToken);
    }
}
