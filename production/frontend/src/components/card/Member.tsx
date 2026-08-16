import type { ReactNode } from 'react';
import { Card } from './Card';

export interface MemberProps {
  name: string;
  job?: string;
  avatar?: string;
  actions?: ReactNode;
}

export function Member({ name, job, avatar, actions }: MemberProps) {
  const initials = (name.trim().charAt(0) ?? '?').toUpperCase();
  return (
    <Card className="member-card">
      <div className="member-avatar" aria-hidden="true">
        {avatar ? <img src={avatar} alt={name} /> : <span>{initials}</span>}
      </div>
      <div className="member-info">
        <strong>{name}</strong>
        {job ? <span>{job}</span> : null}
      </div>
      {actions ? <div className="member-actions">{actions}</div> : null}
    </Card>
  );
}
