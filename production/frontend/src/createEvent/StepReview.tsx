import { lazy, Suspense, useState } from 'react';
import * as Dialog from '@radix-ui/react-dialog';
import {
  ArrowLeft,
  ArrowUpRight,
  CalendarDays,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  CircleDashed,
  Eye,
  MapPin,
  Send,
  Ticket,
  X,
} from 'lucide-react';
import { getCategoryName } from '../shared/eventCategories';
import { formatAmount } from '../shared/money';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import { dateText, showTime, timeZoneLabel } from './schedule';
import type { ReviewData, summarize } from './review';

interface Props {
  data: ReviewData;
  summary: ReturnType<typeof summarize>;
  onJump: (step: number, field?: string, showId?: string) => void;
  onOpenMapEditor?: (id: string) => void;
  confirmOpen: boolean;
  onCancel: () => void;
  onSubmit: () => void;
  readOnly: boolean;
  busy: boolean;
}

const EventDescription = lazy(() => import('./EventDescription'));

export default function StepReview({
  data,
  summary,
  onJump,
  onOpenMapEditor,
  readOnly,
  confirmOpen,
  onCancel,
  onSubmit,
  busy,
}: Props) {
  const { basic, settings } = data;
  const { rows, totals, offline, notes, missing } = summary;
  const [preview, setPreview] = useState(false);
  const first = rows[0]?.show;
  const last = rows[rows.length - 1]?.show;
  const period =
    first && last
      ? first.startAt.slice(0, 10) === last.endAt.slice(0, 10)
        ? dateText(first.startAt)
        : dateText(first.startAt, true) + ' – ' + dateText(last.endAt)
      : 'Chưa có lịch diễn';
  const prices = rows.flatMap((row) => row.tickets.map((t) => t.price));
  const min = Math.min(...prices),
    max = Math.max(...prices);
  const money = (price: number) => (price ? formatAmount(price, basic.currency) : 'Miễn phí');
  const venue = offline ? basic.venueName : 'Trực tuyến';
  const ready = rows.length - missing.length;
  const cover = (
    <div className="ew-review-cover">
      <ScopedMediaImage
        mediaId={basic.bannerPcMediaId}
        fallbackSrc={basic.bannerPcPreview}
        alt="Ảnh bìa sự kiện"
      />
    </div>
  );
  const poster = (
    <div className="ew-summary-title">
      <div className="ew-thumbnail">
        <ScopedMediaImage
          mediaId={basic.bannerMobileMediaId || basic.bannerPcMediaId}
          fallbackSrc={basic.bannerMobilePreview || basic.bannerPcPreview}
          alt=""
        />
      </div>
      <div>
        <h2>{basic.title}</h2>
        <p>
          <MapPin size={16} />
          {venue}
        </p>
        <p>
          <CalendarDays size={16} />
          {period}
        </p>
      </div>
    </div>
  );
  const eventInfo = (
    <>
      {cover}
      <h2>{basic.title}</h2>
      <p>
        {getCategoryName(basic.category)} · {basic.organizerName || 'Chưa có tên ban tổ chức'}
      </p>
      <div className="ew-meta">
        <p>
          <MapPin size={17} />
          <strong>{venue}</strong>
        </p>
        <p>
          <CalendarDays size={17} />
          {period} · {timeZoneLabel}
        </p>
        {!!prices.length && (
          <p>
            <Ticket size={17} />
            {money(min)}
            {max !== min && ' – ' + money(max)}
          </p>
        )}
      </div>
      {basic.description && (
        <Suspense fallback={null}>
          <EventDescription html={basic.description} />
        </Suspense>
      )}
      <dl>
        <div>
          <dt>Nhận vé</dt>
          <dd>{settings.deliveryMode === 'E-Ticket' ? 'Vé điện tử' : 'Vé giấy'}</dd>
        </div>
        <div>
          <dt>Chính sách</dt>
          <dd>{settings.refundPolicy === 'No-Refund' ? 'Không hoàn vé' : 'Cho phép hoàn vé'}</dd>
        </div>
      </dl>
    </>
  );

  return (
    <>
      <div className="ew-heading">
        <div>
          <h1>Kiểm tra bản nháp</h1>
          <p>
            {!rows.length
              ? 'Thêm suất diễn và hạng vé để tiếp tục.'
              : missing.length
                ? offline
                  ? 'Lưu bản nháp rồi thiết lập sơ đồ và gắn vé cho từng suất diễn.'
                  : 'Kiểm tra chế độ bán của từng hạng vé.'
                : 'Đã cấu hình đủ ' +
                  totals.tiers +
                  ' hạng vé cho ' +
                  rows.length +
                  ' suất diễn. Kiểm tra thông tin trước khi gửi.'}
          </p>
        </div>
        <button type="button" className="ew-btn" onClick={() => setPreview(true)}>
          <Eye size={16} />
          Xem trang sự kiện
        </button>
      </div>
      <div className="ew-columns ew-review">
        <div>
          <button type="button" className="ew-mobile-preview" onClick={() => setPreview(true)}>
            {poster}
          </button>
          <div className="ew-row">
            <h2>{offline ? 'Suất diễn & sơ đồ' : 'Suất diễn & vé'}</h2>
            {rows.length > 0 && (
              <span className={missing.length ? 'ew-warn' : 'ew-success'}>
                {missing.length ? <CircleDashed size={16} /> : <CircleCheck size={16} />}
                {ready}/{rows.length} suất đã cấu hình
              </span>
            )}
          </div>
          <div className="ew-totals">
            <strong>{totals.total.toLocaleString('vi-VN')} vé</strong>
            {totals.ga > 0 && (
              <span>
                {totals.ga} {offline ? 'chỗ đứng GA' : 'vé tự do'}
              </span>
            )}
            {totals.seat > 0 && <span>{totals.seat} ghế đánh số</span>}
            {totals.total > totals.ga + totals.seat && (
              <span>{totals.total - totals.ga - totals.seat} vé chưa phân loại</span>
            )}
          </div>
          {rows.map(({ show, ready, hasMap, tickets, ga, seat, total, configured }) => {
            const date = new Date(show.startAt);
            const id = show.backendId ?? show.id;
            const mapAction = offline && !!onOpenMapEditor && tickets.length > 0;
            const action = mapAction
              ? show.hasMapDraft
                ? 'Tiếp tục sơ đồ'
                : !hasMap
                  ? 'Tạo sơ đồ'
                  : ready
                    ? 'Xem sơ đồ'
                    : 'Gắn hạng vé'
              : 'Xem hạng vé';
            const state = !tickets.length
              ? 'Chưa có hạng vé'
              : offline && show.hasMapDraft
                ? 'Còn bản nháp sơ đồ'
                : offline && !hasMap
                  ? 'Chưa có sơ đồ'
                  : (ready ? 'Đã ' : '') +
                    (offline ? 'gắn ' : 'cấu hình ') +
                    configured +
                    '/' +
                    tickets.length;
            const counts = [
              tickets.length + ' hạng',
              ga && ga + (offline ? ' GA' : ' vé tự do'),
              seat && seat + ' ghế',
              total - ga - seat > 0 && total - ga - seat + ' chưa phân loại',
            ].filter(Boolean);
            return (
              <button
                type="button"
                key={id}
                id={'review-' + id}
                className="ew-show-row"
                disabled={busy}
                onClick={() => (mapAction ? onOpenMapEditor(id) : onJump(1, undefined, id))}
              >
                <span className="ew-date">
                  <b>{show.startAt.slice(8, 10)}</b>
                  <small>THG {date.getMonth() + 1}</small>
                  <span className="sr-only">{date.getFullYear()}</span>
                </span>
                <span className="ew-date-meta">
                  <strong>
                    {date.toLocaleDateString('vi-VN', { weekday: 'long' })} · {showTime(show)}
                  </strong>
                  <small>{counts.join(' · ')}</small>
                </span>
                <span className={ready ? 'ew-success' : 'ew-warn'}>
                  {ready ? <CircleCheck size={16} /> : <CircleDashed size={16} />}
                  {state}
                  <span className="ew-mobile-count"> · {total} vé</span>
                </span>
                <span className="ew-action">
                  <span>{action}</span>
                  <ChevronRight size={17} />
                </span>
              </button>
            );
          })}
          {notes.length > 0 && !readOnly && (
            <section className="ew-notes">
              <h2>Thông tin cần xem lại</h2>
              {notes.map((n) => (
                <button key={n.field} type="button" onClick={() => onJump(n.step, n.field)}>
                  <CircleAlert size={17} />
                  <strong>{n.label}</strong>
                  <span>{n.detail}</span>
                  <span>
                    Bổ sung <ArrowUpRight size={17} />
                  </span>
                </button>
              ))}
            </section>
          )}
        </div>
        <aside className="ew-event-info">{eventInfo}</aside>
      </div>
      <Dialog.Root
        open={preview || confirmOpen}
        onOpenChange={(open) => {
          if (!open && !busy) {
            if (preview) setPreview(false);
            else onCancel();
          }
        }}
      >
        <Dialog.Portal>
          <Dialog.Overlay className="ew-overlay" />
          <Dialog.Content
            className="ew-dialog"
            aria-describedby={undefined}
            onCloseAutoFocus={(event) => {
              const button = document.getElementById('ew-next');
              if (!preview && button) {
                event.preventDefault();
                button.focus();
              }
            }}
          >
            <Dialog.Close className="ew-close" aria-label="Đóng" disabled={busy}>
              <X size={20} />
            </Dialog.Close>
            <Dialog.Title>
              {preview ? 'Xem trước trang sự kiện' : 'Gửi sự kiện để duyệt?'}
            </Dialog.Title>
            {preview ? (
              <div className="ew-event-info">
                {eventInfo}
                {rows.map(({ show, tickets }) => (
                  <section key={show.id}>
                    <h3>
                      {dateText(show.startAt)} · {showTime(show)}
                    </h3>
                    {tickets.map((t) => (
                      <div className="ew-row" key={t.id}>
                        <span>{t.name}</span>
                        <strong>{money(t.price)}</strong>
                      </div>
                    ))}
                  </section>
                ))}
              </div>
            ) : (
              <>
                <p>
                  Kiểm tra lần cuối trước khi gửi. Sự kiện có thể được tự động phê duyệt và công
                  khai.
                </p>
                {poster}
                <dl>
                  {[
                    [basic.category ? 'Ảnh bìa và thể loại' : 'Ảnh bìa', 'Đã có'],
                    ['Lịch diễn và số lượng vé', rows.length + ' suất · ' + totals.total + ' vé'],
                    ...(offline
                      ? [['Sơ đồ theo suất', ready + '/' + rows.length + ' đã kiểm tra']]
                      : []),
                    ['Hạng vé đã cấu hình', totals.configured + '/' + totals.tiers + ' hạng'],
                  ].map(([label, value]) => (
                    <div key={label}>
                      <dt>
                        <CircleCheck size={17} />
                        {label}
                      </dt>
                      <dd>{value}</dd>
                    </div>
                  ))}
                </dl>
                {notes.length > 0 && (
                  <div className="ew-alert">
                    <CircleAlert size={18} />
                    <div>
                      <strong>Còn thông tin chưa điền</strong>
                      <p>{notes.map((n) => n.label).join(', ')}. Bạn có thể quay lại để bổ sung.</p>
                    </div>
                  </div>
                )}
                <div className="ew-row ew-dialog-actions">
                  <Dialog.Close className="ew-link" disabled={busy}>
                    <ArrowLeft size={16} />
                    Quay lại kiểm tra
                  </Dialog.Close>
                  <button className="ew-primary" type="button" disabled={busy} onClick={onSubmit}>
                    {busy ? 'Đang gửi…' : 'Gửi duyệt'}
                    <Send size={16} />
                  </button>
                </div>
              </>
            )}
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>
    </>
  );
}
