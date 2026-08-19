import { useEffect, useState } from 'react';
import type { UserSessionData } from '../shared/auth';
import { SwitchField } from '../components/fields/SwitchField';
import { HSeparator } from '../components/separator/Separator';
import { AuthDevAccounts } from './AuthDevAccounts';
import { AuthSessionStatus, type AuthSessionStatusKind } from './AuthSessionStatus';
import type { AuthRedirectContext } from './types';

export interface AuthLoginPanelProps {
  status: AuthSessionStatusKind;
  session: UserSessionData | null;
  rateLimited: { isRateLimited: boolean; retryAfterSeconds?: number };
  context?: AuthRedirectContext;
  onLogin: () => void;
  onContinue: () => void;
}

export function AuthLoginPanel({
  status,
  session,
  rateLimited,
  context,
  onLogin,
  onContinue,
}: AuthLoginPanelProps) {
  const [keepLoggedIn, setKeepLoggedIn] = useState(true);
  const [secondsLeft, setSecondsLeft] = useState(rateLimited.retryAfterSeconds ?? 0);

  useEffect(() => {
    if (!rateLimited.isRateLimited || rateLimited.retryAfterSeconds === undefined) {
      return;
    }

    setSecondsLeft(rateLimited.retryAfterSeconds);
    const timer = window.setInterval(() => {
      setSecondsLeft((current) => Math.max(0, current - 1));
    }, 1000);

    return () => window.clearInterval(timer);
  }, [rateLimited.isRateLimited, rateLimited.retryAfterSeconds]);

  const continueLabel = context === 'map' ? 'Xem sơ đồ ghế' : 'Vào trang quản trị';

  return (
    <section className="auth-login-panel" aria-labelledby="auth-login-title">
      <div className="auth-card-header">
        <div>
          <span className="auth-card-kicker">Tài khoản</span>
          <h2 id="auth-login-title">Đăng nhập bằng Keycloak</h2>
        </div>
        <AuthSessionStatus
          status={status}
          label={
            status === 'authenticated' && session?.userName
              ? `Đã đăng nhập · ${session.userName}`
              : undefined
          }
        />
      </div>

      {context ? (
        <p className="auth-context-note">
          {context === 'map'
            ? 'Bạn cần đăng nhập để truy cập khu vực sơ đồ ghế.'
            : 'Bạn cần đăng nhập để truy cập khu vực quản trị.'}
        </p>
      ) : null}

      {status === 'loading' ? (
        <>
          <p>Đang kiểm tra phiên đăng nhập với backend BFF.</p>
          <button type="button" className="auth-primary" disabled>
            Đang kiểm tra phiên...
          </button>
        </>
      ) : null}

      {status === 'authenticated' && session ? (
        <>
          <div className="auth-session">
            <span>Trạng thái hiện tại</span>
            <strong>{session.userName ?? session.subject ?? 'Người dùng'}</strong>
            {session.roles && session.roles.length > 0 ? (
              <small>Vai trò: {session.roles.join(', ')}</small>
            ) : null}
          </div>
          <button type="button" className="auth-primary" onClick={onContinue}>
            {continueLabel}
          </button>
        </>
      ) : null}

      {status === 'rate-limited' ? (
        <>
          <div className="auth-warning" role="alert">
            <strong>Đã gửi quá nhiều yêu cầu</strong>
            <span>
              {secondsLeft > 0
                ? `Vui lòng thử lại sau ${secondsLeft} giây.`
                : 'Bạn có thể thử đăng nhập lại ngay bây giờ.'}
            </span>
          </div>
          <button
            type="button"
            className="auth-primary"
            disabled={secondsLeft > 0}
            onClick={onLogin}
          >
            Tiếp tục đăng nhập
          </button>
        </>
      ) : null}

      {status === 'guest' ? (
        <>
          <p>
            Nút bên dưới sẽ mở luồng Authorization Code + PKCE qua backend
            `http://localhost:5000/auth/login`.
          </p>
          <SwitchField
            id="auth-keep-logged-in"
            label="Duy trì đăng nhập"
            description="Gia hạn session cookie trước khi hết hạn"
            checked={keepLoggedIn}
            onChange={setKeepLoggedIn}
          />
          <button type="button" className="auth-primary" onClick={onLogin}>
            Tiếp tục đăng nhập
          </button>
          <div className="auth-session">
            <span>Trạng thái hiện tại</span>
            <strong>Phiên khách</strong>
            <small>Đăng nhập để truy cập các tính năng dành riêng cho người dùng có quyền.</small>
          </div>
          <p className="auth-help">Cần tài khoản? Liên hệ quản trị viên.</p>
          {import.meta.env.DEV ? (
            <>
              <HSeparator />
              <AuthDevAccounts />
            </>
          ) : null}
        </>
      ) : null}
    </section>
  );
}
