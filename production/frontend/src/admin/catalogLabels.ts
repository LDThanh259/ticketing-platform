import type {
  EventModeNumber,
  EventStatusNumber,
  ShowStatusNumber,
  TicketTypeStatusNumber,
} from '../shared/catalogApi';

/* ============================================================
   Nhãn hiển thị cho enum của Catalog.
   ----------------------------------------------------------------
   Mã số (0..4, 0..1) là chi tiết của API — KHÔNG hiện ra giao diện.
   Giá trị gửi lên API vẫn là số nguyên y hệt; ở đây chỉ có bảng tra
   số → chuỗi để render. Đổi file này không đổi payload.
   ============================================================ */

/** Backend enum EventStatus. */
export const EVENT_STATUS_LABELS: Record<EventStatusNumber, string> = {
  0: 'Nháp',
  1: 'Chờ duyệt',
  2: 'Đã xuất bản',
  3: 'Đã hoàn tất',
  4: 'Đã hủy',
};

/** Backend enum EventMode. */
export const EVENT_MODE_LABELS: Record<EventModeNumber, string> = {
  0: 'Trực tiếp',
  1: 'Trực tuyến',
};

/** Backend enum ShowStatus. */
export const SHOW_STATUS_LABELS: Record<ShowStatusNumber, string> = {
  0: 'Sắp diễn ra',
  1: 'Đang diễn ra',
  2: 'Đã kết thúc',
  3: 'Đã huỷ',
};

/** Backend enum TicketTypeStatus. */
export const TICKET_STATUS_LABELS: Record<TicketTypeStatusNumber, string> = {
  0: 'Chưa mở bán',
  1: 'Đang bán',
  2: 'Hết vé',
  3: 'Đã đóng',
};

export function eventStatusLabel(status: EventStatusNumber): string {
  return EVENT_STATUS_LABELS[status] ?? 'Không rõ';
}

/**
 * Map nhãn enum (chuỗi) mà API trả về — ví dụ `EventEditorDto.eventStatus` —
 * sang EventStatusNumber. Gặp giá trị lạ thì trả về Published (2) để giao diện
 * khoá ghi thay vì mở toang.
 */
export function eventStatusNumber(label: string): EventStatusNumber {
  switch (label) {
    case 'Draft': return 0;
    case 'PendingReview': return 1;
    case 'Published': return 2;
    case 'Completed': return 3;
    case 'Cancelled': return 4;
    default: return 2;
  }
}

export function eventModeLabel(mode: EventModeNumber): string {
  return EVENT_MODE_LABELS[mode] ?? 'Không rõ';
}

export function showStatusLabel(status: ShowStatusNumber): string {
  return SHOW_STATUS_LABELS[status] ?? 'Không rõ';
}

export function ticketStatusLabel(status: TicketTypeStatusNumber): string {
  return TICKET_STATUS_LABELS[status] ?? 'Không rõ';
}

/* ============================================================
   Định dạng hiển thị
   ============================================================ */

// Chuẩn chung của UI: "08:53 25/12/2026" — cùng dạng với formatInEventZone (shared/eventTime).
const dateTimeFormatter = new Intl.DateTimeFormat('vi-VN', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

const dayFormatter = new Intl.DateTimeFormat('vi-VN', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
});

export function formatDateTime(value?: string): string {
  if (!value) return '—';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '—' : dateTimeFormatter.format(date);
}

export function formatDay(value?: string): string {
  if (!value) return '—';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '—' : dayFormatter.format(date);
}

const compactNumber = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 0 });

/** "1.234" — số đếm, tabular để cột không nhảy. */
export function formatCount(value: number): string {
  return Number.isFinite(value) ? compactNumber.format(value) : '—';
}

const relativeFormatter = new Intl.RelativeTimeFormat('vi-VN', { numeric: 'auto' });

const RELATIVE_UNITS: [Intl.RelativeTimeFormatUnit, number][] = [
  ['second', 60],
  ['minute', 60],
  ['hour', 24],
  ['day', 30],
  ['month', 12],
];

/** "8 phút trước" — dùng cho feed hoạt động. */
export function formatRelative(value?: string): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  let delta = (date.getTime() - Date.now()) / 1000;
  for (const [unit, size] of RELATIVE_UNITS) {
    if (Math.abs(delta) < size) return relativeFormatter.format(Math.round(delta), unit);
    delta /= size;
  }
  return relativeFormatter.format(Math.round(delta), 'year');
}
