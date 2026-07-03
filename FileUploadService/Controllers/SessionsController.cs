using FileUploadService.Models;
using FileUploadService.Services.Chunking;
using FileUploadService.Services.Queue;
using FileUploadService.Services.Shared;
using FileUploadService.Services.Status;
using IdGen;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FileUploadService.Controllers;

public sealed record InitSessionRequest(string FileName, long TotalSize, int TotalChunks);
public sealed record InitSessionResponse(string SessionId, int RecommendedChunkSizeBytes, int TotalChunks);
public sealed record ChunkAckResponse(string SessionId, int ChunkIndex, int[] ReceivedChunks);

[ApiController]
[Route("api/files/sessions")]
public sealed class SessionsController(
    IChunkSessionStore sessionStore,
    IFileUploadQueue queue,
    IFileUploadStatusStore statusStore,
    IOptions<FileUploadOptions> options,
    IWebHostEnvironment env,
    IdGenerator idGenerator) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<InitSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<InitSessionResponse> InitSession([FromBody] InitSessionRequest request)
    {
        if (request.TotalSize <= 0 || request.TotalSize > options.Value.MaxFileSizeBytes)
            return BadRequest($"TotalSize must be between 1 and {options.Value.MaxFileSizeBytes} bytes.");

        var sessionId = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(ResolveChunkPath());
        var chunkSize = options.Value.RecommendedChunkSizeBytes;
        var totalChunks = (int)Math.Max(1, Math.Ceiling((double)request.TotalSize / chunkSize));
        sessionStore.Create(sessionId, Path.GetFileName(request.FileName), request.TotalSize, totalChunks);
        return Ok(new InitSessionResponse(sessionId, chunkSize, totalChunks));
    }

    [HttpGet("{sessionId}")]
    [ProducesResponseType<ChunkSession>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<ChunkSession> GetSession(string sessionId)
    {
        var session = sessionStore.Get(sessionId);
        if (session is null) return NotFound();
        return Ok(session);
    }

    [HttpPut("{sessionId}/chunks/{chunkIndex:int}")]
    [Consumes("application/octet-stream")]
    [ProducesResponseType<ChunkAckResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ChunkAckResponse>> UploadChunk(
        string sessionId, int chunkIndex, CancellationToken cancellationToken)
    {
        var session = sessionStore.Get(sessionId);
        if (session is null) return NotFound();
        if (chunkIndex < 0 || chunkIndex >= session.TotalChunks)
            return BadRequest($"Chunk index must be 0–{session.TotalChunks - 1}.");

        var chunkPath = Path.Combine(ResolveChunkPath(), $"{sessionId}_{chunkIndex}.chunk");
        await using (var file = System.IO.File.Create(chunkPath))
            await Request.Body.CopyToAsync(file, cancellationToken);

        var updated = sessionStore.MarkChunkReceived(sessionId, chunkIndex);
        return Ok(new ChunkAckResponse(sessionId, chunkIndex, updated.ReceivedChunks.ToArray()));
    }

    [HttpPost("{sessionId}/complete")]
    [ProducesResponseType<FileUploadResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<FileUploadResponse>> CompleteSession(
        string sessionId, CancellationToken cancellationToken)
    {
        var session = sessionStore.Get(sessionId);
        if (session is null) return NotFound();

        if (session.ReceivedChunks.Count != session.TotalChunks)
        {
            var missing = Enumerable.Range(0, session.TotalChunks).Except(session.ReceivedChunks).ToArray();
            return BadRequest(new { message = "Not all chunks received.", missingChunks = missing });
        }

        var id = idGenerator.CreateId();
        var createdAt = DateTimeOffset.UtcNow;
        var queueDir = ResolvePath(options.Value.QueuePath);
        Directory.CreateDirectory(queueDir);
        var assembledPath = Path.Combine(queueDir, $"{id}.upload");
        var chunkDir = ResolveChunkPath();

        await using (var output = System.IO.File.Create(assembledPath))
        {
            for (int i = 0; i < session.TotalChunks; i++)
            {
                var chunkPath = Path.Combine(chunkDir, $"{sessionId}_{i}.chunk");
                await using var chunk = System.IO.File.OpenRead(chunkPath);
                await chunk.CopyToAsync(output, cancellationToken);
            }
        }

        for (int i = 0; i < session.TotalChunks; i++)
            System.IO.File.Delete(Path.Combine(chunkDir, $"{sessionId}_{i}.chunk"));
        sessionStore.Remove(sessionId);

        var status = statusStore.Create(id, session.FileName, session.TotalSize, createdAt);
        await queue.QueueAsync(new QueuedFileUpload(id, session.FileName, assembledPath, session.TotalSize, createdAt), cancellationToken);

        var statusUrl = Url.ActionLink("GetStatus", "Files", new { id = status.Id }) ?? $"/api/files/{status.Id}";
        var response = new FileUploadResponse(status.Id, status.FileName, status.Length, status.State, statusUrl);
        return Accepted(response.StatusUrl, response);
    }

    private string ResolveChunkPath() => ResolvePath(options.Value.ChunkPath);
    private string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(env.ContentRootPath, path);
}
