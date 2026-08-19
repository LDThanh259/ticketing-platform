import { Card } from '../components/card/Card';
import { useAuth } from '../shared/auth';
import '../components/components.css';
import { AuthBrandPanel } from './AuthBrandPanel';
import { AuthLoginPanel } from './AuthLoginPanel';
import type { AuthSessionStatusKind } from './AuthSessionStatus';
import type { AuthRedirectContext } from './types';
import './auth.css';

export interface AuthPageProps {
  redirectContext?: AuthRedirectContext;
  onContinue?: () => void;
}

export function AuthPage({ redirectContext, onContinue = () => undefined }: AuthPageProps) {
  const { session, isAuthenticated, isLoading, rateLimited, login } = useAuth();

  const status: AuthSessionStatusKind = isLoading
    ? 'loading'
    : rateLimited.isRateLimited
      ? 'rate-limited'
      : isAuthenticated
        ? 'authenticated'
        : 'guest';

  return (
    <main className="auth-page">
      <section className="auth-shell" aria-labelledby="auth-title">
        <AuthBrandPanel context={redirectContext} />
        <Card className="auth-card">
          <div className="auth-tabs" role="tablist" aria-label="Đăng nhập và đăng ký">
            <button type="button" className="active" role="tab" aria-selected="true">
              Đăng nhập
            </button>
            <button type="button" role="tab" aria-selected="false" disabled>
              Đăng ký
            </button>
          </div>
          <AuthLoginPanel
            status={status}
            session={session}
            rateLimited={rateLimited}
            context={redirectContext}
            onLogin={login}
            onContinue={onContinue}
          />
        </Card>
      </section>
    </main>
  );
}
