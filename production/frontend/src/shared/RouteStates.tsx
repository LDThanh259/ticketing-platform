import { useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { EmptyState } from '../components/ui/EmptyState';
import { safeLocalPath } from '../auth/accountApi';
import { useAuth } from './auth';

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

export function PrivilegedMfaPage() {
  const { logout } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const signInAgain = async () => {
    if (busy) return;
    setBusy(true);
    setError('');
    try {
      if (await logout()) {
        const target = safeLocalPath(`${location.pathname}${location.search}${location.hash}`);
        navigate(`/auth?redirect=${encodeURIComponent(target)}`, { replace: true });
      } else {
        setError('Chưa đăng xuất được. Vui lòng thử lại.');
      }
    } catch {
      setError('Chưa đăng xuất được. Vui lòng thử lại.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="page">
      <h1>Cần xác thực hai bước</h1>
      <p>Phiên hiện tại chưa có xác thực hai bước để mở trang này.</p>
      <p>Nếu chưa bật, hãy thiết lập trong phần Bảo mật tài khoản và lưu mã khôi phục. Sau đó đăng xuất rồi đăng nhập lại bằng mã xác thực.</p>
      <p><Link className="btn btn-secondary" to="/account/security/two-factor/setup">Thiết lập xác thực hai bước</Link></p>
      <button type="button" className="btn" disabled={busy} onClick={() => void signInAgain()}>
        {busy ? 'Đang đăng xuất…' : 'Đăng xuất và đăng nhập lại'}
      </button>
      {error ? <p role="alert">{error}</p> : null}
    </section>
  );
}
