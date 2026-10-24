/**
 * Định dạng tiền cho toàn bộ UI, dựa trên currency BACKEND trả về.
 *
 * <p><b>Vì sao cần một chỗ.</b> Trước đây có 5 bản `Intl.NumberFormat` rời rạc, tất cả
 * đều hardcode `currency: 'VND'`. Khi sự kiện dùng currency khác, những chỗ đó sẽ gắn
 * nhãn sai (hiện "350.000 ₫" cho một vé 350 USD). Ở đây `Intl` nhận mã currency thật,
 * nên nhãn, vị trí ký hiệu và số chữ số thập phân đều đúng theo từng loại tiền tệ —
 * kể cả quy tắc 0 chữ số của VND so với 2 chữ số của USD.
 *
 * <p><b>Đơn vị.</b> API trả tiền ở hai dạng và chúng KHÔNG được trộn:
 * - `price` (TicketType/Event) là số thực theo đơn vị lớn của currency → dùng
 *   {@link formatAmount}.
 * - `amountMinor` / `unitPriceMinor` (Order/PaymentAttempt) là số nguyên theo minor
 *   unit CỦA CHÍNH currency đó (VND 0 chữ số → 1 đồng = 1 minor unit; USD → cent) →
 *   dùng {@link formatMinor}.
 *
 * <p>Không có quy đổi tỷ giá ở tầng UI: mã currency là ĐƠN VỊ, không phải tỷ giá.
 */

/** ISO 4217 mà backend chấp nhận — khớp `CurrencyCatalog` (Ticketing.Core). */
export const SUPPORTED_CURRENCIES = ['VND', 'USD', 'EUR', 'GBP'] as const;

export type SupportedCurrency = (typeof SUPPORTED_CURRENCIES)[number];

/**
 * Nhãn tiếng Việt cho dropdown chọn tiền tệ.
 *
 * <p>Danh sách CỐ TÌNH hẹp và khớp đúng những gì `CurrencyCatalog` chấp nhận, không
 * phải mọi ISO currency: VNPay chỉ nhận VND, còn adapter PayPal nhân/chia cứng 100 nên
 * chỉ đúng với loại 2 chữ số thập phân. Thêm mã ở đây mà không thêm vào backend sẽ tạo
 * form gửi giá trị bị server từ chối.
 */
export const CURRENCY_OPTIONS: ReadonlyArray<{ code: SupportedCurrency; label: string }> = [
  { code: 'VND', label: 'Đồng Việt Nam' },
  { code: 'USD', label: 'Đô la Mỹ' },
  { code: 'EUR', label: 'Đô la Euro' },
  { code: 'GBP', label: 'Bảng Anh' },
];

/**
 * Currency mặc định cho event mới. Payload cũ thiếu currency vẫn được đọc là VND.
 */
export const DEFAULT_CURRENCY: SupportedCurrency = 'USD';
export const LEGACY_DEFAULT_CURRENCY: SupportedCurrency = 'VND';

const FALLBACK_LOCALE = 'vi-VN';

const isSupported = (code: string): code is SupportedCurrency =>
  (SUPPORTED_CURRENCIES as readonly string[]).includes(code);

/**
 * Chuẩn hoá currency đến từ API về một mã hợp lệ.
 *
 * <p>Thiếu/rỗng → {@link LEGACY_DEFAULT_CURRENCY}, vì API cũ có thể không gửi currency.
 * Mã lạ cũng rơi về giá trị lịch sử để `Intl.NumberFormat` không ném
 * `RangeError` với mã không hợp lệ, và một nhãn sai còn hơn một trang trắng. Mã hợp lệ
 * đã được backend kiểm tra rồi, nên nhánh này chỉ là lưới an toàn cho dữ liệu bẩn.
 */
export function resolveCurrency(code?: string | null): SupportedCurrency {
  if (!code) return LEGACY_DEFAULT_CURRENCY;
  const normalized = code.trim().toUpperCase();
  return isSupported(normalized) ? normalized : LEGACY_DEFAULT_CURRENCY;
}

type NumberFormatOptions = Intl.NumberFormatOptions;

/**
 * Bộ nhớ đệm formatter. `Intl.NumberFormat` khá đắt và các trang render lại nhiều lần
 * (mỗi vé, mỗi dòng order), nên cache theo (locale, currency, options).
 */
const formatterCache = new Map<string, Intl.NumberFormat>();

/**
 * Mã lỗi nghiệp vụ về tiền tệ — khớp `BusinessErrorCodes` (Ticketing.Core).
 * Dùng để báo lỗi riêng thay vì gộp vào "xung đột dữ liệu chung", vốn dắt người
 * dùng đi tải lại dữ liệu trong khi tải lại không giúp ích gì cho hai lỗi này.
 */
