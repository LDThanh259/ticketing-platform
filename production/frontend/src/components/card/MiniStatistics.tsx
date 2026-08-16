import type { ReactNode } from 'react';
import { Card } from './Card';

export interface MiniStatisticsProps {
  name: string;
  value: ReactNode;
  growth?: string;
  startContent?: ReactNode;
  endContent?: ReactNode;
}

export function MiniStatistics({
  name,
  value,
  growth,
  startContent,
  endContent,
}: MiniStatisticsProps) {
  return (
    <Card className="mini-stat">
      {startContent ? <div className="mini-stat-icon">{startContent}</div> : null}
      <div className="mini-stat-body">
        <span className="mini-stat-label">{name}</span>
        <strong className="mini-stat-value">{value}</strong>
        {growth ? (
          <div className="mini-stat-growth">
            <span className="mini-stat-growth-value">{growth}</span>
            <span className="mini-stat-growth-hint">since last month</span>
          </div>
        ) : null}
      </div>
      {endContent ? <div className="mini-stat-end">{endContent}</div> : null}
    </Card>
  );
}
