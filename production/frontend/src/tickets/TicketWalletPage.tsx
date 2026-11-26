import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Armchair, CalendarDays, Copy, MapPin, QrCode, SlidersHorizontal, Ticket as TicketIcon } from 'lucide-react';
import { QRCodeCanvas } from 'qrcode.react';
import { Link, Outlet, useLocation, useNavigate, useOutletContext, useParams, useSearchParams } from 'react-router-dom';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { useAccountLanguage } from '../auth/AccountSettingsContext';
import { ApiError } from '../shared/apiTypes';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ticketApi, ticketQrErrorCode, type TicketQr, type TicketView } from '../shared/ticketApi';
import { ErrorState } from '../shared/ErrorState';
import { TicketPass, TicketStatus, WalletBack, WalletDialog, walletButton, walletPrimary } from './WalletSurfaces';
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
    setLoadingMore(false);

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
    <main id="ticket-wallet" className="min-w-0 py-5 text-ink">
      <header className="mb-6">
        <p className="mb-2 text-[10px] font-bold uppercase tracking-[0.15em] text-accent">{messages.tickets.eyebrow}</p>
        <h1 className="text-[28px] font-extrabold tracking-tight sm:text-[32px]">{messages.tickets.title}</h1>
        <p className="mt-2 text-sm text-muted">{messages.tickets.description}</p>
      </header>
      <Outlet context={context} />
    </main>
  );
}

