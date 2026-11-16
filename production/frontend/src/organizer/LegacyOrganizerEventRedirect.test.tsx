import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it } from 'vitest';
import LegacyOrganizerEventRedirect from './LegacyOrganizerEventRedirect';

function LocationProbe() {
  const location = useLocation();
  return <p>{`${location.pathname}${location.search}`}</p>;
}

describe('legacy organizer event routes', () => {
  beforeEach(() => {
    window.localStorage.setItem('ticketing.currentOrganizationId', 'org-1');
  });

  it('redirects the old route to the organization route and keeps its tab and query', async () => {
    render(
      <MemoryRouter initialEntries={['/my-events/event-1/reports?range=30d']}>
        <Routes>
          <Route path="/my-events/:eventId/*" element={<LegacyOrganizerEventRedirect />} />
          <Route path="/org/:orgId/events/:eventId/*" element={<LocationProbe />} />
        </Routes>
      </MemoryRouter>
    );

    expect(
      await screen.findByText('/org/org-1/events/event-1/reports?range=30d')
    ).toBeInTheDocument();
  });
});
