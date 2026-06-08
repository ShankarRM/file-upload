namespace FileUploadService.Models;

public sealed record FileUploadResponse(
    long Id,
    string FileName,
    long Length,
    FileUploadState State,
    string StatusUrl);
