import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventTeamPage from './EventTeamPage';

const setCurrentOrganizationId = vi.fn();
vi.mock('../shared/organizationContext', () => ({ setCurrentOrganizationId: (id: string) => setCurrentOrganizationId(id) }));

let currentLocation = '';
function LocationProbe() {
  const location = useLocation();
  currentLocation = `${location.pathname}${location.search}`;
  return <span>Organizer members</span>;
}

describe('EventTeamPage compatibility redirect', () => {
  beforeEach(() => { currentLocation = ''; setCurrentOrganizationId.mockClear(); });

  it('redirects an old event Team URL to the organizer members screen of that organization', async () => {
    render(<MemoryRouter initialEntries={['/org/org-2/events/event-4/team']}><Routes>
      <Route path="/org/:orgId/events/:eventId/team" element={<EventTeamPage />} />
      <Route path="/my-events/members" element={<LocationProbe />} />
    </Routes></MemoryRouter>);

    expect(await screen.findByText('Organizer members')).toBeInTheDocument();
    await waitFor(() => expect(currentLocation).toBe('/my-events/members'));
    expect(setCurrentOrganizationId).toHaveBeenCalledWith('org-2');
  });
});
