import { useId, useLayoutEffect, useRef, type ReactNode, type RefObject } from 'react';
import { X } from 'lucide-react';

// LƯU Ý: KHÔNG re-export `./arc` tại đây. Barrel này được mọi trang admin
// import (qua Modal/PageHeader...), nên một re-export tĩnh sẽ kéo toàn bộ
// `motion/react` + Radix vào bundle của mọi trang và làm nặng/hỏng test.
// Trang cần primitive Arc thì import thẳng: `import { AdminButton } from '../ui/arc'`.

/**
 * Tầng giao diện dùng chung của /admin.
 *
 * Trước đây mỗi trang tự dựng lại: 4 kiểu page-header (h1/h2 lẫn lộn),
 * 5 kiểu badge trạng thái, 4 kiểu phân trang, 5 backdrop modal tự viết,
 * 3 bản copy của cùng một bộ class field/button. File này là nguồn duy nhất
 * cho các mẫu đó; trang chỉ còn việc truyền dữ liệu.
 *
 * Quy ước: mọi class ở đây đều nằm trong phạm vi `.admin-theme-tbx`
 * (xem admin/ui/ui.css) nên không rò ra ngoài admin.
 */

/* ------------------------------------------------------------------ */
/* PageHeader — luôn là <h1>, lấy tiêu đề từ route để không lệch rail  */
/* ------------------------------------------------------------------ */

export function PageHeader({
  eyebrow,
  title,
  description,
  actions,
}: {
  eyebrow?: ReactNode;
  title: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
}) {
  return (
    <header className="t-page-head">
      <div className="t-page-head-main">
        {eyebrow ? <p className="t-page-eyebrow">{eyebrow}</p> : null}
        <h1 className="t-page-title">{title}</h1>
        {description ? <p className="t-page-desc">{description}</p> : null}
      </div>
      {actions ? <div className="t-page-actions">{actions}</div> : null}
    </header>
  );
}

/* ------------------------------------------------------------------ */
/* Trạng thái dữ liệu — loading / empty / error dùng chung một chỗ     */
/* ------------------------------------------------------------------ */

export type DataStateTone = 'loading' | 'empty' | 'error';

export function DataState({
  tone,
  title,
  description,
  icon,
  action,
}: {
  tone: DataStateTone;
  /** Tiêu đề mặc định theo tone; truyền vào để ghi đè. */
  title?: ReactNode;
  description?: ReactNode;
  icon?: ReactNode;
  action?: ReactNode;
}) {
  const fallbackTitle =
    tone === 'loading'
      ? 'Đang tải…'
      : tone === 'error'
        ? 'Không tải được dữ liệu'
        : 'Chưa có dữ liệu';
  return (
    <div
      className="t-ds"
      data-tone={tone}
      role={tone === 'error' ? 'alert' : 'status'}
      aria-live="polite"
    >
      {icon ? (
        <span className="t-ds-icon" aria-hidden="true">
          {icon}
        </span>
      ) : null}
      <p className="t-ds-t">{title ?? fallbackTitle}</p>
      {description ? <p className="t-ds-d">{description}</p> : null}
      {action ? <div className="t-ds-a">{action}</div> : null}
    </div>
  );
}

/**
 * Khung xương cho <tbody>. Số cột phải khớp với số <th> của bảng;
 * nếu không, cột sẽ lệch khi tải xong.
 */
export function TableSkeleton({
  rows = 6,
  cols,
  label = 'Đang tải dữ liệu',
}: {
  rows?: number;
  cols: number;
  label?: string;
}) {
  return (
    <tr className="t-sk-row">
      <td colSpan={cols}>
        <span className="t-sr">{label}</span>
        <span className="t-sk-stack" aria-hidden="true">
          {Array.from({ length: rows }, (_, r) => (
            <span className="t-sk-line" key={r}>
              {Array.from({ length: cols }, (__, c) => (
                <span
                  className="t-sk"
                  key={c}
                  style={{ width: `${58 + ((r * 7 + c * 13) % 42)}%` }}
                />
              ))}
            </span>
          ))}
        </span>
      </td>
    </tr>
  );
}

/* ------------------------------------------------------------------ */
/* Badge trạng thái — một hình dạng, một bảng màu                      */
/* ------------------------------------------------------------------ */

export type Tone = 'neutral' | 'success' | 'warning' | 'danger' | 'info';

