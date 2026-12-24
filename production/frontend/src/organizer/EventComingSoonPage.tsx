import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { catalogApi } from '../shared/catalogApi';
import { BadgePercent } from 'lucide-react';
import { useOrganizerLocale } from './OrganizerLocaleContext';
import { OcButton } from './ui';

export type ComingSoonSection = 'promotions' | 'finance' | 'team';

const copy = {
  vi: {
    title: { promotions: 'Khuyến mãi', finance: 'Tài chính', team: 'Thành viên' },
    heading: { promotions: 'Chưa hỗ trợ mã khuyến mãi', finance: 'Chưa có dữ liệu tài chính', team: 'Chưa có phân quyền theo sự kiện' },
    pricing: 'Xem Vé & giá',
    message: {
      promotions: 'Hệ thống chưa có dịch vụ mã giảm giá, nên tab này chỉ để báo trước. Giá vé hiện áp dụng đúng như cấu hình trong Vé & giá.',
      finance: 'Chưa có dữ liệu phí nền tảng, phí thanh toán, thuế hoặc trạng thái chi trả.',
      team: 'Chưa có mô hình phân quyền thành viên theo từng sự kiện.',
    },
    status: 'Sắp ra mắt',
    overview: 'Về tổng quan',
  },
  en: {
    title: { promotions: 'Promotions', finance: 'Finance', team: 'Team' },
    heading: { promotions: 'Promotion codes are not supported yet', finance: 'Finance data is not available yet', team: 'Event-level team roles are not available yet' },
    pricing: 'View tickets & pricing',
    message: {
      promotions: 'The system does not yet store promotion codes or referral sources for orders.',
      finance: 'Platform fees, payment fees, tax, and payout status are not available yet.',
      team: 'Event-level team permissions are not modeled yet.',
    },
    status: 'Coming soon',
    overview: 'Back to overview',
  },
} as const;

export default function EventComingSoonPage({ section }: { section: ComingSoonSection }) {
  const { eventId = '', orgId = '' } = useParams();
  const navigate = useNavigate();
  const { locale } = useOrganizerLocale();
  const t = copy[locale];
  const [eventTitle, setEventTitle] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    void catalogApi.getMyEvent(eventId, controller.signal)
      .then((event) => setEventTitle(event.title))
      .catch(() => undefined);
    return () => controller.abort();
  }, [eventId]);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab={section}
      title={eventTitle || t.title[section]}
      subtitle={t.title[section]}
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState loading={false} error={null} isEmpty={false} emptyTitle="">
        <section aria-labelledby={`event-${section}-title`} className="oc-panel flex flex-col items-center gap-3 px-6 py-16 text-center">
          <span className="grid h-11 w-11 place-items-center rounded-[10px] bg-[var(--tbx-surface-muted)]" aria-hidden="true">
            <BadgePercent className="h-5 w-5 text-[var(--tbx-muted)]" />
          </span>
          <span className="sr-only">{t.status}</span>
          <h2 id={`event-${section}-title`} className="text-base font-medium text-[var(--tbx-ink)]">{t.heading[section]}</h2>
          <p className="max-w-[520px] text-sm leading-relaxed text-[var(--tbx-text-secondary)]">{t.message[section]}</p>
          {section === 'promotions'
            ? <OcButton size="sm" onClick={() => navigate(`/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}/tickets`)}>{t.pricing}</OcButton>
            : <OcButton size="sm" onClick={() => navigate(`/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}`)}>{t.overview}</OcButton>}
        </section>
      </WorkspaceState>
    </EventWorkspace>
  );
}
