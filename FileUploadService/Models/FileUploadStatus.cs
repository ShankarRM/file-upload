using System.Text.Json.Serialization;

namespace FileUploadService.Models;


public enum FileUploadState
{
    Queued,
    Processing,
    Scanning,
    Completed,
    Failed
}

public sealed record FileUploadStatus(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    long Id,
    string FileName,
    long Length,
    FileUploadState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    [property: JsonIgnore] string? StoredPath = null,
    string? Error = null,
    string? DownloadUrl = null,
    int? ScanProgress = null,
    long? CompressedSize = null,
    [property: JsonIgnore] ThumbnailBlobNames? ThumbnailBlobNames = null,
    ThumbnailUrls? Thumbnails = null);
