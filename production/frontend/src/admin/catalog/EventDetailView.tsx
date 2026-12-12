import { useId, useState } from 'react';
import { SafeDescription } from '../../catalog/SafeDescription';
import { mediaUrl } from '../../catalog/catalogUtils';
import { Ban, Check, ChevronLeft, Image, Info } from 'lucide-react';
import type { CatalogEventDto } from '../../shared/catalogApi';
import { formatAmount, resolveCurrency } from '../../shared/money';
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

function Field({
  label,
  required,
  children,
  wide,
}: {
  label: string;
  required?: boolean;
  children: React.ReactNode;
  wide?: boolean;
}) {
  return (
    <div className={['t-fi', wide ? 't-fi-wide' : ''].filter(Boolean).join(' ')}>
      <span className="t-fi-l">
        <b>{label}</b>
        {required ? (
          <span className="t-req" aria-hidden="true">
            *
          </span>
        ) : null}
      </span>
      <div className="t-fi-c">{children}</div>
    </div>
  );
}

function ReadOnly({ value, mono }: { value: React.ReactNode; mono?: boolean }) {
  return (
    <div
      className="form-input"
      style={{
        display: 'flex',
        alignItems: 'center',
        ...(mono ? { fontSize: 'var(--t-fs-m1)' } : {}),
      }}
    >
      {value || <span className="dim">—</span>}
    </div>
  );
}

/**
 * Màn "Chi tiết & chỉnh sửa" của admin.
 *
 * Dữ liệu lấy từ CHÍNH đối tượng `CatalogEventDto` mà trang danh sách đã tải về
 * (GET /api/catalog/events/admin) — màn này không phát sinh request nào khác và
 * không thay đổi payload nào. Mọi trường đều ở chế độ chỉ đọc; hai hành động
 * duy nhất mà admin thật sự có là Phê duyệt / Từ chối, và chúng gọi đúng
 * `catalogApi.reviewEvent` như trước.
 */
