import { describe, expect, it } from 'vitest';
import { eventLinks } from './AssignedEventsPage';

const base = { eventId: 'e-1', organizationId: 'o-1', title: 'Workshop', sources: ['event_member'], roles: [] };

describe('eventLinks', () => {
  it('gives a manager the edit form and map, not staff or gates', () => {
    const links = eventLinks({ ...base, permissions: ['event.read', 'event.update', 'event.maps.edit'] });
    expect(links.map((link) => link.to)).toEqual(['/edit/e-1', '/my-events/e-1/map']);
  });

  it('gives a scanner only the scanner app', () => {
    expect(eventLinks({ ...base, permissions: ['event.scanner.eligible'] })).toEqual([{ label: 'Mở máy quét', to: '/scanner' }]);
  });

  it('opens staff and gates inside the organization workspace', () => {
    const links = eventLinks({ ...base, permissions: ['event.staff.manage', 'event.gates.manage'] });
    expect(links.map((link) => link.to)).toEqual(['/org/o-1/events/e-1/team', '/org/o-1/events/e-1/checkin']);
  });
});
