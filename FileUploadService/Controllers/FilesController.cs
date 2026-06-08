using FileUploadService.Models;
using FileUploadService.Services.Acceptance;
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
    IOptions<AzureBlobOptions> blobOptions) : ControllerBase
{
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
}
