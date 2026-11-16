import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { catalogApi } from '../shared/catalogApi';
import { useOrganizerLocale } from './OrganizerLocaleContext';

export type ComingSoonSection = 'promotions' | 'finance' | 'team';

const copy = {
  vi: {
    title: { promotions: 'Khuyến mãi', finance: 'Tài chính', team: 'Thành viên' },
    message: {
      promotions: 'Hệ thống chưa lưu mã khuyến mãi hoặc nguồn giới thiệu cho đơn hàng.',
      finance: 'Chưa có dữ liệu phí nền tảng, phí thanh toán, thuế hoặc trạng thái chi trả.',
      team: 'Chưa có mô hình phân quyền thành viên theo từng sự kiện.',
    },
    status: 'Sắp ra mắt',
    overview: 'Về tổng quan',
  },
  en: {
    title: { promotions: 'Promotions', finance: 'Finance', team: 'Team' },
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
        <section aria-labelledby={`event-${section}-title`} className="max-w-2xl rounded-xl border border-[#1f2937] bg-[#1c212b] p-5 sm:p-7">
          <span className="inline-flex rounded-full border border-[#374151] bg-[#111419] px-2.5 py-1 text-xs font-semibold text-[#e5e7eb]">{t.status}</span>
          <h2 id={`event-${section}-title`} className="mt-4 text-lg font-bold text-white">{t.title[section]}</h2>
          <p className="mt-2 text-sm leading-relaxed text-[#d1d5db]">{t.message[section]}</p>
          <button type="button" onClick={() => navigate(`/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}`)} className="mt-5 min-h-10 rounded-lg border border-[#374151] px-3.5 text-xs font-bold text-white hover:border-[#22c55e] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]">{t.overview}</button>
        </section>
      </WorkspaceState>
    </EventWorkspace>
  );
}
