import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { RolesPage } from './RolesPage';

const apiFetch = vi.hoisted(() => vi.fn());

vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', async (importOriginal) => ({
  ...await importOriginal<typeof import('../../shared/auth')>(),
  useAuth: () => ({ session: { privilegedMfaRequired: false } }),
}));

const roles = [
  { id: 'role-admin', name: 'admin', scope: 'global', isSystem: true, permissionVersion: 3, rowVersion: 1, description: 'System administrator' },
  { id: 'role-organizer', name: 'organizer', scope: 'organization', isSystem: false, permissionVersion: 1, rowVersion: 1, description: 'Organizer' },
];
const permissions = [
  { id: 'p-1', key: 'identity.users.read.global', module: 'identity', scope: 'global', description: 'Read users' },
  { id: 'p-2', key: 'catalog.events.approve.global', module: 'catalog', scope: 'global', description: 'Approve events' },
];

describe('RolesPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/roles') return Promise.resolve(roles);
      if (path === '/api/v1/identity/permissions') return Promise.resolve(permissions);
      if (path === '/api/v1/identity/roles/role-admin/permissions') return Promise.resolve(['identity.users.read.global']);
      return Promise.resolve(undefined);
    });
  });

  it('groups roles by scope and loads permissions when a role is expanded', async () => {
    render(<RolesPage />);

    expect(await screen.findByText('admin')).toBeInTheDocument();
    expect(screen.getByText('Tổ chức')).toBeInTheDocument();
    expect(screen.queryByText('identity.users.read.global')).not.toBeInTheDocument();

    fireEvent.click(screen.getByText('admin'));

    await waitFor(() => expect(screen.getByText('identity.users.read.global')).toBeInTheDocument());
    expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/roles/role-admin/permissions');
    expect(screen.getByText('Phân cấp truy cập')).toBeInTheDocument();
  });
});
