import type { ReactNode } from 'react';
import { Card } from '../card/Card';

export interface StatCardProps {
  label: string;
  value: ReactNode;
  growth?: ReactNode;
  icon?: ReactNode;
  footer?: ReactNode;
}

/**
 * Shared stat card — surface background, radius + shadow from --tbx-* tokens,
 * icon slot uses an accent-soft chip (see .admin-theme-tbx .mini-stat-icon).
 * Canonical implementation; MiniStatistics delegates to this.
 */
export function StatCard({ label, value, growth, icon, footer }: StatCardProps) {
  return (
    <Card className="mini-stat">
      {icon ? <div className="mini-stat-icon">{icon}</div> : null}
      <div className="mini-stat-body">
        <span className="mini-stat-label">{label}</span>
        <strong className="mini-stat-value">{value}</strong>
        {growth ? (
          <div className="mini-stat-growth">
            <span className="mini-stat-growth-value">{growth}</span>
            <span className="mini-stat-growth-hint">since last month</span>
          </div>
        ) : null}
      </div>
      {footer ? <div className="mini-stat-end">{footer}</div> : null}
    </Card>
  );
}