export function TicketWalletListPage({ selectedTicketId }: { selectedTicketId?: string } = {}) {
  const wallet = useTicketWallet();
  const { locale, messages } = useAccountLanguage();
  const t = messages.tickets;
  const [searchParams, setSearchParams] = useSearchParams();
  const [selection, setSelection] = useState<string | null>(null);
  const [filtersOpen, setFiltersOpen] = useState(false);
  const tabParam = searchParams.get('tab');
  const tab: TicketTab = isTicketTab(tabParam) ? tabParam : 'all';
  const fromValue = searchParams.get('from');
  const toValue = searchParams.get('to');
  const from = validDateFilter(fromValue) ? fromValue : '';
  const to = validDateFilter(toValue) ? toValue : '';
  const overdueOrders = wallet.orders.filter((order) =>
    !wallet.hasMore && !wallet.tickets.some((ticket) => ticket.orderId === order.orderId) &&
    order.status === 'Paid' && wallet.now - Date.parse(order.paidAt ?? order.createdAt) >= ISSUANCE_SUPPORT_AFTER_MS
  );
  const dateFilteredTickets = useMemo(() => wallet.tickets.filter((ticket) =>
    matchesShowDateRange(ticket, from, to)
  ), [wallet.tickets, from, to]);
  const counts = useMemo(() => ({
    all: dateFilteredTickets.length,
    upcoming: dateFilteredTickets.filter((ticket) => ticketTabFor(ticket, wallet.now) === 'upcoming').length,
    past: dateFilteredTickets.filter((ticket) => ticketTabFor(ticket, wallet.now) === 'past').length,
    cancelled: dateFilteredTickets.filter((ticket) => ticket.status === 'Revoked').length,
  }), [dateFilteredTickets, wallet.now]);
  const visibleTickets = dateFilteredTickets.filter((ticket) => tab === 'all' || ticketTabFor(ticket, wallet.now) === tab);
  const groups = groupTickets(visibleTickets);
  const selected = visibleTickets.find((ticket) => ticket.ticketId === (selection || selectedTicketId))
    ?? visibleTickets.find((ticket) => ticket.status === 'Issued') ?? visibleTickets[0];
  const group = groups.find((item) => item.showId === selected?.showId);
  const selectTab = (value: TicketTab) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', value);
    setSearchParams(next);
    setSelection(null);
  };
  const clearDates = () => {
    const next = new URLSearchParams(searchParams);
    next.delete('from'); next.delete('to');
    setSearchParams(next);
  };

  if (wallet.phase === 'loading') return <LoadingState label={messages.common.loading} />;
  if (wallet.phase === 'error') return <ErrorState message={wallet.error || t.listError} onRetry={wallet.reload} />;
  if (wallet.tickets.length === 0) {
    if (!wallet.ordersLoaded) return <LoadingState label={messages.common.loading} />;
    const pending = wallet.orders.some((order) => order.status === 'Paid');
    return <section className="rounded-xl border border-border bg-surface p-6 text-center">
      <EmptyState title={pending ? t.issuanceTitle : t.emptyTitle} hint={overdueOrders.length ? t.issuanceOverdue : pending ? t.issuanceHint : t.emptyHint} />
      {pending ? <button className={walletButton + ' mt-4'} type="button" onClick={wallet.reload}>{t.refresh}</button>
        : <Link className={walletPrimary + ' mt-4'} to="/catalog">{t.explore}</Link>}
    </section>;
  }

  return (
    <div>
      {!wallet.hasMore && wallet.ordersLoaded && wallet.orders.some((order) => order.status === 'Paid' && !wallet.tickets.some((ticket) => ticket.orderId === order.orderId)) && (
        <p className="mb-5 rounded-lg border border-accent/30 bg-accent/10 p-4 text-sm text-ink" role="status" aria-live="polite">{overdueOrders.length ? t.issuanceOverdue : t.issuanceHint}</p>
      )}
      {wallet.hasMore && <p className="mb-4 text-xs text-muted">{t.loadedNote(wallet.tickets.length)}</p>}
      <div className="mb-5 flex min-w-0 items-start justify-between gap-3">
        <nav aria-label={t.tabsLabel} className="flex min-w-0 flex-wrap gap-1 rounded-lg border border-border p-1">
          {(['all', 'upcoming', 'past', 'cancelled'] as const).map((value) => (
            <button key={value} type="button" aria-pressed={tab === value} onClick={() => selectTab(value)} className={`inline-flex min-h-11 items-center gap-2 rounded px-3 text-xs font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent ${tab === value ? 'bg-accent/10 text-accent' : 'text-muted hover:text-ink'}`}>
              {t.tabs[value]}<span className="text-[10px] tabular-nums opacity-80">{counts[value]}</span>
            </button>
          ))}
        </nav>
        <button type="button" aria-label={t.filters} onClick={() => setFiltersOpen(true)} className={walletButton + ' shrink-0 px-3'}><SlidersHorizontal className="h-4 w-4" aria-hidden="true" />{(from || to) && <span className="h-2 w-2 rounded-full bg-accent" />}</button>
      </div>
      {(from || to) && <div className="mb-5 flex flex-wrap items-center gap-3 text-xs text-muted"><span>{from || '…'} — {to || '…'}</span><button type="button" onClick={clearDates} className={walletButton}>{t.clearDates}</button></div>}
      {groups.length === 0 ? <section className="rounded-xl border border-border p-8 text-center text-sm text-muted"><p>{t.emptyTab[tab]}</p>{tab === 'all' && <Link className={walletPrimary + ' mt-4'} to="/catalog">{t.explore}</Link>}</section> : (
        <div className="grid min-w-0 items-start gap-6 xl:grid-cols-[minmax(240px,0.85fr)_minmax(0,1.8fr)]">
          <div className={groups.length === 1 ? 'hidden min-w-0 xl:block' : 'min-w-0'}>
            <nav aria-label={t.selectEvent} className="grid max-h-60 gap-3 overflow-y-auto xl:max-h-[60vh]">
              {groups.map((item) => {
                const active = item.showId === selected?.showId;
                const date = item.showStartAt ? new Date(item.showStartAt) : null;
                return <button key={item.showId} type="button" aria-pressed={active} onClick={() => setSelection((item.tickets.find((ticket) => ticket.status === 'Issued') ?? item.tickets[0]).ticketId)} className={`min-h-11 w-full rounded-xl border p-4 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent ${active ? 'border-accent/50 bg-accent/10' : 'border-border bg-surface hover:bg-surface-elevated'}`}>
                  <span className="flex items-start gap-3">
                    <span aria-hidden="true" className="flex w-11 shrink-0 flex-col items-center rounded-lg bg-accent/10 py-2 text-accent"><strong className="text-xl leading-none">{date && Number.isFinite(date.getTime()) ? date.getDate() : '—'}</strong><span className="mt-1 text-[9px] uppercase">{date && Number.isFinite(date.getTime()) ? date.toLocaleDateString(locale, { month: 'short' }) : '—'}</span></span>
                    <span className="min-w-0"><strong className="block break-words text-sm leading-6">{item.eventName || t.unknownEvent}</strong><span className="mt-2 block text-xs leading-5 text-muted">{item.showStartAt ? formatDateTime(item.showStartAt, locale) : t.dateUnavailable}</span><span className="mt-1 block text-xs text-muted">{t.ticketCount(item.tickets.length)}</span></span>
                  </span>
                  <span className="mt-4 flex items-center gap-2 border-t border-border pt-3 text-xs text-accent"><TicketIcon className="h-3.5 w-3.5" aria-hidden="true" />{item.tickets.some((ticket) => ticket.status === 'Issued') ? t.issuedTickets : t.revoked}</span>
                </button>;
              })}
            </nav>
            <div className="mt-5 hidden text-xs leading-5 text-muted xl:block"><p className="font-semibold text-ink">{t.missingTickets}</p><p className="mt-1">{t.missingTicketsHint}</p><button type="button" onClick={wallet.reload} className="mt-1 min-h-11 font-semibold text-accent underline underline-offset-4">{t.refresh}</button></div>
          </div>
          {selected && group && <TicketPass ticket={selected} tickets={group.tickets} onSelect={setSelection} search={searchParams.toString()} />}
        </div>
      )}
      {groups.length > 0 && <button type="button" className={walletButton + ' mt-5 xl:hidden'} onClick={wallet.reload}>{t.refresh}</button>}
      {wallet.loadMoreError && <p className="mt-5 text-sm text-red-300" role="alert">{wallet.loadMoreError}</p>}
      {wallet.hasMore && <button className={walletButton + ' mt-5 w-full'} type="button" onClick={() => void wallet.loadMore()} disabled={wallet.loadingMore} aria-busy={wallet.loadingMore}>{wallet.loadingMore ? t.loadingMore : t.loadMore}</button>}
      {filtersOpen && <WalletDialog title={t.filters} onClose={() => setFiltersOpen(false)}>
        <div className="grid gap-5">
          <div><label htmlFor="ticket-date-from" className="mb-2 block text-sm font-semibold">{t.fromDate}</label><input id="ticket-date-from" type="date" value={from} max={to || undefined} onChange={(event) => updateWalletDate(searchParams, setSearchParams, 'from', event.target.value)} className="min-h-12 w-full rounded-lg border border-border bg-bg px-3 text-base text-ink [color-scheme:dark] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent" /></div>
          <div><label htmlFor="ticket-date-to" className="mb-2 block text-sm font-semibold">{t.toDate}</label><input id="ticket-date-to" type="date" value={to} min={from || undefined} onChange={(event) => updateWalletDate(searchParams, setSearchParams, 'to', event.target.value)} className="min-h-12 w-full rounded-lg border border-border bg-bg px-3 text-base text-ink [color-scheme:dark] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent" /></div>
          {(from || to) && <button className={walletButton} type="button" onClick={clearDates}>{t.clearDates}</button>}
          <button className={walletPrimary} type="button" onClick={() => setFiltersOpen(false)}>{t.applyFilters}</button>
        </div>
      </WalletDialog>}
    </div>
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
  const { pathname } = useLocation();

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
  const back = `/account/tickets?${backParams.toString()}`;
  const ticketPath = `/account/tickets/${encodeURIComponent(ticket.ticketId)}`;
  const query = searchParams.toString();
  const qrUrl = `${ticketPath}/qr${query ? `?${query}` : ''}`;

  return (
    <>
      <TicketWalletListPage selectedTicketId={ticketId} />
      {!pathname.endsWith('/qr') && <WalletDialog title={messages.tickets.detailEyebrow} onClose={() => navigate(back)}>
        <WalletBack onClick={() => navigate(back)} />
        <header className="mb-6"><h3 className="mb-4 text-xl font-bold">{ticket.eventName || messages.tickets.unknownEvent}</h3><TicketStatus ticket={ticket} /><p className="mt-3 text-sm text-muted">{ticketLabel}</p></header>
        <dl className="grid gap-6">
          <DetailValue label={messages.tickets.showDate} value={ticket.showStartAt ? formatDateTime(ticket.showStartAt, locale) : messages.tickets.dateUnavailable} icon={<CalendarDays aria-hidden="true" />} />
          <DetailValue label={messages.tickets.venue} value={ticket.venueName || messages.tickets.venueUnavailable} icon={<MapPin aria-hidden="true" />} />
          <DetailValue label={messages.tickets.seat} value={ticket.seatLabel || messages.tickets.seatUnavailable} icon={<Armchair aria-hidden="true" />} />
          <DetailValue label={messages.tickets.createdAt} value={formatDateTime(ticket.createdAt, locale)} icon={<TicketIcon aria-hidden="true" />} />
          <DetailValue label={messages.tickets.orderLabel} value={ticket.orderId} icon={<TicketIcon aria-hidden="true" />} />
        </dl>
        <div className="my-6 border-y border-border py-5"><span className="text-xs text-muted">{messages.tickets.ticketId}</span><code className="my-2 block break-all text-sm">{ticket.ticketId}</code><button type="button" className={walletButton} onClick={() => void copyTicketId()} aria-label={copied ? messages.tickets.copied : messages.tickets.copyTicketId}><Copy className="h-4 w-4" aria-hidden="true" />{copied ? messages.tickets.copied : messages.tickets.copyTicketId}</button></div>
        {issued ? <Link className={walletPrimary + ' w-full'} to={qrUrl}><QrCode className="h-4 w-4" aria-hidden="true" />{messages.tickets.openQr}</Link> : <p className="text-sm text-red-300">{messages.tickets.revokedNote}</p>}
      </WalletDialog>}
      <Outlet context={wallet} />
    </>
  );
}

