import { Ticket } from 'lucide-react';

export interface BrandProps {
  title?: string;
  /** Ảnh mark. Mặc định lấy đúng logoWhite.png có sẵn trong repo — không tạo logo mới. */
  icon?: string;
}

export function Brand({ title = 'Ticketbox', icon }: BrandProps) {
  return (
    <div className="admin-brand-block">
      <div className="admin-brand ui-brand">
        <span className="admin-brand-icon" aria-hidden="true">
          {icon ? <img src={icon} alt="" /> : <Ticket />}
        </span>
        <span className="t-nav-t">{title}</span>
      </div>
      <span className="admin-brand-caption">Quản trị hệ thống</span>
    </div>
  );
}
