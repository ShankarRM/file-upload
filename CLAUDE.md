# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```bash
# Run a service (from its project directory, e.g. FileUploadService/, CompressionWorker/, ThumbnailWorker/)
dotnet run

# Build
dotnet build

# Run with watch (hot reload)
dotnet watch run

# Run the full multi-container stack (API + ClamAV + both workers)
docker compose up --build
```

No test project exists yet. The `.http` file (`FileUploadService/FileUploadService.http`) can be used to manually test endpoints; the API runs on `http://localhost:5069`.

## Architecture

Event-driven, multi-container system: an ASP.NET Core 9 Web API (`FileUploadService`) plus two standalone worker services (`CompressionWorker`, `ThumbnailWorker`), connected via Azure Service Bus and Azure Blob Storage. No database — upload status lives in `InMemoryFileUploadStatusStore` (lost on restart).

**Upload flow (direct, small files):**
1. `POST /api/files` (FilesController) — validates file, writes raw bytes to `QueuePath` as `{guid}.upload`, creates status record, enqueues a `QueuedFileUpload` message, returns `202 Accepted` with a status URL.
2. `FileUploadWorker` (BackgroundService) — single reader on the channel, dequeues items, hands off to `UploadFileProcessor`.
3. `UploadFileProcessor` — scans the file via ClamAV (`IVirusScanService`), uploads clean files to Azure Blob Storage (quarantines infected ones), marks the status `Completed`/`Failed`, and — on success — publishes a `file-events` Service Bus message (`Id`, `BlobName`, `ContentType`, `IsImage`) for the downstream workers.
4. `GET /api/files/{id}` and `GET /api/files/{id}/progress` (SSE) — poll/stream `InMemoryFileUploadStatusStore` for current state (`Queued → Processing → Scanning → Completed | Failed`), with SAS download/thumbnail URLs injected once available.

**Chunked/resumable upload flow (large files, via SessionsController at `api/files/sessions`):**
1. `POST /sessions` — client declares `fileName`/`totalSize`/`totalChunks`; server creates a `ChunkSession` (rejects if `totalSize` exceeds `MaxFileSizeBytes`) and returns the server's `RecommendedChunkSizeBytes`.
2. `PUT /sessions/{sessionId}/chunks/{chunkIndex}` — client streams one chunk to disk under `ChunkPath`; server tracks received chunk indexes so an interrupted upload can resume (client persists `sessionId` in `localStorage` and calls `GET /sessions/{sessionId}` to recover state).
3. `POST /sessions/{sessionId}/complete` — once all chunks are present, server concatenates them into `QueuePath` and enqueues a `QueuedFileUpload` exactly like the direct-upload path, then deletes the chunk files and the session.
4. `ChunkSessionCleanupWorker` (BackgroundService) — runs every `ChunkSessionCleanupIntervalMinutes`, removes sessions idle longer than `ChunkSessionTimeoutMinutes` and deletes their orphaned chunk files from disk.

**Post-processing workers (separate processes, each subscribed to the `file-events` topic):**
- `CompressionWorker` — on non-image content types, gzip-compresses the blob in place (`GZipFileCompressor`; skips if already `ContentEncoding: gzip`), then calls back `POST /api/internal/files/{id}/compression` on the API with the compressed size.
- `ThumbnailWorker` — on image content types, downloads the blob and generates large/small/xs thumbnails (`ImageSharpThumbnailService`), uploads them as separate blobs, then calls back `POST /api/internal/files/{id}/thumbnails` with the three blob names.
- `InternalFilesController` (`api/internal/files`) on `FileUploadService` receives these callbacks, updates `FileUploadStatus` (`MarkCompressed` / `MarkThumbnailed`), and pushes the update through the SSE progress notifier.

**Key design points:**
- Queue is a bounded `System.Threading.Channels.Channel<T>` (capacity 100, backpressure via `Wait`). If the channel is full, `POST /api/files` will block until space is available.
- `InMemoryFileUploadStatusStore` uses a `ConcurrentDictionary` with optimistic spin-update (no locks); `InMemoryChunkSessionStore` does the same for chunk sessions.
- `FileUploadOptions` (bound from `appsettings.json` section `"FileUpload"`) controls `QueuePath`, `ChunkPath`, `ChannelCapacity`, `MaxFileSizeBytes` (default 200 MB), `RecommendedChunkSizeBytes`, `ChunkSessionTimeoutMinutes`, and `ChunkSessionCleanupIntervalMinutes`. Paths are relative to `ContentRootPath` unless absolute.
- `ServiceBusOptions` (section `"ServiceBus"`) controls the queue/topic names shared by the API and both workers; each worker also reads its own subscription name (`ServiceBus:CompressionSubscription`, `ServiceBus:ThumbnailSubscription`).
- Hard request-size limit of 50 MB enforced via `[RequestSizeLimit]` attribute on the direct upload endpoint (independent of `MaxFileSizeBytes`); chunked uploads are the intended path for files above that size.
- `docker-compose.yml` wires `upload-api`, `compression-worker`, `thumbnail-worker`, and a local `clamav` container together; it does not include a Service Bus or Azure Blob Storage emulator, so `ServiceBus__ConnectionString` / `AzureBlob__ConnectionString` must point at real Azure resources even for local runs — without them, `FileUploadWorker` and both workers fail shortly after startup.
