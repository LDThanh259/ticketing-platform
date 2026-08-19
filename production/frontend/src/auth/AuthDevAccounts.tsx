import { useState } from 'react';
import { Member } from '../components/card/Member';

const devAccounts = [
  { user: 'admin1', password: 'Admin@1234', role: 'Admin' },
  { user: 'organizer1', password: 'Org@1234', role: 'Organizer' },
  { user: 'testuser', password: 'Test@1234', role: 'Customer' },
];

export function AuthDevAccounts() {
  const [visible, setVisible] = useState<Record<string, boolean>>({});

  if (!import.meta.env.DEV) {
    return null;
  }

  return (
    <details className="auth-dev-panel">
      <summary>Tài khoản dev trong realm</summary>
      <div className="auth-dev-list">
        {devAccounts.map((account) => {
          const isVisible = visible[account.user] === true;
          return (
            <Member
              key={account.user}
              name={account.user}
              job={`${account.role} — ${isVisible ? account.password : '••••••••'}`}
              actions={
                <button
                  type="button"
                  className="auth-dev-toggle"
                  aria-pressed={isVisible}
                  onClick={() =>
                    setVisible((current) => ({ ...current, [account.user]: !isVisible }))
                  }
                >
                  {isVisible ? 'Ẩn' : 'Hiện'}
                </button>
              }
            />
          );
        })}
      </div>
    </details>
  );
}
