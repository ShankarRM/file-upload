namespace FileUploadService.Services.Chunking;

public sealed record ChunkSession(
    string SessionId,
    string FileName,
    long TotalSize,
    int TotalChunks,
    IReadOnlySet<int> ReceivedChunks,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt);

public interface IChunkSessionStore
{
    ChunkSession Create(string sessionId, string fileName, long totalSize, int totalChunks);
    ChunkSession? Get(string sessionId);
    ChunkSession MarkChunkReceived(string sessionId, int chunkIndex);
    void Remove(string sessionId);
    IReadOnlyList<ChunkSession> RemoveExpired(TimeSpan maxAge);
}
