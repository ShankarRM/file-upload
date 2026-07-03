using System.Collections.Concurrent;

namespace FileUploadService.Services.Chunking;

public sealed class InMemoryChunkSessionStore : IChunkSessionStore
{
    private readonly ConcurrentDictionary<string, ChunkSession> _sessions = new();

    public ChunkSession Create(string sessionId, string fileName, long totalSize, int totalChunks)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new ChunkSession(sessionId, fileName, totalSize, totalChunks, new HashSet<int>(), now, now);
        if (!_sessions.TryAdd(sessionId, session))
            throw new InvalidOperationException($"Chunk session '{sessionId}' already exists.");
        return session;
    }

    public ChunkSession? Get(string sessionId) => _sessions.GetValueOrDefault(sessionId);

    public ChunkSession MarkChunkReceived(string sessionId, int chunkIndex)
    {
        while (true)
        {
            if (!_sessions.TryGetValue(sessionId, out var current))
                throw new KeyNotFoundException($"Chunk session '{sessionId}' not found.");

            var updatedSet = new HashSet<int>(current.ReceivedChunks) { chunkIndex };
            var next = current with { ReceivedChunks = updatedSet, LastActivityAt = DateTimeOffset.UtcNow };
            if (_sessions.TryUpdate(sessionId, next, current))
                return next;
        }
    }

    public void Remove(string sessionId) => _sessions.TryRemove(sessionId, out _);

    public IReadOnlyList<ChunkSession> RemoveExpired(TimeSpan maxAge)
    {
        var cutoff = DateTimeOffset.UtcNow - maxAge;
        var expired = _sessions.Values.Where(s => s.LastActivityAt < cutoff).ToList();
        foreach (var session in expired)
            _sessions.TryRemove(session.SessionId, out _);
        return expired;
    }
}
