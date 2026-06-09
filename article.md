# From 30 Lines to Production: How a File Upload Service Evolves

Every file upload feature starts the same way. A controller, a `IFormFile`, and the naive belief that writing to disk is enough. It isn't. Here's how a real upload service evolves across five distinct phases — and more importantly, *why* each phase happens.

The full source is tagged by phase if you want to follow along: `git checkout phase-1` through `phase-5`.

---

## Phase 1: The Honest Starting Point

The first version does exactly one thing:

```csharp
[HttpPost]
[Consumes("multipart/form-data")]
public async Task<IActionResult> Upload(IFormFile file, CancellationToken cancellationToken)
{
    if (file is null || file.Length == 0)
        return BadRequest("A non-empty file is required.");

    var uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "uploads");
    Directory.CreateDirectory(uploadsPath);

    var safeFileName = Path.GetFileName(file.FileName);
    var storedPath = Path.Combine(uploadsPath, $"{Guid.NewGuid()}_{safeFileName}");

    await using var stream = System.IO.File.Create(storedPath);
    await file.CopyToAsync(stream, cancellationToken);

    return Ok(new { fileName = safeFileName, size = file.Length });
}
```

This is fine as a sketch. It's not fine in production.

The problem isn't correctness — it's coupling. The HTTP request thread blocks until every byte is written to disk. If you later need to scan for viruses, move to cloud storage, or run post-processing, you bolt it directly onto this request, and your p99 latency climbs with every feature you add.

The instinct to "just add it here" is strong. Resist it early.

---

## Phase 2: Decouple with a Bounded Channel

The core insight of phase 2 is that *accepting* a file and *processing* it are separate concerns. The request thread should do as little as possible: validate, persist the raw bytes somewhere safe, record intent, and return 202. A background worker handles everything else.

The queue that connects them is a `System.Threading.Channels.Channel<T>`:

```csharp
var capacity = Math.Max(1, options.Value.ChannelCapacity);
_channel = Channel.CreateBounded<QueuedFileUpload>(new BoundedChannelOptions(capacity)
{
    FullMode = BoundedChannelFullMode.Wait,
    SingleReader = true,
    SingleWriter = false
});
```

`FullMode = Wait` is the key decision. When the channel hits its 100-item capacity, `WriteAsync` on the producer side will *back-pressure* — it awaits until space opens. The upload endpoint blocks (within its own async context) rather than silently dropping work or blowing up memory. You get natural flow control without any external broker.

`SingleReader = true` is a promise to the runtime that only one consumer calls `ReadAllAsync`. The channel uses this hint to skip some synchronization overhead internally.

The worker is a `BackgroundService` that loops forever:

```csharp
protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    await Task.Yield();

    await foreach (var upload in _queue.DequeueAllAsync(stoppingToken))
    {
        await ProcessAsync(upload, stoppingToken);
    }
}
```

`await Task.Yield()` at the top is non-obvious but deliberate. Without it, `ExecuteAsync` runs synchronously until its first `await`, which means it can block the host startup sequence. Yielding immediately lets the host finish registering services before the loop starts consuming.

### Snowflake IDs instead of GUIDs

Phase 2 also introduces a custom ID generator. The reason is practical: GUIDs are random and don't sort by time. When you have hundreds of uploads in a status store and want to page through them in insertion order, a GUID-keyed dictionary is useless.

A Snowflake ID packs a millisecond timestamp, a machine ID, and a per-millisecond sequence counter into a 64-bit long:

```
[41 bits: ms since custom epoch] [10 bits: machine ID] [12 bits: sequence]
```

The result is a `long` that's:
- **Sortable by time** — larger ID means later upload
- **k-sortable** — IDs within the same millisecond are close together, not scattered
- **Compact** — fits in a URL path segment without encoding
- **Collision-safe** — 4,095 IDs per millisecond per machine before the generator spins to the next millisecond

```csharp
public long NewId()
{
    lock (_lock)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Epoch;

        if (timestamp == _lastTimestamp)
        {
            _sequence = (_sequence + 1) & MaxSequence;
            if (_sequence == 0)
            {
                // Sequence exhausted — spin until next millisecond.
                while (timestamp <= _lastTimestamp)
                    timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Epoch;
            }
        }
        else
        {
            _sequence = 0;
        }

        _lastTimestamp = timestamp;

        return (timestamp << TimestampShift)
             | (_machineId << MachineIdShift)
             | _sequence;
    }
}
```

The spin on sequence exhaustion is the one ugly part. In practice, you'd need 4,096 simultaneous uploads in the same millisecond to hit it. At that throughput you have bigger problems.

---

## Phase 3: Status That Survives a Restart

Phase 2's `InMemoryFileUploadStatusStore` uses a `ConcurrentDictionary` with optimistic spin-update — no locks, compare-and-swap loop. This is fast and correct. It also means every status record vanishes on restart.

For most staging environments that's fine. For anything you actually care about, it's not.

Phase 3 swaps one line in `Program.cs`:

```csharp
// Before
builder.Services.AddSingleton<IFileUploadStatusStore, InMemoryFileUploadStatusStore>();

// After
builder.Services.AddSingleton<IFileUploadStatusStore, JsonFileUploadStatusStore>();
```

