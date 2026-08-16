import { useState } from 'react';
import { useAuth } from '../shared/auth';
import { Card } from '../components/card/Card';
import { IconBox } from '../components/icons/IconBox';
import { Member } from '../components/card/Member';
import { SwitchField } from '../components/fields/SwitchField';
import { HSeparator } from '../components/separator/Separator';
import '../components/components.css';
import './auth.css';

type AuthTab = 'login' | 'register';

const devAccounts = [
  { user: 'admin1', password: 'Admin@1234', role: 'Admin' },
  { user: 'organizer1', password: 'Org@1234', role: 'Organizer' },
  { user: 'testuser', password: 'Test@1234', role: 'Customer' },
];

export function AuthPage() {
  const { login, isLoading, session } = useAuth();
  const [activeTab, setActiveTab] = useState<AuthTab>('login');
  const [keepLoggedIn, setKeepLoggedIn] = useState(true);

  return (
    <main className="auth-page">
      <section className="auth-panel" aria-labelledby="auth-title">
        <div className="auth-copy">
          <p className="auth-eyebrow">Ticketing Platform</p>
          <h1 id="auth-title">Dang nhap de quan tri van hanh</h1>
          <p>Frontend su dung BFF session cookie va chuyen huong sang Keycloak qua backend.</p>
          <div className="auth-feature">
            <IconBox>🎟️</IconBox>
            <span>Identity Admin, sơ đồ ghế Konva & hạ tầng BFF session cookie</span>
          </div>
        </div>

        <Card className="auth-card">
          <div className="auth-tabs" role="tablist" aria-label="Authentication">
            <button
              type="button"
              className={activeTab === 'login' ? 'active' : ''}
              onClick={() => setActiveTab('login')}
            >
              Dang nhap
            </button>
            <button
              type="button"
              className={activeTab === 'register' ? 'active' : ''}
              onClick={() => setActiveTab('register')}
            >
              Dang ky
            </button>
          </div>

          {activeTab === 'login' ? (
            <div className="auth-stack">
              <div>
                <h2>Dang nhap bang Keycloak</h2>
                <p>
                  Nut ben duoi se mo luong Authorization Code + PKCE qua backend
                  `http://localhost:5000/auth/login`.
                </p>
              </div>

              <SwitchField
                id="auth-keep-logged-in"
                label="Keep me logged in"
                description="Gia han session cookie truoc khi het han"
                checked={keepLoggedIn}
                onChange={setKeepLoggedIn}
              />

              <button type="button" className="auth-primary" onClick={login} disabled={isLoading}>
                Tiep tuc dang nhap
              </button>

              <div className="auth-session">
                <span>Trang thai hien tai</span>
                <strong>{session?.authenticated ? 'Da dang nhap' : 'Guest session'}</strong>
              </div>

              <HSeparator />

              <div className="auth-dev">
                <span>Tai khoan dev trong realm</span>
                {devAccounts.map((account) => (
                  <Member
                    key={account.user}
                    name={account.user}
                    job={`${account.role} — ${account.password}`}
                  />
                ))}
              </div>
            </div>
          ) : (
            <div className="auth-stack">
              <div>
                <h2>Dang ky chua duoc bat</h2>
                <p>
                  Realm Keycloak hien dang dat `registrationAllowed: false`, nen frontend khong the
                  tao tai khoan self-service that.
                </p>
              </div>

              <button type="button" className="auth-primary" onClick={() => setActiveTab('login')}>
                Quay lai dang nhap
              </button>
            </div>
          )}
        </Card>
      </section>
    </main>
  );
}
