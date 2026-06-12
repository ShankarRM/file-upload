# How to Build a File Upload Service That Doesn't Fall Apart Under Load

*A phase-by-phase walkthrough of decoupling, durability, and security in ASP.NET Core*

Every file upload feature starts the same way. A controller, an `IFormFile`, a call to `BlobClient.UploadAsync`. It works. Then requirements arrive — background processing, durability, virus scanning — and the simple version starts breaking in ways that weren't obvious upfront.

This is a walkthrough of how that service evolves across four phases. Each phase is a response to one specific problem. The point isn't to prescribe an order — your constraints will differ — it's to show the reasoning behind each decision so you can apply it to your own situation.

The full source is tagged by phase if you want to follow along: `git checkout phase-1` through `phase-4`.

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

    var blobName = $"{Guid.NewGuid()}{Path.GetExtension(file.FileName)}";
    var containerClient = new BlobContainerClient(_connectionString, _containerName);
    var blobClient = containerClient.GetBlobClient(blobName);

    await using var stream = file.OpenReadStream();
    await blobClient.UploadAsync(stream, cancellationToken: cancellationToken);

    return Ok(new { blobName, size = file.Length });
}
```

This is fine as a sketch. It's not fine in production.

The problem isn't correctness — it's coupling. `await blobClient.UploadAsync(...)` is async, so threads are not held during the upload. What *is* held is the HTTP response: the client waits for the blob write to complete before getting any reply. For a 1 MB file that's milliseconds. For a 50 MB file on a slow connection, it's tens of seconds of the client staring at a spinner.

That would be acceptable if the upload were the only step. It never stays the only step. Add virus scanning and the client now waits for the blob write *and* the scan. Add thumbnail generation and it waits for all three. Every feature you add to the request path becomes directly visible as latency to the caller. There's no way to add processing steps without making the upload feel slower.

The instinct to "just add it here" is strong. Resist it early.

**Trade-offs:**

| What you gain | What you give up |
|---|---|
| Zero infrastructure — no queue, no broker, no worker | Client waits for full processing before getting any response |
| Simplest possible mental model | p99 latency grows with every feature added to the request path |
| Easiest to debug — one call stack, one request | No retry — transient blob failure = failed request |

### Downloading: SAS URLs, not byte streaming

One thing phase 1 gets right: downloads never stream through the API tier. Instead of proxying bytes, the endpoint generates a short-lived SAS URL and returns a 302:

```
Flow:  Client  →  GET /api/files/{id}/download  →  Server
       Server  →  GenerateSasUri                →  302 with signed URL
       Client  →  follows redirect              →  downloads directly from Azure Blob
```

```csharp
[HttpGet("{id}/download")]
public ActionResult GetSignedUrl(string id)
{
    var blobClient = _containerClient.GetBlobClient(id);
    var sasBuilder = new BlobSasBuilder
    {
        BlobContainerName = _containerClient.Name,
        BlobName = id,
        Resource = "b",
        ExpiresOn = DateTimeOffset.UtcNow.AddMinutes(15)  // long enough to follow the redirect; short enough to limit exposure if the URL leaks
    };
    sasBuilder.SetPermissions(BlobSasPermissions.Read);
    return Redirect(blobClient.GenerateSasUri(sasBuilder).ToString());
}
```

The client receives a 302 and downloads directly from Azure. Your API server never touches the payload bytes on the download path. This keeps the API tier stateless and means download throughput scales with Azure, not with your VM count.

```
Why proxying costs more (the principle):

  When you proxy:  bytes travel  Blob → VM → Client
                   VM CPU buffers and streams each response
                   Each concurrent download holds a thread + memory
                   VM NIC and thread pool are both in the critical path

  With SAS URL:    bytes travel  Blob → Client (direct)
                   VM handles one HTTP redirect (~1 KB) per download
                   VM CPU, memory, and NIC are not in the download path

  Egress cost (unavoidable either way):
    data leaving Azure to the internet costs the same regardless of route
    300 GB/month × $0.087/GB = ~$26/month whether you proxy or redirect

  Where proxying adds cost:
    → Thread pressure: each concurrent download holds a thread for seconds
      (same problem as synchronous uploads — just on the download path)
    → Memory: response buffers for each concurrent stream
    → NIC saturation becomes a factor only at high concurrent load —
      not the common case, but the thread/memory pressure is universal

  The savings from SAS URLs are real. The exact dollar amount depends on
  your traffic profile. Plug in your own numbers:
    savings = (cost of VM needed to handle download load) - (cost of VM
               sized for your actual app workload, downloads excluded)
