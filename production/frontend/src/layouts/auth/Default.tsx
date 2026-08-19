import type { ReactNode } from 'react';
import { Card } from '../../components/card/Card';
import '../../components/components.css';
import '../../auth/auth.css';

export interface AuthDefaultProps {
  children: ReactNode;
  eyebrow?: string;
  title?: string;
  subtitle?: string;
}

export function Default({
  children,
  eyebrow = 'Ticketing Platform',
  title,
  subtitle,
}: AuthDefaultProps) {
  return (
    <main className="auth-page">
      <section className="auth-panel" aria-labelledby="auth-layout-title">
        <div className="auth-copy">
          <p className="auth-eyebrow">{eyebrow}</p>
          <h1 id="auth-layout-title">{title}</h1>
          {subtitle ? <p>{subtitle}</p> : null}
        </div>
        <Card className="auth-card">{children}</Card>
      </section>
    </main>
  );
}