The `JsonFileUploadStatusStore` writes a JSON file on every state transition. It uses `ReaderWriterLockSlim` since multiple concurrent GETs (reads) shouldn't block each other, but writes are exclusive:

```csharp
public FileUploadStatus? Get(long id)
{
    _lock.EnterReadLock();
    try { return _cache.GetValueOrDefault(id); }
    finally { _lock.ExitReadLock(); }
}

private FileUploadStatus Update(long id, Func<FileUploadStatus, FileUploadStatus> update)
{
    _lock.EnterWriteLock();
    try
    {
        var next = update(_cache[id]);
        _cache[id] = next;
        Save();   // writes the full JSON file
        return next;
    }
    finally { _lock.ExitWriteLock(); }
}
```

Rewriting the full file on every update is fine when you have dozens or hundreds of uploads. It would not be fine at tens of thousands — at that point you'd replace this with a proper database. The value here is correctness and simplicity, not throughput.

---

## Phase 4: Move Storage to Azure Blob

Phase 2 and 3 moved processed files to a local `App_Data/uploads` folder. That works on a single machine. It breaks the moment you scale horizontally or need durable storage that outlives your VM.

Phase 4 replaces the local file move with a blob upload. The worker diff is instructive:

```csharp
// Phase 2: local file move
File.Move(upload.QueuedPath, storedPath, overwrite: false);
_statusStore.MarkCompleted(upload.Id, storedName);

// Phase 4: blob upload
await using var stream = File.OpenRead(upload.QueuedPath);
await _blobService.UploadAsync(stream, blobName, contentType, cancellationToken);
File.Delete(upload.QueuedPath);
_statusStore.MarkCompleted(upload.Id, blobName);
```

Notice what disappeared from the worker's constructor: `IOptions<FileUploadOptions>` and `IWebHostEnvironment`. Once storage is Azure's problem, the worker no longer needs to know about local paths. Fewer dependencies = clearer responsibility.

The controller gains a `/download` endpoint that returns a short-lived SAS URL rather than streaming bytes through the API tier:

```csharp
[HttpGet("{id:long}/download")]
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
```

The client gets a 302 and downloads directly from Azure. Your API tier never touches the payload bytes on the download path.

---

## Phase 5: Scan Before You Store

Phases 1–4 assume uploaded content is benign. Phase 5 stops assuming.

Every file gets scanned by ClamAV before it reaches blob storage. The worker grows a new `Scanning` state to give clients visibility:

```csharp
_statusStore.MarkProcessing(upload.Id);

await using var stream = File.OpenRead(upload.QueuedPath);

_statusStore.MarkScanning(upload.Id);
var scanResult = await _virusScanService.ScanAsync(stream, cancellationToken);

if (!scanResult.IsClean)
{
    stream.Position = 0;
    await _blobService.QuarantineAsync(stream, Path.GetFileName(upload.QueuedPath), cancellationToken);
    File.Delete(upload.QueuedPath);
    _statusStore.MarkFailed(upload.Id, $"Virus detected: {scanResult.ThreatName}");
    _logger.LogWarning("Virus detected in upload {UploadId}: {ThreatName}", upload.Id, scanResult.ThreatName);
    return;
}

stream.Position = 0;
await _blobService.UploadAsync(stream, blobName, contentType, cancellationToken);
```

Two things to notice:

**Stream position reset.** After the scan, `stream.Position` is at the end. Before quarantining or uploading you must reset to 0. Forgetting this sends Azure an empty payload — no exception, just a zero-byte blob.

**Infected files go somewhere, not nowhere.** `QuarantineAsync` writes the infected file to a separate, inaccessible container. This matters for incident response: if a threat bypasses the scanner later, you want the raw evidence. Deleting it outright destroys the chain of custody.

ClamAV runs as a sidecar via Docker:

```yaml
services:
  clamav:
    image: clamav/clamav-debian:stable
    ports:
      - "3310:3310"
    healthcheck:
      test: ["CMD", "clamdcheck.sh"]
      interval: 30s
      start_period: 120s
```

`start_period: 120s` is mandatory. ClamAV downloads its virus definition database on cold start — it takes a couple of minutes before it's ready to accept connections. Without `start_period`, the healthcheck fails immediately and your orchestrator kills the container in a loop.

Test the scanner locally with the EICAR test string — a standardized payload every AV vendor recognizes as a benign test virus:

```
X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*
```

Upload that file and watch the status transition to `Failed` with `"Virus detected: Eicar-Signature"`.

---

## The Shape of the Evolution

Looking back at the five phases, the pattern is consistent:

1. **Phase 1 → 2**: Decouple request handling from processing. The HTTP thread's job is acceptance, not execution.
2. **Phase 2 → 3**: Make state durable. Whatever you'd lose on restart should live somewhere persistent.
3. **Phase 3 → 4**: Replace local I/O with managed infrastructure. Local paths don't survive horizontal scale.
4. **Phase 4 → 5**: Add security where data crosses a trust boundary. User-uploaded content is untrusted by definition.

None of these jumps are big in terms of code. Each one is a clear response to a specific constraint that became real. That's usually how production systems actually get built — not by anticipating everything upfront, but by responding deliberately to the problems that actually materialize.

The tags are there if you want to `git diff phase-1 phase-5` and see the full delta at once.

---

*All code runs on ASP.NET Core 9 / .NET 9. The source is linked at the top of this post.*
