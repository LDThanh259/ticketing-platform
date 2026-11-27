import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Armchair, CalendarDays, ChevronDown, Copy, MapPin, QrCode, SlidersHorizontal, Ticket as TicketIcon } from 'lucide-react';
import { QRCodeCanvas } from 'qrcode.react';
import { Link, Navigate, Outlet, useNavigate, useOutletContext, useParams, useSearchParams } from 'react-router-dom';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { useAccountLanguage } from '../auth/AccountSettingsContext';
import { ApiError } from '../shared/apiTypes';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ticketApi, ticketQrErrorCode, type TicketQr, type TicketView } from '../shared/ticketApi';
import { ErrorState } from '../shared/ErrorState';
import { TicketStatus, WalletBack, WalletDialog, walletButton, walletPrimary } from './WalletSurfaces';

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
    <main id="ticket-wallet" className="account-settings-page" aria-labelledby="account-tickets-title">
      <header className="account-page-heading">
        <span className="account-eyebrow">{messages.tickets.eyebrow}</span>
        <h1 id="account-tickets-title">{messages.tickets.title}</h1>
        <p>{messages.tickets.description}</p>
      </header>
      <Outlet context={context} />
    </main>
  );
}

export function TicketWalletListPage() {
  const wallet = useTicketWallet();
  const { locale, messages } = useAccountLanguage();
  const t = messages.tickets;
  const [searchParams, setSearchParams] = useSearchParams();
  const [expandedOrders, setExpandedOrders] = useState<string[] | null>(null);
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
  const openOrders = expandedOrders ?? groups.slice(0, 1).map((group) => group.orderId);
  const query = searchParams.toString();
  const selectTab = (value: TicketTab) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', value);
    setSearchParams(next);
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
      {!pending && <Link className={walletPrimary + ' mt-4'} to="/catalog">{t.explore}</Link>}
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
        <section aria-label={t.ordersTitle} className="grid min-w-0 gap-4">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="text-base font-bold">{t.ordersTitle} <span className="text-sm font-normal text-muted">({groups.length})</span></h2>
            <div className="flex flex-wrap gap-2">
              <button type="button" className={walletButton} onClick={() => setExpandedOrders(groups.map((group) => group.orderId))}>{t.expandAll}</button>
              <button type="button" className={walletButton} onClick={() => setExpandedOrders([])}>{t.collapseAll}</button>
            </div>
          </div>
          {groups.map((group) => {
            const expanded = openOrders.includes(group.orderId);
            const bodyId = `wallet-order-${encodeURIComponent(group.orderId)}`;
            return <article key={group.orderId} aria-label={`${t.orderLabel} ${group.orderId}`} className="account-surface min-w-0 overflow-hidden">
              <header className="flex items-start justify-between gap-3 p-4 sm:p-5">
                <div className="min-w-0">
                  <p className="break-all text-xs text-muted">{t.orderLabel} · {group.orderId}</p>
                  <h3 className="mt-2 break-words text-base font-bold">{group.eventName || t.unknownEvent}</h3>
                  <p className="mt-2 text-xs leading-5 text-muted">{group.showStartAt ? formatDateTime(group.showStartAt, locale) : t.dateUnavailable} · {t.ticketCount(group.tickets.length)}</p>
                  <p className="mt-1 break-words text-xs leading-5 text-muted">{group.venueName || t.venueUnavailable}</p>
                </div>
                <button type="button" aria-label={`${expanded ? t.collapseOrder : t.expandOrder} ${group.orderId}`} aria-expanded={expanded} aria-controls={bodyId} onClick={() => setExpandedOrders(expanded ? openOrders.filter((id) => id !== group.orderId) : [...openOrders, group.orderId])} className={walletButton + ' shrink-0 px-3'}>
                  <span className="hidden sm:inline">{expanded ? t.collapse : t.expand}</span><ChevronDown className={`h-4 w-4 transition-transform${expanded ? ' rotate-180' : ''}`} aria-hidden="true" />
                </button>
              </header>
              <div id={bodyId} hidden={!expanded} className="border-t border-border">
                <ul className="divide-y divide-border">
                  {group.tickets.map((ticket) => <li key={ticket.ticketId} className="flex min-w-0 flex-wrap items-center justify-between gap-3 p-4 sm:px-5">
                    <div className="min-w-0"><p className="text-sm font-semibold">{t.ticketNumber(ticket.ordinal)}</p><p className="mt-1 break-words text-xs text-muted">{ticket.seatLabel || t.seatUnavailable}</p><div className="mt-2"><TicketStatus ticket={ticket} /></div></div>
                    <Link to={`/account/tickets/${encodeURIComponent(ticket.ticketId)}${query ? `?${query}` : ''}`} aria-label={`${t.detailsAndQr}: ${t.ticketNumber(ticket.ordinal)} · ${t.orderLabel} ${group.orderId}`} className={walletButton}><QrCode className="h-4 w-4" aria-hidden="true" />{t.detailsAndQr}</Link>
                  </li>)}
                </ul>
              </div>
            </article>;
          })}
        </section>
      )}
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
  const t = messages.tickets;
  const { ticketId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const ticket = wallet.tickets.find((item) => item.ticketId === ticketId);
  const { phase, hasMore, loadingMore, loadMoreError, loadMore } = wallet;
  const navigate = useNavigate();
  const [copied, setCopied] = useState(false);
  const copyTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const query = searchParams.toString();
  const back = '/account/tickets' + (query ? '?' + query : '');

  useEffect(() => {
    if (!ticket && phase === 'ready' && hasMore && !loadingMore && !loadMoreError) void loadMore();
  }, [ticket, phase, hasMore, loadingMore, loadMoreError, loadMore]);
  useEffect(() => {
    setCopied(false);
    return () => { if (copyTimer.current) clearTimeout(copyTimer.current); };
  }, [ticketId]);

  const copyTicketId = async () => {
    try {
      await navigator.clipboard.writeText(ticketId);
      setCopied(true);
      if (copyTimer.current) clearTimeout(copyTimer.current);
      copyTimer.current = setTimeout(() => setCopied(false), 1800);
    } catch { setCopied(false); }
  };

  if (wallet.phase === 'loading' || (!ticket && wallet.hasMore && !wallet.loadMoreError)) return <LoadingState label={messages.common.loading} />;
  if (wallet.phase === 'error') return <ErrorState message={wallet.error || t.listError} onRetry={wallet.reload} />;
  if (!ticket) {
    if (wallet.loadMoreError) return <ErrorState message={wallet.loadMoreError} onRetry={() => void wallet.loadMore()} />;
    return <><WalletBack onClick={() => navigate(back)} /><EmptyState title={t.notFoundTitle} hint={t.notFoundHint} /></>;
  }
  const siblings = wallet.tickets.filter((item) => item.orderId === ticket.orderId);
  const index = siblings.findIndex((item) => item.ticketId === ticketId);
  const selectTicket = (id: string) => navigate('/account/tickets/' + encodeURIComponent(id) + (query ? '?' + query : ''), { replace: true });

  return (
    <section aria-label={t.detailsAndQr}>
      <WalletBack onClick={() => navigate(back)} />
      <article className="account-surface min-w-0 overflow-hidden p-5 sm:p-6">
        <header className="mb-6 flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0"><p className="account-eyebrow">{t.detailEyebrow}</p><h2 className="mt-2 break-words text-xl font-bold sm:text-2xl">{ticket.eventName || t.unknownEvent}</h2><p className="mt-2 break-all text-xs text-muted">{t.orderLabel} · {ticket.orderId}</p></div>
          <TicketStatus ticket={ticket} />
        </header>
        <nav aria-label={t.orderTickets} className="mb-6 flex flex-wrap items-center gap-2 border-y border-border py-4">
          <button type="button" className={walletButton} aria-label={t.previousTicket} disabled={index <= 0} onClick={() => selectTicket(siblings[index - 1].ticketId)}>{t.previousTicket}</button>
          <span className="px-1 text-sm font-semibold" aria-live="polite">{t.ticketPosition(index + 1, siblings.length)}</span>
          <button type="button" className={walletButton} aria-label={t.nextTicket} disabled={index >= siblings.length - 1} onClick={() => selectTicket(siblings[index + 1].ticketId)}>{t.nextTicket}</button>
        </nav>
        {wallet.hasMore && <div className="mb-6"><p className="mb-2 text-xs text-muted">{t.loadedNote(wallet.tickets.length)}</p><button type="button" className={walletButton} disabled={wallet.loadingMore} onClick={() => void wallet.loadMore()}>{wallet.loadingMore ? t.loadingMore : t.loadMore}</button>{wallet.loadMoreError && <p role="alert" className="mt-2 text-sm text-red-300">{wallet.loadMoreError}</p>}</div>}
        <div className="grid min-w-0 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_minmax(260px,0.9fr)]">
          <TicketQrPanel key={ticket.ticketId} ticket={ticket} />
          <div className="min-w-0">
            <h3 className="mb-5 text-base font-bold">{t.detailsAndQr}</h3>
            <dl className="grid min-w-0 gap-5 sm:grid-cols-2 xl:grid-cols-1">
              <DetailValue label={t.showDate} value={ticket.showStartAt ? formatDateTime(ticket.showStartAt, locale) : t.dateUnavailable} icon={<CalendarDays aria-hidden="true" />} />
              <DetailValue label={t.venue} value={ticket.venueName || t.venueUnavailable} icon={<MapPin aria-hidden="true" />} />
              <DetailValue label={t.seat} value={ticket.seatLabel || t.seatUnavailable} icon={<Armchair aria-hidden="true" />} />
              <DetailValue label={t.createdAt} value={formatDateTime(ticket.createdAt, locale)} icon={<TicketIcon aria-hidden="true" />} />
              <DetailValue label={t.orderLabel} value={ticket.orderId} icon={<TicketIcon aria-hidden="true" />} />
              <DetailValue label={t.ticketId} value={ticket.ticketId} icon={<TicketIcon aria-hidden="true" />} />
            </dl>
            <button type="button" className={walletButton + ' mt-5'} onClick={() => void copyTicketId()} aria-label={copied ? t.copied : t.copyTicketId}><Copy className="h-4 w-4" aria-hidden="true" />{copied ? t.copied : t.copyTicketId}</button>
          </div>
        </div>
      </article>
    </section>
  );
}