export function StatusBadge({
  tone = 'neutral',
  children,
  title,
}: {
  tone?: Tone;
  children: ReactNode;
  title?: string;
}) {
  return (
    <span className="t-badge" data-tone={tone} title={title}>
      {children}
    </span>
  );
}

/* ------------------------------------------------------------------ */
/* Phân trang — có cửa sổ số, không nở ra hàng trăm nút                */
/* ------------------------------------------------------------------ */

function pageWindow(page: number, pageCount: number): (number | 'gap')[] {
  const keep = new Set<number>([1, pageCount, page - 1, page, page + 1]);
  if (page <= 2) keep.add(3);
  if (page >= pageCount - 1) keep.add(pageCount - 2);
  const sorted = [...keep].filter((p) => p >= 1 && p <= pageCount).sort((a, b) => a - b);
  const out: (number | 'gap')[] = [];
  sorted.forEach((p, i) => {
    if (i > 0 && p - sorted[i - 1] > 1) out.push('gap');
    out.push(p);
  });
  return out;
}

export function Pagination({
  page,
  pageCount,
  onChange,
  summary,
  prevLabel = 'Trước',
  nextLabel = 'Sau',
}: {
  page: number;
  pageCount: number;
  onChange: (page: number) => void;
  summary?: ReactNode;
  prevLabel?: string;
  nextLabel?: string;
}) {
  if (pageCount <= 1) {
    return summary ? <p className="t-pager-summary">{summary}</p> : null;
  }
  return (
    <div className="t-pager">
      {summary ? <span className="t-pager-summary">{summary}</span> : null}
      <nav className="t-pager-nav" aria-label="Phân trang">
        <button
          type="button"
          className="t-pg"
          onClick={() => onChange(page - 1)}
          disabled={page <= 1}
          aria-label={`Trang trước (${prevLabel})`}
        >
          {prevLabel}
        </button>
        {pageWindow(page, pageCount).map((p, i) =>
          p === 'gap' ? (
            <span className="t-pg-gap" key={`gap-${i}`} aria-hidden="true">
              …
            </span>
          ) : (
            <button
              type="button"
              className="t-pg"
              key={p}
              aria-current={p === page ? 'page' : undefined}
              onClick={() => onChange(p)}
            >
              {p}
            </button>
          )
        )}
        <button
          type="button"
          className="t-pg"
          onClick={() => onChange(page + 1)}
          disabled={page >= pageCount}
          aria-label={`Trang sau (${nextLabel})`}
        >
          {nextLabel}
        </button>
      </nav>
    </div>
  );
}

/* ------------------------------------------------------------------ */
/* Modal — native dialog quản lý focus, Esc và top layer              */
/* ------------------------------------------------------------------ */