export function EventDetailView({
  event,
  canReview,
  mfaBlocked,
  busy,
  onBack,
  onApprove,
  onReject,
}: EventDetailViewProps) {
  const [tab, setTab] = useState('info');
  const [bannerError, setBannerError] = useState(false);
  const tabId = useId();
  const tabs = [
    { id: 'info', label: 'Thông tin' },
    { id: 'tickets', label: 'Lịch & vé' },
    { id: 'content', label: 'Nội dung & ảnh' },
  ];
  const shows = event.shows ?? [];
  const ticketTypes = shows.flatMap((show) => show.ticketTypes ?? []);
  // Mọi hạng vé cùng tiền tệ với sự kiện; sự kiện cũ không có field ⇒ VND.
  const currency = resolveCurrency(event.currency);
  const money = (value: number) => formatAmount(value, currency);
  const capacity = ticketTypes.reduce((total, type) => total + (Number(type.capacity) || 0), 0);
  const grossValue = ticketTypes.reduce(
    (total, type) => total + (Number(type.price) || 0) * (Number(type.capacity) || 0),
    0
  );
  const prices = ticketTypes.map((type) => Number(type.price) || 0).filter((price) => price > 0);
  const hasBanner = Boolean(event.bannerMediaId);
  const isPending = event.status === 1;
  return (
    <section className="t-stack ws-event-detail" aria-labelledby="event-detail-title">
      <div className="page-header">
        <div style={{ minWidth: 0 }}>
          <h1 className="page-title" id="event-detail-title">
            {event.title}
          </h1>
          <p className="page-subtitle">
            {event.organizerName || 'Ban tổ chức chưa cung cấp tên'}
            {event.categoryName ? ` · ${event.categoryName}` : ''} · Mã {event.id}
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <span className="t-stub">
            <span className="t-bd" data-st={event.status}>
              {eventStatusLabel(event.status)}
            </span>
          </span>
          <button className="btn" type="button" onClick={onBack}>
            <ChevronLeft className="t-ic t-ic-s" aria-hidden="true" />
            Về bảng
          </button>
        </div>
      </div>

      <div className="ws-event-tabs" role="tablist" aria-label="Chi tiết sự kiện">
        {tabs.map((item, index) => (
          <button
            key={item.id}
            id={`${tabId}-${item.id}`}
            type="button"
            role="tab"
            aria-selected={tab === item.id}
            tabIndex={tab === item.id ? 0 : -1}
            aria-controls={`${tabId}-panel`}
            onClick={() => setTab(item.id)}
            onKeyDown={(event) => {
              let next = index;
              if (event.key === 'ArrowRight') next = (index + 1) % tabs.length;
              else if (event.key === 'ArrowLeft') next = (index + tabs.length - 1) % tabs.length;
              else if (event.key === 'Home') next = 0;
              else if (event.key === 'End') next = tabs.length - 1;
              else return;
              event.preventDefault();
              setTab(tabs[next].id);
              document.getElementById(`${tabId}-${tabs[next].id}`)?.focus();
            }}
          >
            {item.label}
          </button>
        ))}
      </div>
      <div
        className="t-grid12"
        id={`${tabId}-panel`}
        role="tabpanel"
        aria-labelledby={`${tabId}-${tab}`}
      >
        <div className="t-panel t-c8">
          <div className="t-panel-bd">
            <div hidden={tab !== 'info'}>
              <div className="t-sec-t">
                <span className="t-sec-n">01</span>
                <h2 className="t-panel-t">Thông tin sự kiện</h2>
              </div>
              <div className="t-form-grid" style={{ marginTop: 6 }}>
                <Field label="Tiêu đề" required wide>
                  <ReadOnly value={event.title} />
                </Field>
                <Field label="Ban tổ chức" required>
                  <ReadOnly value={event.organizerName || event.organizerId} />
                </Field>
                <Field label="Danh mục" required>
                  <ReadOnly value={event.categoryName || event.categorySlug} />
                </Field>
                <Field label="Chế độ" required>
                  <ReadOnly value={eventModeLabel(event.mode)} />
                </Field>
                <Field label="Tiền tệ giá vé" required>
                  {/* Một sự kiện chỉ có một tiền tệ cho mọi hạng vé — nêu rõ ở đây để
                    không ai đọc nhầm cột tiền trong bảng là VND. */}
                  <ReadOnly value={currency} />
                </Field>
                <Field label="Thời gian" required>
                  <ReadOnly
                    value={`${formatDateTime(event.startAt)} – ${formatDateTime(event.endAt)}`}
                  />
                </Field>
                <Field label="Địa điểm">
                  <ReadOnly
                    value={event.venueId || (event.mode === 1 ? 'Sự kiện trực tuyến' : '')}
                  />
                </Field>
              </div>
            </div>
            <div hidden={tab !== 'content'}>
              <h2 className="t-panel-t">Nội dung sự kiện</h2>
              {event.description ? (
                <SafeDescription value={event.description} />
              ) : (
                <p className="t-hint">Chưa có nội dung.</p>
              )}
              <div className="t-sec-t t-subhead" style={{ paddingTop: 18 }}>
                <span className="t-sec-n">02</span>
                <h2 className="t-panel-t">Ảnh bìa</h2>
              </div>
              <div className="t-media-readonly">
                {hasBanner && !bannerError && (
                  <img
                    className="ws-event-banner"
                    src={mediaUrl(event.bannerMediaId)}
                    alt={`Ảnh bìa ${event.title}`}
                    onError={() => setBannerError(true)}
                  />
                )}
                <div className="t-media-preview">
                  <Image className="t-ic" aria-hidden="true" />
                  <span>
                    {bannerError ? 'Không tải được ảnh' : hasBanner ? 'Đã gắn ảnh' : 'Chưa có ảnh'}
                  </span>
                </div>
                <div>
                  <div style={{ fontSize: 'var(--t-fs-0)', fontWeight: 500, marginBottom: 3 }}>
                    {hasBanner ? 'Ảnh bìa đang phát hành' : 'Sự kiện chưa có ảnh bìa'}
                  </div>
                  <p className="t-hint" style={{ margin: 0 }}>
                    {hasBanner
                      ? 'Ảnh do ban tổ chức tải lên, hiển thị từ media của hệ thống.'
                      : 'Ban tổ chức chưa tải ảnh bìa. Ảnh bìa là ảnh thật trong hệ thống — không dùng ảnh mẫu thay thế.'}
                  </p>
                </div>
              </div>
            </div>
            <div hidden={tab !== 'tickets'}>
              <div className="t-sec-t t-subhead" style={{ paddingTop: 18 }}>
                <span className="t-sec-n">03</span>
                <h2 className="t-panel-t">Lịch diễn</h2>
              </div>
              {shows.length === 0 ? (
                <p className="t-hint">Sự kiện chưa có suất diễn nào.</p>
              ) : (
                <div className="t-tbl-wrap">
                  <table className="t-tbl t-mini">
                    <thead>
                      <tr>
                        <th>Bắt đầu</th>
                        <th>Kết thúc</th>
                        <th style={{ width: 140 }}>Trạng thái</th>
                        <th className="num" style={{ width: 90 }}>
                          Loại vé
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {shows.map((show) => (
                        <tr key={show.id}>
                          <td className="t-num">{formatDateTime(show.startAt)}</td>
                          <td className="t-num">{formatDateTime(show.endAt)}</td>
                          <td>
                            <span
                              className="t-bd t-bd-plain"
                              data-kind="show"
                              data-st={show.status}
                            >
                              {showStatusLabel(show.status)}
                            </span>
                          </td>
                          <td className="num t-idc">{show.ticketTypes?.length ?? 0}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}

              <div className="t-sec-t t-subhead" style={{ paddingTop: 18 }}>
                <span className="t-sec-n">04</span>
                <h2 className="t-panel-t">Loại vé</h2>
              </div>
              {ticketTypes.length === 0 ? (
                <p className="t-hint">Sự kiện chưa khai báo loại vé nào.</p>
              ) : (
                <div className="t-tbl-wrap">
                  <table className="t-tbl t-mini">
                    <thead>
                      <tr>
                        <th>Tên loại vé</th>
                        <th className="num" style={{ width: 130 }}>
                          Giá vé
                        </th>
                        <th className="num" style={{ width: 100 }}>
                          Sức chứa
                        </th>
                        <th style={{ width: 140 }}>Trạng thái</th>
                      </tr>
                    </thead>
                    <tbody>
                      {ticketTypes.map((type) => (
                        <tr key={type.id}>
                          <td>{type.name}</td>
                          <td className="num t-num">{money(Number(type.price) || 0)}</td>
                          <td className="num t-num">{formatCount(Number(type.capacity) || 0)}</td>
                          <td>
                            <span
                              className="t-bd t-bd-plain"
                              data-kind="ticket"
                              data-st={type.status}
                            >
                              {ticketStatusLabel(type.status)}
                            </span>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>

          <div className="t-actionbar">
            <div className="t-hint">
              {isPending
                ? canReview
                  ? 'Duyệt sẽ chuyển sự kiện sang Đã xuất bản. Từ chối sẽ trả về Nháp kèm lý do.'
                  : mfaBlocked
                    ? 'Cần xác thực MFA trước khi phê duyệt hoặc từ chối.'
                    : 'Bạn chưa có quyền phê duyệt hoặc từ chối sự kiện.'
                : `Sự kiện đang ở trạng thái ${eventStatusLabel(event.status)} — không có hành động phê duyệt.`}
            </div>
            <div style={{ display: 'flex', gap: 8 }}>
              <button className="btn" type="button" onClick={onBack}>
                Về bảng
              </button>
              {isPending && canReview && (
                <>
                  <button
                    className="btn btn-accent"
                    type="button"
                    onClick={onApprove}
                    disabled={busy}
                  >
                    <Check className="t-ic t-ic-s" aria-hidden="true" />
                    Phê duyệt
                  </button>
                  <button
                    className="btn btn-danger"
                    type="button"
                    onClick={onReject}
                    disabled={busy}
                  >
                    <Ban className="t-ic t-ic-s" aria-hidden="true" />
                    Từ chối
                  </button>
                </>
              )}
            </div>
          </div>
        </div>

        <div className="t-stack t-c4">
          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Trạng thái phát hành</div>
                <div className="t-panel-x">Trạng thái hiện tại của sự kiện.</div>
              </div>
            </div>
            <div className="t-panel-bd">
              <div
                className="t-stub"
                style={{ minHeight: 60, display: 'flex', alignItems: 'center' }}
              >
                <span
                  className="t-bd"
                  data-st={event.status}
                  style={{ height: 26, fontSize: 'var(--t-fs-0)' }}
                >
                  {eventStatusLabel(event.status)}
                </span>
              </div>
              {event.status === 0 && event.cancelReason && (
                <p className="t-hint" style={{ marginTop: 12, marginBottom: 0 }}>
                  <strong style={{ color: 'var(--t-ink)' }}>Lý do trả lại:</strong>{' '}
                  {event.cancelReason}
                </p>
              )}
              {event.isFeatured && (
                <p className="t-hint" style={{ marginTop: 12, marginBottom: 0 }}>
                  ★ <strong style={{ color: 'var(--t-ink)' }}>Sự kiện nổi bật</strong> — đang hiện trên
                  slide trang chủ.
                </p>
              )}
            </div>
          </div>

          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Thông tin vé</div>
                <div className="t-panel-x">Số liệu thật của bản ghi.</div>
              </div>
            </div>
            <div className="t-panel-bd t-stack-sm">
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Số suất diễn</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {formatCount(shows.length)}
                </span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Số loại vé</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {formatCount(ticketTypes.length)}
                </span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Tổng sức chứa</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {formatCount(capacity)}
                </span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Giá vé thấp nhất</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {prices.length ? money(Math.min(...prices)) : '—'}
                </span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Giá vé cao nhất</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {prices.length ? money(Math.max(...prices)) : '—'}
                </span>
              </div>
              <div className="t-hr" />
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                <span className="t-lab">Giá trị theo sức chứa</span>
                <span className="t-num" style={{ fontWeight: 600 }}>
                  {money(grossValue)}
                </span>
              </div>
            </div>
          </div>

          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Nhật ký thay đổi</div>
                <div className="t-panel-x">Mọi thao tác duyệt đều ghi lại.</div>
              </div>
            </div>
            <div className="t-panel-bd t-panel-bd-tight">
              <div className="t-feed">
                {event.approvedAt && (
                  <div className="t-feed-i">
                    <div className="t-feed-t">
                      <span className="t-feed-w">Đã phê duyệt</span>
                      <div className="t-idc">{formatDateTime(event.approvedAt)}</div>
                    </div>
                  </div>
                )}
                <div className="t-feed-i">
                  <div className="t-feed-t">
                    <span className="t-feed-w">Cập nhật gần nhất</span>
                    <div className="t-idc">{formatDateTime(event.updatedAt)}</div>
                  </div>
                </div>
                <div className="t-feed-i">
                  <div className="t-feed-t">
                    <span className="t-feed-w">Tạo bản ghi</span>
                    <div className="t-idc">{formatDateTime(event.createdAt)}</div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>

      {!hasBanner && (
        <p className="t-hint" style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <Info className="t-ic t-ic-s" aria-hidden="true" />
          Màn này chỉ hiển thị dữ liệu thật của sự kiện; không có ảnh bìa thì để trống thay vì dùng
          ảnh mẫu.
        </p>
      )}
    </section>
  );
}
