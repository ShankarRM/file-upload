import UploadZone from './components/UploadZone';
import UploadCard from './components/UploadCard';
import { useFileUpload } from './hooks/useFileUpload';

export default function App() {
  const { entries, handleUpload } = useFileUpload();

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
