export enum FileUploadState {
  Queued = 'Queued',
  Processing = 'Processing',
  Scanning = 'Scanning',
  Completed = 'Completed',
  Failed = 'Failed',
}

export enum UploadPhase {
  Uploading = 'uploading',
  Processing = 'processing',
  Done = 'done',
  Error = 'error',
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
