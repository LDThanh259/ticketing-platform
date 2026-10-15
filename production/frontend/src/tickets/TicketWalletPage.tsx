import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Armchair, ArrowLeft, CalendarDays, Copy, MapPin, QrCode, Ticket as TicketIcon } from 'lucide-react';
import { QRCodeCanvas } from 'qrcode.react';
import { Link, Outlet, useNavigate, useOutletContext, useParams, useSearchParams } from 'react-router-dom';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { useAccountLanguage } from '../auth/AccountSettingsContext';
import { ApiError } from '../shared/apiTypes';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ticketApi, ticketQrErrorCode, type TicketQr, type TicketView } from '../shared/ticketApi';
import { ErrorState } from '../shared/ErrorState';
import './ticketWallet.css';

type LoadPhase = 'loading' | 'ready' | 'error';
type QrPhase = 'loading' | 'ready' | 'error' | 'hidden';
type TicketTab = 'all' | 'upcoming' | 'past' | 'cancelled';

interface TicketWalletContext {
  tickets: TicketView[];
  phase: LoadPhase;
  error: string;
  hasMore: boolean;
  loadingMore: boolean;
  loadMoreError: string;
  loadMore: () => Promise<void>;
  reload: () => void;
  orders: OrderView[];
  ordersLoaded: boolean;
  now: number;
}

const PAGE_SIZE = 20;
const ISSUANCE_SUPPORT_AFTER_MS = 10 * 60_000;

