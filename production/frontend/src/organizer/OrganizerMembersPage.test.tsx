import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import OrganizerMembersPage from './OrganizerMembersPage';

const { apiFetch } = vi.hoisted(() => ({ apiFetch: vi.fn() }));
const granted = new Set<string>();

vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => granted.has(key),
    session: { authenticated: true, subject: 'u-self' },
    reloadSession: vi.fn(),
    logout: vi.fn(() => Promise.resolve()),
  }),
}));
vi.mock('../shared/organizationContext', () => ({
  getCurrentOrganizationId: () => 'org-1',
  setCurrentOrganizationId: vi.fn(),
  organizationHeaders: () => ({ 'X-Organization-Id': 'org-1' }),
}));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'Chủ', ACCOUNT_FALLBACK_LABEL: 'Tài khoản' }));
vi.mock('./OrganizerLayout', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./OrganizerLayout')>();
  return { ...actual, default: ({ children }: { children: React.ReactNode }) => <div>{children}</div> };
});

const members = [
  { id: 'm1', orgId: 'org-1', userId: 'u-self', email: 'owner@example.com', displayName: 'Chủ', status: 'active', joinedAt: '2026-11-01T00:00:00Z', rowVersion: 1 },
  { id: 'm2', orgId: 'org-1', userId: 'u-staff', email: 'staff@example.com', displayName: 'Minh', status: 'active', joinedAt: '2026-12-02T00:00:00Z', rowVersion: 1 },
];
const roles = [
  { id: 'r-owner', name: 'org_owner', scope: 'organization' },
  { id: 'r-staff', name: 'org_staff', scope: 'organization' },
  { id: 'r-admin', name: 'org_admin', scope: 'organization' },
  { id: 'r-customer', name: 'customer', scope: 'organization' },
];
const assignments: Record<string, { roleId: string; roleName: string }[]> = {
  'u-self': [{ roleId: 'r-owner', roleName: 'org_owner' }],
  'u-staff': [{ roleId: 'r-staff', roleName: 'org_staff' }],
};

function respond(url: string, init?: RequestInit) {
  if (init?.method === 'POST' || init?.method === 'DELETE') return Promise.resolve(undefined);
  if (url.endsWith('/members')) return Promise.resolve(members);
  if (url.endsWith('/org-1/roles')) return Promise.resolve(roles);
  if (url.endsWith('/org-1/permissions')) return Promise.resolve([{ id: 'p1', key: 'catalog.events.cancel', scope: 'organization' }]);
  const role = url.match(/members\/([^/]+)\/roles$/);
  if (role) return Promise.resolve(assignments[role[1]] ?? []);
  if (url.endsWith('/permissions')) return Promise.resolve([]);
  return Promise.reject(new Error(`unexpected ${url}`));
}

const renderPage = () => render(<MemoryRouter><OrganizerMembersPage /></MemoryRouter>);

describe('OrganizerMembersPage', () => {
  beforeEach(() => {
    granted.clear();
    apiFetch.mockReset();
    apiFetch.mockImplementation(respond);
  });

  it('never offers to add or invite people: admins add members, organizers assign roles', async () => {
    granted.add('identity.roles.manage.org');
    renderPage();
    await screen.findByText('Minh');
    expect(screen.queryByRole('button', { name: /Thêm thành viên|Mời/ })).toBeNull();
    expect(screen.getByText('Cần thêm người? Liên hệ quản trị viên hệ thống')).toBeInTheDocument();
    expect(apiFetch.mock.calls.some(([url]) => String(url).includes('/candidates'))).toBe(false);
  });

  it('shows role chips and assigns a role through the org-scoped endpoint', async () => {
    granted.add('identity.roles.manage.org');
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Phân quyền cho Minh' }));
    const drawer = await screen.findByRole('dialog', { name: 'Minh' });
    await within(drawer).findByText('Nhân viên');

    const select = within(drawer).getByLabelText('Thêm vai trò');
    // customer không phải vai trò làm việc trong tổ chức; vai trò đã gán cũng không lặp lại.
    expect(within(select).queryByRole('option', { name: 'customer' })).toBeNull();
    expect(within(select).queryByRole('option', { name: 'Nhân viên' })).toBeNull();
    fireEvent.change(select, { target: { value: 'r-admin' } });
    fireEvent.click(within(drawer).getByRole('button', { name: 'Gán' }));

    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith(
      '/api/v1/orgs/org-1/members/u-staff/roles',
      expect.objectContaining({ method: 'POST', body: JSON.stringify({ roleId: 'r-admin', orgId: 'org-1' }) }),
    ));
  });

  it('locks removing your own owner role', async () => {
    granted.add('identity.roles.manage.org');
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Phân quyền cho Chủ' }));
    const drawer = await screen.findByRole('dialog', { name: 'Chủ' });
    expect(await within(drawer).findByRole('button', { name: 'Gỡ vai trò Chủ sở hữu' })).toBeDisabled();
  });

  it('is read-only for members with only users.read.org', async () => {
    granted.add('identity.users.read.org');
    renderPage();
    await screen.findByText('Minh');
    expect(screen.queryByRole('button', { name: /Phân quyền/ })).toBeNull();
    expect(apiFetch.mock.calls.every(([url]) => String(url).endsWith('/members'))).toBe(true);
  });
});
