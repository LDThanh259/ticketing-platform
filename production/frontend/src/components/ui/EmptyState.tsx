import type { ReactNode } from 'react';

export interface EmptyStateProps {
  icon?: ReactNode;
  title: ReactNode;
  hint?: ReactNode;
}

/** Shared empty state — centered icon + muted text. */
export function EmptyState({ icon, title, hint }: EmptyStateProps) {
  return (
    <div className="empty-state">
      <span className="empty-state-icon" aria-hidden="true">
        {icon ?? '📭'}
      </span>
      <strong>{title}</strong>
      {hint ? <span className="empty-state-hint">{hint}</span> : null}
    </div>
  );
}
