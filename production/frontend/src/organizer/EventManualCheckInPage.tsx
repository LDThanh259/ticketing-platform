import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import * as DialogPrimitive from '@radix-ui/react-dialog';
import { Check, CircleAlert, CircleCheck } from 'lucide-react';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { OcButton, PrefixSelect, SearchField, StatusBadge } from './ui';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerCheckInMethod, OrganizerCheckInSearch, OrganizerCheckInTicket } from '../shared/organizerApi';
import { ApiError } from '../shared/apiTypes';
import { DEFAULT_EVENT_TIME_ZONE, formatEventStart, formatInEventZone } from '../shared/eventTime';

// ============================================================
// Check-in thủ công: Ban tổ chức tìm người mua của một suất rồi check-in hộ, không cần QR.
// design/ticketing.pen → "OC V3 / Sự kiện / Check-in thủ công" (+ "· Xác nhận", "/ Mobile").
// Server giữ mọi quy tắc (vé thu hồi, vé đã vào cổng, quyền theo sự kiện); màn hình chỉ hiển thị
// và hỏi lại trước khi ghi, vì check-in xong thì QR của vé không vào cổng được nữa.
// ============================================================

const MIN_QUERY = 2;

const METHOD_LABELS: Record<OrganizerCheckInMethod, string> = {
  Qr: 'quét QR',
  Offline: 'quét offline',
  Manual: 'thủ công',
};

type Notice = { tone: 'success' | 'error'; text: string };

function ticketCode(ticketId: string) {
  return `#${ticketId.slice(0, 8).toUpperCase()}`;
}

function buyerContact(ticket: OrganizerCheckInTicket) {
  return [ticket.buyerEmail, ticket.buyerPhone].filter(Boolean).join(' · ');
}

function errorCode(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return undefined;
  const code = (error.problem as Record<string, unknown> | undefined)?.errorCode;
  return typeof code === 'string' ? code : undefined;
}

function TicketState({ ticket, zone }: { ticket: OrganizerCheckInTicket; zone: string }) {
  if (ticket.status !== 0) {
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        <StatusBadge tone="danger">Đã thu hồi</StatusBadge>
        {ticket.revokeReason && <span className="text-xs text-[var(--tbx-muted)]">{ticket.revokeReason}</span>}
      </span>
    );
  }
  if (ticket.checkedInAt) {
    const method = ticket.checkInMethod ? METHOD_LABELS[ticket.checkInMethod] : undefined;
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        <StatusBadge tone="success">Đã check-in</StatusBadge>
        <span className="oc-mono text-xs text-[var(--tbx-muted)]">
          {formatInEventZone(ticket.checkedInAt, zone, { hour: '2-digit', minute: '2-digit' })}{method ? ` · ${method}` : ''}
        </span>
      </span>
    );
  }
  return <StatusBadge tone="neutral">Chưa check-in</StatusBadge>;
}

const canCheckIn = (ticket: OrganizerCheckInTicket) => ticket.status === 0 && !ticket.checkedInAt;

