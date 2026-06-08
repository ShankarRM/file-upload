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
    long Id,
    string FileName,
    long Length,
    FileUploadState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    [property: JsonIgnore] string? StoredPath = null,
    string? Error = null,
    string? DownloadUrl = null);
