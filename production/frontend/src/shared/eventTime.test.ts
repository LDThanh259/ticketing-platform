import { describe, expect, it } from 'vitest';
import { calendarDateInZone, formatEventStart, formatInEventZone, zoneLabel } from './eventTime';

describe('eventTime', () => {
  // 17:30 UTC = 00:30 ngày hôm sau ở Việt Nam: ngày và thứ phải theo giờ sự kiện, không theo UTC.
  const iso = '2026-12-26T17:30:00Z';

  it('formats in the event time zone instead of the viewer or UTC', () => {
    expect(formatInEventZone(iso, 'Asia/Ho_Chi_Minh')).toContain('27/12/2026');
    expect(formatInEventZone(iso, 'UTC')).toContain('26/12/2026');
    expect(formatEventStart(iso, 'Asia/Ho_Chi_Minh')).toBe('00:30 · CN, 27/12/2026');
  });

  it('labels the zone offset and falls back for missing or invalid zones', () => {
    expect(zoneLabel('Asia/Ho_Chi_Minh', iso)).toBe('GMT+7');
    expect(zoneLabel('UTC', iso)).toBe('UTC');
    expect(formatInEventZone(iso, 'Not/AZone')).toBe(formatInEventZone(iso, 'Asia/Ho_Chi_Minh'));
    expect(formatInEventZone(null, 'UTC')).toBe('—');
  });
});

describe('calendarDateInZone', () => {
  it('returns the calendar day of the event zone, not of UTC', () => {
    // 17:30Z ngày 31/12 đã là 01/01 ở Việt Nam.
    expect(calendarDateInZone(new Date('2026-12-31T17:30:00Z'), 'Asia/Ho_Chi_Minh')).toBe('2027-01-01');
    expect(calendarDateInZone(new Date('2026-12-31T17:30:00Z'), 'UTC')).toBe('2026-12-31');
  });
});