function DetailValue({ label, value, icon }: { label: string; value: string; icon: ReactNode }) {
  return <div><dt className="mb-2 flex items-center gap-2 text-xs text-muted"><span className="[&>svg]:h-4 [&>svg]:w-4">{icon}</span>{label}</dt><dd className="break-words text-sm font-semibold text-ink">{value}</dd></div>;
}

export function TicketQrPage() {
  const wallet = useTicketWallet();
  const { messages } = useAccountLanguage();
  const { ticketId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const ticket = wallet.tickets.find((item) => item.ticketId === ticketId);
  const request = useRef<AbortController | null>(null);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [phase, setPhase] = useState<QrPhase>('loading');
  const [error, setError] = useState('');
  const [attempt, setAttempt] = useState(0);

  const close = useCallback(() => {
    const query = searchParams.toString();
    navigate(`/account/tickets/${encodeURIComponent(ticketId)}${query ? `?${query}` : ''}`, { replace: true });
  }, [navigate, searchParams, ticketId]);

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
        if (controller.signal.aborted) return;
        if (result.ticketId !== ticket.ticketId || result.showId !== ticket.showId) {
          setError(messages.tickets.qrError);
          setPhase('error');
          return;
        }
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
  const siblings = wallet.tickets.filter((item) => item.showId === ticket.showId);
  const selectTicket = (id: string) => {
    setQr(null);
    const query = searchParams.toString();
    navigate(`/account/tickets/${encodeURIComponent(id)}/qr${query ? `?${query}` : ''}`, { replace: true });
  };
  return (
    <WalletDialog title={messages.tickets.qrTitle} onClose={close} presentation>
      <TicketPass ticket={ticket} tickets={siblings} onSelect={selectTicket} search={searchParams.toString()} presentation>
        {phase === 'loading' && <div className="flex min-h-64 items-center justify-center" role="status"><LoadingState label={messages.tickets.qrLoading} /></div>}
        {phase === 'error' && <div className="flex min-h-64 items-center justify-center text-center text-sm text-red-800" role="alert"><p>{error}</p></div>}
        {phase === 'hidden' && <div className="flex min-h-64 items-center justify-center text-center text-sm" role="status"><p>{messages.tickets.qrHidden}</p></div>}
        {phase === 'ready' && qr && <div className="mx-auto flex justify-center py-2 [&_canvas]:h-auto [&_canvas]:max-w-full" role="img" aria-label={messages.tickets.qrAlt(title, seat)}><QRCodeCanvas value={qr.token} size={240} marginSize={1} /></div>}
        {(phase === 'error' || phase === 'hidden') && ticket.status === 'Issued' && <button className={walletPrimary + ' w-full'} type="button" onClick={() => setAttempt((value) => value + 1)}>{messages.tickets.qrRetry}</button>}
      </TicketPass>
    </WalletDialog>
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
