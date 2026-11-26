import type { ReactNode } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Link } from 'react-router-dom';

export function CheckoutShell({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-dvh flex-col bg-bg font-sans text-ink">
      <header className="border-b border-border">
        <div className="mx-auto flex min-h-[72px] max-w-[1312px] items-center justify-between gap-4 px-5 sm:px-8">
          <div className="flex items-center gap-5">
            <Link
              to="/"
              className="text-2xl font-extrabold tracking-tight focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
            >
              ticketbox
            </Link>
            <span className="hidden border-l border-border pl-5 text-xs text-muted sm:block">
              Đặt vé trực tuyến
            </span>
          </div>
          <Link
            to="/account/tickets"
            className="inline-flex min-h-11 items-center gap-2 text-xs font-semibold text-muted hover:text-ink"
          >
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            Vé của tôi
          </Link>
        </div>
      </header>
      <main
        id="checkout"
        className="mx-auto w-full max-w-[1184px] flex-1 px-5 py-6 sm:px-8 sm:py-8"
      >
        {children}
      </main>
      <footer className="mt-10 border-t border-border">
        <div className="mx-auto flex max-w-[1184px] flex-wrap items-center justify-between gap-3 px-5 py-5 text-[11px] text-muted sm:px-8">
          <span className="flex items-center gap-2">
            <ShieldCheck className="h-3.5 w-3.5" aria-hidden="true" />
            Kết nối bảo mật · Thông tin được bảo vệ
          </span>
          <Link
            to="/terms"
            className="inline-flex min-h-11 items-center underline-offset-4 hover:underline"
          >
            Điều khoản mua vé
          </Link>
        </div>
      </footer>
    </div>
  );
}
