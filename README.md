# File Upload

Full-stack file upload system — ASP.NET Core 9 API backend with a React + TypeScript frontend.

- **Backend** (`FileUploadService/`) — async upload pipeline, ClamAV virus scan, Azure Blob Storage, Server-Sent Events progress stream
- **Frontend** (`react-app/`) — drag-and-drop upload UI with real-time pipeline progress (see [`react-app/README.md`](react-app/README.md))

## Quickstart (full stack)

```bash
# Terminal 1 — start Azurite (local blob storage)
docker run -p 10000:10000 -p 10001:10001 -p 10002:10002 mcr.microsoft.com/azure-storage/azurite

# Terminal 2 — start the API
cd FileUploadService && dotnet run

# Terminal 3 — start the React dev server
cd react-app && npm install && npm run dev
```

API: `http://localhost:5069` — Frontend: `http://localhost:5173`

---

## Backend: FileUploadService

ASP.NET Core 9 Web API for async file uploads to Azure Blob Storage with SAS URL retrieval.

## Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9)
- [Azurite](https://learn.microsoft.com/en-us/azure/storage/common/storage-use-azurite) — local Azure Blob emulator (dev only)

## Local Dev Setup

### 1. Start Azurite

Azurite emulates Azure Blob Storage locally — no Azure account needed for dev.

```bash
# Docker (recommended)
docker run -p 10000:10000 -p 10001:10001 -p 10002:10002 mcr.microsoft.com/azure-storage/azurite

# or npm
npm install -g azurite && azurite --loose
```

### 2. Configure `appsettings.json`

Set `AzureBlob.ConnectionString` to the Azurite dev connection string:

```json
"AzureBlob": {
  "ConnectionString": "UseDevelopmentStorage=true",
  "ContainerName": "uploads",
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

1. Create a Storage Account in the Azure Portal
2. Go to **Storage Account → Access keys → Copy Connection string**
3. Set the connection string via environment variable or Azure App Service configuration — **never commit it to source control**:

```bash
# Environment variable (Azure App Service / CI)
AzureBlob__ConnectionString="DefaultEndpointsProtocol=https;AccountName=...;AccountKey=...;EndpointSuffix=core.windows.net"
```

Or using .NET User Secrets for local staging:
```bash
dotnet user-secrets set "AzureBlob:ConnectionString" "<your-connection-string>"
```

> Prefer **Azure Key Vault** or **Managed Identity** over connection strings in production environments.

## Configuration Reference

| Section | Key | Default | Description |
|---|---|---|---|
| `FileUpload` | `QueuePath` | `App_Data/upload-queue` | Local staging dir for incoming files |
| `FileUpload` | `ChannelCapacity` | `100` | Max items in the in-process queue |
| `FileUpload` | `MaxFileSizeBytes` | `52428800` (50 MB) | Max accepted file size |
| `AzureBlob` | `ConnectionString` | *(required)* | Azure Storage or `UseDevelopmentStorage=true` |
| `AzureBlob` | `ContainerName` | `uploads` | Blob container name |
| `AzureBlob` | `SasExpiryMinutes` | `60` | SAS URL lifetime in minutes |

## API

### Upload a file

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

### Poll upload status

```
GET /api/files/{id}
```

`state` transitions: `Queued` → `Processing` → `Completed` | `Failed`

### Download (signed URL)

```
GET /api/files/{id}/download
```

- `302` — redirects to a time-limited Azure Blob SAS URL (direct download)
- `404` — upload not found
- `409` — upload not yet completed

## Testing

Use the included `FileUploadService.http` file with VS Code REST Client or JetBrains HTTP Client.

### Upload flow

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
POST /api/files
  └─ FileUploadHandler      validates → writes to QueuePath → enqueues → 202

FileUploadWorker (BackgroundService)
  └─ dequeues → uploads to Azure Blob → deletes local staging file → marks Completed

GET /api/files/{id}          polls InMemoryFileUploadStatusStore
GET /api/files/{id}/download generates SAS URL → 302 redirect to blob
```

Queue is a bounded `System.Threading.Channels.Channel<T>` (capacity 100). When full, `POST` requests block until space is available (backpressure). Status is in-memory — lost on restart.
