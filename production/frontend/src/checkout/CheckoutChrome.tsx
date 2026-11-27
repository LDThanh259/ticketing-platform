import type { ReactNode } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Link } from 'react-router-dom';

/** Page content only; PublicLayout owns the shared site header and footer. */
export function CheckoutShell({ children }: { children: ReactNode }) {
  return (
    <main id="checkout" className="mx-auto w-full max-w-page px-4 py-6 sm:py-8">
      {children}
      <div className="mt-10 border-t border-border">
        <div className="flex flex-wrap items-center justify-between gap-3 py-5 text-xs text-muted">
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
      </div>
    </main>
  );
}
