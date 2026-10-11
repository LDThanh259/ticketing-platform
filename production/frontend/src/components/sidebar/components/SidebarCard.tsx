import type { ReactNode } from 'react';
import { Card } from '../../card/Card';

export function SidebarCard({ children }: { children?: ReactNode }) {
  if (children) {
    return <div className="admin-sidebar-card">{children}</div>;
  }
  return (
    <Card className="ui-sidebar-card admin-sidebar-card">
      <strong>Identity Admin</strong>
      <span>Quản trị users, roles &amp; permissions tập trung.</span>
    </Card>
  );
}
