import { FileUploadState, UploadPhase } from '../types';
import type { UploadEntry } from '../types';

interface Props {
  entry: UploadEntry;
}

const STATE_STEPS: FileUploadState[] = [
  FileUploadState.Queued,
  FileUploadState.Processing,
  FileUploadState.Scanning,
  FileUploadState.Completed,
];

const STATE_LABEL: Record<FileUploadState, string> = {
  [FileUploadState.Queued]: 'Queued',
  [FileUploadState.Processing]: 'Processing',
  [FileUploadState.Scanning]: 'Scanning',
  [FileUploadState.Completed]: 'Completed',
  [FileUploadState.Failed]: 'Failed',
};

function formatBytes(bytes: number) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

type BadgeVariant = 'idle' | 'active' | 'passed' | 'success';

const BADGE_STYLES: Record<BadgeVariant, string> = {
  idle:    'bg-gray-100 text-gray-400',
  active:  'bg-blue-100 text-blue-700 animate-pulse',
  passed:  'bg-green-100 text-green-700',
  success: 'bg-green-600 text-white',
};

function getBadgeVariant(state: FileUploadState, current?: FileUploadState): BadgeVariant {
  if (!current || current === FileUploadState.Failed) return 'idle';
  const thisIdx = STATE_STEPS.indexOf(state);
  const currentIdx = STATE_STEPS.indexOf(current);
  if (state === current) return current === FileUploadState.Completed ? 'success' : 'active';
  if (thisIdx < currentIdx) return 'passed';
  return 'idle';
}

function StepBadge({ state, current }: { state: FileUploadState; current?: FileUploadState }) {
  const variant = getBadgeVariant(state, current);
  const cls = `text-xs px-2 py-0.5 rounded-full font-medium ${BADGE_STYLES[variant]}`;

  return (
    <span className={cls}>
      {variant === 'success' ? (
        <span className="flex items-center gap-1">
          <svg className="w-3 h-3" fill="none" stroke="currentColor" viewBox="0 0 24 24">
            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2.5} d="M5 13l4 4L19 7" />
          </svg>
          {STATE_LABEL[state]}
        </span>
      ) : (
        STATE_LABEL[state]
      )}
    </span>
  );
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
        {phase === UploadPhase.Done && status?.downloadUrl && (
          <a
            href={status.downloadUrl}
            target="_blank"
            rel="noreferrer"
            className="shrink-0 text-xs bg-blue-600 text-white px-3 py-1 rounded-lg hover:bg-blue-700 transition-colors"
          >
            Download
          </a>
        )}
        {phase === UploadPhase.Error && (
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

      {/* Scan progress bar — visible only while ClamAV is scanning */}
      {currentState === FileUploadState.Scanning && (
        <div>
          <div className="flex justify-between text-xs text-gray-400 mb-1">
            <span>Scanning</span>
            <span>{status?.scanProgress ?? 0}%</span>
          </div>
          <div className="h-1.5 bg-gray-100 rounded-full overflow-hidden">
            <div
              className="h-full bg-amber-400 rounded-full transition-all duration-300"
              style={{ width: `${status?.scanProgress ?? 0}%` }}
            />
          </div>
        </div>
      )}

      {/* Pipeline states */}
      {phase !== UploadPhase.Uploading && (
        <div className="space-y-2">
          <div className="flex items-center gap-2 flex-wrap">
            {STATE_STEPS.map((s, i) => (
              <span key={s} className="flex items-center gap-1">
                {i > 0 && <span className="text-gray-300 text-xs">→</span>}
                <StepBadge state={s} current={currentState} />
              </span>
            ))}
          </div>
          {phase === UploadPhase.Error && status?.error && (
            <p className="text-xs text-red-500 bg-red-50 px-2 py-1 rounded">{status.error}</p>
          )}
        </div>
      )}

      {/* Thumbnail preview */}
      {phase === UploadPhase.Done && status?.thumbnails && (
        <div className="flex items-center gap-3 pt-1">
          <a href={status.thumbnails.large} target="_blank" rel="noreferrer">
            <img
              src={status.thumbnails.xs}
              alt="thumbnail"
              className="w-14 h-14 object-cover rounded-lg border border-gray-200 cursor-pointer hover:opacity-80 transition-opacity"
              title="Click to view large thumbnail"
            />
          </a>
          <div className="text-xs text-gray-400 space-y-0.5">
            <p>Thumbnails ready</p>
            <a href={status.thumbnails.small} target="_blank" rel="noreferrer" className="text-blue-500 hover:underline block">Small</a>
            <a href={status.thumbnails.large} target="_blank" rel="noreferrer" className="text-blue-500 hover:underline block">Large</a>
          </div>
        </div>
      )}

      {/* Compression savings */}
      {phase === UploadPhase.Done && status?.compressedSize != null && (
        <p className="text-xs text-green-600 bg-green-50 px-2 py-1 rounded">
          Compressed: {formatBytes(status.compressedSize)}{' '}
          ({Math.round((1 - status.compressedSize / status.length) * 100)}% savings)
        </p>
      )}
    </div>
  );
}
