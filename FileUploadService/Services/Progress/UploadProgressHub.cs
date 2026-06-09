using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using FileUploadService.Models;

namespace FileUploadService.Services.Progress;

public sealed class UploadProgressHub : IUploadProgressNotifier
{
    private readonly ConcurrentDictionary<long, Channel<FileUploadStatus>> _channels = new();

    public void Notify(FileUploadStatus status)
    {
        if (!_channels.TryGetValue(status.Id, out var channel))
            return;

        channel.Writer.TryWrite(status);

        if (status.State is FileUploadState.Completed or FileUploadState.Failed)
        {
            channel.Writer.TryComplete();
            _channels.TryRemove(status.Id, out _);
        }
    }

    public async IAsyncEnumerable<FileUploadStatus> WatchAsync(
        long id,
        FileUploadStatus current,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (current.State is FileUploadState.Completed or FileUploadState.Failed)
        {
            yield return current;
            yield break;
        }

        var channel = Channel.CreateUnbounded<FileUploadStatus>();
        _channels[id] = channel;

        try
        {
            yield return current;

            await foreach (var status in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return status;
                if (status.State is FileUploadState.Completed or FileUploadState.Failed)
                    yield break;
            }
        }
        finally
        {
            _channels.TryRemove(id, out _);
        }
    }
}
