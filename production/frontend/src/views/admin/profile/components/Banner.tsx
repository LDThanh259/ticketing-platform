import avatarSimmmple from '../../../../assets/img/avatars/avatarSimmmple.png';
import bannerImg from '../../../../assets/img/profile/Project3.png';
import { Card } from '../../../../components/card/Card';

export function Banner() {
  return (
    <Card className="profile-banner">
      <img className="profile-banner-cover" src={bannerImg} alt="Profile cover" />
      <div className="profile-banner-info">
        <img className="profile-banner-avatar" src={avatarSimmmple} alt="Esthera Jackson" />
        <div>
          <h2>Esthera Jackson</h2>
          <span className="mini-stat-label">Identity Admin — Administrator</span>
        </div>
        <button type="button" className="btn btn-primary">
          ✏️ Edit profile
        </button>
      </div>
    </Card>
  );
}
