using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;
using nClam;

namespace FileUploadService.Services.Scanning;

// Scans file streams via ClamAV daemon over TCP (clamd protocol, default port 3310).
// ClamAV must be running and healthy before any scan is attempted — check /health endpoint.
public sealed class ClamAvScanService : IVirusScanService
{
    private readonly ClamClient _client;   // reused across scans — one TCP connection, not one per scan
    private readonly int _timeoutSeconds;

    public ClamAvScanService(IOptions<ClamAvOptions> options)
    {
        _client = new ClamClient(options.Value.Host, options.Value.Port)
        {
            MaxStreamSize = long.MaxValue  // no client-side size cap — enforced upstream by [RequestSizeLimit]
        };
        _timeoutSeconds = options.Value.TimeoutSeconds;
    }

    public async Task<VirusScanResult> ScanAsync(Stream stream, CancellationToken cancellationToken)
    {
        // layer a scan timeout on top of the caller's cancellation token
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));

        var result = await _client.SendAndScanFileAsync(stream, cts.Token);

        return result.Result switch
        {
            ClamScanResults.Clean         => new VirusScanResult(true, null),
            ClamScanResults.VirusDetected => new VirusScanResult(false, result.InfectedFiles?.FirstOrDefault()?.VirusName ?? "Unknown"),
            _                             => throw new InvalidOperationException($"ClamAV scan error: {result.RawResult}") // throw so message retries — never silently treat a scan error as clean
        };
    }
}
