namespace FileUploadService.Services.Scanning;

public sealed record VirusScanResult(bool IsClean, string? ThreatName);

public interface IVirusScanService
{
    Task<VirusScanResult> ScanAsync(Stream stream, CancellationToken cancellationToken);
}
