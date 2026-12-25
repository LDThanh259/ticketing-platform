import { forwardRef, useEffect, useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, ReactNode, SelectHTMLAttributes, InputHTMLAttributes } from 'react';
import { ChevronDown, MoreVertical, Search } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../components/arc/button/button';
import type { ButtonProps } from '../components/arc/button/button';
import { Badge } from '../components/arc/badge/badge';
import type { BadgeTone } from '../components/arc/badge/badge';

/**
 * Organizer Center V2 primitives (design/ticketing.pen → "Organizer V2 / Thư viện thành phần").
 * They wrap Arc components so the organizer screens share one look with admin, mapped to
 * the --tbx-* palette by `organizer.css`.
 */

/** Arc button. `primary` is the brand accent; keep one per screen. */
export const OcButton = forwardRef<HTMLButtonElement, ButtonProps>(function OcButton({ variant = 'secondary', className, ...props }, ref) {
  return <Button ref={ref} variant={variant} className={[variant === 'primary' ? 'oc-primary' : '', className].filter(Boolean).join(' ')} {...props} />;
});

/** Status as a dot plus a label on a neutral surface, so state never relies on colour alone. */
export function StatusBadge({ tone, children }: { tone: BadgeTone; children: ReactNode }) {
  return <Badge tone={tone} dot className="oc-status">{children}</Badge>;
}

export function PageHeader({ title, description, actions }: { title: ReactNode; description?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div className="min-w-0">
        <h1 className="text-[28px] font-bold leading-tight text-[var(--tbx-ink)]">{title}</h1>
        {description && <p className="mt-1 text-sm text-[var(--tbx-muted)]">{description}</p>}
      </div>
      {actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}

export function Panel({ title, description, actions, children, className = '' }: { title?: ReactNode; description?: ReactNode; actions?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`oc-panel ${className}`}>
      {(title || actions) && (
        <div className="flex flex-wrap items-start justify-between gap-3 px-5 pt-5">
          <div className="min-w-0">
            {title && <h2 className="text-base font-medium text-[var(--tbx-ink)]">{title}</h2>}
            {description && <p className="mt-1 text-xs text-[var(--tbx-muted)]">{description}</p>}
          </div>
          {actions}
        </div>
      )}
      <div className="p-5">{children}</div>
    </section>
  );
}

/** A number with its label and a note that says what it compares to. No icons, no sparklines. */
export function MetricTile({ label, value, hint, progress }: { label: string; value: ReactNode; hint?: ReactNode; progress?: number }) {
  return (
    <div className="oc-panel flex h-full flex-col gap-1 p-5">
      <p className="text-[13px] text-[var(--tbx-muted)]">{label}</p>
      <p className="oc-mono text-[28px] font-bold leading-tight text-[var(--tbx-ink)]">{value}</p>
      {hint && <p className="text-xs text-[var(--tbx-muted)]">{hint}</p>}
      {progress !== undefined && (
        <div className="mt-2 h-1 overflow-hidden rounded-full bg-[var(--tbx-surface-muted)]" role="presentation">
          <div className="h-full rounded-full bg-[var(--tbx-accent)]" style={{ width: `${Math.max(0, Math.min(100, progress))}%` }} />
        </div>
      )}
    </div>
  );
}

export interface TabItem { key: string; label: string; count?: number; to?: string; onSelect?: () => void }

/** Underline tabs with counts. Links when `to` is set (workspace sections), buttons otherwise (filters). */
export function UnderlineTabs({ items, active, label }: { items: TabItem[]; active: string; label: string }) {
  return (
    <nav aria-label={label} className="flex min-w-0 gap-1 overflow-x-auto border-b border-[var(--tbx-border)]">
      {items.map((item) => {
        const selected = item.key === active;
        const className = `relative inline-flex h-11 shrink-0 items-center gap-2 px-3 text-sm transition-colors ${selected ? 'text-[var(--tbx-ink)] after:absolute after:inset-x-2 after:bottom-0 after:h-0.5 after:rounded-full after:bg-[var(--tbx-accent)]' : 'text-[var(--tbx-muted)] hover:text-[var(--tbx-ink)]'}`;
        const body = (
          <>
            {item.label}
            {item.count !== undefined && <span className="oc-mono text-xs text-[var(--tbx-muted)]">{item.count.toLocaleString('vi-VN')}</span>}
          </>
        );
        return item.to
          ? <Link key={item.key} to={item.to} aria-current={selected ? 'page' : undefined} className={className}>{body}</Link>
          : <button key={item.key} type="button" aria-pressed={selected} onClick={item.onSelect} className={className}>{body}</button>;
      })}
    </nav>
  );
}

/** Search field; `/` focuses it from anywhere on the page. */
export function SearchField({ label, className = '', ...props }: InputHTMLAttributes<HTMLInputElement> & { label: string }) {
  const ref = useRef<HTMLInputElement>(null);
  const id = useId();
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const target = event.target as HTMLElement | null;
      if (event.key !== '/' || event.metaKey || event.ctrlKey || target?.closest('input, textarea, select, [contenteditable="true"]')) return;
      event.preventDefault();
      ref.current?.focus();
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);
  return (
    <div className={`relative ${className}`}>
      <label htmlFor={props.id ?? id} className="sr-only">{label}</label>
      <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-[var(--tbx-muted)]" aria-hidden="true" />
      <input ref={ref} id={props.id ?? id} type="search" {...props} className="h-10 w-full rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] pl-9 pr-10 text-sm text-[var(--tbx-ink)] outline-none transition-colors placeholder:text-[var(--tbx-muted)] focus:border-[var(--tbx-border-strong)]" />
      <span className="oc-kbd pointer-events-none absolute right-2.5 top-1/2 -translate-y-1/2" aria-hidden="true">/</span>
    </div>
  );
}

