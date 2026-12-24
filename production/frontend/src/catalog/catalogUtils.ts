import type { PublicEventDto, PublicShowDto, EventStatusNumber } from '../shared/catalogApi';

import { getEventPresentation } from './eventPresentation';
import { apiBaseUrl } from '../shared/apiClient.v2';
import { getCategoryName } from '../shared/eventCategories';
import { formatAmount, formatTicketPrice, resolveCurrency, type SupportedCurrency } from '../shared/money';

/** Absolute URL to a media asset download (needed for <img> — no Vite proxy). */
export function mediaUrl(mediaId?: string): string | undefined {
  if (!mediaId) return undefined;
  return `${apiBaseUrl}/api/media/${encodeURIComponent(mediaId)}/download`;
}

/** Chiều rộng mà `/api/media/{id}/image` chấp nhận (khớp MediaService.PublicImageWidths). */
export const PUBLIC_IMAGE_WIDTHS = [480, 960, 1600] as const;
export type PublicImageWidth = (typeof PUBLIC_IMAGE_WIDTHS)[number];

/**
 * Ảnh catalog public đã thu nhỏ (WebP, cache 1 ngày) — dùng cho thẻ/banner thay vì
 * `/download` (ảnh gốc, redirect presigned không cache được).
 */
export function publicImageUrl(mediaId?: string, width: PublicImageWidth = 960): string | undefined {
  if (!mediaId) return undefined;
  return `${apiBaseUrl}/api/media/${encodeURIComponent(mediaId)}/image?w=${width}`;
}

