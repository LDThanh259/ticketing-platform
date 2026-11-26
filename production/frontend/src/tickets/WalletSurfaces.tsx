import { useEffect, useRef, type ReactNode } from 'react';
import {
  Armchair,
  ArrowLeft,
  CalendarDays,
  ChevronLeft,
  ChevronRight,
  MapPin,
  QrCode,
  X,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { useAccountLanguage } from '../auth/AccountSettingsContext';
import type { TicketView } from '../shared/ticketApi';

export const walletButton =
  'inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink transition-colors hover:bg-surface-elevated focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:cursor-not-allowed disabled:opacity-40';
export const walletPrimary =
  'inline-flex min-h-12 items-center justify-center gap-2 rounded-lg bg-accent px-4 py-3 text-sm font-bold text-[var(--tbx-on-accent)] transition-[filter] hover:brightness-95 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-bg disabled:cursor-not-allowed disabled:opacity-40';

export function WalletDialog({
  title,
  onClose,
  children,
  presentation = false,
}: {
  title: string;
  onClose: () => void;
  children: ReactNode;
  presentation?: boolean;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const { messages } = useAccountLanguage();
  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    element.showModal();
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      previous?.focus();
    };
  }, []);
  return (
    <dialog
      ref={ref}
      aria-label={title}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClick={(event) => {
        if (event.target === ref.current) onClose();
      }}
      className={
        presentation
          ? 'fixed inset-0 m-0 h-dvh max-h-none w-full max-w-none overflow-y-auto border-0 bg-bg p-4 text-ink backdrop:bg-black/70 sm:m-auto sm:h-auto sm:max-h-[94dvh] sm:max-w-[520px] sm:rounded-2xl sm:border sm:border-border sm:p-6'
          : 'fixed inset-x-0 bottom-0 top-auto m-0 max-h-[90dvh] w-full max-w-none overflow-y-auto rounded-t-2xl border border-border bg-surface p-5 text-ink backdrop:bg-black/70 sm:inset-y-0 sm:left-auto sm:right-0 sm:h-dvh sm:max-h-none sm:max-w-[440px] sm:rounded-none sm:p-7'
      }
    >
      <header className="mb-6 flex items-center justify-between gap-3">
        <h2 className="text-lg font-bold">{title}</h2>
        <button
          type="button"
          className={walletButton + ' w-11 shrink-0 px-0'}
          onClick={onClose}
          aria-label={messages.common.close}
        >
          <X className="h-5 w-5" aria-hidden="true" />
        </button>
      </header>
      {children}
    </dialog>
  );
}

export function TicketStatus({ ticket }: { ticket: TicketView }) {
  const { messages } = useAccountLanguage();
  return (
    <span
      className={`inline-flex shrink-0 items-center gap-1.5 rounded px-2 py-1 text-xs font-semibold ${ticket.status === 'Issued' ? 'bg-[var(--tbx-paper-soft)] text-[var(--tbx-paper-ink)]' : 'bg-red-50 text-red-800'}`}
    >
      <span
        aria-hidden="true"
        className={`h-1.5 w-1.5 rounded-full ${ticket.status === 'Issued' ? 'bg-accent-700' : 'bg-red-600'}`}
      />
      {ticket.status === 'Issued' ? messages.tickets.issued : messages.tickets.revoked}
    </span>
  );
}

