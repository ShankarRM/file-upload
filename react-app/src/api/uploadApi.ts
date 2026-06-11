import apiClient from './axiosClient';
import { FileUploadState } from '../types';
import type { FileUploadResponse, FileUploadStatus } from '../types';

export async function uploadFile(
  file: File,
  onProgress: (pct: number) => void,
): Promise<FileUploadResponse> {
  const form = new FormData();
  form.append('file', file);

  const { data } = await apiClient.post<FileUploadResponse>('/api/files', form, {
    onUploadProgress: (e) => {
      if (e.total) onProgress((e.loaded / e.total) * 100);
    },
  });

  return data;
}

export function streamProgress(
  id: string,
  onStatus: (status: FileUploadStatus) => void,
  onClose: () => void,
): () => void {
  const base = import.meta.env.VITE_API_BASE_URL;
  const source = new EventSource(`${base}/api/files/${id}/progress`);

  source.onmessage = (e) => {
    const status = JSON.parse(e.data) as FileUploadStatus;
    onStatus(status);
    if (status.state === FileUploadState.Completed || status.state === FileUploadState.Failed) {
      source.close();
      onClose();
    }
  };

  source.onerror = () => {
    source.close();
    onClose();
  };

  return () => source.close();
}
