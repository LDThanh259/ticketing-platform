import type { ReactNode } from 'react';

export interface TimelineRowProps {
  title: string;
  date: string;
  color?: string;
  index?: number;
  arrLength?: number;
  icon?: ReactNode;
}

export function TimelineRow({
  title,
  date,
  color = 'var(--accent-primary)',
  index = 0,
  arrLength = 1,
  icon = '•',
}: TimelineRowProps) {
  const isLast = index === arrLength - 1;
  return (
    <div className="ui-timeline-item">
      <div className="ui-timeline-axis">
        <span className="ui-timeline-dot" style={{ color, borderColor: color }} aria-hidden="true">
          {icon}
        </span>
        {!isLast ? <span className="ui-timeline-line" aria-hidden="true" /> : null}
      </div>
      <div className="ui-timeline-content">
        <strong>{title}</strong>
        <span>{date}</span>
      </div>
    </div>
  );
}