export function Modal({
  open,
  onClose,
  title,
  description,
  children,
  footer,
  size = 'md',
  initialFocus,
}: {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  description?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
  /** sm = 420px, md = 520px, form = 600px, lg = 720px, wide = 760px, xl = 920px */
  size?: 'sm' | 'md' | 'form' | 'lg' | 'wide' | 'xl';
  /** CSS selector bên trong dialog, hoặc ref. Dùng nút Hủy cho thao tác nguy hiểm. */
  initialFocus?: string | RefObject<HTMLElement>;
}) {
  const titleId = useId();
  const descId = useId();
  const panelRef = useRef<HTMLDialogElement>(null);
  const initialFocusRef = useRef(initialFocus);
  initialFocusRef.current = initialFocus;
  const pressedOutside = useRef(false);
  const ignoredCloseEvents = useRef(0);

  useLayoutEffect(() => {
    const panel = panelRef.current;
    if (!open || !panel) return;
    const target =
      typeof initialFocusRef.current === 'string'
        ? panel.querySelector<HTMLElement>(initialFocusRef.current)
        : initialFocusRef.current?.current;
    const focusTarget = target && panel.contains(target) ? target : null;
    const otherAutofocus = focusTarget
      ? [...panel.querySelectorAll<HTMLElement>('[autofocus]')].filter(
          (node) => node !== focusTarget
        )
      : [];
    const hadAutofocus = target?.hasAttribute('autofocus');
    otherAutofocus.forEach((node) => node.removeAttribute('autofocus'));
    focusTarget?.setAttribute('autofocus', '');
    panel.showModal();
    if (focusTarget && !hadAutofocus) focusTarget.removeAttribute('autofocus');
    otherAutofocus.forEach((node) => node.setAttribute('autofocus', ''));
    return () => {
      // close() lets the browser restore focus before React removes the dialog.
      if (panel.open) {
        ignoredCloseEvents.current += 1;
        panel.close();
      }
    };
  }, [open]);

  return (
    <dialog
      className="t-modal"
      data-size={size}
      {...{ closedby: 'any' }}
      aria-labelledby={titleId}
      aria-describedby={description ? descId : undefined}
      ref={panelRef}
      onCancel={(event) => {
        // Keep the controlled API: onClose may first ask to discard a draft.
        event.preventDefault();
        event.stopPropagation();
        onClose();
      }}
      onClose={(event) => {
        event.stopPropagation();
        if (ignoredCloseEvents.current > 0) {
          ignoredCloseEvents.current -= 1;
          return;
        }
        if (open) onClose();
      }}
      onPointerDown={(event) => {
        if ('closedBy' in HTMLDialogElement.prototype) return;
        const bounds = event.currentTarget.getBoundingClientRect();
        pressedOutside.current =
          event.clientX < bounds.left ||
          event.clientX > bounds.right ||
          event.clientY < bounds.top ||
          event.clientY > bounds.bottom;
      }}
      onPointerUp={(event) => {
        if ('closedBy' in HTMLDialogElement.prototype) return;
        const bounds = event.currentTarget.getBoundingClientRect();
        const outside =
          event.clientX < bounds.left ||
          event.clientX > bounds.right ||
          event.clientY < bounds.top ||
          event.clientY > bounds.bottom;
        if (pressedOutside.current && outside) onClose();
        pressedOutside.current = false;
      }}
    >
      {open && (
        <>
          <div className="t-modal-hd">
            <div className="t-modal-hd-text">
              <h2 className="t-modal-t" id={titleId}>
                {title}
              </h2>
              {description ? (
                <p className="t-modal-x" id={descId}>
                  {description}
                </p>
              ) : null}
            </div>
            <button type="button" className="t-modal-close" onClick={onClose} aria-label="Đóng">
              <X size={16} aria-hidden="true" />
            </button>
          </div>
          <div className="t-modal-bd">{children}</div>
          {footer ? <div className="t-modal-ft">{footer}</div> : null}
        </>
      )}
    </dialog>
  );
}

/* ------------------------------------------------------------------ */
/* KPI — dùng đúng lưới .t-kpis/.t-kpi của theme                       */
/* ------------------------------------------------------------------ */

export function KpiRow({ children }: { children: ReactNode }) {
  return <div className="t-kpis">{children}</div>;
}

export function KpiCard({
  label,
  value,
  detail,
  icon,
}: {
  label: ReactNode;
  value: ReactNode;
  detail?: ReactNode;
  icon?: ReactNode;
}) {
  return (
    <div className="t-kpi">
      <span className="t-kpi-l">{label}</span>
      <span className="t-kpi-v">{value}</span>
      {detail ? <span className="t-kpi-d">{detail}</span> : null}
      {icon ? (
        <span className="t-overview-kpi-icon" aria-hidden="true">
          {icon}
        </span>
      ) : null}
    </div>
  );
}

/* ------------------------------------------------------------------ */
/* Field — nhãn luôn hiển thị, hint gắn aria-describedby                */
/* ------------------------------------------------------------------ */

/** id của phần hint — truyền vào `aria-describedby` của control. */
export function hintId(id: string): string | undefined {
  return id ? `${id}-hint` : undefined;
}

export function Field({
  label,
  htmlFor,
  hint,
  error,
  required,
  children,
}: {
  label: ReactNode;
  htmlFor: string;
  hint?: ReactNode;
  error?: ReactNode;
  required?: boolean;
  children: ReactNode;
}) {
  return (
    <div className="t-field" data-invalid={error ? 'true' : undefined}>
      <label className="t-field-l" htmlFor={htmlFor}>
        {label}
        {required ? (
          <span className="t-field-req" aria-hidden="true">
            {' '}
            *
          </span>
        ) : null}
      </label>
      {children}
      {hint ? (
        <p className="t-field-h" id={hintId(htmlFor)}>
          {hint}
        </p>
      ) : null}
      {error ? (
        <p className="t-field-e" role="alert">
          {error}
        </p>
      ) : null}
    </div>
  );
}

/** Ẩn nhãn khỏi mắt nhưng vẫn đọc được với screen reader. */
export function SrOnly({ children }: { children: ReactNode }) {
  return <span className="t-sr">{children}</span>;
}
