using System.Text.Json;
using System.Text.Json.Serialization;
using FileUploadService.Models;
using FileUploadService.Services.Acceptance;
using FileUploadService.Services.Progress;
using FileUploadService.Services.Shared;
using FileUploadService.Services.Status;
using FileUploadService.Services.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FileUploadService.Controllers;

/// <summary>Manages file upload lifecycle: accept, status polling, download redirect, and SSE progress stream.</summary>
[ApiController]
[Route("api/files")]
public sealed class FilesController(
    IFileUploadHandler handler,
    IFileUploadStatusStore statusStore,
    IAzureBlobStorageService blobService,
    IOptions<AzureBlobOptions> blobOptions,
    IUploadProgressNotifier progressNotifier) : ControllerBase
{
    // CamelCase enum names required by the React client; shared across SSE and status responses.
    private static readonly JsonSerializerOptions _sseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Accepts a file, enqueues it for virus scan + blob upload, and returns 202 with a status URL.</summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<FileUploadResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<FileUploadResponse>> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        var result = await handler.AcceptAsync(file, cancellationToken);

        if (result.ValidationError is not null)
            return BadRequest(result.ValidationError);

        var status = result.Status!;
        var response = new FileUploadResponse(
            status.Id,
            status.FileName,
            status.Length,
            status.State,
            Url.ActionLink(nameof(GetStatus), values: new { id = status.Id }) ?? $"/api/files/{status.Id}");

        return Accepted(response.StatusUrl, response);
    }

    /// <summary>Returns current upload status; injects a short-lived SAS download URL when the file is completed.</summary>
    [HttpGet("{id:long}")]
    [ProducesResponseType<FileUploadStatus>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<FileUploadStatus> GetStatus(long id)
    {
        var status = statusStore.Get(id);
        if (status is null) return NotFound();
        return Ok(InjectSasUrls(status));
    }

    /// <summary>Returns a short-lived SAS URL as JSON so clients can issue Range requests for resumable download.</summary>
    [HttpGet("{id:long}/download-url")]
    [ProducesResponseType<DownloadUrlResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<DownloadUrlResponse> GetDownloadUrl(long id)
    {
        var status = statusStore.Get(id);
        if (status is null) return NotFound();
        if (status.State != FileUploadState.Completed || status.StoredPath is null)
            return Conflict("File is not yet available for download.");

        var url = blobService.GenerateSasUrl(
            status.StoredPath,
            TimeSpan.FromMinutes(blobOptions.Value.SasExpiryMinutes));
        return Ok(new DownloadUrlResponse(url.ToString(), status.Length));
    }

    /// <summary>Issues a 302 redirect to a short-lived Azure Blob SAS URL for direct download.</summary>
    [HttpGet("{id:long}/download")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult GetSignedUrl(long id)
    {
        var status = statusStore.Get(id);
        if (status is null) return NotFound();
        if (status.State != FileUploadState.Completed || status.StoredPath is null)
            return Conflict("File is not yet available for download.");

        var url = blobService.GenerateSasUrl(
            status.StoredPath,
            TimeSpan.FromMinutes(blobOptions.Value.SasExpiryMinutes));

        return Redirect(url.ToString());
    }

    /// <summary>
    /// Streams upload progress as Server-Sent Events (text/event-stream).
    /// Emits a JSON <see cref="FileUploadStatus"/> event per state transition; closes stream on Completed or Failed.
    /// </summary>
    [HttpGet("{id:long}/progress")]
    public async Task StreamProgress(long id, CancellationToken cancellationToken)
    {
        var status = statusStore.Get(id);
        if (status is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Response.Headers["Content-Type"] = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        // Disable Nginx proxy buffering so events reach the client immediately.
        Response.Headers["X-Accel-Buffering"] = "no";

        await foreach (var s in progressNotifier.WatchAsync(id, status, cancellationToken))
        {
            var json = JsonSerializer.Serialize(InjectSasUrls(s), _sseJsonOptions);
            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);

            if (s.State is FileUploadState.Completed or FileUploadState.Failed)
                break;
        }
    }

    private FileUploadStatus InjectSasUrls(FileUploadStatus status)
    {
        var expiry = TimeSpan.FromMinutes(blobOptions.Value.SasExpiryMinutes);

        if (status.State == FileUploadState.Completed && status.StoredPath is not null)
            status = status with { DownloadUrl = blobService.GenerateSasUrl(status.StoredPath, expiry).ToString() };

        if (status.ThumbnailBlobNames is not null)
            status = status with
            {
                Thumbnails = new ThumbnailUrls(
                    blobService.GenerateSasUrl(status.ThumbnailBlobNames.Large, expiry).ToString(),
                    blobService.GenerateSasUrl(status.ThumbnailBlobNames.Small, expiry).ToString(),
                    blobService.GenerateSasUrl(status.ThumbnailBlobNames.Xs, expiry).ToString())
            };

        return status;
    }
}