```

---

## Phase 2: Decouple with a Bounded Channel

The core insight of phase 2 is that *accepting* a file and *processing* it are separate concerns. The request thread should do as little as possible: validate, write the raw bytes to a temporary local path, record intent, and return 202. A background worker handles the blob upload and everything else.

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

`FullMode = Wait` is the key decision — when the channel is full, the producer blocks until space opens rather than dropping work. Natural backpressure, no external broker needed.

`SingleReader = true` lets the runtime skip synchronization on the read side. `SingleWriter = false` keeps the write side thread-safe — every concurrent upload request writes to the channel independently, so there's never just one writer.

```
Channel capacity math (capacity = 100, worker = 1 upload/sec):

  Burst absorption window:  100 items × 1 sec = 100 seconds
  Memory cost per message:  ~300 bytes (QueuedFileUpload struct + overhead)
  Total channel memory:     100 × 300 B = ~30 KB — negligible

  Backpressure kicks in:    at item 101 → producer awaits
  No messages dropped.      No OOM risk. No external broker needed.

  Contrast with FullMode.DropOldest or DropNewest:
    → silent data loss, 202 returned but work never done
```

The worker is a `BackgroundService` that loops forever:

```csharp
protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    await Task.Yield();

    await foreach (var message in _queue.DequeueAllAsync(stoppingToken))
    {
        await ProcessAsync(message, stoppingToken);
    }
}
```

`await Task.Yield()` at the top is non-obvious but deliberate. Without it, `ExecuteAsync` runs synchronously until its first `await`, which means it can block the host startup sequence. Yielding immediately returns control to the host so it can finish calling `StartAsync` on other hosted services before this loop begins consuming.

### Snowflake IDs instead of GUIDs

Phase 2 also introduces a custom ID generator. The reason is practical: GUIDs are random and don't sort by time. When you have hundreds of uploads in a status store and want to page through them in insertion order, a GUID-keyed dictionary is useless.

A Snowflake ID packs a millisecond timestamp, a machine ID, and a per-millisecond sequence counter into a 64-bit long:

```
[41 bits: ms since custom epoch] [10 bits: machine ID] [12 bits: sequence]
```

The result is a `long` that sorts by time (larger ID = later upload), fits in a URL without encoding, and won't collide until you hit 4,095 uploads in the same millisecond on the same machine. GUIDs give you none of that — they're random, so they sort scattered and make range queries useless.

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

The implementation above is shown to make the algorithm tangible. In production, reach for the [`IdGen`](https://www.nuget.org/packages/IdGen) package instead of maintaining it yourself — same algorithm, injectable time source (testable), and a clean `IIdGenerator<long>` interface:

```csharp
// dotnet add package IdGen

// Registration (Program.cs) — preserve the custom epoch:
builder.Services.AddSingleton<IdGenerator>(_ =>
{
    var epoch = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var options = new IdGeneratorOptions(timeSource: new DefaultTimeSource(epoch));
    return new IdGenerator(0, options);  // 0 = machine/generator ID
});

// Usage — identical result, zero maintenance:
var id = _idGenerator.CreateId();  // was: _snowflake.NewId()
```

**Trade-offs:**

| What you gain | What you give up |
|---|---|
| HTTP thread freed immediately — returns 202 in milliseconds | Messages lost on process restart — a crash between enqueue and processing silently drops work |
| Natural backpressure — channel blocks at capacity instead of dropping | Single process only — can't run multiple worker instances against the same queue |
| No external infrastructure — runs entirely in-process | No visibility into queue depth without custom instrumentation |
| Sortable IDs — lifecycle queryable in insertion order | Machine ID must be managed manually when scaling beyond one node |

---


## Phase 3: Replace the Channel with Service Bus

Phase 2's in-memory channel is fast and requires no infrastructure. It has one critical flaw: it lives in the process. When the process restarts — a deploy, a crash, a VM eviction — every message queued but not yet processed is gone. The upload client got a 202, but the work will never happen.

For a staging environment that might be acceptable. For production, silently losing accepted work is not.

Phase 3 replaces the channel with Azure Service Bus. The swap is one line in `Program.cs`:

```csharp
// Before
builder.Services.AddSingleton<IFileUploadQueue, FileUploadQueue>();

// After
builder.Services.AddSingleton<IFileUploadQueue, ServiceBusFileUploadQueue>();
```

The `ServiceBusFileUploadQueue` serializes each upload as JSON into a Service Bus message:

```csharp
public async ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
{
    var json = JsonSerializer.Serialize(upload);
    await _sender.SendMessageAsync(new ServiceBusMessage(json), cancellationToken);
}
```

The worker's `DequeueAllAsync` becomes a polling loop against the Service Bus receiver. The important difference from a channel is what happens when processing fails mid-flight:

```csharp
yield return new QueueMessage<QueuedFileUpload>(
    upload,
    ct => new ValueTask(_receiver.CompleteMessageAsync(received, ct)));
