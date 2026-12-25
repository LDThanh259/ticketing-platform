import type { ReactNode } from 'react';
import { Eye, EyeOff } from 'lucide-react';
import './qrReveal.css';

export type QrRevealLabels = {
  /** Nhãn nút trên ô che: "Hiện mã QR". */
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
        <FauxQr />
        <span className="qr-reveal-pill">
          <Eye aria-hidden="true" />
          {labels.reveal}
        </span>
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

/**
 * Hoa văn QR mờ cố định, chỉ để người dùng nhận ra "đây là chỗ mã QR". Không chứa token và không
 * quét được: ba ô định vị cùng vài khối cố định, vẽ mờ phía sau nút.
 */
const FAUX_MODULES = [
  [9, 0], [11, 1], [9, 2], [12, 3], [10, 4], [9, 6], [11, 6], [0, 9], [2, 9], [4, 10], [6, 9], [8, 9],
  [10, 10], [12, 9], [14, 10], [16, 9], [18, 11], [20, 9], [1, 12], [5, 12], [9, 12], [13, 13], [17, 12],
  [9, 14], [11, 15], [15, 14], [19, 14], [10, 17], [13, 18], [16, 16], [18, 18], [20, 16], [9, 20], [12, 20],
  [15, 20], [17, 19], [19, 20],
];

function FauxQr() {
  const finder = (x: number, y: number) => (
    <g key={`${x}-${y}`}>
      <path d={`M${x} ${y}h7v7h-7z M${x + 1} ${y + 1}v5h5v-5z`} fillRule="evenodd" />
      <rect x={x + 2} y={y + 2} width="3" height="3" />
    </g>
  );
  return (
    <svg className="qr-reveal-faux" viewBox="0 0 21 21" aria-hidden="true" focusable="false">
      {finder(0, 0)}
      {finder(14, 0)}
      {finder(0, 14)}
      {FAUX_MODULES.map(([x, y]) => (
        <rect key={`${x}-${y}`} x={x} y={y} width="1" height="1" />
      ))}
    </svg>
  );
}
