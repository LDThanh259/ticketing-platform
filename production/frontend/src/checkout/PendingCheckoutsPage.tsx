import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ArrowRight, CalendarDays, Clock3, MapPin, RotateCcw, TimerOff } from 'lucide-react';
import { bookingApi, type PendingCheckoutView } from '../shared/bookingApi';
import { formatEventStart, formatInEventZone } from '../shared/eventTime';
import { formatMinor } from '../shared/money';
import { formatRemaining } from './checkoutFlow';
import {
  canResume,
  pendingActionLabel,
  pendingRemainingMs,
  pendingStatusLabel,
  pendingStepLabel,
  prepareResume,
  remainingSpoken,
} from './pendingCheckouts';
import './pendingCheckouts.css';

type LoadState =
  | { phase: 'loading' }
  | { phase: 'error' }
  | { phase: 'ready'; items: PendingCheckoutView[]; serverTime: string; loadedAt: number };

export function PendingCheckoutsPage() {
  const [state, setState] = useState<LoadState>({ phase: 'loading' });
  const [reload, setReload] = useState(0);
  const [now, setNow] = useState(() => Date.now());
  const [announcement, setAnnouncement] = useState('');
  const openIds = useRef<Set<string>>(new Set());

  useEffect(() => {
    const controller = new AbortController();
    setState({ phase: 'loading' });
    bookingApi
      .listPendingCheckouts(controller.signal)
      .then((result) => {
        if (controller.signal.aborted) return;
        const loadedAt = Date.now();
        openIds.current = new Set(
          result.items
            .filter((item) => pendingRemainingMs(item, result.serverTime, loadedAt, loadedAt) > 0)
            .map((item) => item.holdId),
        );
        setNow(loadedAt);
        setState({ phase: 'ready', items: result.items, serverTime: result.serverTime, loadedAt });
      })
      .catch(() => {
        if (!controller.signal.aborted) setState({ phase: 'error' });
      });
    return () => controller.abort();
  }, [reload]);

  const hasOpen = state.phase === 'ready' && state.items.some((item) => item.status !== 'Expired');
  useEffect(() => {
    if (!hasOpen) return;
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [hasOpen]);

  // Một thông báo lịch sự khi một lượt vừa hết giờ trong lúc buyer đang xem trang.
  useEffect(() => {
    if (state.phase !== 'ready') return;
    for (const item of state.items) {
      if (!openIds.current.has(item.holdId)) continue;
      if (pendingRemainingMs(item, state.serverTime, state.loadedAt, now) > 0) continue;
      openIds.current.delete(item.holdId);
      setAnnouncement(`${item.eventName ?? 'Đơn'} đã hết thời gian giữ chỗ.`);
    }
  }, [now, state]);

  const retry = useCallback(() => setReload((value) => value + 1), []);

  return (
    <section className="account-settings-page pending-page" aria-labelledby="pending-title">
      <header className="account-page-heading">
        <h1 id="pending-title">Đơn đang chờ</h1>
        <p>Vé chỉ được giữ trong thời gian có hạn. Hoàn tất trước khi đồng hồ về 0 để không mất chỗ.</p>
      </header>
      <p className="pending-sr-only" aria-live="polite">{announcement}</p>

      {state.phase === 'loading' && <PendingSkeleton />}
      {state.phase === 'error' && (
        <div className="pending-empty" role="alert">
          <h2>Chưa tải được đơn đang chờ</h2>
          <p>Kiểm tra kết nối rồi thử lại. Thời gian giữ chỗ vẫn tiếp tục đếm trên máy chủ.</p>
          <button type="button" className="account-button account-button--secondary" onClick={retry}>Thử lại</button>
        </div>
      )}
      {state.phase === 'ready' && state.items.length === 0 && (
        <div className="pending-empty">
          <TimerOff aria-hidden="true" className="pending-empty-icon" />
          <h2>Không có đơn nào đang giữ chỗ</h2>
          <p>Khi bạn chọn vé nhưng chưa thanh toán xong, đơn sẽ nằm ở đây cho tới khi hết thời gian giữ chỗ.</p>
          <Link className="account-button account-button--primary" to="/catalog">Khám phá sự kiện</Link>
        </div>
      )}
      {state.phase === 'ready' && state.items.length > 0 && (
        <PendingList state={state} now={now} />
      )}
    </section>
  );
}

function PendingList({ state, now }: { state: Extract<LoadState, { phase: 'ready' }>; now: number }) {
  const remaining = state.items.map((item) => pendingRemainingMs(item, state.serverTime, state.loadedAt, now));
  const open = remaining.filter((ms) => ms > 0).length;
  const expired = state.items.length - open;
  const summary = [open > 0 ? `${open} đơn còn giữ chỗ` : null, expired > 0 ? `${expired} đơn đã hết hạn` : null]
    .filter(Boolean)
    .join(' · ');
  return (
    <>
      <p className="pending-summary">{summary}</p>
      <ul className="pending-list">
        {state.items.map((item, index) => (
          <li key={item.holdId}>
            <PendingCard item={item} remainingMs={remaining[index]} />
          </li>
        ))}
      </ul>
      <p className="pending-note">
        Đơn hết hạn hiển thị ở đây trong 24 giờ rồi tự ẩn. Vé đã thanh toán nằm trong{' '}
        <Link to="/account/tickets">Vé của tôi</Link>.
      </p>
    </>
  );
}

function PendingCard({ item, remainingMs }: { item: PendingCheckoutView; remainingMs: number }) {
  const navigate = useNavigate();
  const expired = remainingMs <= 0;
  const resumable = canResume(item, remainingMs);
  const tone = expired ? 'expired' : item.stage === 'Payment' ? 'payment' : 'hold';
  const timerTone = remainingMs <= 60_000 ? 'danger' : remainingMs <= 180_000 ? 'warning' : 'ok';
  const title = item.eventName ?? 'Sự kiện chưa xác định';
  const totalLabel = item.amountMinor === null
    ? 'Chưa xác định được giá, xem ở bước tiếp theo'
    : item.amountIsEstimate ? 'Tạm tính, phí tính ở bước tiếp theo' : 'Tổng thanh toán, đã gồm phí';

  const resume = () => {
    if (!resumable) return;
    navigate(prepareResume(item));
  };

  return (
    <article className={`pending-card${expired ? ' is-expired' : ''}`} aria-labelledby={`pending-${item.holdId}`}>
      <header className="pending-card-heading">
        <div className="pending-card-title">
          <h2 id={`pending-${item.holdId}`}>{title}</h2>
          <div className="pending-card-meta">
            {item.showStartAt && <span><CalendarDays aria-hidden="true" />{formatEventStart(item.showStartAt)}</span>}
            {item.venueName && <span><MapPin aria-hidden="true" />{item.venueName}</span>}
          </div>
        </div>
        <span className={`pending-status pending-status--${tone}`}>{pendingStatusLabel(item, remainingMs)}</span>
      </header>

      <div className="pending-card-body">
        <ul className="pending-lines">
          {item.lines.map((line, index) => (
            <li className="pending-line" key={`${line.ticketTypeName ?? 'unknown'}-${index}`}>
              <span className="pending-line-name">
                <strong>{line.ticketTypeName ?? 'Vé'}</strong>
                <span>
                  {line.quantity} vé{line.seatLabels.length > 0 ? ` · Ghế ${line.seatLabels.join(', ')}` : ''}
                </span>
              </span>
              <span className="pending-line-amount">
                {line.unitPriceMinor === null ? '' : formatMinor(line.unitPriceMinor * line.quantity, item.currency)}
              </span>
            </li>
          ))}
        </ul>
        <div className="pending-total">
          <span>{totalLabel}</span>
          <strong>{formatMinor(item.amountMinor, item.currency)}</strong>
        </div>
      </div>

      <footer className="pending-card-footer">
        {expired ? (
          <>
            <p className="pending-expired-note">
              <TimerOff aria-hidden="true" />
              <span>
                Hết hạn lúc <time dateTime={item.expiresAt}>{expiredAt(item.expiresAt)}</time>
                {' · '}{pendingStepLabel(item, remainingMs)}
              </span>
            </p>
            <Link
              className="account-button account-button--secondary"
              to={item.eventId ? `/event/${encodeURIComponent(item.eventId)}` : '/catalog'}
            >
              <RotateCcw aria-hidden="true" /> Chọn vé lại
            </Link>
          </>
        ) : (
          <>
            <div className="pending-footer-info">
              <span className={`pending-timer pending-timer--${timerTone}`}>
                <Clock3 aria-hidden="true" />
                <span className="pending-timer-label">Giữ vé còn</span>
                <time dateTime={item.expiresAt} aria-label={remainingSpoken(remainingMs)}>
                  <span aria-hidden="true">{formatRemaining(remainingMs)}</span>
                </time>
              </span>
              <span className="pending-step">{pendingStepLabel(item, remainingMs)}</span>
            </div>
            <button type="button" className="account-button account-button--primary" onClick={resume} disabled={!resumable}>
              {pendingActionLabel(item)} <ArrowRight aria-hidden="true" />
            </button>
          </>
        )}
      </footer>
    </article>
  );
}

function expiredAt(iso: string): string {
  const time = formatInEventZone(iso, null, { hour: '2-digit', minute: '2-digit' });
  const day = formatInEventZone(iso, null, { day: '2-digit', month: '2-digit' });
  const today = formatInEventZone(new Date().toISOString(), null, { day: '2-digit', month: '2-digit' });
  return day === today ? `${time} hôm nay` : `${time}, ${day}`;
}

function PendingSkeleton() {
  return (
    <ul className="pending-list" aria-busy="true" aria-label="Đang tải đơn đang chờ">
      {[0, 1].map((key) => (
        <li key={key}><div className="pending-card pending-card--skeleton" /></li>
      ))}
    </ul>
  );
}
