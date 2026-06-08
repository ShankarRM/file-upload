using FileUploadService.Models;

namespace FileUploadService.Services.Acceptance;

public interface IFileUploadHandler
{
    Task<FileAcceptResult> AcceptAsync(IFormFile file, CancellationToken cancellationToken);
}

public sealed record FileAcceptResult(string? ValidationError, FileUploadStatus? Status);
