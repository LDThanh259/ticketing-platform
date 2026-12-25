import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { EventRoute } from './eventAccess';
import { ApiError } from './apiTypes';

let orgPermissions: string[] = [];
vi.mock('./auth', () => ({
  useAuth: () => ({ isAuthenticated: true, session: { subject: 'u-1' }, hasPermission: (key: string) => orgPermissions.includes(key) }),
}));
vi.mock('./RouteStates', () => ({ ForbiddenPage: () => <p>403</p> }));

const getAccess = vi.hoisted(() => vi.fn());
vi.mock('./eventStaffApi', () => ({ eventStaffApi: { getAccess } }));

function renderEdit() {
  return render(<MemoryRouter initialEntries={['/edit/event-1']}><Routes>
    <Route path="/edit/:id" element={<EventRoute orgPermission="catalog.events.update" eventPermission="event.update"><p>Editor</p></EventRoute>} />
  </Routes></MemoryRouter>);
}

describe('EventRoute', () => {
  beforeEach(() => {
    orgPermissions = [];
    getAccess.mockReset();
  });

  it('opens for event staff with the event permission but no organization permission', async () => {
    getAccess.mockResolvedValue({ eventId: 'event-1', permissions: ['event.read', 'event.update'] });
    renderEdit();
    expect(await screen.findByText('Editor')).toBeInTheDocument();
    expect(getAccess).toHaveBeenCalledWith('event-1', expect.any(AbortSignal));
  });

  it('is forbidden when the event permissions do not include the one required', async () => {
    getAccess.mockResolvedValue({ eventId: 'event-1', permissions: ['event.scanner.eligible'] });
    renderEdit();
    expect(await screen.findByText('403')).toBeInTheDocument();
  });

  it('keeps the organization permission rule when event staff is disabled', async () => {
    orgPermissions = ['catalog.events.update'];
    getAccess.mockRejectedValue(new ApiError(404, 'disabled'));
    renderEdit();
    expect(await screen.findByText('Editor')).toBeInTheDocument();
  });

  it('does not guess on a server error', async () => {
    getAccess.mockRejectedValue(new ApiError(500, 'boom'));
    renderEdit();
    expect(await screen.findByText('403')).toBeInTheDocument();
  });
});
