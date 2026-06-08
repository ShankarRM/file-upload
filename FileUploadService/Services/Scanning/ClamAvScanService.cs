using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;
using nClam;

namespace FileUploadService.Services.Scanning;

public sealed class ClamAvScanService : IVirusScanService
{
    private readonly ClamAvOptions _options;

    public ClamAvScanService(IOptions<ClamAvOptions> options)
    {
        _options = options.Value;
    }

    public async Task<VirusScanResult> ScanAsync(Stream stream, CancellationToken cancellationToken)
    {
        var client = new ClamClient(_options.Host, _options.Port)
        {
            MaxStreamSize = long.MaxValue
        };

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        var result = await client.SendAndScanFileAsync(stream, cts.Token);

        return result.Result switch
        {
            ClamScanResults.Clean => new VirusScanResult(true, null),
            ClamScanResults.VirusDetected => new VirusScanResult(false, result.InfectedFiles?.FirstOrDefault()?.VirusName ?? "Unknown"),
            _ => throw new InvalidOperationException($"ClamAV scan error: {result.RawResult}")
        };
    }
}
