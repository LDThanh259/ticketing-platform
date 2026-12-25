import type { ReactNode } from 'react';
import { Eye, EyeOff } from 'lucide-react';
import './qrReveal.css';

export type QrRevealLabels = {
  /** Nhãn của ô che: "Chạm để hiện mã QR". */
  reveal: string;
  /** Nút ẩn lại: "Ẩn mã". */
  hide: string;
};

/**
 * Ô mã QR ẩn mặc định. Cả ô che là một nút: bấm để hiện, bấm "Ẩn mã" để che lại. Component chỉ
 * vẽ; việc tải token, tự ẩn khi rời trang và in vé do nơi dùng quyết định.
 */
export function QrReveal({
  revealed,
  onReveal,
  onHide,
  labels,
  children,
  actions,
  className = '',
}: {
  revealed: boolean;
  onReveal: () => void;
  onHide: () => void;
  labels: QrRevealLabels;
  /** Nội dung khi đã hiện: mã QR, thông báo đang tải hoặc lỗi. */
  children: ReactNode;
  /** Thao tác thêm cạnh "Ẩn mã", ví dụ "Phóng to". */
  actions?: ReactNode;
  className?: string;
}) {
  if (!revealed) {
    return (
      <button type="button" className={`qr-reveal-cover ${className}`} aria-pressed={false} onClick={onReveal}>
        <span className="qr-reveal-eye" aria-hidden="true">
          <Eye />
        </span>
        <span>{labels.reveal}</span>
      </button>
    );
  }
  return (
    <div className={`qr-reveal ${className}`}>
      {children}
      <div className="qr-reveal-actions">
        <button type="button" className="qr-reveal-action" aria-pressed={true} onClick={onHide}>
          <EyeOff aria-hidden="true" />
          {labels.hide}
        </button>
        {actions}
      </div>
    </div>
  );
}
