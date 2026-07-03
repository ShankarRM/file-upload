import apiClient from './axiosClient';
import type {
  ChunkAckResponse,
  ChunkSession,
  FileUploadResponse,
  InitSessionRequest,
  InitSessionResponse,
} from '../types';

export async function initSession(req: InitSessionRequest): Promise<InitSessionResponse> {
  const { data } = await apiClient.post<InitSessionResponse>('/api/files/sessions', req);
  return data;
}

export async function getSession(sessionId: string): Promise<ChunkSession> {
  const { data } = await apiClient.get<ChunkSession>(`/api/files/sessions/${sessionId}`);
  return data;
}

export async function uploadChunk(
  sessionId: string,
  chunkIndex: number,
  chunk: Blob,
  onProgress?: (pct: number) => void,
): Promise<ChunkAckResponse> {
  const { data } = await apiClient.put<ChunkAckResponse>(
    `/api/files/sessions/${sessionId}/chunks/${chunkIndex}`,
    chunk,
    {
      headers: { 'Content-Type': 'application/octet-stream' },
      onUploadProgress: onProgress
        ? (e) => { if (e.total) onProgress((e.loaded / e.total) * 100); }
        : undefined,
    },
  );
  return data;
}

export async function completeSession(sessionId: string): Promise<FileUploadResponse> {
  const { data } = await apiClient.post<FileUploadResponse>(
    `/api/files/sessions/${sessionId}/complete`,
  );
  return data;
}
