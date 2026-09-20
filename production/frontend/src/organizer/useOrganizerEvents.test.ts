import { renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useOrganizerEvents } from './useOrganizerEvents';

const { getMyEvents } = vi.hoisted(() => ({ getMyEvents: vi.fn() }));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({ session: { subject: 'organizer-a' } }),
}));
vi.mock('../shared/catalogApi', () => ({
  catalogApi: { getMyEvents, getVenue: vi.fn() },
}));

const event = (id: string, organizerId: string) => ({
  id, organizerId, title: id, mode: 1, status: 0, startAt: '2026-10-01T10:00:00Z',
  endAt: '2026-10-01T12:00:00Z', shows: [],
});

describe('useOrganizerEvents', () => {
  beforeEach(() => getMyEvents.mockReset());

  it('trusts the server-scoped /events/mine response', async () => {
    getMyEvents.mockResolvedValue([event('owned', 'internal-user-id'), event('second', 'internal-user-id')]);
    const { result } = renderHook(() => useOrganizerEvents());

    await waitFor(() => expect(result.current.loading).toBe(false));
    expect(result.current.events.map((item) => item.id)).toEqual(['owned', 'second']);
  });
});
