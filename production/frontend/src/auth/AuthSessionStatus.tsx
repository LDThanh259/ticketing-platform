export type AuthSessionStatusKind = 'guest' | 'loading' | 'authenticated' | 'rate-limited';

const labels: Record<AuthSessionStatusKind, string> = {
  guest: 'Phiên khách',
  loading: 'Đang kiểm tra phiên',
  authenticated: 'Đã đăng nhập',
  'rate-limited': 'Giới hạn yêu cầu',
};

export interface AuthSessionStatusProps {
  status: AuthSessionStatusKind;
  label?: string;
}

export function AuthSessionStatus({ status, label }: AuthSessionStatusProps) {
  return (
    <span className={`auth-status auth-status--${status}`} role="status">
      {label ?? labels[status]}
    </span>
  );
}
