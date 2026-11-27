import { useState } from 'react';
import type { ReactNode } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Card } from '../components/card/Card';
import { useAuth } from '../shared/auth';
import '../components/components.css';
import './auth.css';
import { AuthBrandPanel } from './AuthBrandPanel';
import { AuthLoginPanel } from './AuthLoginPanel';
import { AuthRegisterPanel } from './AuthRegisterPanel';
import { AuthSessionStatus } from './AuthSessionStatus';
import type { AuthRedirectContext } from './types';

export interface AuthPageProps {
  redirectContext?: AuthRedirectContext;
  onContinue?: () => void;
}

type AuthTab = 'login' | 'register';

export function AuthPage({ redirectContext, onContinue = () => undefined }: AuthPageProps) {
  const { session, isAuthenticated, isLoading, logout } = useAuth();
  const [searchParams] = useSearchParams();
  const [tab, setTab] = useState<AuthTab>(() =>
    searchParams.get('mode') === 'register' ? 'register' : 'login'
  );
  const redirect = searchParams.get('redirect');

  const continueLabel = redirectContext === 'map' ? 'Xem sơ đồ ghế' : redirectContext === 'admin' ? 'Vào trang quản trị' : 'Tiếp tục';
  const contextNote =
    redirectContext === 'map'
      ? 'Bạn cần đăng nhập để truy cập khu vực sơ đồ ghế.'
      : 'Bạn cần đăng nhập để truy cập khu vực quản trị.';

  const switchTab = (next: AuthTab) => {
    setTab(next);
    // keep ?redirect= intact; only normalize the mode marker
    const params = new URLSearchParams(searchParams);
    if (next === 'register') params.set('mode', 'register');
    else params.delete('mode');
  };

  let panel: ReactNode;
  if (isLoading) {
    panel = (
      <div className="auth-login-panel" aria-live="polite">
        <p>Đang kiểm tra phiên đăng nhập với backend...</p>
        <button type="button" className="auth-primary" disabled>
          Đang kiểm tra phiên...
        </button>
      </div>
    );
  } else if (isAuthenticated && session) {
    panel = (
      <div className="auth-login-panel" aria-labelledby="auth-login-title">
        <div className="auth-card-header">
          <div>
            <span className="auth-card-kicker">Tài khoản</span>
            <h2 id="auth-login-title">Bạn đã đăng nhập</h2>
          </div>
          <AuthSessionStatus
            status="authenticated"
            label={session.userName ? `Đã đăng nhập · ${session.userName}` : undefined}
          />
        </div>
        <div className="auth-session">
          <span>Tài khoản hiện tại</span>
          <strong>{session.userName ?? session.subject ?? 'Người dùng'}</strong>
          {session.roles && session.roles.length > 0 ? (
            <small>Vai trò: {session.roles.join(', ')}</small>
          ) : null}
        </div>
        <button type="button" className="auth-primary" onClick={onContinue}>
          {continueLabel}
        </button>
        <button type="button" className="auth-secondary" onClick={() => void logout()}>
          Đăng xuất và dùng tài khoản khác
        </button>
      </div>
    );
  } else {
    panel = (
      <>
        <div className="auth-tabs" role="tablist" aria-label="Đăng nhập và đăng ký">
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'login'}
            className={tab === 'login' ? 'active' : ''}
            onClick={() => switchTab('login')}
          >
            Đăng nhập
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'register'}
            className={tab === 'register' ? 'active' : ''}
            onClick={() => switchTab('register')}
          >
            Đăng ký
          </button>
        </div>
        {tab === 'login' ? (
          <AuthLoginPanel
            redirect={redirect ?? undefined}
            onSwitchToRegister={() => switchTab('register')}
          />
        ) : (
          <AuthRegisterPanel onSwitchToLogin={() => switchTab('login')} />
        )}
      </>
    );
  }

  return (
    <main className="auth-page">
      <section className="auth-shell auth-shell--login" aria-labelledby="auth-title">
        <AuthBrandPanel context={redirectContext} mode={tab} />
        <Card className="auth-card">
          {redirectContext ? <p className="auth-context-note">{contextNote}</p> : null}
          {panel}
        </Card>
      </section>
    </main>
  );
}