function DetailValue({ label, value, icon }: { label: string; value: string; icon: ReactNode }) {
  return <div className="min-w-0"><dt className="mb-2 flex items-center gap-2 text-xs text-muted"><span className="[&>svg]:h-4 [&>svg]:w-4">{icon}</span>{label}</dt><dd className="break-words text-sm font-semibold text-ink [overflow-wrap:anywhere]">{value}</dd></div>;
}

/** Keep previously shared QR URLs working after merging QR and details. */
export function TicketQrPage() {
  const { ticketId = '' } = useParams();
  const [searchParams] = useSearchParams();
  const query = searchParams.toString();
  return <Navigate replace to={'/account/tickets/' + encodeURIComponent(ticketId) + (query ? '?' + query : '')} />;
}

function TicketQrPanel({ ticket }: { ticket: TicketView }) {
  const { messages, locale } = useAccountLanguage();
  const t = messages.tickets;
  const request = useRef<AbortController | null>(null);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [phase, setPhase] = useState<QrPhase>('loading');
  const [error, setError] = useState('');
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (ticket.status !== 'Issued') {
      setQr(null); setPhase('error'); setError(t.qrRevoked);
      return;
    }
    const controller = new AbortController();
    request.current = controller;
    setPhase('loading'); setError(''); setQr(null);
    ticketApi.qr(ticket.ticketId, controller.signal).then((result) => {
      if (controller.signal.aborted) return;
      if (result.ticketId !== ticket.ticketId || result.showId !== ticket.showId) { setError(t.qrError); setPhase('error'); return; }
      if (!Number.isFinite(Date.parse(result.expiresAt)) || Date.parse(result.expiresAt) <= Date.now()) { setError(t.qrExpired); setPhase('hidden'); return; }
      setQr(result); setPhase('ready');
    }).catch((cause: unknown) => {
      if (!controller.signal.aborted) { setError(qrErrorMessage(cause, messages)); setPhase('error'); }
    });
    return () => controller.abort();
  }, [ticket.ticketId, ticket.showId, ticket.status, attempt, messages, t]);

  useEffect(() => {
    const hideQr = () => {
      if (!document.hidden) return;
      request.current?.abort(); setQr(null); setError(''); setPhase('hidden');
    };
    document.addEventListener('visibilitychange', hideQr);
    return () => document.removeEventListener('visibilitychange', hideQr);
  }, []);

  useEffect(() => {
    if (!qr) return;
    const remaining = Date.parse(qr.expiresAt) - Date.now();
    const hide = () => { setQr(null); setError(t.qrExpired); setPhase('hidden'); };
    if (!Number.isFinite(remaining) || remaining <= 0) { hide(); return; }
    const timer = window.setTimeout(hide, Math.min(remaining, 2_147_483_647));
    return () => window.clearTimeout(timer);
  }, [qr, t.qrExpired]);

  useEffect(() => {
    type WakeLockHandle = { release: () => Promise<void> };
    type WakeLockNavigator = Navigator & { wakeLock?: { request: (type: 'screen') => Promise<WakeLockHandle> } };
    let lock: WakeLockHandle | null = null;
    let active = true;
    const wakeLock = (navigator as WakeLockNavigator).wakeLock;
    if (phase === 'ready' && wakeLock) void wakeLock.request('screen').then((value) => {
      if (active) lock = value; else void value.release();
    }).catch(() => { /* Screen wake lock is optional. */ });
    return () => { active = false; if (lock) void lock.release(); };
  }, [phase]);

  return <section aria-label={t.qrTitle} className="min-w-0 rounded-xl bg-[var(--tbx-paper)] p-5 text-center text-[var(--tbx-paper-ink)] sm:p-6">
    <h3 className="text-base font-bold">{t.qrTitle}</h3><p className="mt-2 text-sm">{t.ticketNumber(ticket.ordinal)}</p>
    {phase === 'loading' && <div className="flex min-h-64 items-center justify-center" role="status"><LoadingState label={t.qrLoading} /></div>}
    {phase === 'error' && <p className="my-6 text-sm text-red-800" role="alert">{error}</p>}
    {phase === 'hidden' && <p className="my-6 text-sm" role="status">{error || t.qrHidden}</p>}
    {phase === 'ready' && qr && <div className="mx-auto my-5 flex max-w-full justify-center [&_canvas]:h-auto [&_canvas]:max-w-full" role="img" aria-label={t.qrAlt(ticket.eventName || t.unknownEvent, ticket.seatLabel || t.seatUnavailable)}><QRCodeCanvas value={qr.token} size={240} marginSize={1} /></div>}
    {qr && phase === 'ready' && <p className="mb-4 text-xs text-[var(--tbx-paper-muted)]">{t.qrExpiresAt} {formatDateTime(qr.expiresAt, locale)}</p>}
    {(phase === 'error' || phase === 'hidden') && ticket.status === 'Issued' && <button type="button" className={walletPrimary + ' my-4 w-full'} onClick={() => setAttempt((value) => value + 1)}>{t.qrRetry}</button>}
    <p className="mt-4 text-xs leading-5 text-[var(--tbx-paper-muted)]">{t.qrInstruction}</p>
  </section>;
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
  const groups = new Map<string, { orderId: string; eventName: string | null; showStartAt: string | null; venueName: string | null; tickets: TicketView[] }>();
  for (const ticket of tickets) {
    const group = groups.get(ticket.orderId) ?? { orderId: ticket.orderId, eventName: ticket.eventName ?? null, showStartAt: ticket.showStartAt ?? null, venueName: ticket.venueName ?? null, tickets: [] };
    group.tickets.push(ticket);
    groups.set(ticket.orderId, group);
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
