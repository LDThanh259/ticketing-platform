import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import OrganizerLayout from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';

const { apiFetch, hasPermission } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  hasPermission: vi.fn((_key: string) => true),
}));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission,
    logout: vi.fn(),
    session: { authenticated: true, subject: 'internal-user-id', userName: 'an@example.com' },
  }),
}));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'An Nguyễn' }));

let currentPath = '';

function Probe() {
  const location = useLocation();
  currentPath = `${location.pathname}${location.search}`;
  return null;
}

function renderLayout(activeItem: OrganizerNavItem, onNavigate?: (item: OrganizerNavItem) => void) {
  return render(
    <MemoryRouter initialEntries={['/']}>
      <Routes>
        <Route path="/" element={
          <OrganizerLayout activeItem={activeItem} title="Tiêu đề" onNavigate={onNavigate}>
            <span>nội dung</span>
          </OrganizerLayout>
        } />
        <Route path="/my-events" element={<Probe />} />
        <Route path="/my-events/members" element={<Probe />} />
        <Route path="/admin/orgs" element={<Probe />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('OrganizerLayout sidebar', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([{ id: 'org-1', displayName: 'Organizer One' }]);
    localStorage.removeItem('ticketing.currentOrganizationId');
    hasPermission.mockReturnValue(true);
    currentPath = '';
  });

  it('mục có đường đi mặc định thì tự điều hướng, không cần onNavigate', async () => {
    renderLayout('events');
    const button = await screen.findByRole('button', { name: /Sự kiện của tôi/ });

    expect(button).toBeEnabled();
    fireEvent.click(button);
    await waitFor(() => expect(currentPath).toBe('/my-events'));
  });

  it('opens the common members page for the selected organization', async () => {
    renderLayout('events');
    const button = await screen.findByRole('button', { name: 'Thành viên tổ chức' });

    fireEvent.click(button);
    await waitFor(() => expect(currentPath).toBe('/admin/orgs?orgId=org-1'));
  });

  it.each([
    'identity.users.read.org',
    'identity.roles.manage.org',
    'identity.organizations.read.global',
    'identity.organizations.manage.global',
  ])('shows the members link when %s is granted', async (permission) => {
    hasPermission.mockImplementation((key: string) => key === permission);
    renderLayout('events');

    expect(await screen.findByRole('button', { name: 'Thành viên tổ chức' })).toBeInTheDocument();
  });

  it('không hiện mục điều khoản đã bị loại khỏi menu', async () => {
    renderLayout('terms');
    await screen.findByRole('button', { name: /Sự kiện của tôi/ });
    expect(screen.queryByRole('button', { name: /Điều khoản/ })).toBeNull();
  });

  it('onNavigate được ưu tiên khi có', async () => {
    const onNavigate = vi.fn();
    renderLayout('events', onNavigate);

    fireEvent.click(await screen.findByRole('button', { name: /Sự kiện của tôi/ }));

    expect(onNavigate).toHaveBeenCalledWith('events');
  });

  it('không hiện mục báo cáo đã bị loại khỏi menu', async () => {
    renderLayout('reports');
    await screen.findByRole('button', { name: /Sự kiện của tôi/ });
    const nav = screen.getByRole('navigation');
    expect(within(nav).queryByRole('button', { name: /Báo cáo/ })).toBeNull();
    expect(within(nav).getAllByRole('button').every((button) => !button.hasAttribute('disabled'))).toBe(true);
  });

  it('replaces a raw organization field token with a clear fallback label', async () => {
    apiFetch.mockResolvedValue([{ id: 'org-1', displayName: 'orgLegalname' }]);
    renderLayout('events');

    const selector = await screen.findByRole('combobox', { name: 'Tổ chức' });
    expect(within(selector).getByRole('option', { name: 'Ban tổ chức' })).toBeInTheDocument();
    expect(within(selector).queryByRole('option', { name: 'orgLegalname' })).toBeNull();
  });

  it('opens a mobile navigation drawer and closes it with Escape', async () => {
    renderLayout('events');
    fireEvent.click(screen.getByRole('button', { name: 'Mở menu' }));
    expect(await screen.findByRole('dialog', { name: 'Điều hướng ban tổ chức' })).toBeInTheDocument();

    fireEvent.keyDown(document, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Điều hướng ban tổ chức' })).toBeNull());
  });
});
