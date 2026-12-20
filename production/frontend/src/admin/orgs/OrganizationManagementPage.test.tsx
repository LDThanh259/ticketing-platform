import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseArcSelectOption } from '../../test/selectRadix';
import { OrganizationManagementPage } from './OrganizationManagementPage';

const { apiFetch, auth } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  auth: { canManage: true, isMfa: true, privilegedMfaRequired: true },
}));
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => auth.canManage && key === 'identity.organizations.manage.global',
    session: { isMfa: auth.isMfa, privilegedMfaRequired: auth.privilegedMfaRequired },
  }),
}));

describe('OrganizationManagementPage', () => {
  beforeEach(() => {
    apiFetch.mockReset();
    auth.canManage = true;
    auth.isMfa = true;
    auth.privilegedMfaRequired = true;
  });

  it('keeps organization data readable but hides mutations without required MFA', async () => {
    auth.isMfa = false;
    const org = {
      id: 'org-1', legalName: 'Acme Ltd', displayName: 'Acme', status: 'active', version: 1,
    };
    apiFetch.mockImplementation((path: string) =>
      Promise.resolve(path === '/api/v1/identity/organizations' ? [org] : [])
    );

    render(<OrganizationManagementPage />);

    expect(await screen.findByText('Acme Ltd')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Cần xác thực MFA');
    expect(screen.queryByRole('button', { name: 'Tạo tổ chức' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sửa' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ngừng' })).not.toBeInTheDocument();
    expect(apiFetch).not.toHaveBeenCalledWith(
      '/api/v1/identity/organizations/owner-candidates',
      expect.anything()
    );
  });

  it('exposes mutations without MFA when the server reports privileged MFA is disabled', async () => {
    auth.isMfa = false;
    auth.privilegedMfaRequired = false;
    apiFetch.mockImplementation((path: string) => Promise.resolve(
      path === '/api/v1/identity/organizations'
        ? [{ id: 'org-1', legalName: 'Acme Ltd', displayName: 'Acme', status: 'active', version: 1 }]
        : []
    ));

    render(<OrganizationManagementPage />);

    expect(await screen.findByText('Acme Ltd')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tạo tổ chức' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sửa' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ngừng' })).toBeInTheDocument();
    expect(screen.queryByText(/Cần xác thực MFA/)).not.toBeInTheDocument();
  });

  it('loads full organization DTOs and creates with selected owner', { timeout: 60000 }, async () => {
    const org = {
      id: 'org-1',
      legalName: 'Acme Ltd',
      displayName: 'Acme',
      status: 'active',
      version: 1,
      slug: 'acme',
    };
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path.endsWith('owner-candidates'))
        return Promise.resolve([{ id: 'user-1', displayName: 'Owner', status: 'active' }]);
      if (path === '/api/v1/identity/organizations' && !options) return Promise.resolve([org]);
      if (path === '/api/v1/identity/organizations' && options?.method === 'POST')
        return Promise.resolve(org);
      return Promise.resolve(undefined);
    });
    render(<OrganizationManagementPage />);
    expect(await screen.findByText('Acme Ltd')).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: 'Tạo tổ chức' })[0]);
    fireEvent.change(screen.getByLabelText('Tên pháp lý'), { target: { value: 'New Ltd' } });
    fireEvent.change(screen.getByLabelText('Tên hiển thị'), { target: { value: 'New' } });
    fireEvent.change(screen.getByLabelText(/Slug/), { target: { value: 'new' } });
    // Slug dùng AdminTextField: nhãn là chuỗi thuần "Slug (không bắt buộc)".
    // Radix Select: chọn owner “Owner” (= user-1) bằng bàn phím.
    await chooseArcSelectOption(screen.getByRole('combobox', { name: 'Người sở hữu' }), 'Owner');
    fireEvent.click(screen.getAllByRole('button', { name: 'Tạo tổ chức' })[1]);
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/v1/identity/organizations',
        expect.objectContaining({ method: 'POST', body: expect.stringContaining('user-1') })
      )
    );
  });

  it('opens the create form in a modal instead of an inline panel', async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path.endsWith('owner-candidates'))
        return Promise.resolve([{ id: 'user-1', displayName: 'Owner', status: 'active' }]);
      return Promise.resolve([]);
    });
    render(<OrganizationManagementPage />);
    await screen.findByText('Danh sách tổ chức');

    // Không còn panel form nằm cuối trang.
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Tên pháp lý')).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Tạo tổ chức' }));

    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByLabelText('Tên pháp lý')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Tên hiển thị')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Người sở hữu')).toBeInTheDocument();
  });

  it('renders API errors', async () => {
    apiFetch.mockRejectedValue(new Error('Slug already exists.'));
    render(<OrganizationManagementPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Slug already exists.');
  });

  it('filters and paginates the complete organization list locally without changing API contracts', { timeout: 60000 }, async () => {
    apiFetch.mockClear();
    const orgs = Array.from({ length: 22 }, (_, index) => ({
      id: `org-${index}`,
      legalName: `Legal ${index}`,
      displayName: `Org ${String(index).padStart(2, '0')}`,
      slug: `org-${index}`,
      status: index === 21 ? 'suspended' : 'active',
      version: 1,
    }));
    apiFetch.mockImplementation((path: string) =>
      Promise.resolve(path.endsWith('owner-candidates') ? [] : orgs)
    );
    render(<OrganizationManagementPage />);
    await screen.findByText('Legal 0');
    expect(screen.getByRole('heading', { level: 1, name: 'Tổ chức' })).toBeInTheDocument();
    expect(screen.queryByText('Legal 21')).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau (Sau)' }));
    expect(screen.getByText('Legal 21')).toBeInTheDocument();
    // Radix Select: chọn option “Tạm đình chỉ” (= suspended) bằng bàn phím.
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Trạng thái' }),
      'Tạm đình chỉ',
    );
    expect(screen.getByText('Legal 21')).toBeInTheDocument();
    expect(screen.getByText('1 tổ chức · Trang 1/1')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Tìm tổ chức'), { target: { value: 'missing' } });
    expect(screen.getByText('Không tìm thấy tổ chức phù hợp')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    expect(screen.getByText('Legal 0')).toBeInTheDocument();
    expect(
      apiFetch.mock.calls.filter(([path]) => path === '/api/v1/identity/organizations')
    ).toHaveLength(1);
  });
});
