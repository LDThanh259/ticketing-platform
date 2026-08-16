import type { ReactNode } from 'react';

export interface ItemContentProps {
  info: string;
  date?: string;
  icon?: ReactNode;
}

export function ItemContent({ info, date, icon = '🔔' }: ItemContentProps) {
  return (
    <div className="ui-item-content">
      <div className="ui-item-content-icon" aria-hidden="true">
        {icon}
      </div>
      <div className="ui-item-content-body">
        <strong>New Update: {info}</strong>
        {date ? <span>{date}</span> : null}
      </div>
    </div>
  );
}
