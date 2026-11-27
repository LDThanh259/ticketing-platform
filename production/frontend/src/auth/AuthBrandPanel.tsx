import type { AuthRedirectContext } from './types';

export interface AuthBrandPanelProps {
  context?: AuthRedirectContext;
  mode?: 'login' | 'register';
}

export function AuthBrandPanel({ context, mode = 'login' }: AuthBrandPanelProps) {
  const title = mode === 'register' ? 'Tạo tài khoản Ticketbox' : context === 'map' ? 'Đăng nhập để xem sơ đồ ghế' : 'Chào mừng trở lại';
  const subtitle =
    context === 'map'
      ? 'Đăng nhập để tiếp tục quản lý sơ đồ ghế sự kiện.'
      : mode === 'register' ? 'Lưu vé và theo dõi những sự kiện bạn yêu thích.' : 'Đăng nhập để mua vé và theo dõi đơn hàng của bạn.';

  return (
    <div className="auth-brand-panel">
      <p className="auth-eyebrow">TICKETBOX · TRẢI NGHIỆM SỰ KIỆN</p>
      <h1 id="auth-title">{title}</h1>
      <p>{subtitle}</p>
    </div>
  );
}
