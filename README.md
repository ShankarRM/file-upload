# File Upload

Event-driven, multi-container file upload system — ASP.NET Core 9 API backend, two background worker services, and a React + TypeScript frontend.

- **Backend** (`FileUploadService/`) — async/chunked upload pipeline, ClamAV virus scan, Azure Blob Storage, Server-Sent Events progress stream
- **CompressionWorker** (`CompressionWorker/`) — gzip-compresses non-image uploads after they land in blob storage
- **ThumbnailWorker** (`ThumbnailWorker/`) — generates large/small/xs thumbnails for image uploads
- **Frontend** (`react-app/`) — drag-and-drop upload UI with resumable chunked uploads and real-time pipeline progress (see [`react-app/README.md`](react-app/README.md))

All three backend services communicate over Azure Service Bus (a `file-events` topic published by the API, consumed by each worker via its own subscription) and share an Azure Blob Storage container. The workers call back into the API (`api/internal/files`) to report results.

## Quickstart (Docker Compose)

```bash
# Requires a real Azure Service Bus namespace and Storage Account connection string —
# docker-compose.yml has no local emulator for either.
export SERVICEBUS_CONNECTION_STRING="Endpoint=sb://...;SharedAccessKeyName=...;SharedAccessKey=..."
export AZUREBLOB_CONNECTION_STRING="DefaultEndpointsProtocol=https;AccountName=...;AccountKey=...;EndpointSuffix=core.windows.net"

docker compose up --build
```

This starts `clamav`, `upload-api` (port `5069`), `compression-worker`, and `thumbnail-worker`. Then, separately:

```bash
cd react-app && npm install && npm run dev
```

API: `http://localhost:5069` — Frontend: `http://localhost:5173`

## Quickstart (run services individually, for development)

```bash
# Terminal 1 — start Azurite (local blob storage)
docker run -p 10000:10000 -p 10001:10001 -p 10002:10002 mcr.microsoft.com/azure-storage/azurite

# Terminal 2 — start ClamAV (local virus scan)
docker run -p 3310:3310 clamav/clamav-debian:stable

# Terminal 3 — start the API
cd FileUploadService && dotnet run

# Terminal 4 — start the workers (each needs real Service Bus + Blob Storage connection strings)
cd CompressionWorker && dotnet run
cd ThumbnailWorker && dotnet run

# Terminal 5 — start the React dev server
cd react-app && npm install && npm run dev
```

Azurite covers Blob Storage locally, but there is no local Service Bus emulator — the API and both workers need a real `ServiceBus:ConnectionString` to exchange `file-events` messages, even in dev.

---

## Backend: FileUploadService

ASP.NET Core 9 Web API for async and chunked file uploads, with ClamAV virus scanning and Azure Blob Storage.

## Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9)
- [Azurite](https://learn.microsoft.com/en-us/azure/storage/common/storage-use-azurite) — local Azure Blob emulator (dev only)
- [ClamAV](https://hub.docker.com/r/clamav/clamav-debian) — virus scan daemon (`clamav/clamav-debian:stable` image, port `3310`)
- An Azure Service Bus namespace (real; no local emulator) — required for post-processing (compression/thumbnails) to run

## Local Dev Setup

### 1. Start Azurite and ClamAV

```bash
docker run -p 10000:10000 -p 10001:10001 -p 10002:10002 mcr.microsoft.com/azure-storage/azurite
docker run -p 3310:3310 clamav/clamav-debian:stable
```

### 2. Configure `appsettings.json`

```json
"FileUpload": {
  "QueuePath": "App_Data/upload-queue",
  "ChunkPath": "App_Data/upload-chunks",
  "QuarantinePath": "App_Data/quarantine",
  "ChannelCapacity": 100,
  "MaxFileSizeBytes": 209715200,
  "RecommendedChunkSizeBytes": 5242880
},
"ServiceBus": {
  "ConnectionString": "<your Service Bus connection string>",
  "QueueName": "file-uploads",
  "TopicName": "file-events"
},
"ClamAv": {
  "Host": "localhost",
  "Port": 3310,
  "TimeoutSeconds": 30
},
"AzureBlob": {
  "ConnectionString": "UseDevelopmentStorage=true",
  "ContainerName": "uploads",
  "QuarantineContainerName": "quarantine",
  "SasExpiryMinutes": 60
}
```

### 3. Run the service

```bash
cd FileUploadService
dotnet run
```

Service starts at `http://localhost:5069`.

Hot reload:
```bash
dotnet watch run
```

## Production Setup

1. Create a Storage Account and a Service Bus namespace (with a `file-events` topic and one subscription per worker, e.g. `compression-sub`, `thumbnail-sub`) in the Azure Portal.
2. Set connection strings via environment variable or Azure App Service configuration — **never commit them to source control**:

```bash
AzureBlob__ConnectionString="DefaultEndpointsProtocol=https;AccountName=...;AccountKey=...;EndpointSuffix=core.windows.net"
ServiceBus__ConnectionString="Endpoint=sb://...;SharedAccessKeyName=...;SharedAccessKey=..."
```

Or using .NET User Secrets for local staging:
```bash
dotnet user-secrets set "AzureBlob:ConnectionString" "<your-connection-string>"
dotnet user-secrets set "ServiceBus:ConnectionString" "<your-connection-string>"
```

> Prefer **Azure Key Vault** or **Managed Identity** over connection strings in production environments.

## Configuration Reference

| Section | Key | Default | Description |
|---|---|---|---|
| `FileUpload` | `QueuePath` | `App_Data/upload-queue` | Local staging dir for assembled/direct uploads awaiting processing |
| `FileUpload` | `ChunkPath` | `App_Data/upload-chunks` | Local staging dir for in-progress chunk uploads |
| `FileUpload` | `QuarantinePath` | `App_Data/quarantine` | Reserved local path for quarantine staging (infected files are quarantined directly to the `AzureBlob:QuarantineContainerName` blob container) |
| `FileUpload` | `ChannelCapacity` | `100` | Max items in the in-process queue |
| `FileUpload` | `MaxFileSizeBytes` | `209715200` (200 MB) | Max accepted file size (enforced for both direct and chunked/session uploads) |
| `FileUpload` | `RecommendedChunkSizeBytes` | `5242880` (5 MB) | Chunk size the server recommends to chunked-upload clients |
| `FileUpload` | `ChunkSessionTimeoutMinutes` | `60` | Idle time before an in-progress chunk session is considered abandoned |
| `FileUpload` | `ChunkSessionCleanupIntervalMinutes` | `15` | How often `ChunkSessionCleanupWorker` sweeps for expired sessions |
| `ServiceBus` | `ConnectionString` | *(required)* | Azure Service Bus namespace connection string |
| `ServiceBus` | `QueueName` | `file-uploads` | (reserved) |
| `ServiceBus` | `TopicName` | `file-events` | Topic the API publishes to after a successful upload; workers subscribe to this |
| `ClamAv` | `Host` / `Port` / `TimeoutSeconds` | `localhost` / `3310` / `30` | ClamAV daemon connection for virus scanning |
| `AzureBlob` | `ConnectionString` | *(required)* | Azure Storage or `UseDevelopmentStorage=true` |
| `AzureBlob` | `ContainerName` | `uploads` | Blob container for clean uploads |
| `AzureBlob` | `QuarantineContainerName` | `quarantine` | Blob container for files that failed the virus scan |
| `AzureBlob` | `SasExpiryMinutes` | `60` | SAS URL lifetime in minutes |

## API

### Direct upload (small files)

```
POST /api/files
Content-Type: multipart/form-data
```

Returns `202 Accepted` immediately with a status polling URL.

```json
{
  "id": 123456789,
  "fileName": "report.pdf",
  "length": 204800,
  "state": "Queued",
  "statusUrl": "http://localhost:5069/api/files/123456789"
}
```

### Chunked / resumable upload (large files)

```
POST /api/files/sessions                          { "fileName", "totalSize", "totalChunks" } → { "sessionId", "recommendedChunkSizeBytes", "totalChunks" }
GET  /api/files/sessions/{sessionId}               → current ChunkSession (fileName, totalSize, totalChunks, receivedChunks) — use to resume
PUT  /api/files/sessions/{sessionId}/chunks/{i}    body: application/octet-stream chunk bytes → { "sessionId", "chunkIndex", "receivedChunks" }
POST /api/files/sessions/{sessionId}/complete      once all chunks received → 202 Accepted with the same shape as a direct upload
```

`TotalSize` is rejected with `400` if it exceeds `MaxFileSizeBytes`. Sessions idle longer than `ChunkSessionTimeoutMinutes` are removed automatically along with their chunk files.

### Poll upload status

```
GET /api/files/{id}
```

`state` transitions: `Queued` → `Processing` → `Scanning` → `Completed` | `Failed`. Once `Completed`, the response includes a `downloadUrl`; if the file was compressed or thumbnailed, `compressedSize` / `thumbnails` are populated as those workers finish.

### Stream upload progress (SSE)

```
GET /api/files/{id}/progress
```

Emits a `FileUploadStatus` JSON event per state transition (including compression/thumbnail updates); closes on `Completed` or `Failed`.

### Download

```
GET /api/files/{id}/download
GET /api/files/{id}/download-url
```

- `/download` — `302` redirect to a time-limited Azure Blob SAS URL (direct download)
- `/download-url` — `200` with the SAS URL as JSON (`{ "url", "size" }`), so clients can issue Range requests
- Both: `404` — upload not found; `409` — upload not yet completed

### Internal worker callbacks

```
POST /api/internal/files/{id}/compression   { "compressedSize" }         → 204
POST /api/internal/files/{id}/thumbnails    { "largeBlobName", "smallBlobName", "xsBlobName" } → 204
```

Called by `CompressionWorker` / `ThumbnailWorker` after they finish processing a blob; not intended for external clients.

## Testing

Use the included `FileUploadService/FileUploadService.http` file with VS Code REST Client or JetBrains HTTP Client for the direct-upload flow, or drive the chunked flow through the React app.

### Direct upload flow

```
POST http://localhost:5069/api/files
```

Copy the `id` from the response, then poll:

```
GET http://localhost:5069/api/files/{id}
```

Once `state` is `Completed`, download:

```
GET http://localhost:5069/api/files/{id}/download
```

## Architecture

```
POST /api/files                        FilesController      validates → writes to QueuePath → enqueues → 202
POST /api/files/sessions/...           SessionsController    chunked upload → assembles into QueuePath → enqueues → 202

FileUploadWorker (BackgroundService)
  └─ dequeues → UploadFileProcessor: ClamAV scan → Azure Blob upload (or quarantine) → marks Completed/Failed
               → publishes "file-events" Service Bus message (Id, BlobName, ContentType, IsImage)

ChunkSessionCleanupWorker (BackgroundService)
  └─ sweeps sessions idle past ChunkSessionTimeoutMinutes → deletes orphaned chunk files

CompressionWorker (separate process)     subscribes "file-events" → gzips non-image blobs → callback /api/internal/files/{id}/compression
ThumbnailWorker (separate process)       subscribes "file-events" → generates thumbnails for image blobs → callback /api/internal/files/{id}/thumbnails

GET /api/files/{id}                    polls InMemoryFileUploadStatusStore
GET /api/files/{id}/progress           streams status via SSE
GET /api/files/{id}/download           generates SAS URL → 302 redirect to blob
```

Queue is a bounded `System.Threading.Channels.Channel<T>` (capacity 100). When full, `POST` requests block until space is available (backpressure). Status and chunk sessions are in-memory — lost on restart.
