import { useEffect, useRef, type ReactNode } from 'react';
import {
  ArrowLeft,
  X,
} from 'lucide-react';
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
}: {
  title: string;
  onClose: () => void;
  children: ReactNode;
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
      className="fixed inset-x-0 bottom-0 top-auto m-0 max-h-[90dvh] w-full max-w-none overflow-y-auto rounded-t-2xl border border-border bg-surface p-5 text-ink backdrop:bg-black/70 sm:inset-y-0 sm:left-auto sm:right-0 sm:h-dvh sm:max-h-none sm:max-w-[440px] sm:rounded-none sm:p-7"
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

export function WalletBack({ onClick }: { onClick: () => void }) {
  const { messages } = useAccountLanguage();
  return (
    <button type="button" className={walletButton + ' mb-5'} onClick={onClick}>
      <ArrowLeft className="h-4 w-4" aria-hidden="true" />
      {messages.tickets.backToTickets}
    </button>
  );
}
