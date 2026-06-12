namespace FileUploadService.Services.Scanning;

// Wraps a readable stream and fires onProgress(0-100) when the reported percentage
// advances by at least ThresholdPct, avoiding SSE floods on large files.
internal sealed class ProgressTrackingStream(Stream inner, long totalBytes, Action<int> onProgress) : Stream
{
    private const int ThresholdPct = 5;

    private long _bytesRead;
    private int _lastReported = -1;

    public override bool CanRead  => inner.CanRead;
    public override bool CanSeek  => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length   => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }

    public override void Flush() => inner.Flush();
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => inner.SetLength(value);
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        var n = inner.Read(buffer, offset, count);
        Report(n);
        return n;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var n = await inner.ReadAsync(buffer, cancellationToken);
        Report(n);
        return n;
    }

    private void Report(int n)
    {
        if (n <= 0 || totalBytes <= 0) return;
        _bytesRead += n;
        var pct = (int)Math.Min(100, _bytesRead * 100 / totalBytes);
        if (pct - _lastReported < ThresholdPct && pct < 100) return;
        _lastReported = pct;
        onProgress(pct);
    }

    // Caller owns the inner stream lifetime — do not dispose it here.
    protected override void Dispose(bool disposing) => base.Dispose(disposing);
}