/** Owner-scoped list shell shared by list, detail, and QR routes. */
export function TicketWalletPage() {
  const { messages } = useAccountLanguage();
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [orders, setOrders] = useState<OrderView[]>([]);
  const [ordersLoaded, setOrdersLoaded] = useState(false);
  const [phase, setPhase] = useState<LoadPhase>('loading');
  const [error, setError] = useState('');
  const [reloadCount, setReloadCount] = useState(0);
  const [cursor, setCursor] = useState<string | null>(null);
  const [hasMore, setHasMore] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [loadMoreError, setLoadMoreError] = useState('');
  const [clockNow, setClockNow] = useState(Date.now());
  const messagesRef = useRef(messages);
  messagesRef.current = messages;
  const pageRequest = useRef<AbortController | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    let active = true;
    setPhase('loading');
    setError('');
    setTickets([]);
    setCursor(null);
    setHasMore(false);
    setLoadMoreError('');
    pageRequest.current?.abort();

    ticketApi.list(controller.signal, null, PAGE_SIZE)
      .then((page) => {
        if (!active) return;
        setTickets(page.items ?? []);
        setCursor(page.nextCursor ?? null);
        setHasMore(page.hasMore);
        setPhase('ready');
      })
      .catch((cause: unknown) => {
        if (!active || controller.signal.aborted) return;
        setError(cause instanceof ApiError && cause.status === 401 ? '' : messagesRef.current.tickets.listError);
        setPhase('error');
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, [reloadCount]);

  useEffect(() => {
    const controller = new AbortController();
    setOrdersLoaded(false);
    bookingApi.listOrders(1, 20, controller.signal)
      .then((page) => {
        if (!controller.signal.aborted) setOrders(page.items ?? []);
      })
      .catch(() => {
        if (!controller.signal.aborted) setOrders([]);
      })
      .finally(() => {
        if (!controller.signal.aborted) setOrdersLoaded(true);
      });
    return () => controller.abort();
  }, [reloadCount]);

  const loadMore = useCallback(async () => {
    if (!cursor || !hasMore || loadingMore) return;
    pageRequest.current?.abort();
    const controller = new AbortController();
    pageRequest.current = controller;
    setLoadingMore(true);
    setLoadMoreError('');
    try {
      const page = await ticketApi.list(controller.signal, cursor, PAGE_SIZE);
      if (controller.signal.aborted) return;
      setTickets((current) => {
        const seen = new Set(current.map((ticket) => ticket.ticketId));
        return [...current, ...page.items.filter((ticket) => !seen.has(ticket.ticketId))];
      });
      setCursor(page.nextCursor ?? null);
      setHasMore(page.hasMore);
    } catch {
      if (!controller.signal.aborted) setLoadMoreError(messages.tickets.loadMoreError);
    } finally {
      if (!controller.signal.aborted) setLoadingMore(false);
    }
  }, [cursor, hasMore, loadingMore, messages.tickets.loadMoreError]);

  useEffect(() => () => pageRequest.current?.abort(), []);

  const pendingOrders = useMemo(
    () => hasMore ? [] : orders.filter((order) => order.status === 'Paid' && !tickets.some((ticket) => ticket.orderId === order.orderId)),
    [hasMore, orders, tickets]
  );

  useEffect(() => {
    const timer = window.setInterval(() => setClockNow(Date.now()), 60_000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    if (phase !== 'ready' || !pendingOrders.length) return;
    let active = true;
    let refreshing = false;
    const refresh = async () => {
      if (refreshing) return;
      refreshing = true;
      try {
        const [ticketPage, orderPage] = await Promise.all([
          ticketApi.list(undefined, null, PAGE_SIZE),
          bookingApi.listOrders(1, 20),
        ]);
        if (!active) return;
        setTickets((current) => {
          const refreshedIds = new Set(ticketPage.items.map((ticket) => ticket.ticketId));
          return [...ticketPage.items, ...current.filter((ticket) => !refreshedIds.has(ticket.ticketId))];
        });
        setOrders(orderPage.items ?? []);
      } catch {
        // Keep showing the last successful list; retry on the next interval.
      } finally {
        refreshing = false;
      }
    };
    const timer = window.setInterval(() => void refresh(), 10_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [phase, pendingOrders.length]);

  const context: TicketWalletContext = {
    tickets, phase, error, hasMore, loadingMore, loadMoreError, loadMore,
    reload: () => setReloadCount((value) => value + 1), orders, ordersLoaded, now: clockNow,
  };

  return (
    <main className="ticket-wallet">
      <header className="ticket-wallet-heading">
        <p className="ticket-wallet-eyebrow">{messages.tickets.eyebrow}</p>
        <h1>{messages.tickets.title}</h1>
        <p>{messages.tickets.description}</p>
      </header>
      <Outlet context={context} />
    </main>
  );
}

export function TicketWalletListPage() {
  const wallet = useTicketWallet();
  const { locale, messages } = useAccountLanguage();
  const [searchParams, setSearchParams] = useSearchParams();
  const now = wallet.now;
  const tabParam = searchParams.get('tab');
  const tab: TicketTab = isTicketTab(tabParam) ? tabParam : 'all';
  const overdueOrders = wallet.orders.filter((order) =>
    !wallet.hasMore && !wallet.tickets.some((ticket) => ticket.orderId === order.orderId) &&
    order.status === 'Paid' && now - Date.parse(order.paidAt ?? order.createdAt) >= ISSUANCE_SUPPORT_AFTER_MS
  );

  const counts = useMemo(() => ({
    all: wallet.tickets.length,
    upcoming: wallet.tickets.filter((ticket) => ticketTabFor(ticket, now) === 'upcoming').length,
    past: wallet.tickets.filter((ticket) => ticketTabFor(ticket, now) === 'past').length,
    cancelled: wallet.tickets.filter((ticket) => ticket.status === 'Revoked').length,
  }), [wallet.tickets, now]);

  const visibleTickets = wallet.tickets.filter((ticket) => tab === 'all' || ticketTabFor(ticket, now) === tab);
  const groups = groupTickets(visibleTickets);

  const selectTab = (value: TicketTab) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', value);
    setSearchParams(next);
  };

  if (wallet.phase === 'loading') return <LoadingState label={messages.common.loading} />;
  if (wallet.phase === 'error') {
    return <ErrorState message={wallet.error || messages.tickets.listError} onRetry={wallet.reload} />;
  }

  if (wallet.tickets.length === 0) {
    if (!wallet.ordersLoaded) return <LoadingState label={messages.common.loading} />;
    const pending = wallet.orders.some((order) => order.status === 'Paid');
    const title = pending ? messages.tickets.issuanceTitle : messages.tickets.emptyTitle;
    const hint = overdueOrders.length
      ? messages.tickets.issuanceOverdue
      : pending ? messages.tickets.issuanceHint : messages.tickets.emptyHint;
    return (
      <section className="ticket-wallet-empty-wrap">
        <EmptyState title={title} hint={hint} />
        {!pending && <Link className="ticket-wallet-primary-link" to="/catalog">{messages.tickets.explore}</Link>}
        {pending && <button className="ticket-wallet-secondary-button" type="button" onClick={wallet.reload}>{messages.tickets.refresh}</button>}
      </section>
    );
  }

  return (
    <div className="ticket-wallet-content">
      {!wallet.hasMore && wallet.ordersLoaded && wallet.orders.some((order) => order.status === 'Paid' && !wallet.tickets.some((ticket) => ticket.orderId === order.orderId)) && (
        <p className="ticket-wallet-pending" role="status" aria-live="polite">
          {overdueOrders.length ? messages.tickets.issuanceOverdue : messages.tickets.issuanceHint}
        </p>
      )}

      {wallet.hasMore && <p className="ticket-wallet-loaded-note">{messages.tickets.loadedNote(wallet.tickets.length)}</p>}

      <nav className="ticket-wallet-tabs" aria-label={messages.tickets.tabsLabel}>
        {(['all', 'upcoming', 'past', 'cancelled'] as const).map((value) => (
          <button
            key={value}
            className={`ticket-wallet-tab${tab === value ? ' is-active' : ''}`}
            type="button"
            aria-pressed={tab === value}
            onClick={() => selectTab(value)}
          >
            <span>{messages.tickets.tabs[value]}</span>
            <span className="ticket-wallet-tab-count">{counts[value]}</span>
          </button>
        ))}
      </nav>

      {groups.length === 0 ? (
        <section className="ticket-wallet-empty-tab">
          <p>{messages.tickets.emptyTab[tab]}</p>
          {tab === 'all' && <Link to="/catalog">{messages.tickets.explore}</Link>}
        </section>
      ) : (
        <div className="ticket-wallet-groups">
          {groups.map((group) => (
            <section className="ticket-wallet-group" key={group.showId} aria-labelledby={`show-${group.showId}`}>
              <header className="ticket-wallet-group-heading">
                <div className="ticket-wallet-group-title">
                  <h2 id={`show-${group.showId}`}>{group.eventName || messages.tickets.unknownEvent}</h2>
                  <div className="ticket-wallet-group-meta">
                    {group.showStartAt ? (
                      <span><CalendarDays aria-hidden="true" />{messages.tickets.showSession}: {formatDateTime(group.showStartAt, locale)}</span>
                    ) : <span>{messages.tickets.showSession}: {messages.tickets.dateUnavailable}</span>}
                    {group.venueName ? <span><MapPin aria-hidden="true" />{group.venueName}</span> : null}
                  </div>
                </div>
                <span className="ticket-wallet-group-count">{messages.tickets.ticketCount(group.tickets.length)}</span>
              </header>

              <div className="ticket-wallet-orders">
                {group.orders.map((order) => (
                  <details className="ticket-wallet-order" key={order.orderId}>
                    <summary className="ticket-wallet-order-summary">
                      <span className="ticket-wallet-order-label">
                        <strong>{messages.tickets.orderLabel}</strong>
                      </span>
                      <span className="ticket-wallet-group-count">{messages.tickets.ticketCount(order.tickets.length)}</span>
                    </summary>
                    <ul className="ticket-wallet-ticket-list">
                      {order.tickets.map((ticket) => (
                        <TicketRow key={ticket.ticketId} ticket={ticket} />
                      ))}
                    </ul>
                  </details>
                ))}
              </div>
            </section>
          ))}
        </div>
      )}

      {wallet.loadMoreError && <p className="ticket-wallet-load-error" role="alert">{wallet.loadMoreError}</p>}
      {wallet.hasMore && (
        <button className="ticket-wallet-load-more" type="button" onClick={() => void wallet.loadMore()} disabled={wallet.loadingMore} aria-busy={wallet.loadingMore}>
          {wallet.loadingMore ? messages.tickets.loadingMore : messages.tickets.loadMore}
        </button>
      )}
    </div>
  );
}

function TicketRow({ ticket }: { ticket: TicketView }) {
  const { messages } = useAccountLanguage();
  const issued = ticket.status === 'Issued';
  const ticketLabel = messages.tickets.ticketNumber(ticket.ordinal);
  return (
    <li className={`ticket-wallet-row${issued ? '' : ' is-revoked'}`}>
      <div className="ticket-wallet-row-main">
        <div className="ticket-wallet-row-title">
          <TicketIcon aria-hidden="true" />
          <strong>{ticketLabel}</strong>
          <span className={`ticket-wallet-status${issued ? '' : ' is-revoked'}`}>{issued ? messages.tickets.issued : messages.tickets.revoked}</span>
        </div>
        <div className="ticket-wallet-row-seat">
          <Armchair aria-hidden="true" />
          <span>{ticket.seatLabel || messages.tickets.seatUnavailable}</span>
        </div>
      </div>
      <div className="ticket-wallet-row-actions">
        <Link to={`/account/tickets/${encodeURIComponent(ticket.ticketId)}`} aria-label={`${messages.tickets.details}: ${ticketLabel}`}>
          {messages.tickets.details}
        </Link>
        {issued && (
          <Link className="ticket-wallet-qr-link" to={`/account/tickets/${encodeURIComponent(ticket.ticketId)}/qr`}>
            <QrCode aria-hidden="true" />{messages.tickets.openQr}
          </Link>
        )}
      </div>
    </li>
  );
}

export function TicketDetailPage() {
  const wallet = useTicketWallet();
  const { messages, locale } = useAccountLanguage();
  const { ticketId = '' } = useParams();
  const ticket = wallet.tickets.find((item) => item.ticketId === ticketId);
  const navigate = useNavigate();
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    if (!ticket && wallet.phase === 'ready' && wallet.hasMore && !wallet.loadingMore && !wallet.loadMoreError) {
      void wallet.loadMore();
    }
  }, [ticket, wallet.phase, wallet.hasMore, wallet.loadingMore, wallet.loadMoreError, wallet.loadMore]);

  const copyTicketId = async () => {
    try {
      await navigator.clipboard.writeText(ticketId);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1800);
    } catch {
      setCopied(false);
    }
  };

  if (wallet.phase === 'loading' || (!ticket && wallet.hasMore && !wallet.loadMoreError)) {
    return <LoadingState label={messages.common.loading} />;
  }
  if (wallet.phase === 'error') return <ErrorState message={wallet.error || messages.tickets.listError} onRetry={wallet.reload} />;
  if (!ticket) {
    if (wallet.loadMoreError) return <ErrorState message={wallet.loadMoreError} onRetry={() => void wallet.loadMore()} />;
    return <EmptyState title={messages.tickets.notFoundTitle} hint={messages.tickets.notFoundHint} />;
  }

  const issued = ticket.status === 'Issued';
  const ticketLabel = messages.tickets.ticketNumber(ticket.ordinal);
  const back = `/account/tickets?tab=${ticketTabFor(ticket, Date.now()) ?? 'all'}`;

  return (
    <>
      <section className="ticket-wallet-detail">
        <button className="ticket-wallet-back" type="button" onClick={() => navigate(back)}>
          <ArrowLeft aria-hidden="true" />{messages.tickets.backToTickets}
        </button>
        <header className="ticket-wallet-detail-heading">
          <p>{messages.tickets.detailEyebrow}</p>
          <h2>{ticket.eventName || messages.tickets.unknownEvent}</h2>
          <span className="ticket-wallet-detail-number">{ticketLabel}</span>
          <span className={`ticket-wallet-status${issued ? '' : ' is-revoked'}`}>{issued ? messages.tickets.issued : messages.tickets.revoked}</span>
        </header>
        <dl className="ticket-wallet-detail-grid">
          <DetailValue label={messages.tickets.showDate} value={ticket.showStartAt ? formatDateTime(ticket.showStartAt, locale) : messages.tickets.dateUnavailable} icon={<CalendarDays aria-hidden="true" />} />
          <DetailValue label={messages.tickets.venue} value={ticket.venueName || messages.tickets.venueUnavailable} icon={<MapPin aria-hidden="true" />} />
          <DetailValue label={messages.tickets.seat} value={ticket.seatLabel || messages.tickets.seatUnavailable} icon={<Armchair aria-hidden="true" />} />
          <DetailValue label={messages.tickets.createdAt} value={formatDateTime(ticket.createdAt, locale)} icon={<TicketIcon aria-hidden="true" />} />
        </dl>
        <div className="ticket-wallet-id-row">
          <div><span>{messages.tickets.ticketId}</span><code>{ticket.ticketId}</code></div>
          <button type="button" onClick={() => void copyTicketId()} aria-label={copied ? messages.tickets.copied : messages.tickets.copyTicketId}>
            <Copy aria-hidden="true" />{copied ? messages.tickets.copied : messages.tickets.copyTicketId}
          </button>
        </div>
        {issued ? (
          <Link className="ticket-wallet-primary-link" to={`/account/tickets/${encodeURIComponent(ticket.ticketId)}/qr`}>
            <QrCode aria-hidden="true" />{messages.tickets.openQr}
          </Link>
        ) : <p className="ticket-wallet-revoked-note">{messages.tickets.revokedNote}</p>}
      </section>
      <Outlet context={wallet} />
    </>
  );
}

