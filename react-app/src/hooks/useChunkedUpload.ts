import { useState, useRef, useCallback } from 'react';
import { initSession, getSession, uploadChunk, completeSession } from '../api/chunkedUploadApi';
import { streamProgress } from '../api/uploadApi';
import { FileUploadState, UploadPhase } from '../types';
import type { UploadEntry } from '../types';

const CHUNK_THRESHOLD = 10 * 1024 * 1024; // use chunked upload for files > 10 MB

function sessionKey(file: File) {
  return `chunk_session_${file.name}_${file.size}`;
}

export function useChunkedUpload() {
  const [entries, setEntries] = useState<UploadEntry[]>([]);
  const counter = useRef(0);

  const update = useCallback((localId: string, patch: Partial<UploadEntry>) => {
    setEntries((prev) =>
      prev.map((e) => (e.localId === localId ? { ...e, ...patch } : e)),
    );
  }, []);

  const isChunkedFile = (file: File) => file.size > CHUNK_THRESHOLD;

  const handleChunkedUpload = useCallback(async (file: File) => {
    const localId = String(++counter.current);
    setEntries((prev) => [
      { localId, file, uploadProgress: 0, phase: UploadPhase.Uploading },
      ...prev,
    ]);

    try {
      // Check for in-progress session in localStorage
      let sessionId = localStorage.getItem(sessionKey(file));
      let receivedChunks = new Set<number>();

      // Detect chunk size: init a new session or resume existing
      let chunkSize = 5 * 1024 * 1024;

      if (sessionId) {
        try {
          const existing = await getSession(sessionId);
          receivedChunks = new Set(existing.receivedChunks);
          chunkSize = Math.ceil(file.size / existing.totalChunks);
        } catch {
          // Session expired on server — start fresh
          sessionId = null;
          localStorage.removeItem(sessionKey(file));
        }
      }

      let totalChunks = Math.ceil(file.size / chunkSize);

      if (!sessionId) {
        const init = await initSession({ fileName: file.name, totalSize: file.size, totalChunks });
        sessionId = init.sessionId;
        chunkSize = init.recommendedChunkSizeBytes;
        totalChunks = init.totalChunks;
        localStorage.setItem(sessionKey(file), sessionId);
      }

      let chunksUploaded = receivedChunks.size;

      for (let i = 0; i < totalChunks; i++) {
        if (receivedChunks.has(i)) continue;

        const start = i * chunkSize;
        const chunk = file.slice(start, start + chunkSize);
        await uploadChunk(sessionId, i, chunk);

        chunksUploaded++;
        update(localId, { uploadProgress: (chunksUploaded / totalChunks) * 100 });
      }

      const response = await completeSession(sessionId);
      localStorage.removeItem(sessionKey(file));

      update(localId, { uploadProgress: 100, phase: UploadPhase.Processing });

      streamProgress(
        response.id,
        (status) => {
          const phase =
            status.state === FileUploadState.Completed
              ? UploadPhase.Done
              : status.state === FileUploadState.Failed
                ? UploadPhase.Error
                : UploadPhase.Processing;
          update(localId, { status, phase });
        },
        () => {},
      );
    } catch {
      update(localId, { phase: UploadPhase.Error, uploadProgress: 100 });
    }
  }, [update]);

  return { entries, handleChunkedUpload, isChunkedFile };
}