export const EVENT_CURRENCY_NOT_SUPPORTED = 3019;
/** Sự kiện đã có đơn/thanh toán ⇒ không được đổi tiền tệ. */
export const EVENT_CURRENCY_CHANGE_LOCKED = 3020;

function formatter(locale: string, currency: SupportedCurrency, options: NumberFormatOptions) {
  const key = `${locale}|${currency}|${JSON.stringify(options)}`;
  let cached = formatterCache.get(key);
  if (!cached) {
    cached = new Intl.NumberFormat(locale, { style: 'currency', currency, ...options });
    formatterCache.set(key, cached);
  }
  return cached;
}

/**
 * Định dạng số tiền theo đơn vị lớn (dùng cho `TicketType.price`).
 *
 * <p>Không ép `fractionDigits`: `Intl` tự suy ra theo ISO 4217 (VND 0 chữ số, USD 2),
 * và ép tay sẽ phá quy tắc của bất kỳ currency nào thêm vào sau này. Với VND, kết quả
 * giống hệt formatter cũ nên không đổi hiển thị nào đang chạy.
 */
export function formatAmount(
  amount: number | null | undefined,
  currency?: string | null,
  locale: string = FALLBACK_LOCALE,
  overrides: NumberFormatOptions = {},
): string {
  if (amount === null || amount === undefined || !Number.isFinite(amount)) return '—';
  return formatter(locale, resolveCurrency(currency), overrides).format(amount);
}

/**
 * Định dạng số nguyên minor unit (dùng cho `Order.amountMinor`,
 * `PaymentAttempt.amountMinor`, `OrderItem.unitPriceMinor`).
 *
 * <p>Bước chuyển đổi nằm ở đây chứ không rải ra từng call site, vì dùng nhầm là mất
 * 100 lần tiền: 250000 minor USD là $2.500, không phải $2.500.000.
 */
export function formatMinor(
  amountMinor: number | null | undefined,
  currency?: string | null,
  locale: string = FALLBACK_LOCALE,
  overrides: NumberFormatOptions = {},
): string {
  if (amountMinor === null || amountMinor === undefined || !Number.isFinite(amountMinor)) return '—';
  const resolved = resolveCurrency(currency);
  return formatAmount(fromMinor(amountMinor, resolved), resolved, locale, overrides);
}

/** minor unit → đơn vị lớn, theo số chữ số thập phân của currency. */
export function fromMinor(amountMinor: number, currency?: string | null): number {
  return amountMinor / 10 ** minorUnitDigits(resolveCurrency(currency));
}

/** Số chữ số thập phân của currency (VND = 0, USD/EUR/GBP = 2). */
export function minorUnitDigits(code?: string | null): number {
  return resolveCurrency(code) === 'VND' ? 0 : 2;
}

/**
 * Đơn vị lớn → minor unit, LÀM TRÒN NỬA RA XA SỐ 0 — giống hệt
 * `CurrencyCatalog.ToMinor` ở backend.
 *
 * <p>Cần khi client tự tính `acceptedTotal` để so sánh: phải trùng quy tắc làm tròn
 * với server, nếu không một vé USD 350.50 sẽ lệch 1 cent và checkout thành
 * PRICE_CHANGED ngay dù giá không hề đổi. Backend vẫn là nơi quyết định — số ở đây
 * chỉ để so sánh.
 */
export function toMinor(amount: number, currency?: string | null): number {
  const scale = 10 ** minorUnitDigits(currency);
  const sign = amount < 0 ? -1 : 1;
  return sign * Math.round(Math.abs(amount) * scale);
}

/** "1,2 triệu ₫" — cho KPI và thẻ tóm tắt. */
export function formatCompactAmount(
  amount: number | null | undefined,
  currency?: string | null,
  locale: string = FALLBACK_LOCALE,
): string {
  if (amount === null || amount === undefined || !Number.isFinite(amount)) return '—';
  return formatter(locale, resolveCurrency(currency), {
    notation: 'compact',
    maximumFractionDigits: 1,
  }).format(amount);
}

/**
 * Giá vé hiển thị trong danh mục: 0 → "Miễn phí", không đọc được → "Đang cập nhật".
 * Giữ nguyên câu chữ cũ để không đổi bản dịch hiện hữu.
 */
export function formatTicketPrice(
  price: number | null | undefined,
  currency?: string | null,
): string {
  if (price === null || price === undefined || !Number.isFinite(price)) return 'Đang cập nhật';
  if (price <= 0) return 'Miễn phí';
  return formatAmount(price, currency);
}