function DetailValue({ label, value, icon }: { label: string; value: string; icon: ReactNode }) {
  return <div className="ticket-wallet-detail-value"><dt>{icon}{label}</dt><dd>{value}</dd></div>;
}

export function TicketQrPage() {
  const wallet = useTicketWallet();
  const { messages } = useAccountLanguage();
  const { ticketId = '' } = useParams();
  const navigate = useNavigate();
  const ticket = wallet.tickets.find((item) => item.ticketId === ticketId);
  const dialog = useRef<HTMLDialogElement>(null);
  const request = useRef<AbortController | null>(null);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [phase, setPhase] = useState<QrPhase>('loading');
  const [error, setError] = useState('');
  const [attempt, setAttempt] = useState(0);

  const close = useCallback(() => navigate(`/account/tickets/${encodeURIComponent(ticketId)}`, { replace: true }), [navigate, ticketId]);

  useEffect(() => {
    const element = dialog.current;
    if (element && !element.open) {
      if (typeof element.showModal === 'function') element.showModal();
      else element.setAttribute('open', '');
    }
    return () => {
      if (!element?.open) return;
      if (typeof element.close === 'function') element.close();
      else element.removeAttribute('open');
    };
  }, []);

  useEffect(() => {
    if (!ticket || ticket.status !== 'Issued') {
      setQr(null);
      setPhase('error');
      setError(messages.tickets.revokedNote);
      return;
    }
    const controller = new AbortController();
    request.current?.abort();
    request.current = controller;
    setPhase('loading');
    setError('');
    setQr(null);
    ticketApi.qr(ticket.ticketId, controller.signal)
      .then((result) => {
        if (controller.signal.aborted || result.ticketId !== ticket.ticketId) return;
        setQr(result);
        setPhase('ready');
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return;
        setError(qrErrorMessage(cause, messages));
        setPhase('error');
      });
    return () => controller.abort();
  }, [ticket, attempt, messages]);

  useEffect(() => {
    const hideQr = () => {
      if (!document.hidden) return;
      request.current?.abort();
      request.current = null;
      setQr(null);
      setPhase('hidden');
    };
    document.addEventListener('visibilitychange', hideQr);
    return () => document.removeEventListener('visibilitychange', hideQr);
  }, []);

  useEffect(() => {
    type WakeLockHandle = { release: () => Promise<void> };
    type WakeLockNavigator = Navigator & { wakeLock?: { request: (type: 'screen') => Promise<WakeLockHandle> } };
    let lock: WakeLockHandle | null = null;
    let active = true;
    const wakeLock = (navigator as WakeLockNavigator).wakeLock;
    if (ticket?.status === 'Issued' && wakeLock) void wakeLock.request('screen').then((value) => {
      if (active) lock = value;
      else void value.release();
    }).catch(() => { /* Wake lock is optional; the QR remains available. */ });
    return () => {
      active = false;
      if (lock) void lock.release();
    };
  }, [ticket?.status]);

  useEffect(() => () => {
    request.current?.abort();
    request.current = null;
  }, []);

  if (wallet.phase === 'loading' || !ticket) return null;
  const title = ticket.eventName || messages.tickets.unknownEvent;
  const seat = ticket.seatLabel || messages.tickets.seatUnavailable;

  return (
    <dialog
      ref={dialog}
      className="ticket-wallet-qr-dialog"
      aria-labelledby="ticket-qr-title"
      onCancel={(event) => { event.preventDefault(); close(); }}
      onClick={(event) => { if (event.target === dialog.current) close(); }}
    >
      <div className="ticket-wallet-qr-panel">
        <header className="ticket-wallet-qr-heading">
          <div><p>{messages.tickets.qrEyebrow}</p><h2 id="ticket-qr-title">{messages.tickets.qrTitle}</h2></div>
          <button className="ticket-wallet-qr-close" type="button" onClick={close} aria-label={messages.common.close}>×</button>
        </header>
        <p className="ticket-wallet-qr-event">{title}<span>{messages.tickets.ticketNumber(ticket.ordinal)} · {seat}</span></p>
        {phase === 'loading' && <div className="ticket-wallet-qr-message" role="status"><LoadingState label={messages.tickets.qrLoading} /></div>}
        {phase === 'error' && <div className="ticket-wallet-qr-message" role="alert"><p>{error}</p></div>}
        {phase === 'hidden' && <div className="ticket-wallet-qr-message" role="status"><p>{messages.tickets.qrHidden}</p></div>}
        {phase === 'ready' && qr && (
          <>
            <div className="ticket-wallet-qr-code" role="img" aria-label={messages.tickets.qrAlt(title, seat)}>
              <QRCodeCanvas value={qr.token} size={256} marginSize={1} />
            </div>
            <p className="ticket-wallet-qr-hint">{messages.tickets.qrInstruction}</p>
          </>
        )}
        {(phase === 'error' || phase === 'hidden') && ticket.status === 'Issued' && (
          <button className="ticket-wallet-primary-link" type="button" onClick={() => setAttempt((value) => value + 1)}>
            {messages.tickets.qrRetry}
          </button>
        )}
      </div>
    </dialog>
  );
}

