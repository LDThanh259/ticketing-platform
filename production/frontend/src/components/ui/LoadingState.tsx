import type { ReactNode } from 'react';

export interface LoadingStateProps {
  label?: ReactNode;
}

/** Shared loading state — spinner + muted text. */
export function LoadingState({ label = 'Đang tải...' }: LoadingStateProps) {
  return (
    <div className="loading-state" role="status">
      <span className="loading-spinner" aria-hidden="true" />
      {label}
    </div>
  );
}
