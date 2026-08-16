export interface BrandProps {
  title?: string;
  icon?: string;
}

export function Brand({ title = 'Identity Admin', icon = '🎟️' }: BrandProps) {
  return (
    <div className="admin-brand ui-brand">
      <div className="admin-brand-icon" aria-hidden="true">
        {icon}
      </div>
      <span>{title}</span>
    </div>
  );
}