function useTicketWallet() {
  return useOutletContext<TicketWalletContext>();
}

function ticketTabFor(ticket: TicketView, now: number): Exclude<TicketTab, 'all'> | null {
  if (ticket.status === 'Revoked') return 'cancelled';
  if (!ticket.showStartAt || !Number.isFinite(Date.parse(ticket.showStartAt))) return null;
  return Date.parse(ticket.showStartAt) > now ? 'upcoming' : 'past';
}

function groupTickets(tickets: TicketView[]) {
  const groups = new Map<string, {
    showId: string;
    eventName: string | null;
    showStartAt: string | null;
    venueName: string | null;
    tickets: TicketView[];
    orders: { orderId: string; tickets: TicketView[] }[];
    orderById: Map<string, { orderId: string; tickets: TicketView[] }>;
  }>();
  for (const ticket of tickets) {
    const group = groups.get(ticket.showId) ?? {
      showId: ticket.showId,
      eventName: ticket.eventName ?? null,
      showStartAt: ticket.showStartAt ?? null,
      venueName: ticket.venueName ?? null,
      tickets: [],
      orders: [],
      orderById: new Map<string, { orderId: string; tickets: TicketView[] }>(),
    };
    let order = group.orderById.get(ticket.orderId);
    if (!order) {
      order = { orderId: ticket.orderId, tickets: [] };
      group.orderById.set(ticket.orderId, order);
      group.orders.push(order);
    }
    group.tickets.push(ticket);
    order.tickets.push(ticket);
    groups.set(ticket.showId, group);
  }
  return Array.from(groups.values());
}

