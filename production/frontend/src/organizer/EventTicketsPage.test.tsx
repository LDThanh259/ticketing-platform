import type { ReactNode } from 'react';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventTicketsPage from './EventTicketsPage';

const { getEventInventory } = vi.hoisted(() => ({ getEventInventory: vi.fn() }));

vi.mock('../shared/organizerApi', () => ({ organizerApi: { getEventInventory } }));
vi.mock('../shared/auth', () => ({ useAuth: () => ({ hasPermission: () => false }) }));
vi.mock('./EventWorkspace', () => ({
  default: ({ title, children }: { title: string; children: ReactNode }) => <div><h1>{title}</h1>{children}</div>,
  WorkspaceState: ({ loading, error, isEmpty, children }: {
    loading: boolean;
    error: string | null;
    isEmpty: boolean;
    children: ReactNode;
  }) => loading ? <p role="status">Loading</p> : error ? <p role="alert">{error}</p> : isEmpty ? <p>Empty</p> : children,
}));

const inventory = (title: string) => ({
  event: { id: title, title, status: 2, currency: 'VND' },
  ticketTypes: [],
});

describe('EventTicketsPage', () => {
  beforeEach(() => vi.clearAllMocks());

  it('clears the previous event inventory while the next event is loading or fails', async () => {
    let rejectSecond: (reason: Error) => void = () => undefined;
    getEventInventory.mockImplementation((eventId: string) => eventId === 'event-1'
      ? Promise.resolve(inventory('First event'))
      : new Promise((_resolve, reject) => { rejectSecond = reject; }));

    render(
      <MemoryRouter initialEntries={['/my-events/event-1/tickets']}>
        <Link to="/my-events/event-2/tickets">Next event</Link>
        <Routes>
          <Route path="/my-events/:eventId/tickets" element={<EventTicketsPage />} />
        </Routes>
      </MemoryRouter>,
    );

    expect(await screen.findByRole('heading', { name: 'First event' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('link', { name: 'Next event' }));

    expect(await screen.findByRole('status')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'First event' })).toBeNull();
    act(() => rejectSecond(new Error('Inventory unavailable')));
    expect(await screen.findByRole('alert')).toHaveTextContent('Inventory unavailable');
    expect(screen.queryByRole('heading', { name: 'First event' })).toBeNull();
  });
});
