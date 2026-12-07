import { Link } from 'react-router-dom';
import { ShieldCheck } from 'lucide-react';
import { AccountProfilePage } from '../../../auth/AccountProfilePage';
import { AccountLanguageProvider } from '../../../auth/AccountSettingsContext';

export default function Profile() {
  return (
    <div className="t-stack ws-profile">
      <AccountLanguageProvider fixedLocale="vi">
        <AccountProfilePage embedded />
      </AccountLanguageProvider>
      <section
        className="t-panel t-panel-bd ws-profile-security"
        aria-labelledby="admin-profile-security"
      >
        <ShieldCheck size={24} aria-hidden="true" />
        <div>
          <h2 className="t-panel-t" id="admin-profile-security">
            Bảo mật tài khoản
          </h2>
          <p>Quản lý mật khẩu, xác thực hai lớp và thiết bị đăng nhập.</p>
        </div>
        <Link className="btn btn-secondary" to="/account/security">
          Mở cài đặt bảo mật
        </Link>
      </section>
    </div>
  );
}
