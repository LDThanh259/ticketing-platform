import { Banner } from './components/Banner';
import { General } from './components/General';
import { Information } from './components/Information';
import { Notifications } from './components/Notifications';
import { Projects } from './components/Projects';
import { Storage } from './components/Storage';
import { Upload } from './components/Upload';

export default function Profile() {
  return (
    <section className="t-stack view-page" aria-labelledby="admin-profile-title">
      <div className="page-header">
        <div>
          <h2 id="admin-profile-title" className="page-title">
            Hồ sơ quản trị
          </h2>
          <p className="page-subtitle">Thông tin hồ sơ và tùy chọn tài khoản.</p>
        </div>
      </div>
      <Banner />
      <div className="view-grid-2">
        <Information />
        <General />
      </div>
      <div className="view-grid-2">
        <Notifications />
        <div className="view-stack">
          <Storage />
          <Upload />
        </div>
      </div>
      <Projects />
    </section>
  );
}
