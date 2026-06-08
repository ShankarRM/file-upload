namespace FileUploadService.Services.Queue;

public sealed record QueuedFileUpload(
    long Id,
    string OriginalFileName,
    string QueuedPath,
    long Length,
    DateTimeOffset CreatedAt);
