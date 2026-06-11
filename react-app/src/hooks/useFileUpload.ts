import { useState, useRef, useCallback } from 'react';
import { uploadFile, streamProgress } from '../api/uploadApi';
import { FileUploadState, UploadPhase } from '../types';
import type { UploadEntry } from '../types';

export function useFileUpload() {
  const [entries, setEntries] = useState<UploadEntry[]>([]);
  const counter = useRef(0);

  const update = useCallback((localId: string, patch: Partial<UploadEntry>) => {
    setEntries((prev) =>
      prev.map((e) => (e.localId === localId ? { ...e, ...patch } : e)),
    );
  }, []);

  const handleUpload = useCallback(async (file: File) => {
    const localId = String(++counter.current);

    setEntries((prev) => [
      { localId, file, uploadProgress: 0, phase: UploadPhase.Uploading },
      ...prev,
    ]);

    let response;
    try {
      response = await uploadFile(file, (pct) =>
        update(localId, { uploadProgress: pct }),
      );
    } catch {
      update(localId, { phase: UploadPhase.Error, uploadProgress: 100 });
      return;
    }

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
  }, [update]);

  return { entries, handleUpload };
}
