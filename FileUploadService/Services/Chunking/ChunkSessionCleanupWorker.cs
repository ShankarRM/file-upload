using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Chunking;

public sealed class ChunkSessionCleanupWorker(
    IChunkSessionStore sessionStore,
    IOptions<FileUploadOptions> options,
    IWebHostEnvironment env,
    ILogger<ChunkSessionCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(options.Value.ChunkSessionCleanupIntervalMinutes);
        using var timer = new PeriodicTimer(interval);

        do
        {
            var maxAge = TimeSpan.FromMinutes(options.Value.ChunkSessionTimeoutMinutes);
            var expired = sessionStore.RemoveExpired(maxAge);
            if (expired.Count == 0)
                continue;

            var chunkDir = Path.IsPathRooted(options.Value.ChunkPath)
                ? options.Value.ChunkPath
                : Path.Combine(env.ContentRootPath, options.Value.ChunkPath);

            foreach (var session in expired)
            {
                for (int i = 0; i < session.TotalChunks; i++)
                {
                    var chunkPath = Path.Combine(chunkDir, $"{session.SessionId}_{i}.chunk");
                    try
                    {
                        File.Delete(chunkPath);
                    }
                    catch (IOException ex)
                    {
                        logger.LogWarning(ex, "Failed to delete orphaned chunk file {ChunkPath}", chunkPath);
                    }
                }
                logger.LogInformation("Removed expired chunk session {SessionId} ({FileName})", session.SessionId, session.FileName);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
