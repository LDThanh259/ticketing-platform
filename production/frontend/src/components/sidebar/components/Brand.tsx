import logoWhite from '../../../assets/img/layout/logoWhite.png';

export interface BrandProps {
  title?: string;
  /** Ảnh mark. Mặc định lấy đúng logoWhite.png có sẵn trong repo — không tạo logo mới. */
  icon?: string;
}

/**
 * Thanh thương hiệu trên rail. Dùng logoWhite.png (41×41, trắng trên nền
 * trong suốt) đã có sẵn trong repo; trước đây ở đây là icon vé + nền gradient.
 */
export function Brand({ title = 'Ticketbox', icon }: BrandProps) {
  return (
    <div className="admin-brand ui-brand">
      <span className="admin-brand-icon" aria-hidden="true">
        <img src={icon ?? logoWhite} alt="" />
      </span>
      <span className="t-nav-t">{title}</span>
    </div>
  );
}
