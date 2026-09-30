import type { AuthRedirectContext } from './types';

export interface AuthBrandPanelProps {
  context?: AuthRedirectContext;
}

export function AuthBrandPanel({ context }: AuthBrandPanelProps) {
  const title = context === 'map' ? 'Đăng nhập để xem sơ đồ ghế' : 'Chào mừng trở lại';
  const subtitle =
    context === 'map'
      ? 'Đăng nhập để tiếp tục quản lý sơ đồ ghế sự kiện.'
      : 'Đăng nhập để tiếp tục quản lý sự kiện của bạn.';

  return (
    <div className="auth-brand-panel">
      <p className="auth-eyebrow">CỔNG QUẢN TRỊ SỰ KIỆN</p>
      <h1 id="auth-title">{title}</h1>
      <p>{subtitle}</p>
    </div>
  );
}