/** Native select with an inline prefix label ("Thời gian: Mọi thời điểm"). */
export function PrefixSelect({ prefix, children, className = '', ...props }: SelectHTMLAttributes<HTMLSelectElement> & { prefix: string }) {
  return (
    <label className={`relative inline-flex h-10 max-w-full items-center gap-1.5 rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] pl-3 pr-8 text-sm ${className}`}>
      <span className="shrink-0 text-[var(--tbx-muted)]">{prefix}:</span>
      <select {...props} aria-label={props['aria-label'] ?? prefix} className="min-w-0 max-w-[14rem] truncate appearance-none bg-transparent text-[var(--tbx-ink)] outline-none [&>option]:bg-[var(--tbx-surface)]">
        {children}
      </select>
      <ChevronDown className="pointer-events-none absolute right-2.5 h-4 w-4 text-[var(--tbx-muted)]" aria-hidden="true" />
    </label>
  );
}

export interface RowMenuItem { key: string; label: string; icon?: ReactNode; danger?: boolean; disabled?: boolean; onSelect: () => void }

/** Row action menu: button with aria-haspopup, arrow keys move, Escape returns focus. */
export function RowMenu({ label, items }: { label: string; items: RowMenuItem[] }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const first = menu.current?.querySelector<HTMLButtonElement>('[role="menuitem"]:not(:disabled)');
    first?.focus();
    const onPointer = (event: PointerEvent) => {
      if (!menu.current?.contains(event.target as Node) && !button.current?.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener('pointerdown', onPointer);
    return () => document.removeEventListener('pointerdown', onPointer);
  }, [open]);
  const onKeyDown = (event: ReactKeyboardEvent) => {
    const nodes = [...(menu.current?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not(:disabled)') ?? [])];
    const index = nodes.indexOf(document.activeElement as HTMLButtonElement);
    if (event.key === 'Escape') { setOpen(false); button.current?.focus(); }
    if (event.key === 'ArrowDown') { event.preventDefault(); nodes[(index + 1) % nodes.length]?.focus(); }
    if (event.key === 'ArrowUp') { event.preventDefault(); nodes[(index - 1 + nodes.length) % nodes.length]?.focus(); }
    if (event.key === 'Tab') setOpen(false);
  };
  if (items.length === 0) return null;
  return (
    <div className="relative inline-block">
      <button ref={button} type="button" aria-label={label} aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen((value) => !value)} className="grid h-8 w-8 place-items-center rounded-lg text-[var(--tbx-text-secondary)] transition-colors hover:bg-[var(--tbx-surface-elevated)] aria-expanded:bg-[var(--tbx-surface-elevated)]">
        <MoreVertical className="h-4 w-4" aria-hidden="true" />
      </button>
      {open && (
        <div ref={menu} role="menu" aria-label={label} onKeyDown={onKeyDown} className="absolute right-0 top-10 z-30 w-56 rounded-xl border border-[var(--tbx-border-strong)] bg-[var(--tbx-surface-elevated)] p-1 shadow-[0_8px_24px_rgba(0,0,0,0.4)]">
          {items.map((item, index) => (
            <div key={item.key}>
              {item.danger && index > 0 && <div className="my-1 h-px bg-[var(--tbx-border)]" role="separator" />}
              <button type="button" role="menuitem" disabled={item.disabled} onClick={() => { setOpen(false); item.onSelect(); }} className={`flex h-9 w-full items-center gap-2.5 rounded-lg px-2.5 text-left text-sm transition-colors hover:bg-[var(--tbx-surface-muted)] focus:bg-[var(--tbx-surface-muted)] focus:outline-none disabled:opacity-50 ${item.danger ? 'text-[var(--tbx-danger)]' : 'text-[var(--tbx-ink)]'}`}>
                {item.icon && <span className="grid h-4 w-4 place-items-center text-current opacity-80" aria-hidden="true">{item.icon}</span>}
                {item.label}
              </button>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

/** Loading, error and empty states shared by every organizer screen. */
export function StateBlock({ kind, title, hint, action }: { kind: 'loading' | 'error' | 'empty'; title: string; hint?: string; action?: ReactNode }) {
  return (
    <div role={kind === 'error' ? 'alert' : undefined} aria-busy={kind === 'loading' || undefined} aria-live={kind === 'loading' ? 'polite' : undefined} className={`rounded-[14px] border px-6 py-10 text-center ${kind === 'error' ? 'border-[color-mix(in_oklab,var(--tbx-danger)_30%,transparent)] bg-[var(--tbx-danger-soft)]' : 'border-[var(--tbx-border)] bg-[var(--tbx-surface)]'}`}>
      <p className={`text-sm font-medium ${kind === 'error' ? 'text-[var(--tbx-danger)]' : 'text-[var(--tbx-ink)]'}`}>{title}</p>
      {hint && <p className="mt-1 text-xs text-[var(--tbx-muted)]">{hint}</p>}
      {action && <div className="mt-4 flex justify-center">{action}</div>}
    </div>
  );
}
