import { useEffect, useState } from 'react';
import {
  CalendarDays,
  CalendarPlus,
  Check,
  MapPin,
  Printer,
  QrCode,
  RefreshCw,
} from 'lucide-react';
import { QRCodeCanvas } from 'qrcode.react';
import { Link } from 'react-router-dom';
import { bookingApi, type OrderReceiptView, type OrderView } from '../shared/bookingApi';
import { formatMinor } from '../shared/money';
import { ticketApi, type TicketQr, type TicketView } from '../shared/ticketApi';

const primary =
  'inline-flex min-h-12 items-center justify-center gap-2 rounded-lg bg-accent px-4 py-3 text-sm font-bold text-[var(--tbx-on-accent)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent';
const secondary =
  'inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:bg-surface-elevated focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-40';

export function PaidTicketReceipt({
  order,
  eventTitle,
  showTime,
  locationName,
  locationAddress,
  ticketName,
}: {
  order: OrderView;
  eventTitle: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
  ticketName?: string;
}) {
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [receipt, setReceipt] = useState<OrderReceiptView | null>(null);
  const [phase, setPhase] = useState<'loading' | 'ready' | 'pending' | 'error'>('loading');
  const [attempt, setAttempt] = useState(0);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [qrOpen, setQrOpen] = useState(false);
  const [qrError, setQrError] = useState(false);
  const ticket = tickets.find((item) => item.ticketId === selectedId) ?? tickets[0];

  useEffect(() => {
    const controller = new AbortController();
    setPhase('loading');
    setTickets([]);
    setReceipt(null);
    setQrOpen(false);
    void bookingApi
      .getOrderReceipt(order.orderId, controller.signal)
      .then((value) => {
        if (!controller.signal.aborted) setReceipt(value);
      })
      .catch(() => {
        /* Receipt contact details are optional. */
      });
    void (async () => {
      try {
        for (const delay of [0, 2_000, 5_000, 10_000]) {
          if (delay) await waitForIssuance(delay, controller.signal);
          if (controller.signal.aborted) return;
          const found = new Map<string, TicketView>();
          let cursor: string | undefined;
          const seen = new Set<string>();
          do {
            const page = await ticketApi.list(controller.signal, cursor, 100);
            if (controller.signal.aborted) return;
            page.items
              .filter((item) => item.orderId === order.orderId && item.status === 'Issued')
              .forEach((item) => found.set(item.ticketId, item));
            cursor = page.hasMore ? (page.nextCursor ?? undefined) : undefined;
            if (!cursor || seen.has(cursor)) break;
            seen.add(cursor);
          } while (found.size < order.items.reduce((count, item) => count + item.quantity, 0));
          if (found.size) {
            setTickets([...found.values()]);
            setPhase('ready');
            return;
          }
        }
        if (!controller.signal.aborted) setPhase('pending');
      } catch {
        if (!controller.signal.aborted) setPhase('error');
      }
    })();
    return () => controller.abort();
  }, [attempt, order.orderId, order.items]);

  useEffect(() => {
    setQr(null);
    setQrError(false);
    if (!qrOpen || !ticket) return;
    const controller = new AbortController();
    void ticketApi
      .qr(ticket.ticketId, controller.signal)
      .then((value) => {
        if (controller.signal.aborted) return;
        if (value.ticketId !== ticket.ticketId || value.showId !== ticket.showId)
          throw new Error('QR does not match the selected ticket');
        setQr(value);
      })
      .catch(() => {
        if (!controller.signal.aborted) setQrError(true);
      });
    const hide = () => {
      if (document.hidden) {
        controller.abort();
        setQr(null);
        setQrOpen(false);
      }
    };
    document.addEventListener('visibilitychange', hide);
    return () => {
      controller.abort();
      document.removeEventListener('visibilitychange', hide);
    };
  }, [qrOpen, ticket]);

  return (
    <div className="grid min-w-0 gap-6 lg:col-span-2 lg:grid-cols-[minmax(0,2fr)_minmax(280px,1fr)]">
      <section
        aria-label="Vé đã đặt"
        className="min-w-0 rounded-xl border border-border bg-surface p-5 sm:p-6"
      >
        <div className="mb-5 flex flex-wrap items-center justify-between gap-3">
          <nav className="flex flex-wrap gap-2" aria-label="Chọn vé đã đặt">
            {tickets.map((item, index) => (
              <button
                type="button"
                key={item.ticketId}
                aria-pressed={ticket?.ticketId === item.ticketId}
                onClick={() => {
                  setQrOpen(false);
                  setQr(null);
                  setSelectedId(item.ticketId);
                }}
                className={`${secondary} ${ticket?.ticketId === item.ticketId ? 'border-accent/50 bg-accent/10 text-accent' : ''}`}
              >
                Vé {index + 1}
              </button>
            ))}
          </nav>
          <span className="text-xs text-muted">
            {tickets.length > 0 ? `${tickets.length} vé đã cấp` : 'Đang kiểm tra vé'}
          </span>
        </div>
        <div className="grid min-w-0 overflow-hidden rounded-lg border border-border bg-bg sm:grid-cols-[minmax(0,1fr)_196px]">
          <div className="min-w-0 p-5">
            <p className="text-[10px] font-semibold uppercase tracking-[0.14em] text-accent">
              Vé điện tử · {ticketName || order.items[0]?.ticketTypeName || 'Vé'}
            </p>
            <h2 className="mt-4 break-words text-xl font-bold leading-snug">{eventTitle}</h2>
            <p className="mt-4 flex gap-2 text-xs leading-5">
              <CalendarDays className="h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
              {showTime || 'Thời gian đang cập nhật'}
            </p>
            <p className="mt-3 flex gap-2 text-xs leading-5">
              <MapPin className="h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
              <span>
                {locationName}
                {locationAddress && (
                  <span className="mt-1 block text-muted">{locationAddress}</span>
                )}
              </span>
            </p>
            <dl className="mt-5 grid gap-4 border-t border-border pt-4 text-xs">
              <div>
                <dt className="text-muted">Vị trí</dt>
                <dd className="mt-1 font-semibold">
                  {ticket?.seatLabel || 'Vị trí chưa cập nhật'}
                </dd>
              </div>
              {receipt?.buyerFullName && (
                <div>
                  <dt className="text-muted">Người nhận</dt>
                  <dd className="mt-1 break-words font-semibold">{receipt.buyerFullName}</dd>
                </div>
              )}
            </dl>
          </div>
          <div className="flex min-h-[220px] flex-col items-center justify-center gap-3 border-t border-dashed border-border p-4 sm:border-l sm:border-t-0">
            {phase === 'loading' && (
              <p role="status" className="text-center text-sm text-muted">
                Đang tải vé…
              </p>
            )}
            {(phase === 'pending' || phase === 'error') && (
              <>
                <p role="status" className="text-center text-sm text-muted">
                  {phase === 'pending' ? 'Vé đang được phát hành' : 'Chưa tải được vé'}
                </p>
                <button
                  type="button"
                  className={secondary}
                  onClick={() => setAttempt((value) => value + 1)}
                >
                  <RefreshCw className="h-4 w-4" aria-hidden="true" />
                  Thử lại
                </button>
              </>
            )}
            {ticket && !qrOpen && (
              <button type="button" onClick={() => setQrOpen(true)} className={secondary}>
                <QrCode className="h-5 w-5" aria-hidden="true" />
                Hiện mã QR
              </button>
            )}
            {qrOpen && !qr && !qrError && (
              <p role="status" className="text-sm text-muted">
                Đang tạo mã QR…
              </p>
            )}
            {qrOpen && qrError && (
              <>
                <p role="alert" className="text-center text-xs text-red-300">
                  Chưa tải được mã QR.
                </p>
                <button type="button" onClick={() => setQrOpen(false)} className={secondary}>
                  Đóng mã QR
                </button>
              </>
            )}
            {qrOpen && qr && (
              <>
                <div
                  className="rounded-lg bg-[var(--tbx-paper)] p-2"
                  role="img"
                  aria-label={`Mã QR vé ${eventTitle}`}
                >
                  <QRCodeCanvas value={qr.token} size={148} marginSize={1} />
                </div>
                <button
                  type="button"
                  className="min-h-11 text-xs text-muted underline"
                  onClick={() => setQrOpen(false)}
                >
                  Ẩn mã QR
                </button>
              </>
            )}
            {ticket && (
              <code className="max-w-full break-all text-center text-[10px] text-muted">
                {ticket.ticketId}
              </code>
            )}
          </div>
        </div>
        {phase === 'ready' &&
          tickets.length < order.items.reduce((count, item) => count + item.quantity, 0) && (
            <p role="status" className="mt-4 text-xs leading-5 text-muted">
              Một số vé vẫn đang được phát hành. Mở ví vé để kiểm tra các vé còn lại.
            </p>
          )}
        <div className="mt-4 flex flex-wrap gap-3">
          <Link to="/account/tickets" className={primary + ' flex-1'}>
            <QrCode className="h-4 w-4" aria-hidden="true" />
            Mở ví vé của tôi
          </Link>
          <button type="button" onClick={() => window.print()} className={secondary}>
            <Printer className="h-4 w-4" aria-hidden="true" />
            In vé
          </button>
        </div>
        <p className="mt-4 break-words text-xs leading-5 text-muted">
          Vé sẽ được gửi tới {receipt?.buyerEmail || 'email nhận vé đã cung cấp'} sau khi phát hành.
          Nếu chưa thấy email, hãy kiểm tra thư rác hoặc mở ví vé.
        </p>
        <p className="mt-2 text-xs leading-5 text-muted">
          Xuất trình mã QR tại cổng soát vé. Không chia sẻ mã QR công khai.
        </p>
        <button
          type="button"
          disabled={!order.showStartAt}
          onClick={() =>
            downloadCalendarEvent(eventTitle, order.showStartAt!, locationName, order.orderId)
          }
          className={secondary + ' mt-5 w-full'}
        >
          <CalendarPlus className="h-4 w-4" aria-hidden="true" />
          Thêm vào lịch
        </button>
      </section>
      <aside
        aria-label="Chi tiết đơn hàng"
        className="rounded-xl border border-border bg-surface p-5 sm:p-6"
      >
        <h2 className="text-sm font-bold">Chi tiết đơn hàng</h2>
        <dl className="mt-5 space-y-5 text-xs">
          <ReceiptRow label="Mã đơn hàng" value={order.orderId} />
          {receipt?.buyerFullName && (
            <ReceiptRow label="Người nhận vé" value={receipt.buyerFullName} />
          )}
          {receipt?.buyerEmail && <ReceiptRow label="Email nhận vé" value={receipt.buyerEmail} />}
          {receipt?.buyerPhone && <ReceiptRow label="Số điện thoại" value={receipt.buyerPhone} />}
          <div className="flex items-center gap-2 text-accent">
            <Check className="h-4 w-4" aria-hidden="true" />
            <dt>Đã thanh toán</dt>
          </div>
          <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-5">
            <dt className="font-semibold">Tổng thanh toán</dt>
            <dd className="text-xl font-extrabold tabular-nums text-accent">
              {formatMinor(order.buyerTotalMinor, order.currency)}
            </dd>
          </div>
        </dl>
      </aside>
    </div>
  );
}

