import { useState, type ReactNode } from 'react';
import { Ban, Check, ChevronLeft, Image } from 'lucide-react';
import type { CatalogEventDto } from '../../shared/catalogApi';
import { formatAmount, resolveCurrency } from '../../shared/money';
import { SafeDescription } from '../../catalog/SafeDescription';
import { mediaUrl } from '../../catalog/catalogUtils';
import { PageHeader, StatusBadge } from '../ui';
import {
  eventModeLabel,
  eventStatusLabel,
  formatCount,
  formatDateTime,
  showStatusLabel,
  ticketStatusLabel,
} from '../catalogLabels';

export interface EventDetailViewProps {
  event: CatalogEventDto;
  canReview: boolean;
  mfaBlocked: boolean;
  busy: boolean;
  onBack: () => void;
  onApprove: () => void;
  onReject: () => void;
}

function Detail({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children || '—'}</dd>
    </div>
  );
}

/** Read-only Catalog data; approval callbacks retain the existing request/version checks. */
export function EventDetailView({
  event,
  canReview,
  mfaBlocked,
  busy,
  onBack,
  onApprove,
  onReject,
}: EventDetailViewProps) {
  const [tab, setTab] = useState<'info' | 'content' | 'tickets'>('info');
  const [showId, setShowId] = useState(event.shows?.[0]?.id ?? '');
  const [imageFailed, setImageFailed] = useState(false);
  const shows = event.shows ?? [];
  const show = shows.find((item) => item.id === showId) ?? shows[0];
  const ticketTypes = shows.flatMap((item) => item.ticketTypes ?? []);
  const currency = resolveCurrency(event.currency);
  const money = (amount: number) => formatAmount(amount, currency);
  const prices = ticketTypes
    .map((ticket) => Number(ticket.price) || 0)
    .filter((price) => price > 0);
  const capacity = ticketTypes.reduce((sum, ticket) => sum + (Number(ticket.capacity) || 0), 0);
  const inventoryValue = ticketTypes.reduce(
    (sum, ticket) => sum + (Number(ticket.price) || 0) * (Number(ticket.capacity) || 0),
    0
  );
  const pending = event.status === 1;
  return (
    <section className="t-stack" aria-labelledby="event-detail-title">
      <PageHeader
        eyebrow="Tổng quan & sự kiện / Duyệt sự kiện"
        title={<span id="event-detail-title">{event.title}</span>}
        description={event.organizerName || 'Chưa có tên ban tổ chức'}
        actions={
          <button className="btn btn-secondary" onClick={onBack}>
            <ChevronLeft size={16} />
            Về bảng
          </button>
        }
      />
      <div className="pen-actions">
        <StatusBadge tone={pending ? 'warning' : event.status === 2 ? 'success' : 'neutral'}>
          {eventStatusLabel(event.status)}
        </StatusBadge>
        {pending && canReview && (
          <>
            <button className="btn btn-accent" onClick={onApprove} disabled={busy}>
              <Check size={16} />
              Phê duyệt
            </button>
            <button className="btn btn-danger" onClick={onReject} disabled={busy}>
              <Ban size={16} />
              Từ chối
            </button>
          </>
        )}
      </div>
      <div className="pen-channel-tabs" role="tablist" aria-label="Chi tiết sự kiện">
        {(
          [
            { id: 'info', label: 'Thông tin' },
            { id: 'content', label: 'Nội dung & ảnh' },
            { id: 'tickets', label: 'Lịch & vé' },
          ] as const
        ).map((item) => (
          <button
            key={item.id}
            className="btn btn-secondary"
            role="tab"
            aria-selected={tab === item.id}
            aria-controls={`event-panel-${item.id}`}
            onClick={() => setTab(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>
      <div
        role="tabpanel"
        id={`event-panel-${tab}`}
        aria-label={
          tab === 'info' ? 'Thông tin' : tab === 'content' ? 'Nội dung & ảnh' : 'Lịch & vé'
        }
      >
        {tab === 'info' && (
          <section className="pen-detail t-stack">
            <h2 className="t-panel-t">Thông tin sự kiện</h2>
            <dl>
              <Detail label="Tiêu đề">{event.title}</Detail>
              <Detail label="Ban tổ chức">{event.organizerName || event.organizerId}</Detail>
              <Detail label="Danh mục">
                {event.categoryNames?.join(', ') || event.categoryName || event.categorySlug}
              </Detail>
              <Detail label="Chế độ">{eventModeLabel(event.mode)}</Detail>
              <Detail label="Thời gian">
                {formatDateTime(event.startAt)} – {formatDateTime(event.endAt)}
              </Detail>
              <Detail label="Tiền tệ giá vé">{currency}</Detail>
              <Detail label="Địa điểm">
                {event.mode === 1
                  ? 'Sự kiện trực tuyến'
                  : event.venueSnapshot?.name || event.venueId}
              </Detail>
              <Detail label="Mã sự kiện">{event.id}</Detail>
            </dl>
            {event.cancelReason && (
              <p className="pen-info">
                <strong>Lý do trả lại:</strong> {event.cancelReason}
              </p>
            )}
            <details>
              <summary>Thống kê và nhật ký thay đổi</summary>
              <dl className="mt-4">
                <Detail label="Số suất diễn">{formatCount(shows.length)}</Detail>
                <Detail label="Số loại vé">{formatCount(ticketTypes.length)}</Detail>
                <Detail label="Tổng sức chứa">{formatCount(capacity)}</Detail>
                <Detail label="Khoảng giá vé">
                  {prices.length
                    ? `${money(Math.min(...prices))} – ${money(Math.max(...prices))}`
                    : '—'}
                </Detail>
                <Detail label="Giá trị toàn bộ sức chứa">{money(inventoryValue)}</Detail>
                <Detail label="Đã phê duyệt">{formatDateTime(event.approvedAt)}</Detail>
                <Detail label="Cập nhật gần nhất">{formatDateTime(event.updatedAt)}</Detail>
                <Detail label="Tạo bản ghi">{formatDateTime(event.createdAt)}</Detail>
              </dl>
            </details>
          </section>
        )}
        {tab === 'content' && (
          <div className="t-stack">
            <section className="pen-detail t-stack">
              <h2 className="t-panel-t">Ảnh bìa</h2>
              {event.bannerMediaId && !imageFailed ? (
                <>
                  <img
                    className="pen-event-banner"
                    src={mediaUrl(event.bannerMediaId)}
                    alt={`Ảnh bìa ${event.title}`}
                    onError={() => setImageFailed(true)}
                  />
                  <a
                    className="pen-detail-link"
                    href={mediaUrl(event.bannerMediaId)}
                    target="_blank"
                    rel="noreferrer"
                  >
                    Mở ảnh gốc →
                  </a>
                </>
              ) : (
                <div className="t-ds">
                  <Image size={32} />
                  <p>{imageFailed ? 'Không tải được ảnh bìa' : 'Sự kiện chưa có ảnh bìa'}</p>
                </div>
              )}
            </section>
            <section className="pen-detail t-stack">
              <h2 className="t-panel-t">Mô tả sự kiện</h2>
              {event.description ? (
                <SafeDescription value={event.description} />
              ) : (
                <p>Chưa có mô tả.</p>
              )}
            </section>
          </div>
        )}
        {tab === 'tickets' && (
          <div className="t-stack">
            <label className="t-stack-sm">
              Suất diễn đang xem
              <select
                className="form-select"
                value={show?.id ?? ''}
                onChange={(e) => setShowId(e.target.value)}
              >
                {shows.map((item) => (
                  <option key={item.id} value={item.id}>
                    {formatDateTime(item.startAt)} – {showStatusLabel(item.status)}
                  </option>
                ))}
              </select>
            </label>
            {show ? (
              <>
                <div className="pen-info">
                  {formatDateTime(show.startAt)} – {formatDateTime(show.endAt)} ·{' '}
                  {showStatusLabel(show.status)}
                </div>
                <section className="t-panel">
                  <div className="t-panel-hd">
                    <h2 className="t-panel-t">Loại vé trong suất diễn</h2>
                  </div>
                  {show.ticketTypes?.length ? (
                    <table className="t-tbl pen-responsive-table">
                      <thead>
                        <tr>
                          <th>Loại vé</th>
                          <th>Giá vé</th>
                          <th>Sức chứa</th>
                          <th>Trạng thái</th>
                        </tr>
                      </thead>
                      <tbody>
                        {show.ticketTypes.map((ticket) => (
                          <tr key={ticket.id}>
                            <td data-label="Loại vé">{ticket.name}</td>
                            <td data-label="Giá vé">{money(Number(ticket.price) || 0)}</td>
                            <td data-label="Sức chứa">
                              {formatCount(Number(ticket.capacity) || 0)}
                            </td>
                            <td data-label="Trạng thái">
                              <StatusBadge>{ticketStatusLabel(ticket.status)}</StatusBadge>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  ) : (
                    <p className="t-panel-bd">Suất diễn chưa khai báo loại vé.</p>
                  )}
                </section>
              </>
            ) : (
              <div className="pen-info">Sự kiện chưa có suất diễn.</div>
            )}
          </div>
        )}
      </div>
      <p className="pen-info">
        {pending
          ? canReview
            ? 'Phê duyệt sẽ xuất bản sự kiện. Từ chối trả về nháp và bắt buộc nhập lý do.'
            : mfaBlocked
              ? 'Cần xác thực MFA trước khi phê duyệt hoặc từ chối.'
              : 'Bạn chưa có quyền phê duyệt hoặc từ chối sự kiện.'
          : `Sự kiện đang ở trạng thái ${eventStatusLabel(event.status)}.`}
      </p>
    </section>
  );
}
