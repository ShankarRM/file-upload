import { useState, useCallback } from 'react';
import { uploadFile, streamProgress } from './api/uploadApi';
import UploadZone from './components/UploadZone';
import UploadCard from './components/UploadCard';
import type { UploadEntry } from './types';

let localIdCounter = 0;

export default function App() {
  const [entries, setEntries] = useState<UploadEntry[]>([]);

  const update = useCallback((localId: string, patch: Partial<UploadEntry>) => {
    setEntries((prev) =>
      prev.map((e) => (e.localId === localId ? { ...e, ...patch } : e)),
    );
  }, []);

  const handleUpload = useCallback(async (file: File) => {
    const localId = String(++localIdCounter);

    setEntries((prev) => [
      { localId, file, uploadProgress: 0, phase: 'uploading' },
      ...prev,
    ]);

    let response;
    try {
      response = await uploadFile(file, (pct) =>
        update(localId, { uploadProgress: pct }),
      );
    } catch (err) {
      update(localId, { phase: 'error', uploadProgress: 100 });
      return;
    }

    update(localId, { uploadProgress: 100, phase: 'processing' });

    streamProgress(
      response.id,
      (status) => {
        const phase =
          status.state === 'Completed'
            ? 'done'
            : status.state === 'Failed'
              ? 'error'
              : 'processing';
        update(localId, { status, phase });
      },
      () => {},
    );
  }, [update]);

  return (
    <div className="min-h-screen bg-gray-50 py-12 px-4">
      <div className="max-w-xl mx-auto space-y-6">
        <div className="text-center">
          <h1 className="text-2xl font-semibold text-gray-900">File Upload</h1>
          <p className="text-sm text-gray-500 mt-1">
            Upload a file and watch it move through the processing pipeline
          </p>
        </div>

        <UploadZone onUpload={handleUpload} />

        {entries.length > 0 && (
          <div className="space-y-3">
            {entries.map((entry) => (
              <UploadCard key={entry.localId} entry={entry} />
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