```

Messages are only completed (acknowledged) when `AckAsync` is explicitly called after successful processing. If the worker crashes before that point, the message lock expires and Service Bus redelivers it automatically. The upload is retried, not lost.

Contrast this with the in-memory channel: once a message is dequeued, it exists only in the `ProcessAsync` call stack. A crash there means it's gone.

```
Durability comparison — what survives a crash at T+20s into a 40s upload:

  In-memory channel:
    Message dequeued at T+0 → worker crashes at T+20 → message gone
    Client received 202 → work never completes → silent failure

  Service Bus (lock timeout = 30s default, MaxDeliveryCount = 10):
    Message locked at T+0 → worker crashes at T+20
    Lock expires at T+30 → Service Bus redelivers automatically
    Worker picks it up again → upload retried from scratch
    After 10 failed attempts → moved to dead-letter queue (visible, not silent)

  Cost of durability: ~$0.05 per million operations (Service Bus Standard)
  Cost of silent data loss: a user's file, gone forever
```

There's also a dead-letter path for messages that can't be deserialized — malformed payloads go to the dead-letter queue rather than blocking the processor or being silently dropped:

```csharp
catch
{
    await _receiver.DeadLetterMessageAsync(received, cancellationToken: CancellationToken.None);
    continue;
}
```

The controller side doesn't change at all. From the request handler's perspective, `IFileUploadQueue.QueueAsync` still takes a `QueuedFileUpload` and returns. The durability guarantee is entirely behind the interface.

**Trade-offs:**

| What you gain | What you give up |
|---|---|
| Messages survive process restarts and crashes | External dependency — Service Bus must be provisioned and reachable |
| Built-in retry with dead-letter after `MaxDeliveryCount` | Network round-trip per enqueue/dequeue adds latency (~5–20ms) |
| Multiple worker instances can consume the same queue | Cost — ~$0.05/million operations (Standard tier) |
| Competing consumers — scale workers independently of the API | Operational complexity: connection strings, lock timeouts, dead-letter monitoring |

---

## Phase 4: Scan Before You Store

Phases 1–3 assume uploaded content is benign. Phase 4 stops assuming.

Every file gets scanned by ClamAV before it reaches blob storage. The worker grows a new `Scanning` state to give clients visibility.

`_statusStore` tracks each upload's state (`Queued → Processing → Scanning → Completed | Failed`). Clients poll `GET /api/files/{id}` to read it; the worker writes to it at each transition. The current implementation backs this with a JSON file — fine for demos, but swap it for PostgreSQL or Redis before going to production. The interface is the same; it's one line in `Program.cs`.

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

```
Scan pipeline impact vs phase 3 (no scan):

  Before: worker throughput limited by blob upload speed
  After:  worker throughput limited by max(scan time, blob upload time)

  Scan time varies by file type — flat binaries are fast; ZIP archives,
  Office documents, and PDFs trigger unpacking/parsing and take longer.
  Measure p99 against your actual file mix before setting scan timeouts.

  One config gap to close before going live:
    clamd.conf StreamMaxLength defaults to 25 MB. Files above that limit
    are rejected — not silently passed as clean, but rejected with an error
    that causes retries and eventually dead-letters the message. If your
    upload limit is 50 MB, set StreamMaxLength to match:

      StreamMaxLength 100M
```

ClamAV runs as a sidecar via Docker:

```yaml
services:
  clamav:
    image: clamav/clamav-debian:stable
    ports:
      - "3310:3310"
    volumes:
      - clamav-db:/var/lib/clamav  # persist signature DB — without this, every restart re-downloads ~250 MB
    healthcheck:
      test: ["CMD", "clamdcheck.sh"]
      interval: 30s
      start_period: 120s

volumes:
  clamav-db:
