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

[ApiController]
[Route("api/files")]
public sealed class FilesController(
    IFileUploadHandler handler,
    IFileUploadStatusStore statusStore,
    IAzureBlobStorageService blobService,
    IOptions<AzureBlobOptions> blobOptions,
    IUploadProgressNotifier progressNotifier) : ControllerBase
{
    private static readonly JsonSerializerOptions _sseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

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

    [HttpGet("{id:long}")]
    [ProducesResponseType<FileUploadStatus>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<FileUploadStatus> GetStatus(long id)
    {
        var status = statusStore.Get(id);
        if (status is null) return NotFound();

        if (status.State == FileUploadState.Completed && status.StoredPath is not null)
        {
            var sasUrl = blobService.GenerateSasUrl(
                status.StoredPath,
                TimeSpan.FromMinutes(blobOptions.Value.SasExpiryMinutes));
            status = status with { DownloadUrl = sasUrl.ToString() };
        }

        return Ok(status);
    }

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
        Response.Headers["X-Accel-Buffering"] = "no";

        await foreach (var s in progressNotifier.WatchAsync(id, status, cancellationToken))
        {
            var payload = s;
            if (payload.State == FileUploadState.Completed && payload.StoredPath is not null)
            {
                var sasUrl = blobService.GenerateSasUrl(
                    payload.StoredPath,
                    TimeSpan.FromMinutes(blobOptions.Value.SasExpiryMinutes));
                payload = payload with { DownloadUrl = sasUrl.ToString() };
            }

            var json = JsonSerializer.Serialize(payload, _sseJsonOptions);
            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);

            if (s.State is FileUploadState.Completed or FileUploadState.Failed)
                break;
        }
    }
}
