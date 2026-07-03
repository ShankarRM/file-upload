import UploadZone from './components/UploadZone';
import UploadCard from './components/UploadCard';
import { useFileUpload } from './hooks/useFileUpload';
import { useChunkedUpload } from './hooks/useChunkedUpload';

export default function App() {
  const { entries: normalEntries, handleUpload } = useFileUpload();
  const { entries: chunkedEntries, handleChunkedUpload, isChunkedFile } = useChunkedUpload();

  const allEntries = [...chunkedEntries, ...normalEntries].sort(
    (a, b) => parseInt(b.localId) - parseInt(a.localId),
  );

  const handleFile = (file: File) => {
    if (isChunkedFile(file)) {
      handleChunkedUpload(file);
    } else {
      handleUpload(file);
    }
  };

  return (
    <div className="min-h-screen bg-gray-50 py-12 px-4">
      <div className="max-w-xl mx-auto space-y-6">
        <div className="text-center">
          <h1 className="text-2xl font-semibold text-gray-900">File Upload</h1>
          <p className="text-sm text-gray-500 mt-1">
            Files over 10 MB upload in resumable chunks. Images get thumbnails. Text files are compressed.
          </p>
        </div>

        <UploadZone onUpload={handleFile} />

        {allEntries.length > 0 && (
          <div className="space-y-3">
            {allEntries.map((entry) => (
              <UploadCard key={entry.localId} entry={entry} />
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
