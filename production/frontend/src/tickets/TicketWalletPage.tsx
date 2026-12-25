import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Armchair, ArrowLeft, ArrowRight, CalendarDays, ChevronDown, ChevronUp, Clock3, Copy, Hash, MapPin, Maximize2, QrCode, Receipt, Sun, Ticket as TicketIcon, X } from 'lucide-react';
import { QRCodeCanvas } from 'qrcode.react';
import { Link, Navigate, Outlet, useNavigate, useOutletContext, useParams, useSearchParams } from 'react-router-dom';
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
// Issuance is time-sensitive; cap the scan at the 60 newest orders per wallet load.
const MAX_ORDER_SCAN_PAGES = 3;
const ISSUANCE_SUPPORT_AFTER_MS = 10 * 60_000;

/** Owner-scoped list shell shared by list, detail, and QR routes. */
export function TicketWalletPage() {
  const { messages } = useAccountLanguage();
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [orders, setOrders] = useState<OrderView[]>([]);
  const [ordersLoaded, setOrdersLoaded] = useState(false);
  const [ordersPage, setOrdersPage] = useState(0);
  const [ordersComplete, setOrdersComplete] = useState(false);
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
    setOrders([]);
    setOrdersLoaded(false);
    setOrdersPage(0);
    setOrdersComplete(false);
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
    if (phase !== 'ready' || hasMore || ordersLoaded || ordersComplete) return;
    if (pendingOrders.length) {
      setOrdersLoaded(true);
      return;
    }

    const controller = new AbortController();
    let active = true;
    bookingApi.listOrders(ordersPage + 1, PAGE_SIZE, controller.signal)
      .then((page) => {
        if (!active) return;
        setOrders((current) => {
          const seen = new Set(current.map((order) => order.orderId));
          return [...current, ...(page.items ?? []).filter((order) => !seen.has(order.orderId))];
        });
        setOrdersPage(page.page);
        const complete = !page.items?.length || page.page * page.pageSize >= page.totalCount || page.page >= MAX_ORDER_SCAN_PAGES;
        setOrdersComplete(complete);
        if (complete) setOrdersLoaded(true);
      })
      .catch(() => {
        if (active && !controller.signal.aborted) setOrdersLoaded(true);
      });
    return () => {
      active = false;
      controller.abort();
    };
  }, [hasMore, ordersComplete, ordersLoaded, ordersPage, pendingOrders.length, phase]);

  useEffect(() => {
    const timer = window.setInterval(() => setClockNow(Date.now()), 60_000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    if (phase !== 'ready' || !pendingOrders.length) return;
    let active = true;
    let refreshing = false;
    let refreshController: AbortController | null = null;
    const refresh = async () => {
      if (refreshing) return;
      refreshing = true;
      const controller = new AbortController();
      refreshController = controller;
      try {
        const [ticketPage, refreshedOrders] = await Promise.all([
          ticketApi.list(controller.signal, null, PAGE_SIZE),
          Promise.all(pendingOrders.map((order) => bookingApi.getOrder(order.orderId, controller.signal).catch(() => null))),
        ]);
        if (!active || controller.signal.aborted) return;
        setTickets((current) => {
          const refreshedIds = new Set(ticketPage.items.map((ticket) => ticket.ticketId));
          return [...ticketPage.items, ...current.filter((ticket) => !refreshedIds.has(ticket.ticketId))];
        });
        const byId = new Map(refreshedOrders.filter((order): order is OrderView => order !== null).map((order) => [order.orderId, order]));
        if (byId.size) setOrders((current) => current.map((order) => byId.get(order.orderId) ?? order));
      } catch {
        // Keep showing the last successful list; retry on the next interval.
      } finally {
        refreshing = false;
        if (refreshController === controller) refreshController = null;
      }
    };
    const timer = window.setInterval(() => void refresh(), 10_000);
    return () => {
      active = false;
      window.clearInterval(timer);
      refreshController?.abort();
    };
  }, [phase, pendingOrders]);

  const context: TicketWalletContext = {
    tickets, phase, error, hasMore, loadingMore, loadMoreError, loadMore,
    reload: () => setReloadCount((value) => value + 1), orders, ordersLoaded, now: clockNow,
  };

  return (
    <main className="ticket-wallet">
      <header className="ticket-wallet-heading">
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
  const fromValue = searchParams.get('from');
  const toValue = searchParams.get('to');
  const from = validDateFilter(fromValue) ? fromValue : '';
  const to = validDateFilter(toValue) ? toValue : '';
  const overdueOrders = wallet.orders.filter((order) =>
    !wallet.hasMore && !wallet.tickets.some((ticket) => ticket.orderId === order.orderId) &&
    order.status === 'Paid' && now - Date.parse(order.paidAt ?? order.createdAt) >= ISSUANCE_SUPPORT_AFTER_MS
  );

  const dateFilteredTickets = useMemo(() => wallet.tickets.filter((ticket) =>
    matchesShowDateRange(ticket, from, to)
  ), [wallet.tickets, from, to]);

  const counts = useMemo(() => ({
    all: dateFilteredTickets.length,
    upcoming: dateFilteredTickets.filter((ticket) => ticketTabFor(ticket, now) === 'upcoming').length,
    past: dateFilteredTickets.filter((ticket) => ticketTabFor(ticket, now) === 'past').length,
    cancelled: dateFilteredTickets.filter((ticket) => ticket.status === 'Revoked').length,
  }), [dateFilteredTickets, now]);

  const visibleTickets = dateFilteredTickets.filter((ticket) => tab === 'all' || ticketTabFor(ticket, now) === tab);
  const groups = groupTickets(visibleTickets);

  const selectTab = (value: TicketTab) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', value);
    next.delete('qr');
    setSearchParams(next);
  };

  // Suất đang mở và vé đang hiện QR nằm trên URL (chỉ id, không có token) để quay lại vẫn giữ nguyên.
  // Chưa chọn gì thì mở sẵn suất đầu tiên (gần nhất).
  const openParam = searchParams.get('open');
  const openGroups = new Set(openParam === null ? groups.slice(0, 1).map((group) => group.showId) : openParam.split(',').filter(Boolean));
  const openQr = searchParams.get('qr');
  const toggleGroup = (showId: string) => {
    const nextOpen = new Set(openGroups);
    if (nextOpen.has(showId)) nextOpen.delete(showId);
    else nextOpen.add(showId);
    const next = new URLSearchParams(searchParams);
    next.set('open', [...nextOpen].join(','));
    if (openQr && !nextOpen.has(wallet.tickets.find((ticket) => ticket.ticketId === openQr)?.showId ?? '')) next.delete('qr');
    setSearchParams(next, { replace: true });
  };
  const toggleQr = (ticketId: string) => {
    const next = new URLSearchParams(searchParams);
    if (openQr === ticketId) next.delete('qr');
    else next.set('qr', ticketId);
    setSearchParams(next, { replace: true });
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

      <div className="ticket-wallet-toolbar">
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

        <div className="ticket-wallet-dates" role="group" aria-label={messages.tickets.showSession}>
          <CalendarDays aria-hidden="true" />
          <label className="ticket-wallet-sr-only" htmlFor="ticket-date-from">{messages.tickets.fromDate}</label>
          <input id="ticket-date-from" type="date" value={from} max={to || undefined}
            onChange={(event) => updateWalletDate(searchParams, setSearchParams, 'from', event.target.value)} />
          <ArrowRight aria-hidden="true" className="ticket-wallet-dates-arrow" />
          <label className="ticket-wallet-sr-only" htmlFor="ticket-date-to">{messages.tickets.toDate}</label>
          <input id="ticket-date-to" type="date" value={to} min={from || undefined}
            onChange={(event) => updateWalletDate(searchParams, setSearchParams, 'to', event.target.value)} />
          {(from || to) && (
            <button type="button" className="ticket-wallet-dates-clear" aria-label={messages.tickets.clearDates}
              onClick={() => { const next = new URLSearchParams(searchParams); next.delete('from'); next.delete('to'); setSearchParams(next); }}>
              <X aria-hidden="true" />
            </button>
          )}
        </div>
      </div>

      {groups.length === 0 ? (
        <section className="ticket-wallet-empty-tab">
          <p>{messages.tickets.emptyTab[tab]}</p>
          {tab === 'all' && <Link to="/catalog">{messages.tickets.explore}</Link>}
        </section>
      ) : (
        <div className="ticket-wallet-groups">
          {groups.map((group) => {
            const expanded = openGroups.has(group.showId);
            const panelId = `show-panel-${group.showId}`;
            return (
              <section className={`ticket-wallet-group${expanded ? ' is-open' : ''}`} key={group.showId} aria-labelledby={`show-${group.showId}`}>
                <h2 className="ticket-wallet-group-heading">
                  <button type="button" aria-expanded={expanded} aria-controls={panelId} onClick={() => toggleGroup(group.showId)}>
                    <DateTile value={group.showStartAt} locale={locale} />
                    <span className="ticket-wallet-group-title">
                      <span id={`show-${group.showId}`} className="ticket-wallet-group-name">{group.eventName || messages.tickets.unknownEvent}</span>
                      <span className="ticket-wallet-group-meta">
                        <span><Clock3 aria-hidden="true" />{group.showStartAt ? formatShowTime(group.showStartAt, locale) : messages.tickets.dateUnavailable}</span>
                        {group.venueName ? <span><MapPin aria-hidden="true" />{group.venueName}</span> : null}
                      </span>
                    </span>
                    <span className="ticket-wallet-group-count">{messages.tickets.ticketCount(group.tickets.length)}</span>
                    <ChevronDown className="ticket-wallet-group-chevron" aria-hidden="true" />
                  </button>
                </h2>

                {expanded && (
                  <div id={panelId}>
                    {group.orders.map((order) => (
                      <div className="ticket-wallet-order" key={order.orderId}>
                        <p className="ticket-wallet-order-bar">
                          <Receipt aria-hidden="true" />
                          <span>{messages.tickets.orderLabel} …{order.orderId.slice(-4).toUpperCase()}</span>
                        </p>
                        <ul className="ticket-wallet-ticket-list">
                          {order.tickets.map((ticket) => (
                            <TicketRow
                              key={ticket.ticketId}
                              ticket={ticket}
                              searchParams={searchParams}
                              qrOpen={openQr === ticket.ticketId}
                              onToggleQr={() => toggleQr(ticket.ticketId)}
                            />
                          ))}
                        </ul>
                      </div>
                    ))}
                  </div>
                )}
              </section>
            );
          })}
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

function TicketRow({ ticket, searchParams, qrOpen, onToggleQr }: {
  ticket: TicketView;
  searchParams: URLSearchParams;
  qrOpen: boolean;
  onToggleQr: () => void;
}) {
  const { messages } = useAccountLanguage();
  const issued = ticket.status === 'Issued';
  const ticketLabel = messages.tickets.ticketNumber(ticket.ordinal);
  const detailParams = new URLSearchParams(searchParams);
  detailParams.delete('qr');
  const query = detailParams.toString();
  const detailUrl = `/account/tickets/${encodeURIComponent(ticket.ticketId)}${query ? `?${query}` : ''}`;
  const qrPanelId = `ticket-qr-${ticket.ticketId}`;
  return (
    <li className={`ticket-wallet-row${issued ? '' : ' is-revoked'}${qrOpen ? ' is-qr-open' : ''}`}>
      <div className="ticket-wallet-row-line">
        <div className="ticket-wallet-row-main">
          <strong>{ticketLabel}</strong>
          <span className="ticket-wallet-row-seat">
            <Armchair aria-hidden="true" />
            <span>{ticket.seatLabel || messages.tickets.seatUnavailable}</span>
          </span>
          <span className={`ticket-wallet-status${issued ? '' : ' is-revoked'}`}>{issued ? messages.tickets.issued : messages.tickets.revoked}</span>
        </div>
        <div className="ticket-wallet-row-actions">
          <Link className="ticket-wallet-text-link" to={detailUrl} aria-label={`${messages.tickets.details}: ${ticketLabel}`}>
            {messages.tickets.details}
          </Link>
          {issued && (
            <button
              type="button"
              className={qrOpen ? 'ticket-wallet-secondary-action' : 'ticket-wallet-qr-link'}
              aria-expanded={qrOpen}
              aria-controls={qrPanelId}
              onClick={onToggleQr}
            >
              {qrOpen ? <ChevronUp aria-hidden="true" /> : <QrCode aria-hidden="true" />}
              {qrOpen ? messages.tickets.hideQr : messages.tickets.openQr}
            </button>
          )}
        </div>
      </div>
      {issued && qrOpen && (
        <div className="ticket-wallet-row-qr" id={qrPanelId}>
          <TicketQrBlock ticket={ticket} />
        </div>
      )}
    </li>
  );
}

export function TicketDetailPage() {
  const wallet = useTicketWallet();
  const { messages, locale } = useAccountLanguage();
  const { ticketId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const ticket = wallet.tickets.find((item) => item.ticketId === ticketId);
  const { phase, hasMore, loadingMore, loadMoreError, loadMore } = wallet;
  const navigate = useNavigate();
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    if (!ticket && phase === 'ready' && hasMore && !loadingMore && !loadMoreError) {
      void loadMore();
    }
  }, [ticket, phase, hasMore, loadingMore, loadMoreError, loadMore]);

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
  const backParams = new URLSearchParams(searchParams);
  backParams.set('tab', ticketTabFor(ticket, Date.now()) ?? 'all');
  const back = `/account/tickets?${backParams.toString()}`;

  return (
    <>
      <button className="ticket-wallet-back" type="button" onClick={() => navigate(back)}>
        <ArrowLeft aria-hidden="true" />{messages.tickets.backToTickets}
      </button>
      <header className="ticket-wallet-detail-heading">
        <h2 id="ticket-detail-title">{ticket.eventName || messages.tickets.unknownEvent}</h2>
        <p>
          <span className="ticket-wallet-detail-number">{ticketLabel} · {ticket.seatLabel || messages.tickets.seatUnavailable}</span>
          <span className={`ticket-wallet-status${issued ? '' : ' is-revoked'}`}>{issued ? messages.tickets.issued : messages.tickets.revoked}</span>
        </p>
      </header>
      <div className="ticket-wallet-detail">
        <section className="ticket-wallet-detail-card" aria-labelledby="ticket-detail-title">
          <dl className="ticket-wallet-detail-grid">
            <DetailValue label={messages.tickets.showDate} value={ticket.showStartAt ? formatDateTime(ticket.showStartAt, locale) : messages.tickets.dateUnavailable} icon={<CalendarDays aria-hidden="true" />} />
            <DetailValue label={messages.tickets.venue} value={ticket.venueName || messages.tickets.venueUnavailable} icon={<MapPin aria-hidden="true" />} />
            <DetailValue label={messages.tickets.seat} value={ticket.seatLabel || messages.tickets.seatUnavailable} icon={<Armchair aria-hidden="true" />} />
            <DetailValue label={messages.tickets.createdAt} value={formatDateTime(ticket.createdAt, locale)} icon={<TicketIcon aria-hidden="true" />} />
            <div className="ticket-wallet-detail-value ticket-wallet-id-row">
              <dt><Hash aria-hidden="true" />{messages.tickets.ticketId}</dt>
              <dd>
                <code>{ticket.ticketId}</code>
                <button type="button" onClick={() => void copyTicketId()} aria-label={copied ? messages.tickets.copied : messages.tickets.copyTicketId}>
                  <Copy aria-hidden="true" />
                </button>
              </dd>
            </div>
          </dl>
        </section>
        <aside className="ticket-wallet-pass" aria-label={messages.tickets.qrTitle}>
          {issued
            ? <TicketQrBlock ticket={ticket} allowFullscreen />
            : <p className="ticket-wallet-revoked-note">{messages.tickets.revokedNote}</p>}
        </aside>
      </div>
      <Outlet context={wallet} />
    </>
  );
}

function DetailValue({ label, value, icon }: { label: string; value: string; icon: ReactNode }) {
  return <div className="ticket-wallet-detail-value"><dt>{icon}{label}</dt><dd>{value}</dd></div>;
}

/** Ô ngày diễn — "TH 12 / 27", dùng chung cho danh sách, chi tiết và hộp mã QR. */
function DateTile({ value, locale }: { value: string | null | undefined; locale: 'vi' | 'en' }) {
  const date = value ? new Date(value) : null;
  const valid = date && Number.isFinite(date.getTime());
  const month = valid ? (locale === 'en'
    ? new Intl.DateTimeFormat('en-US', { month: 'short' }).format(date).toUpperCase()
    : `TH ${date.getMonth() + 1}`) : '—';
  return (
    <span className="ticket-wallet-date-tile" aria-hidden="true">
      <span>{month}</span>
      <strong>{valid ? date.getDate() : '–'}</strong>
    </span>
  );
}

/** Đường dẫn cũ /account/tickets/:id/qr: trang chi tiết đã hiện mã sẵn nên chỉ cần quay về đó. */
export function TicketQrPage() {
  const { ticketId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const query = searchParams.toString();
  return <Navigate to={`/account/tickets/${encodeURIComponent(ticketId)}${query ? `?${query}` : ''}`} replace />;
}

/**
 * Mã QR hiện tại chỗ (dòng vé hoặc trang chi tiết). Chỉ tải token khi khối này hiện,
 * ẩn ngay khi rời tab/ứng dụng, giữ màn hình sáng khi có thể, và không đưa token lên URL.
 */
function TicketQrBlock({ ticket, allowFullscreen = false }: { ticket: TicketView; allowFullscreen?: boolean }) {
  const { messages } = useAccountLanguage();
  const container = useRef<HTMLDivElement>(null);
  const request = useRef<AbortController | null>(null);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [phase, setPhase] = useState<QrPhase>('loading');
  const [error, setError] = useState('');
  const [attempt, setAttempt] = useState(0);
  const ticketId = ticket.ticketId;
  const messagesRef = useRef(messages);
  messagesRef.current = messages;

  useEffect(() => {
    const controller = new AbortController();
    request.current?.abort();
    request.current = controller;
    setPhase('loading');
    setError('');
    setQr(null);
    ticketApi.qr(ticketId, controller.signal)
      .then((result) => {
        if (controller.signal.aborted || result.ticketId !== ticketId) return;
        setQr(result);
        setPhase('ready');
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return;
        setError(qrErrorMessage(cause, messagesRef.current));
        setPhase('error');
      });
    return () => controller.abort();
  }, [ticketId, attempt]);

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
    if (wakeLock) void wakeLock.request('screen').then((value) => {
      if (active) lock = value;
      else void value.release();
    }).catch(() => { /* Wake lock is optional; the QR remains available. */ });
    return () => {
      active = false;
      if (lock) void lock.release();
    };
  }, []);

  useEffect(() => () => {
    request.current?.abort();
    request.current = null;
  }, []);

  const title = ticket.eventName || messages.tickets.unknownEvent;
  const seat = ticket.seatLabel || messages.tickets.seatUnavailable;
  const canFullscreen = allowFullscreen && typeof document !== 'undefined' && typeof document.documentElement.requestFullscreen === 'function';
  const openFullscreen = () => { void container.current?.requestFullscreen?.().catch(() => { /* optional */ }); };

  return (
    <div className="ticket-wallet-qr" ref={container}>
      {phase === 'loading' && <div className="ticket-wallet-qr-message" role="status"><LoadingState label={messages.tickets.qrLoading} /></div>}
      {phase === 'error' && <div className="ticket-wallet-qr-message" role="alert"><p>{error}</p></div>}
      {phase === 'hidden' && <div className="ticket-wallet-qr-message" role="status"><p>{messages.tickets.qrHidden}</p></div>}
      {phase === 'ready' && qr && (
        <div className="ticket-wallet-qr-code" role="img" aria-label={messages.tickets.qrAlt(title, seat)}>
          <QRCodeCanvas value={qr.token} size={256} marginSize={1} />
        </div>
      )}
      <div className="ticket-wallet-qr-side">
        <p className="ticket-wallet-qr-hint"><Sun aria-hidden="true" />{messages.tickets.qrInstruction}</p>
        {(phase === 'error' || phase === 'hidden') && (
          <button className="ticket-wallet-primary-link" type="button" onClick={() => setAttempt((value) => value + 1)}>
            {messages.tickets.qrRetry}
          </button>
        )}
        {phase === 'ready' && canFullscreen && (
          <button className="ticket-wallet-secondary-action" type="button" onClick={openFullscreen}>
            <Maximize2 aria-hidden="true" />{messages.tickets.qrFullscreen}
          </button>
        )}
      </div>
    </div>
  );
}

function useTicketWallet() {
  return useOutletContext<TicketWalletContext>();
}

function updateWalletDate(
  current: URLSearchParams,
  setSearchParams: (next: URLSearchParams) => void,
  key: 'from' | 'to',
  value: string,
) {
  const next = new URLSearchParams(current);
  if (validDateFilter(value)) next.set(key, value);
  else next.delete(key);
  setSearchParams(next);
}

function validDateFilter(value: string | null): value is string {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const date = new Date(`${value}T00:00:00`);
  if (!Number.isFinite(date.getTime())) return false;
  const localValue = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
  return localValue === value;
}

function matchesShowDateRange(ticket: TicketView, from: string, to: string) {
  if (!from && !to) return true;
  if (!ticket.showStartAt) return false;
  const showDate = new Date(ticket.showStartAt);
  if (!Number.isFinite(showDate.getTime())) return false;
  const localDate = `${showDate.getFullYear()}-${String(showDate.getMonth() + 1).padStart(2, '0')}-${String(showDate.getDate()).padStart(2, '0')}`;
  return (!from || localDate >= from) && (!to || localDate <= to);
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

function formatShowTime(value: string, locale: 'vi' | 'en') {
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return '—';
  const language = locale === 'en' ? 'en-US' : 'vi-VN';
  const weekday = new Intl.DateTimeFormat(language, { weekday: 'long' }).format(date);
  const time = new Intl.DateTimeFormat(language, { hour: '2-digit', minute: '2-digit' }).format(date);
  return `${weekday.charAt(0).toUpperCase()}${weekday.slice(1)} · ${time}`;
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
