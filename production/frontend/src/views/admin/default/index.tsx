import { ArrowRight, BarChart3, CalendarDays, ClipboardList, CircleDashed } from 'lucide-react';
import { AppLink } from '../../../components/common/AppLink';

const overviewMetrics = [
  { label: 'Chờ duyệt', icon: ClipboardList, note: 'Sự kiện cần xử lý' },
  { label: 'Đã xuất bản', icon: CalendarDays, note: 'Sự kiện đang hiển thị' },
  { label: 'Tổng sự kiện', icon: BarChart3, note: 'Toàn bộ trạng thái' },
];

export default function DashboardDefault() {
  return (
    <section className="t-stack" aria-labelledby="overview-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="overview-title">
            Tổng quan vận hành
          </h2>
          <p className="page-subtitle">Tình hình vận hành và các mục cần theo dõi.</p>
        </div>
        <AppLink className="btn btn-secondary" to="/admin/event-review">
          Mở quản lý sự kiện <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
        </AppLink>
      </div>

      <div className="t-kpis">
        {overviewMetrics.map(({ label, icon: Icon, note }) => (
          <div className="t-kpi" key={label}>
            <span className="t-kpi-l">{label}</span>
            <strong className="t-kpi-v" aria-label="Chưa có dữ liệu">
              —
            </strong>
            <span className="t-kpi-d">{note}</span>
            <Icon className="t-overview-kpi-icon" aria-hidden="true" />
          </div>
        ))}
      </div>

      <div className="t-grid12">
        <section className="t-panel t-c8" aria-labelledby="overview-revenue-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-revenue-title">
                Doanh thu nền tảng · 14 ngày
              </h3>
              <div className="t-panel-x">Biểu đồ sẽ hiển thị khi có dữ liệu tổng hợp.</div>
            </div>
          </div>
          <div className="t-overview-empty">
            <CircleDashed aria-hidden="true" />
            <span>Chưa có dữ liệu doanh thu</span>
          </div>
        </section>
        <section className="t-panel t-c4" aria-labelledby="overview-category-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-category-title">
                Cơ cấu theo danh mục
              </h3>
              <div className="t-panel-x">Tổng hợp từ sự kiện đã xuất bản.</div>
            </div>
          </div>
          <div className="t-overview-empty">
            <CircleDashed aria-hidden="true" />
            <span>Chưa có dữ liệu danh mục</span>
          </div>
        </section>
      </div>

      <div className="t-grid12">
        <section className="t-panel t-c7" aria-labelledby="overview-review-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-review-title">
                Sự kiện cần chú ý
              </h3>
              <div className="t-panel-x">Mở danh sách để xem trạng thái và xử lý.</div>
            </div>
            <AppLink className="btn btn-secondary btn-sm" to="/admin/event-review">
              Mở bảng <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
            </AppLink>
          </div>
          <div className="t-overview-empty">
            <CircleDashed aria-hidden="true" />
            <span>Chưa có dữ liệu sự kiện</span>
          </div>
        </section>
        <section className="t-panel t-c5" aria-labelledby="overview-activity-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-activity-title">
                Hoạt động gần đây
              </h3>
              <div className="t-panel-x">Nhật ký hệ thống, mới nhất trước.</div>
            </div>
            <AppLink className="btn btn-secondary btn-sm" to="/admin/audit-logs">
              Mở nhật ký <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
            </AppLink>
          </div>
          <div className="t-overview-empty">
            <CircleDashed aria-hidden="true" />
            <span>Chưa có hoạt động để hiển thị</span>
          </div>
        </section>
      </div>
    </section>
  );
}
