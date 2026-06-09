using FileUploadService.Models;

namespace FileUploadService.Services.Progress;

public interface IUploadProgressNotifier
{
    void Notify(FileUploadStatus status);

    IAsyncEnumerable<FileUploadStatus> WatchAsync(
        long id,
        FileUploadStatus current,
        CancellationToken cancellationToken);
}
