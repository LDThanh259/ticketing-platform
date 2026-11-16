import { describe, expect, it } from 'vitest';
import {
  CURRENCY_OPTIONS,
  DEFAULT_CURRENCY,
  EVENT_CURRENCY_CHANGE_LOCKED,
  EVENT_CURRENCY_NOT_SUPPORTED,
  SUPPORTED_CURRENCIES,
  formatAmount,
  formatCompactAmount,
  formatMinor,
  formatTicketPrice,
  fromMinor,
  minorUnitDigits,
  resolveCurrency,
  toMinor,
} from './money';

// `Intl` dùng khoảng trắng không ngắt dòng (U+00A0) trước ký hiệu ₫ nên so khớp bằng
// regex thay vì so chuỗi thẳng — cùng lý do CheckoutPage.test.tsx dùng regex.
const VND = (value: number) => new RegExp(`^${value.toLocaleString('vi-VN')}\\s*₫$`);

describe('resolveCurrency', () => {
  it('defaults to VND when the event has no currency (legacy rows read as VND)', () => {
    expect(resolveCurrency(undefined)).toBe('VND');
    expect(resolveCurrency(null)).toBe('VND');
    expect(resolveCurrency('')).toBe('VND');
  });

  it('accepts every supported code regardless of case or padding', () => {
    for (const code of SUPPORTED_CURRENCIES) {
      expect(resolveCurrency(code)).toBe(code);
      expect(resolveCurrency(code.toLowerCase())).toBe(code);
      expect(resolveCurrency(` ${code} `)).toBe(code);
    }
  });

  it('falls back to VND for an unknown code instead of throwing', () => {
    // `Intl.NumberFormat` ném RangeError với mã lạ — một nhãn sai còn hơn trang trắng.
    expect(resolveCurrency('JPY')).toBe('VND');
    expect(resolveCurrency('BTC')).toBe('VND');
  });
});

describe('minor units', () => {
  it('treats VND as 0-decimal and the rest as 2-decimal, matching CurrencyCatalog', () => {
    expect(minorUnitDigits('VND')).toBe(0);
    expect(minorUnitDigits('USD')).toBe(2);
    expect(minorUnitDigits('EUR')).toBe(2);
    expect(minorUnitDigits('GBP')).toBe(2);
  });

  it('converts major → minor per currency, rounding half away from zero', () => {
    expect(toMinor(500, 'VND')).toBe(500);
    expect(toMinor(500, 'USD')).toBe(50_000);
    // 12.5 là ranh giới: phải ra 13 (USD) chứ không phải 12 — cùng Math.Round của backend.
    expect(toMinor(12.5, 'USD')).toBe(1_250);
    expect(toMinor(-12.5, 'USD')).toBe(-1_250);
    expect(toMinor(350.5, 'VND')).toBe(351);
  });

  it('round-trips major → minor → major without drifting', () => {
    // VND không có phần lẻ nên 1234.56 làm tròn thành 1235 — đúng, không phải lỗi.
    expect(fromMinor(toMinor(1234.56, 'VND'), 'VND')).toBe(1235);
    for (const code of SUPPORTED_CURRENCIES) {
      const major = minorUnitDigits(code) === 0 ? 999_999 : 1234.56;
      expect(fromMinor(toMinor(major, code), code)).toBeCloseTo(major, 2);
    }
  });
});

describe('formatAmount / formatMinor', () => {
  it('labels each currency with its own symbol and decimal rule', () => {
    expect(formatAmount(500_000, 'VND')).toMatch(VND(500_000));
    // Locale vi-VN: dấu chấm phân cách nghìn, dấu phẩy phân cách thập phân.
    // USD có 2 chữ số thập phân nên phần lẻ phải hiện, và không phải ký hiệu ₫.
    expect(formatAmount(500_000, 'USD')).toMatch(/500\.000,00\s*US\$/);
    expect(formatAmount(500_000, 'USD')).not.toContain('₫');
    expect(formatAmount(500_000, 'EUR')).toMatch(/500\.000,00\s*€/);
    expect(formatAmount(500_000, 'GBP')).toMatch(/500\.000,00\s*£/);
  });

  it('keeps VND output identical to the pre-currency formatter', () => {
    // Không đổi một ký tự nào của dữ liệu VND cũ — cùng Intl mặc định.
    expect(formatAmount(500_000, 'VND'))
      .toBe(new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(500_000));
    expect(formatAmount(500_000))
      .toBe(new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(500_000));
  });

  it('scales minor units by the currency — the difference is 100x', () => {
    expect(formatMinor(500_000, 'VND')).toMatch(VND(500_000));
    // 500000 cent = $5,000. Gọi nhầm `formatAmount` ở đây là mất 100 lần tiền.
    expect(formatMinor(500_000, 'USD')).toMatch(/5\.000,00\s*US\$/);
  });

  it('renders a non-finite or missing amount as an em dash, never NaN', () => {
    expect(formatAmount(Number.NaN, 'USD')).toBe('—');
    expect(formatAmount(null, 'USD')).toBe('—');
    expect(formatAmount(undefined, 'USD')).toBe('—');
    expect(formatMinor(Number.NaN, 'USD')).toBe('—');
    expect(formatCompactAmount(null, 'USD')).toBe('—');
  });

  it('compacts large amounts for KPI tiles and keeps the currency label', () => {
    const vnd = formatCompactAmount(1_200_000, 'VND');
    expect(vnd).toMatch(/1,2\s*Tr/);
    expect(vnd).toContain('₫');
    expect(formatCompactAmount(1_200_000, 'USD')).toMatch(/^1,2\s*Tr\s*US\$$/);
  });
});

describe('formatTicketPrice', () => {
  it('keeps the catalogue wording for free and unknown prices', () => {
    expect(formatTicketPrice(0, 'VND')).toBe('Miễn phí');
    expect(formatTicketPrice(0, 'USD')).toBe('Miễn phí');
    expect(formatTicketPrice(Number.NaN, 'VND')).toBe('Đang cập nhật');
  });

  it('never hardcodes VND for a non-VND event', () => {
    expect(formatTicketPrice(350, 'USD')).toMatch(/350,00\s*US\$/);
    expect(formatTicketPrice(350, 'USD')).not.toContain('₫');
  });
});

describe('contract constants', () => {
  it('exposes exactly the codes the backend catalog accepts', () => {
    expect(SUPPORTED_CURRENCIES).toEqual(['VND', 'USD', 'EUR', 'GBP']);
    expect(DEFAULT_CURRENCY).toBe('USD');
    expect(CURRENCY_OPTIONS.map((option) => option.code)).toEqual([...SUPPORTED_CURRENCIES]);
  });

  it('mirrors BusinessErrorCodes for the two currency rejections', () => {
    expect(EVENT_CURRENCY_NOT_SUPPORTED).toBe(3019);
    expect(EVENT_CURRENCY_CHANGE_LOCKED).toBe(3020);
  });
});
