using System.IO.Compression;

namespace CompressionWorker.Services;

public sealed class GZipFileCompressor
{
    private static readonly HashSet<string> _compressible = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain", "text/html", "text/css", "text/csv", "text/xml",
        "application/json", "application/xml", "application/javascript",
        "application/x-javascript", "text/javascript"
    };

    public bool ShouldCompress(string contentType)
    {
        var baseType = contentType.Split(';')[0].Trim();
        return _compressible.Contains(baseType) || baseType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<MemoryStream> CompressAsync(Stream input, CancellationToken cancellationToken)
    {
        var output = new MemoryStream();
        await using var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true);
        await input.CopyToAsync(gzip, cancellationToken);
        await gzip.FlushAsync(cancellationToken);
        output.Position = 0;
        return output;
    }
}
