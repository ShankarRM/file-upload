using FileUploadService.Models;
using FileUploadService.Services.Queue;
using FileUploadService.Services.Shared;
using FileUploadService.Services.Status;
using IdGen;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Acceptance;

public sealed class FileUploadHandler : IFileUploadHandler
{
    private readonly IFileUploadQueue _queue;
    private readonly IFileUploadStatusStore _statusStore;
    private readonly FileUploadOptions _options;
    private readonly IWebHostEnvironment _environment;
    private readonly IdGenerator _idGenerator;

    public FileUploadHandler(
        IFileUploadQueue queue,
        IFileUploadStatusStore statusStore,
        IOptions<FileUploadOptions> options,
        IWebHostEnvironment environment,
        IdGenerator idGenerator)
    {
        _queue = queue;
        _statusStore = statusStore;
        _options = options.Value;
        _environment = environment;
        _idGenerator = idGenerator;
    }

    public async Task<FileAcceptResult> AcceptAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length == 0)
            return new FileAcceptResult("A non-empty file is required.", null);

        if (file.Length > _options.MaxFileSizeBytes)
            return new FileAcceptResult($"File size cannot exceed {_options.MaxFileSizeBytes} bytes.", null);

        var id = _idGenerator.CreateId();
        var createdAt = DateTimeOffset.UtcNow;
        var safeFileName = Path.GetFileName(file.FileName);
        var queuedPath = Path.Combine(ResolvePath(_options.QueuePath), $"{id}.upload");

        Directory.CreateDirectory(Path.GetDirectoryName(queuedPath)!);

        await using (var stream = System.IO.File.Create(queuedPath))
        {
            await file.CopyToAsync(stream, cancellationToken);
        }

        var status = _statusStore.Create(id, safeFileName, file.Length, createdAt);
        await _queue.QueueAsync(new QueuedFileUpload(id, safeFileName, queuedPath, file.Length, createdAt), cancellationToken);

        return new FileAcceptResult(null, status);
    }

    private string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(_environment.ContentRootPath, path);
}
