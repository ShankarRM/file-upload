export const FileUploadState = {
  Queued: 'Queued',
  Processing: 'Processing',
  Scanning: 'Scanning',
  Completed: 'Completed',
  Failed: 'Failed',
} as const;
export type FileUploadState = (typeof FileUploadState)[keyof typeof FileUploadState];

export const UploadPhase = {
  Uploading: 'uploading',
  Processing: 'processing',
  Done: 'done',
  Error: 'error',
} as const;
export type UploadPhase = (typeof UploadPhase)[keyof typeof UploadPhase];

export interface ThumbnailUrls {
  large: string;
  small: string;
  xs: string;
}

export interface FileUploadStatus {
  id: string;
  fileName: string;
  length: number;
  state: FileUploadState;
  createdAt: string;
  updatedAt: string;
  error?: string;
  downloadUrl?: string;
  scanProgress?: number;
  compressedSize?: number;
  thumbnails?: ThumbnailUrls;
}

export interface InitSessionRequest {
  fileName: string;
  totalSize: number;
  totalChunks: number;
}

export interface InitSessionResponse {
  sessionId: string;
  recommendedChunkSizeBytes: number;
  totalChunks: number;
}

export interface ChunkAckResponse {
  sessionId: string;
  chunkIndex: number;
  receivedChunks: number[];
}

export interface ChunkSession {
  sessionId: string;
  fileName: string;
  totalSize: number;
  totalChunks: number;
  receivedChunks: number[];
}

export interface DownloadUrlResponse {
  url: string;
  size: number;
}

export interface FileUploadResponse {
  id: string;
  fileName: string;
  length: number;
  state: FileUploadState;
  statusUrl: string;
}

export interface UploadEntry {
  localId: string;
  file: File;
  uploadProgress: number;
  status?: FileUploadStatus;
  phase: UploadPhase;
}
