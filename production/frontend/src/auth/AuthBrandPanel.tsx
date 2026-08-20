import type { AuthRedirectContext } from './types';

const trustPoints = [
  {
    label: 'BFF',
    title: 'Session cookie bảo mật',
    detail: 'Token được xử lý qua backend, frontend chỉ làm việc với phiên đăng nhập.',
  },
  {
    label: 'RBAC',
    title: 'Phân quyền theo vai trò',
    detail: 'Quyền truy cập quản trị, sơ đồ ghế và vận hành được kiểm soát tập trung.',
  },
  {
    label: 'OIDC',
    title: 'Keycloak + PKCE',
    detail: 'Đăng nhập tập trung bằng luồng Authorization Code qua Identity module.',
  },
];

export interface AuthBrandPanelProps {
  context?: AuthRedirectContext;
}

export function AuthBrandPanel({ context }: AuthBrandPanelProps) {
  const title =
    context === 'map' ? 'Đăng nhập để xem sơ đồ ghế' : 'Đăng nhập để quản trị vận hành';
  const subtitle =
    context === 'map'
      ? 'Xác thực tài khoản nội bộ để xem và thao tác với sơ đồ ghế sự kiện.'
      : 'Truy cập khu vực quản trị sự kiện, bán vé, phân quyền và audit trên một nền tảng.';

  return (
    <div className="auth-brand-panel">
      <span className="auth-brand-mark" aria-hidden="true">
        🎟️
      </span>
      <p className="auth-eyebrow">Ticketing Platform</p>
      <h1 id="auth-title">{title}</h1>
      <p>{subtitle}</p>
      <div className="auth-trust-grid">
        {trustPoints.map((point) => (
          <div className="auth-trust-card" key={point.label}>
            <strong>{point.label}</strong>
            <span>{point.title}</span>
            <small>{point.detail}</small>
          </div>
        ))}
      </div>
    </div>
  );
}
