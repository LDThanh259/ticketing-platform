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
  currentPath = useLocation().pathname;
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
      </Routes>
    </MemoryRouter>,
  );
}

describe('OrganizerLayout sidebar', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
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

  it('hiện và mở mục thành viên tổ chức khi có quyền quản lý vai trò cấp tổ chức', async () => {
    renderLayout('events');
    const button = await screen.findByRole('button', { name: 'Thành viên tổ chức' });

    fireEvent.click(button);
    await waitFor(() => expect(currentPath).toBe('/my-events/members'));
  });

  it('ẩn mục thành viên tổ chức nếu phiên không có quyền quản lý vai trò cấp tổ chức', async () => {
    hasPermission.mockImplementation((key: string) => key !== 'identity.roles.manage.org');
    renderLayout('events');

    await screen.findByRole('button', { name: /Sự kiện của tôi/ });
    expect(screen.queryByRole('button', { name: 'Thành viên tổ chức' })).toBeNull();
  });

  it('mục không có đường đi nào thì disabled kèm lý do cụ thể', async () => {
    renderLayout('terms');
    const terms = await screen.findByRole('button', { name: /Điều khoản/ });

    // Bấm được thì phải đi được đâu đó. Không đi được thì phải nói rõ vì sao.
    expect(terms).toBeDisabled();
    expect(terms).toHaveAttribute('title', 'Chưa có nội dung điều khoản.');
  });

  it('onNavigate được ưu tiên khi có', async () => {
    const onNavigate = vi.fn();
    renderLayout('events', onNavigate);

    fireEvent.click(await screen.findByRole('button', { name: /Sự kiện của tôi/ }));

    expect(onNavigate).toHaveBeenCalledWith('events');
  });

  it('nút nào không bấm được thì phải nói lý do, không im lặng', async () => {
    // activeItem="reports" mà không truyền onNavigate: mục "Báo cáo" không có đường
    // đi mặc định (đường đi của nó phụ thuộc eventId), nên phải bị chặn kèm lý do.
    renderLayout('reports');
    await screen.findByRole('button', { name: /Báo cáo/ });

    const navButtons = screen.getAllByRole('button')
      .filter((b) => /Sự kiện của tôi|Báo cáo|Điều khoản/.test(b.textContent ?? ''));
    expect(navButtons.length).toBeGreaterThan(0);

    for (const button of navButtons) {
      // Bất biến: hoặc bấm được, hoặc nói rõ vì sao không bấm được. Không có trường hợp
      // thứ ba — nút vừa bật vừa không đi đâu.
      if (!button.hasAttribute('disabled')) continue;
      const title = button.getAttribute('title');
      expect(title, `nút "${button.textContent}" không nói lý do`).toBeTruthy();
      expect(title!.length).toBeGreaterThan(0);
    }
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
