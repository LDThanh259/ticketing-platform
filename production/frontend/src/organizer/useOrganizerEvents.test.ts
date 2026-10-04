import { renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { KEYWORD_DEBOUNCE_MS, useOrganizerEvents } from './useOrganizerEvents';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import type { OrganizerEventStatusFilter, PagedResult } from '../shared/catalogApi';

const { getMyEventsPaged, getVenue } = vi.hoisted(() => ({
  getMyEventsPaged: vi.fn(),
  getVenue: vi.fn(),
}));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({ session: { subject: 'organizer-a' } }),
}));
vi.mock('../shared/catalogApi', () => ({
  catalogApi: { getMyEventsPaged, getVenue },
}));

const event = (id: string, status = 2) => ({
  id, organizerId: 'internal-user-id', title: id, mode: 1, status,
  startAt: '2026-10-01T10:00:00Z', endAt: '2099-10-01T12:00:00Z', shows: [],
});

const page = (
  ids: string[],
  overrides: Record<string, unknown> = {},
): PagedResult<never> => ({
  items: ids.map((id) => event(id)),
  totalCount: ids.length,
  pageNumber: 1,
  pageSize: 5,
  totalPages: 1,
  hasNext: false,
  hasPrevious: false,
  ...overrides,
}) as unknown as PagedResult<never>;

describe('useOrganizerEvents', () => {
  beforeEach(() => {
    getMyEventsPaged.mockReset();
    getVenue.mockReset();
    setCurrentOrganizationId('org-a');
  });

  it('renders the server page and its real total count', async () => {
    getMyEventsPaged.mockResolvedValue(page(['a', 'b'], { totalCount: 12, totalPages: 3, hasNext: true }));
    const { result } = renderHook(() => useOrganizerEvents());

    await waitFor(() => expect(result.current.loading).toBe(false));
    // totalCount là số của server, KHÔNG phải độ dài trang hiện tại — đây là điều phân biệt
    // "đã phân trang ở server" với "tải hết rồi cắt bằng client".
    expect(result.current.totalCount).toBe(12);
    expect(result.current.totalPages).toBe(3);
    expect(result.current.hasNext).toBe(true);
    expect(result.current.events.map((item) => item.id)).toEqual(['a', 'b']);
  });

  it('sends tab, page and page size to the server instead of filtering locally', async () => {
    getMyEventsPaged.mockResolvedValue(page([]));
    const { result } = renderHook(() =>
      useOrganizerEvents({ status: 'cancelled', page: 3, pageSize: 10 }));

    await waitFor(() => expect(result.current.loading).toBe(false));
    expect(getMyEventsPaged).toHaveBeenCalledWith({
      q: undefined, status: 'cancelled', page: 3, pageSize: 10,
    });
  });

  it('re-requests with the new tab when the status changes', async () => {
    getMyEventsPaged.mockResolvedValue(page([]));
    const { result, rerender } = renderHook(
      ({ status }: { status: OrganizerEventStatusFilter }) => useOrganizerEvents({ status, immediate: true }),
      { initialProps: { status: 'upcoming' as OrganizerEventStatusFilter } },
    );
    await waitFor(() => expect(result.current.loading).toBe(false));

    rerender({ status: 'draft' });
    await waitFor(() =>
      expect(getMyEventsPaged).toHaveBeenLastCalledWith({
        q: undefined, status: 'draft', page: 1, pageSize: 5,
      }));
  });

  it('debounces the keyword before hitting the network', async () => {
    vi.useFakeTimers();
    try {
      getMyEventsPaged.mockResolvedValue(page([]));
      const { rerender } = renderHook(
        ({ keyword }: { keyword: string }) => useOrganizerEvents({ keyword }),
        { initialProps: { keyword: '' } },
      );

      // Lần gọi đầu tiên là trạng thái rỗng ban đầu; đếm từ đó.
      await vi.advanceTimersByTimeAsync(0);
      getMyEventsPaged.mockClear();

      rerender({ keyword: 'a' });
      rerender({ keyword: 'ac' });
      rerender({ keyword: 'acoustic' });
      await vi.advanceTimersByTimeAsync(KEYWORD_DEBOUNCE_MS - 1);
      expect(getMyEventsPaged).not.toHaveBeenCalled();

      await vi.advanceTimersByTimeAsync(1);
      // Một lần gọi duy nhất, mang từ khóa cuối — gõ 3 ký tự không được bắn 3 request.
      expect(getMyEventsPaged).toHaveBeenCalledTimes(1);
      expect(getMyEventsPaged.mock.calls[0][0].q).toBe('acoustic');
    } finally {
      vi.useRealTimers();
    }
  });

  it('maps a cancelled event to its own status, never to "past"', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [event('a', 4)], totalCount: 1, pageNumber: 1, pageSize: 5,
      totalPages: 1, hasNext: false, hasPrevious: false,
    } as unknown as PagedResult<never>);
    const { result } = renderHook(() => useOrganizerEvents());

    await waitFor(() => expect(result.current.loading).toBe(false));
    expect(result.current.events[0].status).toBe('cancelled');
  });

  it('surfaces a load error instead of silently showing an empty list', async () => {
    getMyEventsPaged.mockRejectedValue(new Error('Không tải được danh sách'));
    const { result } = renderHook(() => useOrganizerEvents());

    await waitFor(() => expect(result.current.loading).toBe(false));
    expect(result.current.error).toBe('Không tải được danh sách');
  });

  it('clears stale events and reloads when the organization changes', async () => {
    getMyEventsPaged
      .mockResolvedValueOnce(page(['org-a-event']))
      .mockResolvedValueOnce(page(['org-b-event']));
    const { result } = renderHook(() => useOrganizerEvents());

    await waitFor(() => expect(result.current.events.map((item) => item.id)).toEqual(['org-a-event']));
    setCurrentOrganizationId('org-b');
    await waitFor(() => expect(result.current.events.map((item) => item.id)).toEqual(['org-b-event']));
    expect(getMyEventsPaged).toHaveBeenCalledTimes(2);
  });

  it('does not call the API when the user lacks the read permission', async () => {
    getMyEventsPaged.mockResolvedValue(page([]));
    const { result } = renderHook(() => useOrganizerEvents({ enabled: false }));

    await waitFor(() => expect(result.current.loading).toBe(false));
    expect(getMyEventsPaged).not.toHaveBeenCalled();
    expect(result.current.events).toEqual([]);
  });
});