```

`start_period: 120s` is mandatory. ClamAV downloads its virus definition database on cold start — it takes a couple of minutes before it's ready to accept connections. Without `start_period`, the healthcheck fails immediately and your orchestrator kills the container in a loop.

Test the scanner locally with the EICAR test string — a standardized payload every AV vendor recognizes as a benign test virus:

```
X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*
```

Upload that file and watch the status transition to `Failed` with `"Virus detected: Eicar-Signature"`.

**Trade-offs:**

| What you gain | What you give up |
|---|---|
| Infected files never reach blob storage | Scan adds 10–500ms per file to processing time |
| Quarantine preserves evidence for incident response | ClamAV sidecar = extra infra: 250 MB RAM, 2 min cold start |
| `Scanning` state gives clients real-time visibility | Signature DB must be kept current — stale DB = missed threats |
| Scan is the bottleneck for small files on fast connections — not blob upload | ClamAV is not a guarantee — unknown/zero-day threats bypass signature scanning |

---

## Observability and Resilience

The four phases cover the upload pipeline. They don't cover what happens when something quietly goes wrong — a worker that stops processing, a ClamAV sidecar that flaps, a deploy that cuts an upload in half. These gaps exist in the current codebase.

### What's already there

The worker logs `upload.Id` at every state transition. Because IDs are time-sortable, a `grep` gives you the full lifecycle in order — no correlation middleware needed. State is exposed via `GET /api/files/{id}`.

### What's missing: observability

The service has no metrics — no counters, no timers, nothing a tool like Prometheus or Azure Monitor can scrape. Log lines tell you what happened to one specific upload. Metrics tell you what's happening across all of them right now.

Without a `queue_depth` metric, a dead worker is invisible until a user complains. With one, you get an alert at 2am instead of a Slack message at 9am.

Five metrics worth adding:

- **`queue_depth`** — uploads waiting. Spikes when the worker is slow or stopped.
- **`processing_duration_ms`** — time from queued to completed. p99 spikes mean the scan or blob upload is degraded.
- **`scan_hit_rate`** — infected ÷ total. Non-zero means someone is actively probing.
- **`dead_letter_count`** — messages Service Bus gave up on. Non-zero means a deserialization bug or a poison message.
- **`orphaned_temp_files`** — files in `QueuePath` older than 1 hour. Left by a worker crash.

Health checks are also missing. The worker depends on three external services and nothing verifies they're reachable:

```csharp
builder.Services.AddHealthChecks()
    .AddAzureBlobStorage(connectionString, containerName)
    .AddServiceBusQueue(connectionString, queueName)
    .AddTcpHealthCheck("localhost", 3310);  // ClamAV
```

`/health` returns `200` only when all three pass. An orchestrator that sees `503` stops routing traffic before users notice.

### What's missing: resilience

**Blob upload has no retry policy.** The Azure SDK retries 3 times immediately — no backoff. A transient blip dead-letters the message after 3 rapid failures. Replace with Polly exponential backoff:

```csharp
var pipeline = new ResiliencePipelineBuilder()
    .AddRetry(new RetryStrategyOptions
    {
        MaxRetryAttempts = 5,
        Delay = TimeSpan.FromSeconds(1),
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true
    })
    .Build();

await pipeline.ExecuteAsync(async ct =>
    await _blobService.UploadAsync(stream, blobName, contentType, ct), cancellationToken);
```

**No circuit breaker on ClamAV.** A sidecar restart drops the TCP connection, `ScanAsync` throws, and every queued upload fails until it recovers. Without a half-open circuit breaker, one restart floods your dead-letter queue with legitimate files.

**Idempotency is unguarded.** Service Bus redelivers messages when the lock expires before `AckAsync` — so the worker may process the same upload twice. Blob upload handles this fine (same bytes, same name = overwrite). Anything else — webhooks, DB writes, email — needs an "already done" check on `upload.Id`.

**Orphaned temp files accumulate silently.** If the process dies between writing the file and sending the Service Bus message, the file sits on disk forever. Send the message first, then write the file — or add a startup sweep that deletes files in `QueuePath` older than a threshold.

**Graceful shutdown isn't enforced.** `SIGTERM` cancels `StoppingToken` and stops new messages from dequeuing. But if `ProcessAsync` doesn't pass `stoppingToken` through to every I/O call, the in-flight upload ignores the signal. A mid-upload deploy leaves the file stuck at `Processing` with no worker to finish it. Set `terminationGracePeriodSeconds` above your p99 processing time — for 50 MB files that's about 30 seconds, which is Kubernetes' default.

---

## What Each Phase Was Really About

Each phase addresses one constraint. The code change is usually small — the reasoning behind it is the point:

1. **Phase 1 → 2**: The HTTP thread shouldn't do the work. Accept fast, process separately.
2. **Phase 2 → 3**: In-process queues don't survive restarts. Move the queue outside the process.
3. **Phase 3 → 4**: User-uploaded content is untrusted. Scan before storing, quarantine before deleting.

These aren't the only decisions you'll face. Depending on your load, your team, and your infrastructure, you might reach for a different queue, a different scanner, or skip phases entirely. The goal here isn't a blueprint — it's to show that each layer exists for a reason, and that reason is worth understanding before you add it.

The tags are there if you want to `git diff phase-1 phase-4` and see the full delta at once. Note: the repo has a `phase-3` tag (a JSON file status store) that this article skips — the git phase numbers don't align with the article's phase numbers after that point.

---

*All code runs on ASP.NET Core 9 / .NET 9. The source is linked at the top of this post.*