const PUBLIC_IMAGE_PATTERN = /\/api\/media\/[^/?#]+\/image\?w=\d+$/;

/** `srcSet` đủ các bề rộng cho ảnh từ {@link publicImageUrl}; ảnh khác (placeholder) thì không có. */
export function imageSrcSet(src?: string): string | undefined {
  if (!src || !PUBLIC_IMAGE_PATTERN.test(src)) return undefined;
  const base = src.replace(/\?w=\d+$/, '');
  return PUBLIC_IMAGE_WIDTHS.map((width) => `${base}?w=${width} ${width}w`).join(', ');
}

// ============================================================
// Helpers to map backend Catalog DTOs into display data
// ============================================================

export interface CatalogDisplayEvent {
  id: string;
  title: string;
  category: string;
  categorySlug?: string;
  categories: Array<{ slug: string; name: string }>;
  /** formatted city/venue line */
  location: string;
  /** "Thứ 7, 20:00 · 12/07" */
  dateLabel: string;
  /** day number for the date badge */
  dateDay: string;
  /** "TH07" month label for the date badge */
  dateMonth: string;
  /** Current sellable price (0 = free); NaN when no price can be advertised. */
  priceFrom: number;
  /** Tiền tệ của sự kiện — `priceFrom` không có nghĩa nếu thiếu nó. */
  currency: SupportedCurrency;
  /** image url — banner media or placeholder */
  image: string;
  description?: string;
  /** numeric EventStatus: 0=Draft 1=PendingReview 2=Published 3=Completed 4=Cancelled */
  status: EventStatusNumber;
  startAt: string;
  endAt: string;
  shows: PublicShowDto[];
  /** numeric EventMode: 0 = Offline, 1 = Online */
  mode: number;
}

const MONTHS_VI = ['TH01', 'TH02', 'TH03', 'TH04', 'TH05', 'TH06', 'TH07', 'TH08', 'TH09', 'TH10', 'TH11', 'TH12'];

const WEEKDAYS_VI = ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7'];

/**
 * Giá vé trong danh mục: 0 → "Miễn phí", không đọc được → "Đang cập nhật".
 *
 * <p>Chuyển tiếp sang formatter chung — trước đây chỗ này tự `${price}đ`, nghĩa là mọi
 * sự kiện đều bị gắn nhãn VND.
 */
export function formatPrice(price: number, currency?: string | null): string {
  return formatTicketPrice(price, currency);
}

/** Số tiền đầy đủ theo currency của sự kiện: "800.000 ₫" / "80,00 US$". */
export function formatCurrency(amount: number, currency?: string | null): string {
  return formatAmount(amount, currency);
}

function pad(n: number): string {
  return n < 10 ? `0${n}` : `${n}`;
}

function toVietnamTime(iso: string): Date {
  // Backend timestamps are UTC (Z). Display in local time.
  return new Date(iso);
}

/** "Thứ 7, 20:00 · 12/07" */
export function formatDateLabel(iso: string): string {
  const d = toVietnamTime(iso);
  const weekday = WEEKDAYS_VI[d.getDay()];
  const time = `${pad(d.getHours())}:${pad(d.getMinutes())}`;
  const day = pad(d.getDate());
  const month = pad(d.getMonth() + 1);
  return `${weekday}, ${time} · ${day}/${month}`;
}

/** "20:00 - 22:00, 28/08/2026" (Ticketbox detail style) */
export function formatEventTimeRange(startIso: string, endIso: string): string {
  const start = toVietnamTime(startIso);
  const end = toVietnamTime(endIso);
  const sameDay =
    start.getFullYear() === end.getFullYear() &&
    start.getMonth() === end.getMonth() &&
    start.getDate() === end.getDate();

  const time = `${pad(start.getHours())}:${pad(start.getMinutes())} - ${pad(end.getHours())}:${pad(end.getMinutes())}`;
  const day = `${pad(start.getDate())}/${pad(start.getMonth() + 1)}/${start.getFullYear()}`;
  // Sự kiện nhiều ngày (mỗi suất một ngày) phải hiện cả ngày kết thúc, không thì
  // "19:00 - 14:00" đọc như cùng một ngày.
  if (sameDay) return `${time}, ${day}`;
  const endDay = `${pad(end.getDate())}/${pad(end.getMonth() + 1)}/${end.getFullYear()}`;
  return `${time}, ${day} - ${endDay}`;
}

/** "28/08/2026" */
export function formatDateOnly(iso: string): string {
  const d = toVietnamTime(iso);
  return `${pad(d.getDate())}/${pad(d.getMonth() + 1)}/${d.getFullYear()}`;
}

/** "20:00" */
export function formatTimeOnly(iso: string): string {
  const d = toVietnamTime(iso);
  return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** Day number for the ticketbox date badge */
export function formatDateDay(iso: string): string {
  return pad(toVietnamTime(iso).getDate());
}

/** "TH07" for the ticketbox date badge */
export function formatDateMonth(iso: string): string {
  return MONTHS_VI[toVietnamTime(iso).getMonth()];
}

/**
 * Địa điểm hiển thị trên card: "Tên địa điểm · Quận/Huyện" — lấy từ `venueSnapshot`.
 * Card chỉ có ~1 dòng nên KHÔNG ghép cả số nhà/đường/phường/xã (dài, bị cắt giữa dòng);
 * trang chi tiết vẫn hiện địa chỉ đầy đủ. Thiếu venue mới rơi về placeholder.
 */
export function locationFromEvent(event: PublicEventDto): string {
  if (event.mode === 1) return 'Sự kiện online';
  const venue = event.venueSnapshot;
  const name = venue?.name?.trim();
  const area = venue?.district?.trim() || venue?.ward?.trim() || venue?.province?.trim();
  if (name && area) return `${name} · ${area}`;
  return name || area || 'Địa điểm sẽ cập nhật';
}

/** Map a backend EventDto into the display model used by the catalog UI */
export function toDisplayEvent(event: PublicEventDto): CatalogDisplayEvent {
  const presentation = getEventPresentation(event);
  const categories = event.categories?.length
    ? event.categories
    : (event.categorySlugs ?? (event.categorySlug ? [event.categorySlug] : []))
      .map((slug, index) => ({ slug, name: event.categoryNames?.[index] ?? getCategoryName(slug) }));
  const slug = categories[0]?.slug;
  const name = categories[0]?.name ?? event.categoryName ?? event.category;
  return {
    id: event.id,
    title: event.title,
    category: name ?? (slug ? getCategoryName(slug) : 'Sự kiện'),
    categorySlug: slug,
    categories,
    location: locationFromEvent(event),
    dateLabel: formatDateLabel(presentation.displayStartAt),
    dateDay: formatDateDay(presentation.displayStartAt),
    dateMonth: formatDateMonth(presentation.displayStartAt),
    priceFrom: presentation.price ?? Number.NaN,
    currency: resolveCurrency(event.currency),
    image: publicImageUrl(event.bannerMediaId) ?? placeholderImage(event.title),
    description: event.description,
    status: event.status,
    startAt: event.startAt,
    endAt: event.endAt,
    shows: event.shows,
    mode: event.mode,
  };
}

/** Deterministic gradient placeholder when an event has no banner */
export function placeholderImage(seed: string): string {
  // Use a stable gradient generated via SVG data URI (no external dependency).
  const hue = hashSeed(seed) % 360;
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="600" height="340"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="hsl(${hue},70%,22%)"/><stop offset="1" stop-color="hsl(${(hue + 40) % 360},70%,14%)"/></linearGradient></defs><rect width="600" height="340" fill="url(#g)"/><text x="50%" y="50%" fill="rgba(255,255,255,0.75)" font-family="sans-serif" font-size="40" font-weight="700" text-anchor="middle" dominant-baseline="middle">🎟️</text></svg>`;
  return `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
}

function hashSeed(seed: string): number {
  let h = 0;
  for (let i = 0; i < seed.length; i++) {
    h = (h << 5) - h + seed.charCodeAt(i);
    h |= 0;
  }
  return Math.abs(h);
}

/** Distinct category list derived from events (keeps backend as source of truth) */
export function deriveCategories(events: CatalogDisplayEvent[]): string[] {
  const set = new Set<string>();
  for (const e of events) {
    if (e.category) set.add(e.category);
  }
  return ['Tất cả', ...Array.from(set).sort((a, b) => a.localeCompare(b, 'vi'))];
}
