import { Ticket } from 'lucide-react';

export interface BrandProps {
  title?: string;
  icon?: string;
}

export function Brand({ title = 'Identity Admin', icon }: BrandProps) {
  return (
    <div className="admin-brand ui-brand">
      <div className="admin-brand-icon" aria-hidden="true">
        {icon ?? <Ticket className="h-5 w-5 -rotate-45 text-white" />}
      </div>
      <span>{title}</span>
    </div>
  );
}
