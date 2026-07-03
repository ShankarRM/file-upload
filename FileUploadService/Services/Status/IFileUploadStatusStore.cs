using FileUploadService.Models;

namespace FileUploadService.Services.Status;


public interface IFileUploadStatusStore
{
    FileUploadStatus Create(long id, string fileName, long length, DateTimeOffset createdAt);

    FileUploadStatus? Get(long id);

    FileUploadStatus MarkProcessing(long id);

    FileUploadStatus MarkScanning(long id);

    FileUploadStatus MarkCompleted(long id, string storedPath);

    FileUploadStatus MarkFailed(long id, string error);

    FileUploadStatus MarkCompressed(long id, long compressedSize);

    FileUploadStatus MarkThumbnailed(long id, ThumbnailBlobNames blobNames);
}
