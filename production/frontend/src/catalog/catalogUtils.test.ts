import { describe, expect, it } from 'vitest';
import { formatEventTimeRange } from './catalogUtils';

describe('formatEventTimeRange', () => {
  it('keeps a single date when the show starts and ends on the same day', () => {
    expect(formatEventTimeRange('2026-10-01T10:00:00Z', '2026-10-01T12:00:00Z')).toContain('2026');
  });

  it('shows the end date for a multi-day event so the range is not read as one day', () => {
    const range = formatEventTimeRange('2026-11-30T12:00:00Z', '2026-12-01T03:00:00Z');
    // Không được kết thúc bằng ngày bắt đầu — phải có thêm ngày kết thúc.
    expect(range.split(' - ').length).toBeGreaterThan(1);
    expect(range).toContain('01/12/2026');
    expect(range).toContain('30/11/2026');
  });
});