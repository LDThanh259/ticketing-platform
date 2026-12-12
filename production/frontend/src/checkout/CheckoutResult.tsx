import { Link } from 'react-router-dom';
import { ArrowRight, CircleAlert, RefreshCw, Ticket } from 'lucide-react';

export function CheckoutResult({
  title,
  description,
  notice,
  orderId,
  primaryLabel = 'Mở ví vé',
  primaryHref = '/account/tickets',
  onRetry,
}: {
  title: string;
  description: string;
  notice?: string;
  orderId?: string;
  primaryLabel?: string;
  primaryHref?: string;
  onRetry?: () => void;
}) {
  return (
    <main className="checkout-page mx-auto grid w-full max-w-page items-start gap-6 px-4 py-10 text-ink lg:grid-cols-[minmax(0,1fr)_336px]">
      <section className="space-y-5 rounded-xl border border-[var(--checkout-line)] bg-[var(--checkout-panel)] p-5 sm:p-8">
        <span className="grid h-14 w-14 place-items-center rounded-full bg-amber-400/10 text-amber-300">
          <CircleAlert className="h-7 w-7" aria-hidden="true" />
        </span>
        <h1 className="text-[25px] font-bold sm:text-3xl">{title}</h1>
        <p className="text-[15px] leading-relaxed text-muted">{description}</p>
        {notice && (
          <p className="rounded-lg bg-amber-400/10 p-3.5 text-sm leading-6 text-amber-200">
            {notice}
          </p>
        )}
        {orderId && (
          <div className="rounded-lg bg-[var(--checkout-inset)] p-4">
            <p className="text-[11px] text-muted">MÃ ĐƠN HÀNG</p>
            <p className="mt-1 break-all text-sm font-semibold">{orderId}</p>
          </div>
        )}
        {onRetry ? (
          <button
            type="button"
            onClick={onRetry}
            className="inline-flex min-h-[52px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-black"
          >
            <RefreshCw className="h-5 w-5" aria-hidden="true" />
            Thử lại
          </button>
        ) : (
          <Link
            to={primaryHref}
            className="inline-flex min-h-[52px] w-full items-center justify-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-black"
          >
            <Ticket className="h-5 w-5" aria-hidden="true" />
            {primaryLabel}
          </Link>
        )}
        <Link
          to="/catalog"
          className="inline-flex min-h-[52px] w-full items-center justify-center gap-2 rounded-lg border border-[var(--checkout-control)] px-4 text-sm font-semibold"
        >
          <ArrowRight className="h-5 w-5" aria-hidden="true" />
          Khám phá sự kiện
        </Link>
      </section>
      <aside className="space-y-4 py-6">
        <h2 className="text-lg font-semibold">Bạn cần hỗ trợ?</h2>
        <p className="text-sm leading-6 text-muted">
          Liên hệ ban tổ chức và cung cấp mã đơn hàng hoặc thông tin giao dịch để được kiểm tra.
        </p>
        <p className="border-t border-[var(--checkout-line)] pt-4 text-[13px] text-muted">
          Bạn có thể mở ví vé để kiểm tra các đơn đã đặt.
        </p>
      </aside>
    </main>
  );
}
