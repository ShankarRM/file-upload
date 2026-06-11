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
│   ├── axiosClient.ts     # Axios instance — baseURL, request/response interceptors
│   └── uploadApi.ts       # uploadFile() and streamProgress() functions
├── components/
│   ├── UploadZone.tsx     # Drag-and-drop / click-to-browse file picker
│   └── UploadCard.tsx     # Per-file progress card with pipeline step badges
├── hooks/
│   └── useFileUpload.ts   # Upload state and orchestration logic
├── types.ts               # Shared TypeScript types and enums
└── App.tsx                # Root component
```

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
