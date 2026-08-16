import { Banner } from './components/Banner';
import { General } from './components/General';
import { Information } from './components/Information';
import { Notifications } from './components/Notifications';
import { Projects } from './components/Projects';
import { Storage } from './components/Storage';
import { Upload } from './components/Upload';

export default function Profile() {
  return (
    <div className="view-page">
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
    </div>
  );
}
