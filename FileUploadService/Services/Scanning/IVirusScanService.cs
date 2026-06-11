namespace FileUploadService.Services.Scanning;

// ThreatName is null when IsClean = true; populated with virus name when infected
public sealed record VirusScanResult(bool IsClean, string? ThreatName);

public interface IVirusScanService
{
    // stream position must be 0 on entry — caller resets after any prior read
    Task<VirusScanResult> ScanAsync(Stream stream, CancellationToken cancellationToken);
}