export function TicketPass({
  ticket,
  tickets,
  onSelect,
  search,
  presentation,
  children,
}: {
  ticket: TicketView;
  tickets: TicketView[];
  onSelect: (ticketId: string) => void;
  search: string;
  presentation?: boolean;
  children?: ReactNode;
}) {
  const { locale, messages } = useAccountLanguage();
  const t = messages.tickets;
  const index = Math.max(
    0,
    tickets.findIndex((item) => item.ticketId === ticket.ticketId)
  );
  const path = `/account/tickets/${encodeURIComponent(ticket.ticketId)}`;
  const query = search ? `?${search}` : '';
  return (
    <article
      aria-label={t.selectedEvent}
      className={`min-w-0 overflow-hidden rounded-2xl bg-[var(--tbx-paper)] p-5 text-[var(--tbx-paper-ink)] ${presentation ? '' : 'sm:p-8'}`}
    >
      <div className="mb-4 flex items-center justify-between gap-3">
        <span className="text-[10px] font-semibold tracking-[0.16em] text-[var(--tbx-paper-muted)]">
          {t.electronicTicket}
        </span>
        <TicketStatus ticket={ticket} />
      </div>
      <h2
        className={`max-w-xl break-words font-extrabold leading-tight tracking-tight ${presentation ? 'text-xl' : 'text-2xl sm:text-[30px]'}`}
      >
        {ticket.eventName || t.unknownEvent}
      </h2>
      <dl
        className={`grid border-b border-dashed border-[var(--tbx-paper-border)] ${presentation ? 'mt-3 gap-2 pb-4 text-xs' : 'mt-5 gap-5 pb-6 text-sm sm:grid-cols-2'}`}
      >
        <div>
          <dt
            className={
              presentation
                ? 'sr-only'
                : 'mb-1.5 flex items-center gap-1.5 text-xs text-[var(--tbx-paper-muted)]'
            }
          >
            <CalendarDays className="h-3.5 w-3.5" aria-hidden="true" />
            {t.showDate}
          </dt>
          <dd>
            {ticket.showStartAt ? walletDateTime(ticket.showStartAt, locale) : t.dateUnavailable}
          </dd>
        </div>
        <div>
          <dt
            className={
              presentation
                ? 'sr-only'
                : 'mb-1.5 flex items-center gap-1.5 text-xs text-[var(--tbx-paper-muted)]'
            }
          >
            <MapPin className="h-3.5 w-3.5" aria-hidden="true" />
            {t.venue}
          </dt>
          <dd className="break-words">{ticket.venueName || t.venueUnavailable}</dd>
        </div>
      </dl>
      {presentation ? (
        <nav aria-label={t.selectTicket} className="my-4 flex items-center justify-between gap-3">
          <button
            type="button"
            aria-label={t.previousTicket}
            disabled={index === 0}
            onClick={() => onSelect(tickets[index - 1].ticketId)}
            className="flex h-11 w-11 items-center justify-center rounded-lg bg-[var(--tbx-paper-soft)] disabled:opacity-30 focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent-700"
          >
            <ChevronLeft aria-hidden="true" />
          </button>
          <span className="text-sm font-bold" aria-live="polite">
            {t.ticketPosition(index + 1, tickets.length)}
          </span>
          <button
            type="button"
            aria-label={t.nextTicket}
            disabled={index === tickets.length - 1}
            onClick={() => onSelect(tickets[index + 1].ticketId)}
            className={walletPrimary + ' w-11 px-0'}
          >
            <ChevronRight aria-hidden="true" />
          </button>
        </nav>
      ) : (
        <nav aria-label={t.selectTicket} className="my-5 flex flex-wrap gap-2">
          {tickets.map((item) => (
            <button
              key={item.ticketId}
              type="button"
              aria-pressed={item.ticketId === ticket.ticketId}
              onClick={() => onSelect(item.ticketId)}
              className={`min-h-11 rounded-lg border px-4 py-2 text-sm font-bold focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent-700 ${item.ticketId === ticket.ticketId ? 'border-[var(--tbx-paper-ink)] bg-[var(--tbx-paper-ink)] text-[var(--tbx-paper)]' : 'border-[var(--tbx-paper-border)] text-[var(--tbx-paper-ink)]'}`}
            >
              {t.ticketNumber(item.ordinal)}
            </button>
          ))}
        </nav>
      )}
      {children}
      <dl
        className={
          presentation
            ? 'my-4 grid gap-2 text-center text-xs'
            : 'my-5 grid gap-4 text-sm sm:grid-cols-2'
        }
      >
        <div className="min-w-0">
          <dt
            className={
              presentation
                ? 'sr-only'
                : 'mb-1 text-[10px] font-semibold uppercase tracking-wider text-[var(--tbx-paper-muted)]'
            }
          >
            {t.ticketId}
          </dt>
          <dd className="break-all font-mono text-xs">{ticket.ticketId}</dd>
        </div>
        <div>
          <dt
            className={
              presentation
                ? 'sr-only'
                : 'mb-1 flex items-center gap-1.5 text-[10px] font-semibold uppercase tracking-wider text-[var(--tbx-paper-muted)]'
            }
          >
            <Armchair className="h-3 w-3" aria-hidden="true" />
            {t.seat}
          </dt>
          <dd>{ticket.seatLabel || t.seatUnavailable}</dd>
        </div>
      </dl>
      {!presentation &&
        (ticket.status === 'Issued' ? (
          <Link to={`${path}/qr${query}`} className={walletPrimary + ' w-full'}>
            <QrCode className="h-5 w-5" aria-hidden="true" />
            {t.presentTicket}
          </Link>
        ) : (
          <p role="status" className="rounded-lg bg-red-50 p-4 text-sm leading-6 text-red-800">
            {t.revokedNote}
          </p>
        ))}
      {presentation ? (
        <p className="mx-auto mt-4 max-w-xs text-center text-xs leading-5 text-[var(--tbx-paper-muted)]">
          {t.qrInstruction}
        </p>
      ) : (
        <Link
          to={`${path}${query}`}
          aria-label={`${t.details}: ${t.ticketNumber(ticket.ordinal)}`}
          className="mt-3 flex min-h-11 items-center justify-center gap-2 rounded-lg text-sm font-semibold text-[var(--tbx-paper-muted)] hover:bg-[var(--tbx-paper-soft)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent-700"
        >
          {t.details}
          <ChevronRight className="h-4 w-4" aria-hidden="true" />
        </Link>
      )}
    </article>
  );
}

export function WalletBack({ onClick }: { onClick: () => void }) {
  const { messages } = useAccountLanguage();
  return (
    <button type="button" className={walletButton + ' mb-5'} onClick={onClick}>
      <ArrowLeft className="h-4 w-4" aria-hidden="true" />
      {messages.tickets.backToTickets}
    </button>
  );
}

export function walletDateTime(value: string, locale: 'vi' | 'en') {
  const date = new Date(value);
  if (!Number.isFinite(date.getTime())) return '—';
  const language = locale === 'en' ? 'en-US' : 'vi-VN';
  return `${new Intl.DateTimeFormat(language, { dateStyle: 'medium' }).format(date)} · ${new Intl.DateTimeFormat(language, { hour: '2-digit', minute: '2-digit' }).format(date)}`;
}
