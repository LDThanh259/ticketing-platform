import { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import OrganizerLayout, { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import { PageHeader, StateBlock, StatusBadge, OcButton } from './ui';
import { eventStaffApi, EVENT_ROLE_LABELS, type EventAccessDto } from '../shared/eventStaffApi';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { useAuth } from '../shared/auth';

interface EventLink { label: string; to: string }

/** Các trang người dùng mở được trên sự kiện, theo quyền `/access` đã tính sẵn. */
export function eventLinks(event: EventAccessDto): EventLink[] {
  const has = (permission: string) => event.permissions.includes(permission);
  const base = `/org/${encodeURIComponent(event.organizationId)}/events/${encodeURIComponent(event.eventId)}`;
  const links: EventLink[] = [];
  if (has('event.update')) links.push({ label: 'Sửa sự kiện', to: `/edit/${encodeURIComponent(event.eventId)}` });
  if (has('event.maps.edit')) links.push({ label: 'Sơ đồ chỗ ngồi', to: `/my-events/${encodeURIComponent(event.eventId)}/map` });
  if (has('event.staff.manage')) links.push({ label: 'Nhân sự', to: `${base}/team` });
  if (has('event.gates.manage')) links.push({ label: 'Cổng & ca trực', to: `${base}/checkin` });
  if (has('event.scanner.eligible')) links.push({ label: 'Mở máy quét', to: '/scanner' });
  return links;
}

/**
 * "Sự kiện được phân công": mọi sự kiện người dùng có quyền, theo mọi nguồn. Là trang chính của
 * người không có quyền xem danh sách sự kiện cấp tổ chức.
 */
export default function AssignedEventsPage() {
  const navigate = useNavigate();
  const { logout } = useAuth();
  const [items, setItems] = useState<EventAccessDto[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setItems(null);
    setError(null);
    eventStaffApi.getAssigned(1, 100, controller.signal)
      .then((page) => { if (!controller.signal.aborted) setItems(page.items); })
      .catch(() => { if (!controller.signal.aborted) setError('Không tải được danh sách sự kiện được phân công.'); });
    return () => controller.abort();
  }, [reloadKey]);

  // Trang của sự kiện gọi API bằng tổ chức của sự kiện, không phải tổ chức đang chọn.
  const open = useCallback((event: EventAccessDto, to: string) => {
    setCurrentOrganizationId(event.organizationId);
    navigate(to);
  }, [navigate]);

  return (
    <OrganizerLayout
      activeItem="events"
      title={<span className="font-medium text-[var(--tbx-ink)]">Sự kiện được phân công</span>}
      headerActions={<span />}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onLogout={() => { void logout().then(() => { window.location.href = '/'; }); }}
    >
      <div className="mx-auto max-w-[1200px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader
          title="Sự kiện được phân công"
          description={items ? `${items.length.toLocaleString('vi-VN')} sự kiện` : 'Đang tải…'}
        />
        {error && <StateBlock kind="error" title={error} action={<OcButton size="sm" onClick={() => setReloadKey((key) => key + 1)}>Thử lại</OcButton>} />}
        {!error && !items && <StateBlock kind="loading" title="Đang tải sự kiện…" />}
        {items && items.length === 0 && (
          <StateBlock kind="empty" title="Bạn chưa được phân công vào sự kiện nào" hint="Quản lý của sự kiện sẽ thêm bạn vào nhân sự sự kiện." />
        )}
        {items && items.length > 0 && (
          <ul className="divide-y divide-[var(--tbx-border)] border-y border-[var(--tbx-border)]">
            {items.map((event) => {
              const links = eventLinks(event);
              const inherited = !event.sources.includes('event_member');
              return (
                <li key={event.eventId} className="flex flex-wrap items-center justify-between gap-4 py-4">
                  <div className="min-w-0">
                    <p className="truncate text-sm font-medium text-[var(--tbx-ink)]">{event.title}</p>
                    <div className="mt-1.5 flex flex-wrap items-center gap-1.5">
                      {event.roles.map((role) => <StatusBadge key={role} tone="info">{EVENT_ROLE_LABELS[role] ?? role}</StatusBadge>)}
                      {inherited && <StatusBadge tone="neutral">Kế thừa từ BTC</StatusBadge>}
                      {event.membershipSuspended && <StatusBadge tone="warning">Tạm khóa</StatusBadge>}
                      {event.membershipExpiresAt && (
                        <span className="text-xs text-[var(--tbx-muted)]">Hết hạn {new Date(event.membershipExpiresAt).toLocaleDateString('vi-VN')}</span>
                      )}
                    </div>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    {links.map((link) => (
                      <Link
                        key={link.to}
                        to={link.to}
                        onClick={(click) => { click.preventDefault(); open(event, link.to); }}
                        className="inline-flex min-h-9 items-center rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)] transition hover:bg-[var(--tbx-surface-elevated)]"
                      >
                        {link.label}
                      </Link>
                    ))}
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </OrganizerLayout>
  );
}