export default function EventManualCheckInPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const [context, setContext] = useState<OrganizerCheckInSearch | null>(null);
  const [showId, setShowId] = useState('');
  const [input, setInput] = useState('');
  const [query, setQuery] = useState('');
  const [items, setItems] = useState<OrganizerCheckInTicket[] | null>(null);
  const [truncated, setTruncated] = useState(false);
  const [loading, setLoading] = useState(true);
  const [searching, setSearching] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [hint, setHint] = useState<string | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);
  const [pending, setPending] = useState<OrganizerCheckInTicket | null>(null);
  const [busy, setBusy] = useState(false);
  const latest = useRef(0);

  const zone = context?.event.timeZone ?? DEFAULT_EVENT_TIME_ZONE;

  const loadContext = useCallback(async () => {
    if (!eventId) return;
    setLoading(true);
    setError(null);
    try {
      const next = await organizerApi.searchCheckInTickets(eventId);
      setContext(next);
      setShowId((current) => next.shows.some((show) => show.showId === current) ? current : next.showId ?? next.shows[0]?.showId ?? '');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể tải sự kiện.');
    } finally {
      setLoading(false);
    }
  }, [eventId]);

  useEffect(() => { void loadContext(); }, [loadContext]);

  const search = useCallback(async (q: string, show: string) => {
    const requestId = ++latest.current;
    setSearching(true);
    setError(null);
    try {
      const result = await organizerApi.searchCheckInTickets(eventId, { showId: show, q });
      if (requestId !== latest.current) return;
      setItems(result.items);
      setTruncated(result.truncated);
    } catch (err) {
      if (requestId === latest.current) setError(err instanceof Error ? err.message : 'Không thể tìm vé.');
    } finally {
      if (requestId === latest.current) setSearching(false);
    }
  }, [eventId]);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const q = input.trim();
    setNotice(null);
    if (q.length < MIN_QUERY) {
      setHint(`Gõ ít nhất ${MIN_QUERY} ký tự để tìm.`);
      return;
    }
    setHint(null);
    setQuery(q);
    void search(q, showId);
  };

  const changeShow = (next: string) => {
    setShowId(next);
    setNotice(null);
    if (query) void search(query, next);
  };

  const confirm = async () => {
    if (!pending) return;
    const ticket = pending;
    setBusy(true);
    try {
      const updated = await organizerApi.manualCheckIn(eventId, showId, ticket.ticketId);
      const next = updated ?? { ...ticket, checkedInAt: new Date().toISOString(), checkInMethod: 'Manual' as const };
      setItems((current) => current?.map((item) => item.ticketId === ticket.ticketId ? next : item) ?? current);
      setNotice({
        tone: 'success',
        text: `Đã check-in vé ${ticketCode(ticket.ticketId)}${ticket.buyerName ? ` · ${ticket.buyerName}` : ''}${ticket.seatLabel ? ` · ghế ${ticket.seatLabel}` : ''} lúc ${formatInEventZone(next.checkedInAt, zone, { hour: '2-digit', minute: '2-digit' })}. Mã QR của vé này không vào cổng được nữa.`,
      });
    } catch (err) {
      const code = errorCode(err);
      const firstAt = err instanceof ApiError ? (err.problem as Record<string, unknown> | undefined)?.firstCheckedInAt : undefined;
      const text = code === 'TICKET_ALREADY_USED'
        ? `Vé ${ticketCode(ticket.ticketId)} đã check-in${typeof firstAt === 'string' ? ` lúc ${formatInEventZone(firstAt, zone, { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit', year: 'numeric' })}` : ''}. Không check-in lại.`
        : code === 'TICKET_REVOKED'
          ? `Vé ${ticketCode(ticket.ticketId)} đã bị thu hồi nên không check-in được.`
          : code === 'TICKET_NOT_FOUND'
            ? `Không tìm thấy vé ${ticketCode(ticket.ticketId)} trong suất đang chọn.`
            : code === 'SHOW_CANCELLED'
              ? 'Suất diễn đã hủy, không check-in được.'
              : err instanceof Error ? err.message : 'Không thể check-in. Vui lòng thử lại.';
      setNotice({ tone: 'error', text });
      // Trạng thái trên màn có thể đã cũ (vé vừa được quét ở cổng): tải lại kết quả.
      if (query) void search(query, showId);
    } finally {
      setBusy(false);
      setPending(null);
    }
  };

  const shows = context?.shows ?? [];
  const selectedShow = shows.find((show) => show.showId === showId);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="manualCheckin"
      title={context?.event.title ?? 'Đang tải sự kiện…'}
      subtitle="Tìm người mua theo mã vé, mã đơn, email, tên, số điện thoại hoặc ghế để check-in mà không cần quét QR."
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading}
        error={context ? null : error}
        isEmpty={Boolean(context) && shows.length === 0}
        emptyTitle="Sự kiện này chưa có suất diễn."
        emptyHint="Check-in thủ công cần một suất diễn để tìm vé."
        onRetry={loadContext}
      >
        <div className="space-y-4">
          <form role="search" onSubmit={submit} className="flex flex-col gap-3 md:flex-row md:items-center">
            {shows.length > 1 ? (
              <PrefixSelect prefix="Suất" aria-label="Suất diễn" value={showId} onChange={(event) => changeShow(event.target.value)}>
                {shows.map((show) => <option key={show.showId} value={show.showId}>{formatEventStart(show.startAt, zone)}</option>)}
              </PrefixSelect>
            ) : selectedShow ? (
              <span className="text-sm text-[var(--tbx-text-secondary)]">Suất {formatEventStart(selectedShow.startAt, zone)}</span>
            ) : null}
            <div className="flex flex-1 gap-2">
              <SearchField
                label="Tìm vé theo mã vé, mã đơn, email, tên, số điện thoại hoặc ghế"
                placeholder="Mã vé, mã đơn, email, tên, SĐT hoặc ghế"
                className="flex-1"
                value={input}
                maxLength={100}
                onChange={(event) => setInput(event.target.value)}
              />
              <OcButton type="submit" variant="primary" disabled={searching || !showId}>Tìm vé</OcButton>
            </div>
          </form>
          <p className={`text-xs ${hint ? 'text-[var(--tbx-warning)]' : 'text-[var(--tbx-muted)]'}`} role={hint ? 'alert' : undefined}>
            {hint ?? 'Email và số điện thoại cần gõ đầy đủ; mã vé, mã đơn chỉ cần 6 ký tự đầu.'}
          </p>

          {notice && (
            <div
              role={notice.tone === 'error' ? 'alert' : 'status'}
              className={`flex items-start gap-2.5 rounded-[10px] px-4 py-3 text-sm text-[var(--tbx-ink)] ${notice.tone === 'success' ? 'bg-[var(--tbx-accent-subtle)]' : 'bg-[var(--tbx-danger-subtle)]'}`}
            >
              {notice.tone === 'success'
                ? <CircleCheck className="mt-0.5 h-4 w-4 shrink-0 text-[var(--tbx-accent)]" aria-hidden="true" />
                : <CircleAlert className="mt-0.5 h-4 w-4 shrink-0 text-[var(--tbx-danger)]" aria-hidden="true" />}
              <p>{notice.text}</p>
            </div>
          )}

          {context && error && <p role="alert" className="text-sm text-[var(--tbx-danger)]">{error}</p>}

          {items && (
            <section aria-labelledby="checkin-results" className="oc-panel overflow-hidden" aria-busy={searching}>
              <div className="flex flex-wrap items-baseline justify-between gap-2 px-5 py-4">
                <h2 id="checkin-results" className="text-[15px] font-semibold text-[var(--tbx-ink)]">
                  {items.length === 0 ? `Không có vé khớp “${query}”` : `${items.length} vé khớp “${query}”`}
                </h2>
                {truncated && <span className="text-xs text-[var(--tbx-muted)]">Chỉ hiện 50 vé đầu, hãy gõ cụ thể hơn</span>}
              </div>
              {items.length === 0 ? (
                <p className="border-t border-[var(--tbx-border)] px-5 py-6 text-sm text-[var(--tbx-muted)]">
                  Thử mã vé hoặc mã đơn, email đầy đủ, hoặc chọn suất diễn khác.
                </p>
              ) : (
                <>
                  <table className="oc-table hidden md:table">
                    <caption className="sr-only">Vé khớp tìm kiếm của suất đang chọn</caption>
                    <thead>
                      <tr>
                        <th scope="col">Mã vé</th>
                        <th scope="col">Người mua</th>
                        <th scope="col">Ghế · hạng vé</th>
                        <th scope="col">Trạng thái</th>
                        <th scope="col"><span className="sr-only">Thao tác</span></th>
                      </tr>
                    </thead>
                    <tbody>
                      {items.map((ticket) => (
                        <tr key={ticket.ticketId}>
                          <td className="oc-mono whitespace-nowrap text-xs" title={ticket.ticketId}>{ticketCode(ticket.ticketId)}</td>
                          <td>
                            <span className="block font-medium text-[var(--tbx-ink)]">{ticket.buyerName ?? 'Người mua chưa có tên'}</span>
                            {buyerContact(ticket) && <span className="block text-xs text-[var(--tbx-muted)]">{buyerContact(ticket)}</span>}
                          </td>
                          <td>
                            <span className="oc-mono block text-[var(--tbx-ink)]">{ticket.seatLabel?.trim() || 'Không chọn ghế'}</span>
                            {ticket.ticketTypeName && <span className="block text-xs text-[var(--tbx-muted)]">{ticket.ticketTypeName}</span>}
                          </td>
                          <td><TicketState ticket={ticket} zone={zone} /></td>
                          <td className="text-right">
                            {canCheckIn(ticket) && (
                              <OcButton size="sm" variant="primary" onClick={() => setPending(ticket)} aria-label={`Check-in vé ${ticketCode(ticket.ticketId)}`}>
                                Check-in <Check className="ml-1 h-3.5 w-3.5" aria-hidden="true" />
                              </OcButton>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                  <ul className="divide-y divide-[var(--tbx-border)] border-t border-[var(--tbx-border)] md:hidden">
                    {items.map((ticket) => (
                      <li key={ticket.ticketId} className="space-y-3 px-4 py-4">
                        <div className="flex items-start justify-between gap-3">
                          <div className="min-w-0">
                            <p className="truncate text-[15px] font-semibold text-[var(--tbx-ink)]">{ticket.buyerName ?? 'Người mua chưa có tên'}</p>
                            {buyerContact(ticket) && <p className="truncate text-xs text-[var(--tbx-muted)]">{buyerContact(ticket)}</p>}
                          </div>
                          <span className="oc-mono shrink-0 text-lg font-semibold text-[var(--tbx-ink)]">{ticket.seatLabel?.trim() || '—'}</span>
                        </div>
                        <p className="text-xs text-[var(--tbx-muted)]">
                          <span className="oc-mono text-[var(--tbx-text-secondary)]">{ticketCode(ticket.ticketId)}</span>
                          {ticket.ticketTypeName ? ` · ${ticket.ticketTypeName}` : ''}
                        </p>
                        <div className="flex items-center justify-between gap-3">
                          <TicketState ticket={ticket} zone={zone} />
                          {canCheckIn(ticket) && (
                            <OcButton variant="primary" onClick={() => setPending(ticket)} aria-label={`Check-in vé ${ticketCode(ticket.ticketId)}`}>
                              Check-in <Check className="ml-1 h-4 w-4" aria-hidden="true" />
                            </OcButton>
                          )}
                        </div>
                      </li>
                    ))}
                  </ul>
                </>
              )}
            </section>
          )}
        </div>
      </WorkspaceState>

      <DialogPrimitive.Root open={pending !== null} onOpenChange={(open) => { if (!open && !busy) setPending(null); }}>
        <DialogPrimitive.Portal>
          <DialogPrimitive.Overlay className="fixed inset-0 z-40 bg-black/60" />
          <DialogPrimitive.Content className="oc fixed left-1/2 top-1/2 z-50 w-[calc(100%-32px)] max-w-[440px] -translate-x-1/2 -translate-y-1/2 space-y-5 rounded-2xl border border-[var(--tbx-border-strong)] bg-[var(--tbx-surface-elevated)] p-6 text-[var(--tbx-ink)] shadow-[0_24px_64px_rgba(0,0,0,0.6)] focus:outline-none">
            {pending && (
              <>
                <div className="space-y-1.5">
                  <DialogPrimitive.Title className="text-[17px] font-semibold">Check-in vé này?</DialogPrimitive.Title>
                  <DialogPrimitive.Description className="text-sm leading-relaxed text-[var(--tbx-text-secondary)]">
                    Sau khi check-in, mã QR của vé không vào cổng được nữa. Thao tác được ghi nhận dưới tên của bạn.
                  </DialogPrimitive.Description>
                </div>
                <div className="rounded-xl border border-[var(--tbx-border)] bg-[var(--tbx-bg)]">
                  <div className="flex items-center gap-3 px-4 py-3.5">
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-[15px] font-semibold">{pending.buyerName ?? 'Người mua chưa có tên'}</p>
                      {buyerContact(pending) && <p className="truncate text-xs text-[var(--tbx-muted)]">{buyerContact(pending)}</p>}
                    </div>
                    <div className="shrink-0 text-right">
                      <p className="text-xs text-[var(--tbx-muted)]">Ghế</p>
                      <p className="oc-mono text-xl font-semibold">{pending.seatLabel?.trim() || '—'}</p>
                    </div>
                  </div>
                  <p className="flex flex-wrap gap-x-3 border-t border-[var(--tbx-border)] px-4 py-2.5 text-xs text-[var(--tbx-muted)]">
                    <span className="oc-mono text-[var(--tbx-text-secondary)]">{ticketCode(pending.ticketId)}</span>
                    {[pending.ticketTypeName, selectedShow ? formatEventStart(selectedShow.startAt, zone) : null].filter(Boolean).join(' · ')}
                  </p>
                </div>
                <div className="flex justify-end gap-2">
                  <DialogPrimitive.Close asChild>
                    <OcButton disabled={busy}>Hủy</OcButton>
                  </DialogPrimitive.Close>
                  <OcButton variant="primary" disabled={busy} onClick={() => void confirm()}>
                    {busy ? 'Đang check-in…' : 'Check-in'}
                    {!busy && <Check className="ml-1 h-4 w-4" aria-hidden="true" />}
                  </OcButton>
                </div>
              </>
            )}
          </DialogPrimitive.Content>
        </DialogPrimitive.Portal>
      </DialogPrimitive.Root>
    </EventWorkspace>
  );
}
