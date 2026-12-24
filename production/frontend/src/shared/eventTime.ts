/**
 * Giờ của sự kiện hiển thị theo múi giờ IANA của chính sự kiện (backend trả `timeZone`), không
 * theo múi giờ máy người xem. Mọi mốc từ API vẫn là UTC; chỉ cách hiển thị đổi.
 */
export const DEFAULT_EVENT_TIME_ZONE = 'Asia/Ho_Chi_Minh';

/** Múi giờ cho phép chọn ở form địa điểm/sự kiện. Giá trị là id IANA mà backend chấp nhận. */
export const EVENT_TIME_ZONE_OPTIONS: { value: string; label: string }[] = [
  { value: 'Asia/Ho_Chi_Minh', label: 'Việt Nam (GMT+7)' },
  { value: 'Asia/Bangkok', label: 'Bangkok (GMT+7)' },
  { value: 'Asia/Singapore', label: 'Singapore (GMT+8)' },
  { value: 'Asia/Tokyo', label: 'Tokyo (GMT+9)' },
  { value: 'Asia/Seoul', label: 'Seoul (GMT+9)' },
  { value: 'Australia/Sydney', label: 'Sydney' },
  { value: 'Europe/London', label: 'London' },
  { value: 'Europe/Paris', label: 'Paris' },
  { value: 'America/New_York', label: 'New York' },
  { value: 'America/Los_Angeles', label: 'Los Angeles' },
  { value: 'UTC', label: 'UTC' },
];

function safeZone(timeZone?: string | null): string {
  if (!timeZone) return DEFAULT_EVENT_TIME_ZONE;
  try {
    new Intl.DateTimeFormat('en-US', { timeZone }).format(0);
    return timeZone;
  } catch {
    return DEFAULT_EVENT_TIME_ZONE;
  }
}

/** Định dạng một mốc UTC theo múi giờ sự kiện. Trả '—' khi giá trị rỗng hoặc sai. */
export function formatInEventZone(
  iso: string | null | undefined,
  timeZone: string | null | undefined,
  options: Intl.DateTimeFormatOptions = { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' },
  locale = 'vi-VN',
): string {
  if (!iso) return '—';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat(locale, { hour12: false, ...options, timeZone: safeZone(timeZone) }).format(date);
}

/** Nhãn ngắn của múi giờ tại thời điểm đó, ví dụ "GMT+7". */
/** Ngày lịch yyyy-mm-dd của `date` tại múi giờ `timeZone` (dùng cho ô `<input type="date">`). */
export function calendarDateInZone(date: Date, timeZone: string = DEFAULT_EVENT_TIME_ZONE): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(date);
  const pick = (type: string) => parts.find((part) => part.type === type)?.value ?? '';
  return `${pick('year')}-${pick('month')}-${pick('day')}`;
}

export function zoneLabel(timeZone: string | null | undefined, iso?: string | null): string {
  const zone = safeZone(timeZone);
  if (zone === 'UTC') return 'UTC';
  const date = iso ? new Date(iso) : new Date();
  const part = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'shortOffset' })
    .formatToParts(Number.isNaN(date.getTime()) ? new Date() : date)
    .find((p) => p.type === 'timeZoneName');
  return part?.value ?? zone;
}

const WEEKDAYS_VI: Record<string, string> = { Sun: 'CN', Mon: 'T2', Tue: 'T3', Wed: 'T4', Thu: 'T5', Fri: 'T6', Sat: 'T7' };

/** "20:00 · T7, 27/12/2026" theo múi giờ sự kiện. */
export function formatEventStart(iso: string, timeZone?: string | null): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  const zone = safeZone(timeZone);
  const time = formatInEventZone(iso, zone, { hour: '2-digit', minute: '2-digit' });
  const short = new Intl.DateTimeFormat('en-US', { timeZone: zone, weekday: 'short' }).format(date);
  const weekday = WEEKDAYS_VI[short] ?? '';
  const day = formatInEventZone(iso, zone, { day: '2-digit', month: '2-digit', year: 'numeric' });
  return `${time} · ${weekday}, ${day}`;
}
