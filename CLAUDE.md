# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```bash
# Run the service (from FileUploadService/)
dotnet run

# Build
dotnet build

# Run with watch (hot reload)
dotnet watch run
```

No test project exists yet. The `.http` file (`FileUploadService.http`) can be used to manually test endpoints; runs on `http://localhost:5069`.

## Architecture

ASP.NET Core 9 Web API with an async background processing pipeline. No persistence layer — status is in-memory only (lost on restart).

**Upload flow:**
1. `POST /api/files` (FilesController) — validates file, writes raw bytes to `QueuePath` as `{guid}.upload`, creates status record, enqueues a `QueuedFileUpload` message, returns `202 Accepted` with a status URL.
2. `FileUploadWorker` (BackgroundService) — single reader on the channel, dequeues items, moves file from `QueuePath` → `StoragePath` (renamed to `{guid}{ext}`), updates status to `Completed` or `Failed`.
3. `GET /api/files/{id}` — polls `InMemoryFileUploadStatusStore` for current state (`Queued → Processing → Completed | Failed`).

**Key design points:**
- Queue is a bounded `System.Threading.Channels.Channel<T>` (capacity 100, backpressure via `Wait`). If the channel is full, `POST /api/files` will block until space is available.
- `InMemoryFileUploadStatusStore` uses a `ConcurrentDictionary` with optimistic spin-update (no locks).
- `FileUploadOptions` (bound from `appsettings.json` section `"FileUpload"`) controls `QueuePath`, `StoragePath`, `ChannelCapacity`, and `MaxFileSizeBytes` (default 50 MB). Paths are relative to `ContentRootPath` unless absolute.
- Hard request-size limit of 50 MB enforced via `[RequestSizeLimit]` attribute on the upload endpoint (independent of `MaxFileSizeBytes` option).
