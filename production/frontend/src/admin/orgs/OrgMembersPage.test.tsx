import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrgMembersPage } from './OrgMembersPage';

const state = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  confirm: vi.fn(async () => true),
  permissions: [] as string[],
  reloadSession: vi.fn(async () => undefined),
}));
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch: state.apiFetch }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => state.permissions.includes(key),
    session: { subject: 'actor-1' },
    reloadSession: state.reloadSession,
  }),
}));
vi.mock('../../components/ui/ConfirmDialog', () => ({ useConfirm: () => state.confirm }));

const orgs = [
  { id: 'org-1', displayName: 'Organizer One', status: 'active' },
  { id: 'org-2', displayName: 'Organizer Two', status: 'active' },
];

function renderPage(entry = '/admin/orgs') {
  return render(
    <MemoryRouter initialEntries={[entry]}>
      <OrgMembersPage />
    </MemoryRouter>
  );
}

describe('OrgMembersPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.removeItem('ticketing.currentOrganizationId');
    state.permissions = [];
    state.confirm.mockResolvedValue(true);
    state.apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path.endsWith('/members')) return Promise.resolve([]);
      return Promise.resolve([]);
    });
  });

  it('lets an organization reader load only the member list', async () => {
    state.permissions = ['identity.users.read.org'];
    state.apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path === '/api/v1/orgs/org-1/members')
        return Promise.resolve([
          {
            id: 'm1',
            orgId: 'org-1',
            userId: 'user-1',
            displayName: 'Member One',
            status: 'active',
            rowVersion: 1,
          },
        ]);
      return Promise.resolve([]);
    });

    renderPage();

    expect(await screen.findByText('Member One')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm thành viên' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Vai trò và quyền' })).not.toBeInTheDocument();
    expect(state.apiFetch).not.toHaveBeenCalledWith('/api/v1/identity/users', expect.anything());
    expect(state.apiFetch).not.toHaveBeenCalledWith(
      '/api/v1/orgs/org-1/members/candidates',
      expect.anything()
    );
    expect(state.apiFetch).not.toHaveBeenCalledWith('/api/v1/orgs/org-1/roles', expect.anything());
  });

  it('loads candidates on demand and re-adds a former member without old assignments', async () => {
    state.permissions = ['identity.organizations.manage.global'];
    state.apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path === '/api/v1/orgs/org-1/members/candidates')
        return Promise.resolve([
          { id: 'user-old', displayName: 'Former Member', status: 'active' },
        ]);
      if (path === '/api/v1/orgs/org-1/members' && options?.method === 'POST')
        return Promise.resolve({
          id: 'm1',
          orgId: 'org-1',
          userId: 'user-old',
          status: 'active',
          rowVersion: 3,
        });
      if (path === '/api/v1/orgs/org-1/members')
        return Promise.resolve([
          {
            id: 'm1',
            orgId: 'org-1',
            userId: 'user-old',
            displayName: 'Former Member',
            status: 'left',
            rowVersion: 2,
          },
        ]);
      return Promise.resolve([]);
    });

    renderPage();

    expect(await screen.findByText('Đã rời')).toBeInTheDocument();
    expect(state.apiFetch).not.toHaveBeenCalledWith(
      '/api/v1/orgs/org-1/members/candidates',
      expect.anything()
    );
    fireEvent.click(screen.getByRole('button', { name: 'Thêm thành viên' }));
    const candidate = (await screen.findByLabelText('Người dùng')) as HTMLSelectElement;
    await waitFor(() => expect(candidate).toBeEnabled());
    fireEvent.change(candidate, { target: { value: 'user-old' } });
    fireEvent.click(screen.getByRole('button', { name: 'Thêm vào tổ chức' }));

    await waitFor(() =>
      expect(state.apiFetch).toHaveBeenCalledWith(
        '/api/v1/orgs/org-1/members',
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ userId: 'user-old', status: 'active' }),
        })
      )
    );
    expect(state.confirm).toHaveBeenCalledWith(
      expect.objectContaining({ title: 'Thêm lại thành viên?' })
    );
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Đã thêm lại thành viên. Hãy gán lại các quyền cần thiết.'
    );
  });

  it('lets org role managers suspend members but not perform a transition involving left', async () => {
    state.permissions = ['identity.roles.manage.org'];
    state.apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path === '/api/v1/orgs/org-1/members')
        return Promise.resolve([
          {
            id: 'm1',
            orgId: 'org-1',
            userId: 'user-2',
            displayName: 'Member Two',
            status: 'active',
            rowVersion: 4,
          },
        ]);
      if (path.endsWith('/roles') || path.endsWith('/permissions')) return Promise.resolve([]);
      return Promise.resolve([]);
    });

    renderPage();

    expect(await screen.findByText('Member Two')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Chi tiết →' }));
    expect(screen.getByRole('button', { name: 'Tạm đình chỉ' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Gỡ khỏi tổ chức' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm thành viên' })).not.toBeInTheDocument();
  });

  it('does not trust an unauthorized orgId in the URL', async () => {
    state.permissions = ['identity.users.read.org'];
    state.apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path.endsWith('/members')) return Promise.resolve([]);
      return Promise.resolve([]);
    });

    renderPage('/admin/orgs?orgId=foreign-org');

    await screen.findByText('Tổ chức này chưa có thành viên đang hoạt động.');
    expect(state.apiFetch).toHaveBeenCalledWith('/api/v1/orgs/org-1/members', expect.anything());
    expect(state.apiFetch).not.toHaveBeenCalledWith(
      '/api/v1/orgs/foreign-org/members',
      expect.anything()
    );
  });

  it('ignores an older member response after switching organizations', async () => {
    state.permissions = ['identity.organizations.read.global'];
    let resolveOrgOne!: (members: unknown[]) => void;
    state.apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve(orgs);
      if (path === '/api/v1/orgs/org-1/members')
        return new Promise((resolve) => {
          resolveOrgOne = resolve;
        });
      if (path === '/api/v1/orgs/org-2/members')
        return Promise.resolve([
          {
            id: 'm2',
            orgId: 'org-2',
            userId: 'user-2',
            displayName: 'Org Two Member',
            status: 'active',
            rowVersion: 1,
          },
        ]);
      return Promise.resolve([]);
    });

    renderPage('/admin/orgs?orgId=org-1');
    await waitFor(() =>
      expect(state.apiFetch).toHaveBeenCalledWith('/api/v1/orgs/org-1/members', expect.anything())
    );
    fireEvent.change(screen.getByLabelText('Tổ chức đang thao tác'), {
      target: { value: 'org-2' },
    });

    expect(await screen.findByText('Org Two Member')).toBeInTheDocument();
    resolveOrgOne([
      {
        id: 'm1',
        orgId: 'org-1',
        userId: 'user-1',
        displayName: 'Stale Org One Member',
        status: 'active',
        rowVersion: 1,
      },
    ]);
    await waitFor(() => expect(screen.queryByText('Stale Org One Member')).not.toBeInTheDocument());
  });
});