function ReceiptRow({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-muted">{label}</dt>
      <dd className="mt-1 break-words font-medium text-ink">{value}</dd>
    </div>
  );
}

function downloadCalendarEvent(title: string, startsAt: string, location: string, orderId: string) {
  const escape = (value: string) =>
    value.replace(/\\/g, '\\\\').replace(/\n/g, '\\n').replace(/,/g, '\\,').replace(/;/g, '\\;');
  const start = new Date(startsAt);
  if (!Number.isFinite(start.getTime())) return;
  const content = [
    'BEGIN:VCALENDAR',
    'VERSION:2.0',
    'PRODID:-//Ticketing//Checkout//VI',
    'BEGIN:VEVENT',
    `UID:${orderId}@ticketing`,
    `DTSTAMP:${new Date()
      .toISOString()
      .replace(/[-:]/g, '')
      .replace(/\.\d{3}Z$/, 'Z')}`,
    `DTSTART:${start
      .toISOString()
      .replace(/[-:]/g, '')
      .replace(/\.\d{3}Z$/, 'Z')}`,
    `SUMMARY:${escape(title)}`,
    `LOCATION:${escape(location)}`,
    'END:VEVENT',
    'END:VCALENDAR',
    '',
  ].join('\r\n');
  const url = URL.createObjectURL(new Blob([content], { type: 'text/calendar;charset=utf-8' }));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `ticket-${orderId.slice(0, 8)}.ics`;
  anchor.click();
  URL.revokeObjectURL(url);
}

function waitForIssuance(delay: number, signal: AbortSignal) {
  return new Promise<void>((resolve) => {
    const finish = () => {
      window.clearTimeout(timer);
      signal.removeEventListener('abort', finish);
      resolve();
    };
    const timer = window.setTimeout(finish, delay);
    signal.addEventListener('abort', finish, { once: true });
    if (signal.aborted) finish();
  });
}
