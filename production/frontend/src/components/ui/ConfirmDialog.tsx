import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import './confirm-dialog.css';

export type ConfirmOptions = {
  title: string;
  description: string;
  confirmLabel?: string;
  cancelLabel?: string;
  tone?: 'default' | 'danger';
};

type ConfirmRequest = ConfirmOptions & {
  workspace: boolean;
  resolve: (confirmed: boolean) => void;
};
type Confirm = (options: ConfirmOptions) => Promise<boolean>;

const ConfirmContext = createContext<Confirm>(() => Promise.resolve(false));

export function useConfirm() {
  return useContext(ConfirmContext);
}

export function ConfirmProvider({ children }: { children: ReactNode }) {
  const [pending, setPending] = useState<ConfirmRequest | null>(null);
  const active = useRef<ConfirmRequest | null>(null);
  const queued = useRef<ConfirmRequest[]>([]);
  const dialog = useRef<HTMLDialogElement>(null);

  const confirm = useCallback<Confirm>(
    (options) =>
      new Promise((resolve) => {
        const request = {
          ...options,
          resolve,
          workspace: !!document.querySelector('.admin-layout.admin-theme-workspace'),
        };
        if (active.current) queued.current.push(request);
        else {
          active.current = request;
          setPending(request);
        }
      }),
    []
  );

  const settle = useCallback((confirmed: boolean) => {
    const current = active.current;
    if (!current) return;
    current.resolve(confirmed);
    const next = queued.current.shift() ?? null;
    active.current = next;
    setPending(next);
  }, []);

  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    if (pending && !element.open) element.showModal();
    else if (!pending && element.open) element.close();
  }, [pending]);

  useEffect(
    () => () => {
      active.current?.resolve(false);
      active.current = null;
      queued.current.splice(0).forEach((request) => request.resolve(false));
    },
    []
  );

  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      <dialog
        ref={dialog}
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="confirm-dialog-title"
        aria-describedby="confirm-dialog-description"
        onCancel={(event) => {
          event.preventDefault();
          settle(false);
        }}
        onClick={(event) => {
          if (event.target === event.currentTarget) settle(false);
        }}
        className={`${pending?.workspace ? 'workspace-confirm-dialog ' : ''}m-auto w-11/12 max-w-md rounded-2xl border border-border bg-surface p-0 text-ink shadow-2xl backdrop:bg-black/70 backdrop:backdrop-blur-sm`}
      >
        {pending && (
          <div className="p-5 sm:p-6">
            <p className="text-xs font-bold uppercase tracking-wider text-accent">
              Xác nhận thao tác
            </p>
            <h2 id="confirm-dialog-title" className="mt-2 text-lg font-bold">
              {pending.title}
            </h2>
            <p id="confirm-dialog-description" className="mt-2 text-sm leading-6 text-muted">
              {pending.description}
            </p>
            <div className="mt-6 flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
              <button
                type="button"
                autoFocus
                onClick={() => settle(false)}
                className="min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:bg-base focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
              >
                {pending.cancelLabel ?? 'Quay lại'}
              </button>
              <button
                type="button"
                onClick={() => settle(true)}
                className={
                  pending.tone === 'danger'
                    ? 'min-h-11 rounded-lg bg-red-500 px-4 py-2 text-sm font-bold text-white hover:bg-red-400 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-red-400'
                    : 'min-h-11 rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black hover:brightness-110 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent'
                }
              >
                {pending.confirmLabel ?? 'Xác nhận'}
              </button>
            </div>
          </div>
        )}
      </dialog>
    </ConfirmContext.Provider>
  );
}
