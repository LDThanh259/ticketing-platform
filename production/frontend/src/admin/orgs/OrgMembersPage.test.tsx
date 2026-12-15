import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrgMembersPage } from './OrgMembersPage';
import { chooseArcSelectOption } from '../../test/selectRadix';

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

  it('loads candidates on demand and re-adds a former member without old assignments', { timeout: 60000 }, async () => {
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
    const candidate = await screen.findByRole('combobox', { name: 'Người dùng' });
    await waitFor(() => expect(candidate).toBeEnabled());
    // Radix Select: chọn bằng bàn phím (fireEvent.change không đổi được giá trị).
    await chooseArcSelectOption(candidate, 'Former Member');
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

  it('ignores an older member response after switching organizations', { timeout: 60000 }, async () => {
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
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Tổ chức đang thao tác' }),
      'Organizer Two',
    );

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

  function accessFixture(failAssignments = false) {
    state.permissions = ['identity.roles.manage.org'];
    const roles = [
      { id: 'r-admin', name: 'org_admin', scope: 'org' },
      { id: 'r-staff', name: 'org_staff', scope: 'org' },
    ];
    const assigned = [{ roleId: 'r-admin', roleName: 'org_admin', orgId: 'org-1' }];
    const overrides: Array<{ permissionId: string; permissionKey: string; effect: string }> = [];
    state.apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([orgs[0]]);
      if (path === '/api/v1/orgs/org-1/members')
        return Promise.resolve([
          {
            id: 'm1',
            orgId: 'org-1',
            userId: 'user-1',
            displayName: 'La Maritza Show',
            status: 'active',
            rowVersion: 1,
          },
        ]);
      if (path === '/api/v1/orgs/org-1/roles') return Promise.resolve(roles);
      if (path === '/api/v1/orgs/org-1/permissions')
        return Promise.resolve([
          {
            id: 'p1',
            key: 'catalog.events.update',
            description: 'Chỉnh sửa sự kiện',
            scope: 'org',
          },
        ]);
      if (path.endsWith('/members/user-1/roles')) {
        if (failAssignments) return Promise.reject(new Error('Unavailable'));
        if (options?.method === 'POST')
          assigned.push({ roleId: 'r-staff', roleName: 'org_staff', orgId: 'org-1' });
        return Promise.resolve([...assigned]);
      }
      if (path.endsWith('/members/user-1/permissions')) {
        if (options?.method === 'POST')
          overrides.push({
            permissionId: 'p1',
            permissionKey: 'catalog.events.update',
            effect: JSON.parse(String(options.body)).effect,
          });
        return Promise.resolve([...overrides]);
      }
      return Promise.resolve([]);
    });
  }

  it('shows readable assigned roles and submits selected roles without changing the API contract', { timeout: 60000 }, async () => {
    accessFixture();
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Vai trò và quyền' }));
    const panel = await screen.findByRole('region', { name: 'Quyền truy cập · La Maritza Show' });
    expect(await within(panel).findByText('Quản trị tổ chức')).toBeInTheDocument();
    expect(
      within(panel).getByRole('button', { name: 'Gỡ vai trò Quản trị tổ chức' })
    ).toBeInTheDocument();
    const select = within(panel).getByRole('combobox', { name: 'Vai trò tổ chức' });
    await chooseArcSelectOption(select, 'Nhân viên (org_staff)');
    fireEvent.click(within(panel).getByRole('button', { name: 'Gán vai trò' }));
    await waitFor(() =>
      expect(state.apiFetch).toHaveBeenCalledWith(
        '/api/v1/orgs/org-1/members/user-1/roles',
        expect.objectContaining({ method: 'POST', body: JSON.stringify({ roleId: 'r-staff' }) })
      )
    );
    expect(
      await within(panel).findByRole('button', { name: 'Gỡ vai trò Nhân viên' })
    ).toBeInTheDocument();
  });

  it('applies deny only on submit and returns focus when closing the access panel', { timeout: 60000 }, async () => {
    accessFixture();
    renderPage();
    const trigger = await screen.findByRole('button', { name: 'Vai trò và quyền' });
    fireEvent.click(trigger);
    const panel = await screen.findByRole('region', { name: 'Quyền truy cập · La Maritza Show' });
    const permissionSelect = await within(panel).findByRole('combobox', {
      name: 'Quyền tổ chức',
    });
    await waitFor(() => expect(permissionSelect).toBeEnabled());
    await chooseArcSelectOption(permissionSelect, 'Chỉnh sửa sự kiện');
    fireEvent.click(within(panel).getByRole('radio', { name: 'Từ chối' }));
    expect(
      state.apiFetch.mock.calls.filter(([, options]) => options?.method === 'POST')
    ).toHaveLength(0);
    fireEvent.click(within(panel).getByRole('button', { name: 'Gán quyền' }));
    await waitFor(() =>
      expect(state.apiFetch).toHaveBeenCalledWith(
        '/api/v1/orgs/org-1/members/user-1/permissions',
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ permissionId: 'p1', effect: 'deny' }),
        })
      )
    );
    const assigned = await within(panel).findByRole('list', { name: 'Quyền riêng đã gán' });
    expect(within(assigned).getByText('Từ chối')).toBeInTheDocument();
    fireEvent.click(within(panel).getByRole('button', { name: 'Đóng phân quyền' }));
    expect(panel).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
  });

  it('offers retry instead of an empty editor when assignments fail to load', async () => {
    accessFixture(true);
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Vai trò và quyền' }));
    expect(await screen.findByRole('button', { name: 'Thử tải lại quyền' })).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Gán vai trò' })).not.toBeInTheDocument();
  });
});
