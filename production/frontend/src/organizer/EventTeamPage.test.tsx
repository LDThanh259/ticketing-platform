import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventTeamPage from './EventTeamPage';
import type { EventAccessState } from '../shared/eventAccess';
import { ApiError } from '../shared/apiTypes';

const setCurrentOrganizationId = vi.fn();
vi.mock('../shared/organizationContext', () => ({
  setCurrentOrganizationId: (id: string) => setCurrentOrganizationId(id),
  getCurrentOrganizationId: () => 'org-2',
}));
vi.mock('../shared/auth', () => ({ useAuth: () => ({ hasPermission: () => false }) }));
vi.mock('./OrganizerLayout', () => ({
  default: ({ children }: { children: unknown }) => <div>{children as never}</div>,
  ORGANIZER_NAV_ROUTES: {},
}));

let access: EventAccessState;
vi.mock('../shared/eventAccess', () => ({
  useEventAccess: () => access,
  useEventCan: () => ({ can: () => true, pending: false }),
  EventAccessProvider: ({ children }: { children: unknown }) => children,
}));

const api = vi.hoisted(() => ({
  listMembers: vi.fn(),
  listCandidates: vi.fn(),
  assign: vi.fn(),
  update: vi.fn(),
  revoke: vi.fn(),
}));
vi.mock('../shared/eventStaffApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../shared/eventStaffApi')>()),
  eventStaffApi: api,
}));

function ready(permissions: string[]): EventAccessState {
  return {
    eventId: 'event-4',
    status: 'ready',
    access: { eventId: 'event-4', organizationId: 'org-2', title: 'Summer Festival', sources: ['organization_owner'], roles: [], permissions },
    has: (permission) => permissions.includes(permission),
  };
}

const member = {
  id: 'm-1', eventId: 'event-4', userId: 'u-1', email: 'ngoc@example.test', displayName: 'Trần Bảo Ngọc',
  source: 'internal', roles: ['event_scanner'], permissions: ['event.scanner.eligible'], status: 'active',
  joinedAt: '2026-12-01T00:00:00Z', expiresAt: null, assignedBy: 'u-0', rowVersion: 3,
};

let currentLocation = '';
function LocationProbe() {
  const location = useLocation();
  currentLocation = location.pathname;
  return <span>Organizer members</span>;
}

function renderPage() {
  return render(<MemoryRouter initialEntries={['/org/org-2/events/event-4/team']}><Routes>
    <Route path="/org/:orgId/events/:eventId/team" element={<EventTeamPage />} />
    <Route path="/my-events/members" element={<LocationProbe />} />
  </Routes></MemoryRouter>);
}

describe('EventTeamPage', () => {
  beforeEach(() => {
    currentLocation = '';
    setCurrentOrganizationId.mockClear();
    Object.values(api).forEach((fn) => fn.mockReset());
    api.listMembers.mockResolvedValue({ members: [member], inheritedManagers: [{ userId: 'u-0', displayName: 'Nguyễn Minh Anh' }] });
    api.listCandidates.mockResolvedValue([{ userId: 'u-1', displayName: 'Trần Bảo Ngọc' }, { userId: 'u-2', displayName: 'Lê Mai' }]);
  });

  it('keeps the old organization members screen when event staff is disabled', async () => {
    access = { eventId: 'event-4', status: 'disabled', access: null, has: () => false };
    renderPage();

    expect(await screen.findByText('Organizer members')).toBeInTheDocument();
    await waitFor(() => expect(currentLocation).toBe('/my-events/members'));
    expect(setCurrentOrganizationId).toHaveBeenCalledWith('org-2');
    expect(api.listMembers).not.toHaveBeenCalled();
  });

  it('opens the organization members page when /access works but has no event.staff.manage (flag off on production)', async () => {
    // Flag tắt: /access vẫn trả 200 với quyền của người tạo, không có event.staff.manage.
    access = ready(['event.read', 'event.update', 'event.gates.manage']);
    renderPage();

    expect(await screen.findByText('Organizer members')).toBeInTheDocument();
    expect(setCurrentOrganizationId).toHaveBeenCalledWith('org-2');
    expect(api.listMembers).not.toHaveBeenCalled();
  });

  it('opens the organization members page when /members reports event staff disabled (3040)', async () => {
    access = ready(['event.staff.manage']);
    api.listMembers.mockRejectedValue(new ApiError(404, 'Event staff management is not enabled.', { code: 3040 } as never));
    renderPage();

    expect(await screen.findByText('Organizer members')).toBeInTheDocument();
  });

  it('lists inherited managers apart from revocable members and offers only free candidates', async () => {
    access = ready(['event.staff.manage']);
    renderPage();

    expect(await screen.findByText('Kế thừa từ BTC')).toBeInTheDocument();
    expect(screen.getByText('Nguyễn Minh Anh')).toBeInTheDocument();
    expect(screen.getByRole('row', { name: /Trần Bảo Ngọc/ })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Thêm nhân sự/ }));
    const select = screen.getByLabelText('Thành viên BTC');
    expect(Array.from((select as HTMLSelectElement).options).map((option) => option.textContent)).toEqual(['Chọn thành viên', 'Lê Mai']);
  });

  it('shows the affected shift count before revoking and sends the row version', async () => {
    access = ready(['event.staff.manage']);
    api.revoke.mockResolvedValueOnce({ eventMemberId: 'm-1', affectedShifts: 2 }).mockResolvedValueOnce({ eventMemberId: 'm-1', affectedShifts: 2 });
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Thu hồi' }));

    await waitFor(() => expect(api.revoke).toHaveBeenCalledTimes(2));
    expect(api.revoke).toHaveBeenNthCalledWith(1, 'event-4', 'm-1', 3, true);
    expect(api.revoke).toHaveBeenNthCalledWith(2, 'event-4', 'm-1', 3);
    expect(confirm.mock.calls[0][0]).toContain('2 ca trực');
    confirm.mockRestore();
  });
});
