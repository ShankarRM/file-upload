export type FileUploadState =
  | 'Queued'
  | 'Processing'
  | 'Scanning'
  | 'Completed'
  | 'Failed';

export interface FileUploadStatus {
  id: string;
  fileName: string;
  length: number;
  state: FileUploadState;
  createdAt: string;
  updatedAt: string;
  error?: string;
  downloadUrl?: string;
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
  phase: 'uploading' | 'processing' | 'done' | 'error';
}
