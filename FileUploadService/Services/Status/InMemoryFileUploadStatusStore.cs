using System.Collections.Concurrent;
using FileUploadService.Models;

namespace FileUploadService.Services.Status;

public sealed class InMemoryFileUploadStatusStore : IFileUploadStatusStore
{
    private readonly ConcurrentDictionary<long, FileUploadStatus> _uploads = new();

    public FileUploadStatus Create(long id, string fileName, long length, DateTimeOffset createdAt)
    {
        var status = new FileUploadStatus(
            id,
            fileName,
            length,
            FileUploadState.Queued,
            createdAt,
            createdAt);

        if (!_uploads.TryAdd(id, status))
        {
            throw new InvalidOperationException($"Upload status already exists for id '{id}'.");
        }

        return status;
    }

    public FileUploadStatus? Get(long id)
    {
        return _uploads.GetValueOrDefault(id);
    }

    public FileUploadStatus MarkProcessing(long id)
    {
        return Update(id, current => current with
        {
            State = FileUploadState.Processing,
            UpdatedAt = DateTimeOffset.UtcNow,
            Error = null
        });
    }

    public FileUploadStatus MarkScanning(long id)
    {
        return Update(id, current => current with
        {
            State = FileUploadState.Scanning,
            UpdatedAt = DateTimeOffset.UtcNow,
            Error = null
        });
    }

    public FileUploadStatus MarkCompleted(long id, string storedPath)
    {
        return Update(id, current => current with
        {
            State = FileUploadState.Completed,
            UpdatedAt = DateTimeOffset.UtcNow,
            StoredPath = storedPath,
            Error = null
        });
    }

    public FileUploadStatus MarkFailed(long id, string error)
    {
        return Update(id, current => current with
        {
            State = FileUploadState.Failed,
            UpdatedAt = DateTimeOffset.UtcNow,
            Error = error
        });
    }

    public FileUploadStatus MarkCompressed(long id, long compressedSize) =>
        Update(id, current => current with { CompressedSize = compressedSize, UpdatedAt = DateTimeOffset.UtcNow });

    public FileUploadStatus MarkThumbnailed(long id, ThumbnailBlobNames blobNames) =>
        Update(id, current => current with { ThumbnailBlobNames = blobNames, UpdatedAt = DateTimeOffset.UtcNow });

    private FileUploadStatus Update(long id, Func<FileUploadStatus, FileUploadStatus> update)
    {
        while (true)
        {
            if (!_uploads.TryGetValue(id, out var current))
            {
                throw new KeyNotFoundException($"Upload status was not found for id '{id}'.");
            }

            var next = update(current);
            if (_uploads.TryUpdate(id, next, current))
            {
                return next;
            }
        }
    }
}
