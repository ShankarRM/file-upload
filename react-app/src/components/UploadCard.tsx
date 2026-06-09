import type { UploadEntry, FileUploadState } from '../types';

interface Props {
  entry: UploadEntry;
}

const STATE_STEPS: FileUploadState[] = ['Queued', 'Processing', 'Scanning', 'Completed'];

const STATE_LABEL: Record<FileUploadState, string> = {
  Queued: 'Queued',
  Processing: 'Processing',
  Scanning: 'Scanning',
  Completed: 'Completed',
  Failed: 'Failed',
};

function formatBytes(bytes: number) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

function StepBadge({ state, current }: { state: FileUploadState; current?: FileUploadState }) {
  const steps = STATE_STEPS;
  const currentIdx = current ? steps.indexOf(current) : -1;
  const thisIdx = steps.indexOf(state);

  let cls = 'text-xs px-2 py-0.5 rounded-full font-medium ';
  if (current === 'Failed') {
    cls += thisIdx <= currentIdx
      ? 'bg-gray-100 text-gray-400'
      : 'bg-gray-100 text-gray-300';
  } else if (current === state) {
    cls += 'bg-blue-100 text-blue-700 animate-pulse';
  } else if (thisIdx < currentIdx) {
    cls += 'bg-green-100 text-green-700';
  } else {
    cls += 'bg-gray-100 text-gray-400';
  }

  return <span className={cls}>{STATE_LABEL[state]}</span>;
}

export default function UploadCard({ entry }: Props) {
  const { file, uploadProgress, status, phase } = entry;
  const currentState = status?.state;

  return (
    <div className="bg-white border border-gray-200 rounded-xl p-4 shadow-sm space-y-3">
      {/* Header */}
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="text-sm font-medium text-gray-800 truncate">{file.name}</p>
          <p className="text-xs text-gray-400">{formatBytes(file.size)}</p>
        </div>
        {phase === 'done' && status?.downloadUrl && (
          <a
            href={status.downloadUrl}
            target="_blank"
            rel="noreferrer"
            className="shrink-0 text-xs bg-blue-600 text-white px-3 py-1 rounded-lg hover:bg-blue-700 transition-colors"
          >
            Download
          </a>
        )}
        {phase === 'error' && (
          <span className="shrink-0 text-xs bg-red-100 text-red-600 px-2 py-1 rounded-lg">
            Failed
          </span>
        )}
      </div>

      {/* Upload progress bar */}
      <div>
        <div className="flex justify-between text-xs text-gray-400 mb-1">
          <span>Upload</span>
          <span>{Math.round(uploadProgress)}%</span>
        </div>
        <div className="h-1.5 bg-gray-100 rounded-full overflow-hidden">
          <div
            className="h-full bg-blue-500 rounded-full transition-all duration-200"
            style={{ width: `${uploadProgress}%` }}
          />
        </div>
      </div>

      {/* Pipeline states */}
      {phase !== 'uploading' && (
        <div className="space-y-2">
          <div className="flex items-center gap-2 flex-wrap">
            {STATE_STEPS.map((s, i) => (
              <span key={s} className="flex items-center gap-1">
                {i > 0 && <span className="text-gray-300 text-xs">→</span>}
                <StepBadge state={s} current={currentState} />
              </span>
            ))}
          </div>
          {phase === 'error' && status?.error && (
            <p className="text-xs text-red-500 bg-red-50 px-2 py-1 rounded">{status.error}</p>
          )}
        </div>
      )}
    </div>
  );
}
