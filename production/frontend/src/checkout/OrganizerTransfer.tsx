import { useEffect, useState } from 'react';
import { Check, Copy, Landmark } from 'lucide-react';
import { ApiError } from '../shared/apiTypes';
import { bookingApi, type OrderTransferInstructions } from '../shared/bookingApi';
import { formatMinor } from '../shared/money';

type Phase =
  | { kind: 'loading' }
  | { kind: 'ready'; value: OrderTransferInstructions }
  | { kind: 'error'; message: string };

/**
 * Hướng dẫn chuyển khoản cho "Thanh toán với ban tổ chức": tài khoản nhận, số tiền và nội dung
 * chuyển khoản (mã đơn) kèm nút sao chép, cùng hạn giữ chỗ. Số tài khoản chỉ đọc qua endpoint
 * owner-scoped, không có trong dữ liệu công khai của sự kiện.
 */
export function OrganizerTransfer({ orderId, deadline }: { orderId: string; deadline: string }) {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const [copied, setCopied] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setPhase({ kind: 'loading' });
    bookingApi
      .getTransferInstructions(orderId, controller.signal)
      .then((value) => {
        if (!controller.signal.aborted) setPhase({ kind: 'ready', value });
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        setPhase({
          kind: 'error',
          message:
            error instanceof ApiError && error.status === 409
              ? 'Đơn không còn chờ thanh toán nên không còn thông tin chuyển khoản.'
              : 'Chưa tải được thông tin chuyển khoản. Vui lòng thử lại.',
        });
      });
    return () => controller.abort();
  }, [orderId, attempt]);

  const copy = async (key: string, value: string) => {
    try {
      await navigator.clipboard.writeText(value);
      setCopied(key);
      window.setTimeout(() => setCopied((current) => (current === key ? null : current)), 1800);
    } catch {
      setCopied(null);
    }
  };

  return (
    <section aria-labelledby="organizer-transfer-title" className="mt-6 space-y-4">
      <h3 id="organizer-transfer-title" className="flex items-center gap-2.5 text-base font-bold text-ink">
        <Landmark className="h-[18px] w-[18px] text-accent" aria-hidden="true" />
        Chuyển khoản cho ban tổ chức
      </h3>
      {phase.kind === 'loading' && (
        <p role="status" className="text-sm text-muted">
          Đang tải thông tin chuyển khoản…
        </p>
      )}
      {phase.kind === 'error' && (
        <div role="alert" className="flex flex-wrap items-center gap-3 border-l-2 border-red-400 py-1 pl-3 text-sm text-red-300">
          <span>{phase.message}</span>
          <button
            type="button"
            onClick={() => setAttempt((value) => value + 1)}
            className="min-h-10 font-semibold underline underline-offset-2"
          >
            Thử lại
          </button>
        </div>
      )}
      {phase.kind === 'ready' && (
        <>
          <p className="text-sm leading-6 text-[var(--checkout-supporting)]">
            {phase.value.available
              ? `Chuyển đúng số tiền và nội dung bên dưới trước ${deadline}. Quá hạn, đơn tự hủy và ban tổ chức không xác nhận được.`
              : `Ban tổ chức chưa khai báo tài khoản nhận tiền trên hệ thống. Hãy liên hệ ban tổ chức để thanh toán trước ${deadline}, ghi rõ nội dung bên dưới.`}
          </p>
          <dl className="divide-y divide-[var(--checkout-line)] border-y border-[var(--checkout-line)] text-sm">
            {phase.value.available && (
              <>
                <TransferRow
                  label="Ngân hàng"
                  value={[phase.value.bankName, phase.value.bankBranch].filter(Boolean).join(' · ') || 'Chưa có tên ngân hàng'}
                />
                <TransferRow
                  label="Số tài khoản"
                  value={phase.value.accountNumber ?? ''}
                  mono
                  copied={copied === 'account'}
                  onCopy={() => void copy('account', phase.value.accountNumber ?? '')}
                />
                {phase.value.accountHolder && <TransferRow label="Chủ tài khoản" value={phase.value.accountHolder} />}
              </>
            )}
            <TransferRow
              label="Số tiền"
              value={formatMinor(phase.value.amountMinor, phase.value.currency)}
              strong
              copied={copied === 'amount'}
              onCopy={() => void copy('amount', formatMinor(phase.value.amountMinor, phase.value.currency))}
            />
            <TransferRow
              label="Nội dung"
              value={phase.value.reference}
              mono
              strong
              copied={copied === 'reference'}
              onCopy={() => void copy('reference', phase.value.reference)}
            />
          </dl>
          <p className="border-l-2 border-amber-400 py-0.5 pl-3 text-[13px] leading-5 text-amber-200">
            Ghi đúng nội dung {phase.value.reference} để ban tổ chức đối chiếu. Không chuyển cho tài khoản nào khác
            ngoài thông tin trên trang này.
          </p>
        </>
      )}
    </section>
  );
}

function TransferRow({
  label,
  value,
  mono = false,
  strong = false,
  copied = false,
  onCopy,
}: {
  label: string;
  value: string;
  mono?: boolean;
  strong?: boolean;
  copied?: boolean;
  onCopy?: () => void;
}) {
  return (
    <div className="flex min-h-[52px] items-center gap-4 py-2.5">
      <dt className="w-28 shrink-0 text-muted sm:w-36">{label}</dt>
      <dd className={`min-w-0 flex-1 break-words text-ink ${mono ? 'font-mono' : ''} ${strong ? 'font-bold' : 'font-medium'}`}>
        {value}
      </dd>
      {onCopy && (
        <button
          type="button"
          onClick={onCopy}
          aria-label={copied ? `Đã sao chép ${label.toLowerCase()}` : `Sao chép ${label.toLowerCase()}`}
          className="inline-flex min-h-10 shrink-0 items-center gap-1.5 rounded-lg border border-[var(--checkout-control)] px-3 text-[13px] text-[var(--checkout-supporting)] hover:text-ink"
        >
          {copied ? <Check className="h-3.5 w-3.5" aria-hidden="true" /> : <Copy className="h-3.5 w-3.5" aria-hidden="true" />}
          {copied ? 'Đã chép' : 'Sao chép'}
        </button>
      )}
    </div>
  );
}
