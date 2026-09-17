import { Link } from 'react-router-dom';
import { EmptyState } from '../components/ui/EmptyState';

export function NotFoundPage() {
  return (
    <main className="page">
      <EmptyState title="404 — Không tìm thấy trang" hint={<Link to="/">Về trang chủ</Link>} />
    </main>
  );
}

export function ForbiddenPage() {
  return (
    <main className="page">
      <EmptyState title="403 — Không có quyền truy cập" hint={<Link to="/">Về trang chủ</Link>} />
    </main>
  );
}
