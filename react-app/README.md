# File Upload — React Frontend

React + TypeScript + Vite frontend for the FileUploadService API.

## Prerequisites

- Node.js 18+
- FileUploadService running on `http://localhost:5069` (see root README)

## Setup

### 1. Install dependencies

```bash
cd react-app
npm install
```

### 2. Configure environment

Copy the example env file and set the API base URL:

```bash
cp .env .env.local
```

`.env.local`:
```
VITE_API_BASE_URL=http://localhost:5069
```

> `.env` holds the default dev value. Override in `.env.local` — it is gitignored.

### 3. Start the dev server

```bash
npm run dev
```

Opens at `http://localhost:5173`.

## Scripts

| Command | Description |
|---|---|
| `npm run dev` | Start dev server with HMR |
| `npm run build` | Type-check and build to `dist/` |
| `npm run preview` | Preview the production build locally |

## Project Structure

```
src/
├── api/
│   ├── axiosClient.ts       # Axios instance — baseURL, request/response interceptors
│   ├── uploadApi.ts         # uploadFile() and streamProgress() functions
│   └── chunkedUploadApi.ts  # initSession(), getSession(), uploadChunk(), completeSession()
├── components/
│   ├── UploadZone.tsx     # Drag-and-drop / click-to-browse file picker
│   └── UploadCard.tsx     # Per-file progress card with pipeline step badges
├── hooks/
│   ├── useFileUpload.ts        # Direct-upload state and orchestration logic
│   └── useChunkedUpload.ts     # Resumable chunked-upload orchestration (files > 10 MB)
├── types.ts               # Shared TypeScript types and enums
└── App.tsx                # Root component — routes each file to direct or chunked upload
```

## Chunked uploads

Files over 10 MB (`CHUNK_THRESHOLD` in `useChunkedUpload.ts`) are uploaded in 5 MB chunks via `POST /api/files/sessions`, `PUT /api/files/sessions/{sessionId}/chunks/{i}`, and `POST /api/files/sessions/{sessionId}/complete`. The in-progress `sessionId` is persisted in `localStorage` (keyed by file name + size), so refreshing the page or retrying a failed chunk resumes the same session instead of re-uploading from scratch — `useChunkedUpload` calls `GET /api/files/sessions/{sessionId}` on mount to fetch which chunks the server already has.

## Adding interceptors

Request and response interceptors live in `src/api/axiosClient.ts`:

```ts
// Add an auth header to every request
apiClient.interceptors.request.use((config) => {
  config.headers.Authorization = `Bearer ${getToken()}`;
  return config;
});

// Redirect to login on 401
apiClient.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response?.status === 401) window.location.href = '/login';
    return Promise.reject(error);
  },
);
```

## Pointing to a different API

Change `VITE_API_BASE_URL` in `.env.local` (dev) or set it as a build-time environment variable for staging/production:

```bash
VITE_API_BASE_URL=https://api.example.com npm run build
```
