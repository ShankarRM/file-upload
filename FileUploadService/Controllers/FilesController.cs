using Microsoft.AspNetCore.Mvc;

namespace FileUploadService.Controllers;

[ApiController]
[Route("api/files")]
public sealed class FilesController : ControllerBase
{
    private const long MaxFileSizeBytes = 50 * 1024 * 1024;

    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest("A non-empty file is required.");

        if (file.Length > MaxFileSizeBytes)
            return BadRequest($"File size cannot exceed {MaxFileSizeBytes} bytes.");

        var uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "uploads");
        Directory.CreateDirectory(uploadsPath);

        var safeFileName = Path.GetFileName(file.FileName);
        var storedPath = Path.Combine(uploadsPath, $"{Guid.NewGuid()}_{safeFileName}");

        await using var stream = System.IO.File.Create(storedPath);
        await file.CopyToAsync(stream, cancellationToken);

        return Ok(new { fileName = safeFileName, size = file.Length });
    }
}
