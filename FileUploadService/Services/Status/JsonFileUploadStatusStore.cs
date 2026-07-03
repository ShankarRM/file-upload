using System.Text.Json;
using System.Text.Json.Serialization;
using FileUploadService.Models;

namespace FileUploadService.Services.Status;

public sealed class JsonFileUploadStatusStore : IFileUploadStatusStore, IDisposable
{
    private sealed record PersistedStatus(
        long Id, string FileName, long Length, FileUploadState State,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
        string? StoredPath, string? Error,
        long? CompressedSize = null,
        ThumbnailBlobNames? ThumbnailBlobNames = null)
    {
        public FileUploadStatus ToStatus() =>
            new(Id, FileName, Length, State, CreatedAt, UpdatedAt, StoredPath, Error,
                CompressedSize: CompressedSize, ThumbnailBlobNames: ThumbnailBlobNames);

        public static PersistedStatus FromStatus(FileUploadStatus s) =>
            new(s.Id, s.FileName, s.Length, s.State, s.CreatedAt, s.UpdatedAt, s.StoredPath, s.Error,
                s.CompressedSize, s.ThumbnailBlobNames);
    }

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly ReaderWriterLockSlim _lock = new();
    private Dictionary<long, FileUploadStatus> _cache;

    public JsonFileUploadStatusStore(IWebHostEnvironment env)
    {
        _filePath = Path.Combine(env.ContentRootPath, "App_Data", "upload-status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        _cache = Load();
    }

    public FileUploadStatus Create(long id, string fileName, long length, DateTimeOffset createdAt)
    {
        var status = new FileUploadStatus(id, fileName, length, FileUploadState.Queued, createdAt, createdAt);

        _lock.EnterWriteLock();
        try
        {
            if (!_cache.TryAdd(id, status))
                throw new InvalidOperationException($"Upload status already exists for id '{id}'.");
            Save();
        }
        finally { _lock.ExitWriteLock(); }

        return status;
    }

    public FileUploadStatus? Get(long id)
    {
        _lock.EnterReadLock();
        try { return _cache.GetValueOrDefault(id); }
        finally { _lock.ExitReadLock(); }
    }

    public FileUploadStatus MarkProcessing(long id) =>
        Update(id, s => s with { State = FileUploadState.Processing, UpdatedAt = DateTimeOffset.UtcNow, Error = null });

    public FileUploadStatus MarkScanning(long id) =>
        Update(id, s => s with { State = FileUploadState.Scanning, UpdatedAt = DateTimeOffset.UtcNow, Error = null });

    public FileUploadStatus MarkCompleted(long id, string storedPath) =>
        Update(id, s => s with { State = FileUploadState.Completed, UpdatedAt = DateTimeOffset.UtcNow, StoredPath = storedPath, Error = null });

    public FileUploadStatus MarkFailed(long id, string error) =>
        Update(id, s => s with { State = FileUploadState.Failed, UpdatedAt = DateTimeOffset.UtcNow, Error = error });

    public FileUploadStatus MarkCompressed(long id, long compressedSize) =>
        Update(id, s => s with { CompressedSize = compressedSize, UpdatedAt = DateTimeOffset.UtcNow });

    public FileUploadStatus MarkThumbnailed(long id, ThumbnailBlobNames blobNames) =>
        Update(id, s => s with { ThumbnailBlobNames = blobNames, UpdatedAt = DateTimeOffset.UtcNow });

    private FileUploadStatus Update(long id, Func<FileUploadStatus, FileUploadStatus> update)
    {
        _lock.EnterWriteLock();
        try
        {
            if (!_cache.TryGetValue(id, out var current))
                throw new KeyNotFoundException($"Upload status not found for id '{id}'.");
            var next = update(current);
            _cache[id] = next;
            Save();
            return next;
        }
        finally { _lock.ExitWriteLock(); }
    }

    private Dictionary<long, FileUploadStatus> Load()
    {
        if (!File.Exists(_filePath)) return new();
        var json = File.ReadAllText(_filePath);
        var persisted = JsonSerializer.Deserialize<Dictionary<long, PersistedStatus>>(json, _jsonOptions) ?? new();
        return persisted.ToDictionary(kv => kv.Key, kv => kv.Value.ToStatus());
    }

    private void Save()
    {
        var persisted = _cache.ToDictionary(kv => kv.Key, kv => PersistedStatus.FromStatus(kv.Value));
        var json = JsonSerializer.Serialize(persisted, _jsonOptions);
        File.WriteAllText(_filePath, json);
    }

    public void Dispose() => _lock.Dispose();
}
