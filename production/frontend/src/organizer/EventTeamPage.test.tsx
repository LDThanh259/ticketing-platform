import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventTeamPage from './EventTeamPage';

vi.mock('../shared/organizationContext', () => ({ getCurrentOrganizationId: () => 'org-1' }));

let currentLocation = '';
function LocationProbe() {
  const location = useLocation();
  currentLocation = `${location.pathname}${location.search}`;
  return <span>Common organization members</span>;
}

describe('EventTeamPage compatibility redirect', () => {
  beforeEach(() => { currentLocation = ''; });

  it('redirects the legacy organizer members route to the common page for the selected org', async () => {
    render(<MemoryRouter initialEntries={['/my-events/members']}><Routes>
      <Route path="/my-events/members" element={<EventTeamPage />} />
      <Route path="/admin/orgs" element={<LocationProbe />} />
    </Routes></MemoryRouter>);

    expect(await screen.findByText('Common organization members')).toBeInTheDocument();
    await waitFor(() => expect(currentLocation).toBe('/admin/orgs?orgId=org-1'));
  });

  it('redirects an old event Team URL to the common page for the route organization', async () => {
    render(<MemoryRouter initialEntries={['/org/org-2/events/event-4/team']}><Routes>
      <Route path="/org/:orgId/events/:eventId/team" element={<EventTeamPage />} />
      <Route path="/admin/orgs" element={<LocationProbe />} />
    </Routes></MemoryRouter>);

    expect(await screen.findByText('Common organization members')).toBeInTheDocument();
    await waitFor(() => expect(currentLocation).toBe('/admin/orgs?orgId=org-2'));
  });
});