function isTicketTab(value: string | null): value is TicketTab {
  return value === 'all' || value === 'upcoming' || value === 'past' || value === 'cancelled';
}

function formatDateTime(value: string, locale: 'vi' | 'en') {
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return '—';
  const language = locale === 'en' ? 'en-US' : 'vi-VN';
  const dateLabel = new Intl.DateTimeFormat(language, { dateStyle: 'medium' }).format(date);
  const timeLabel = new Intl.DateTimeFormat(language, { hour: '2-digit', minute: '2-digit' }).format(date);
  return `${dateLabel} · ${timeLabel}`;
}

function qrErrorMessage(error: unknown, messages: ReturnType<typeof useAccountLanguage>['messages']) {
  switch (ticketQrErrorCode(error)) {
    case 'TICKET_REVOKED': return messages.tickets.qrRevoked;
    case 'SHOW_CANCELLED': return messages.tickets.qrShowCancelled;
    case 'TICKET_SHOW_UNAVAILABLE': return messages.tickets.qrShowUnavailable;
    case 'QR_NOT_CONFIGURED': return messages.tickets.qrUnavailable;
    case 'NOT_FOUND': return messages.tickets.notFoundHint;
    default:
      return error instanceof ApiError && error.status === 401
        ? messages.tickets.sessionExpired
        : messages.tickets.qrError;
  }
}
