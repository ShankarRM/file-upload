import type { FileUploadResponse, FileUploadStatus } from '../types';

const BASE = 'http://localhost:5069';

export function uploadFile(
  file: File,
  onProgress: (pct: number) => void,
): Promise<FileUploadResponse> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    const form = new FormData();
    form.append('file', file);

    xhr.upload.onprogress = (e) => {
      if (e.lengthComputable) onProgress((e.loaded / e.total) * 100);
    };

    xhr.onload = () => {
      if (xhr.status === 202) {
        resolve(JSON.parse(xhr.responseText) as FileUploadResponse);
      } else {
        reject(new Error(xhr.responseText || `HTTP ${xhr.status}`));
      }
    };

    xhr.onerror = () => reject(new Error('Network error'));

    xhr.open('POST', `${BASE}/api/files`);
    xhr.send(form);
  });
}

export function streamProgress(
  id: string,
  onStatus: (status: FileUploadStatus) => void,
  onClose: () => void,
): () => void {
  const source = new EventSource(`${BASE}/api/files/${id}/progress`);

  source.onmessage = (e) => {
    const status = JSON.parse(e.data) as FileUploadStatus;
    onStatus(status);
    if (status.state === 'Completed' || status.state === 'Failed') {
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
