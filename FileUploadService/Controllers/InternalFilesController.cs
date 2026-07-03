using FileUploadService.Models;
using FileUploadService.Services.Progress;
using FileUploadService.Services.Status;
using Microsoft.AspNetCore.Mvc;

namespace FileUploadService.Controllers;

public sealed record CompressionCallbackRequest(long CompressedSize);
public sealed record ThumbnailCallbackRequest(string LargeBlobName, string SmallBlobName, string XsBlobName);

[ApiController]
[Route("api/internal/files")]
public sealed class InternalFilesController(
    IFileUploadStatusStore statusStore,
    IUploadProgressNotifier notifier) : ControllerBase
{
    [HttpPost("{id:long}/compression")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult UpdateCompression(long id, [FromBody] CompressionCallbackRequest request)
    {
        try
        {
            var status = statusStore.MarkCompressed(id, request.CompressedSize);
            notifier.Notify(status);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("{id:long}/thumbnails")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult UpdateThumbnails(long id, [FromBody] ThumbnailCallbackRequest request)
    {
        try
        {
            var blobNames = new ThumbnailBlobNames(request.LargeBlobName, request.SmallBlobName, request.XsBlobName);
            var status = statusStore.MarkThumbnailed(id, blobNames);
            notifier.Notify(status);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
