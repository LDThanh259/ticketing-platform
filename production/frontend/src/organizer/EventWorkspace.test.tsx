import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventWorkspace from './EventWorkspace';
import { setCurrentOrganizationId } from '../shared/organizationContext';

const { apiFetch } = vi.hoisted(() => ({ apiFetch: vi.fn() }));

const granted = new Set([
  'catalog.events.reports.read',
  'catalog.events.attendees.read',
]);

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => granted.has(key),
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

function renderWorkspace() {
  return render(
    <MemoryRouter initialEntries={['/my-events/e-1/reports']}>
      <Routes>
        <Route path="/my-events" element={<Probe />} />
        <Route path="/my-events/:eventId" element={<><EventWorkspace eventId="e-1" title="Đêm nhạc" activeTab="overview"><span>nội dung</span></EventWorkspace><Probe /></>} />
        <Route path="/my-events/e-2/reports" element={<Probe />} />
        <Route path="/my-events/:eventId/reports" element={<><EventWorkspace eventId="e-1" title="Đêm nhạc" activeTab="reports"><span>nội dung</span></EventWorkspace><Probe /></>} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('EventWorkspace sidebar', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    granted.add('catalog.events.reports.read');
    granted.add('catalog.events.attendees.read');
    apiFetch.mockResolvedValue([]);
    currentPath = '';
  });

  it('"Tất cả sự kiện" đưa về danh sách sự kiện', async () => {
    renderWorkspace();
    // Một liên kết ở sidebar (desktop), một ở header mobile — cả hai cùng về danh sách.
    const links = await screen.findAllByRole('link', { name: 'Tất cả sự kiện' });
    expect(links.map((link) => link.getAttribute('href'))).toEqual(['/my-events', '/my-events']);
    fireEvent.click(links[0]);
    await waitFor(() => expect(currentPath).toBe('/my-events'));
  });

  it('sidebar là menu của sự kiện, không chạy song song menu tổ chức', async () => {
    renderWorkspace();

    const nav = await screen.findByRole('navigation', { name: 'Mục sự kiện' });
    expect(within(nav).getByRole('link', { name: 'Báo cáo' })).toHaveAttribute('aria-current', 'page');
    expect(screen.queryByRole('button', { name: 'Sự kiện' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Đơn hàng' })).toBeNull();
    expect(screen.getByRole('heading', { level: 1, name: 'Báo cáo' })).toBeInTheDocument();
  });

  it('mở báo cáo bằng mục trong sidebar sự kiện', async () => {
    renderWorkspace();

    const link = await screen.findByRole('link', { name: 'Báo cáo' });
    expect(link).toHaveAttribute('href', '/my-events/e-1/reports');
  });
});

describe('EventWorkspace phân quyền mục', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    currentPath = '';
  });

  it('ẩn Khách tham dự khi thiếu quyền người tham dự', async () => {
    granted.clear();
    granted.add('catalog.events.reports.read');
    renderWorkspace();

    await screen.findByRole('link', { name: 'Tổng quan sự kiện' });
    expect(screen.queryByRole('link', { name: 'Khách tham dự' })).toBeNull();
    expect(screen.getByRole('link', { name: 'Báo cáo' })).toBeInTheDocument();
  });

  it('ẩn Tổng quan và Báo cáo khi chỉ có quyền người tham dự', async () => {
    granted.clear();
    granted.add('catalog.events.attendees.read');
    renderWorkspace();

    await screen.findByRole('link', { name: 'Khách tham dự' });
    expect(screen.queryByRole('link', { name: 'Tổng quan sự kiện' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Báo cáo' })).toBeNull();
  });

  it.each([
    'identity.users.read.org',
    'identity.roles.manage.org',
    'identity.organizations.read.global',
    'identity.organizations.manage.global',
  ])('shows organization members for %s and keeps the event org in its link', async (permission) => {
    granted.clear();
    granted.add(permission);
    render(<MemoryRouter initialEntries={['/org/org-2/events/e-4']}><Routes>
      <Route path="/org/:orgId/events/:eventId" element={<EventWorkspace eventId="e-4" title="Event" activeTab="overview"><span>content</span></EventWorkspace>} />
    </Routes></MemoryRouter>);

    const team = await screen.findByRole('link', { name: 'Thành viên tổ chức' });
    expect(team).toHaveAttribute('href', '/org/org-2/events/e-4/team');
  });

  it('không có quyền nào thì nói rõ thay vì để trang trắng', async () => {
    granted.clear();
    renderWorkspace();

    expect(await screen.findByText(/Bạn chưa có quyền xem mục này/)).toBeInTheDocument();
    expect(screen.queryByRole('navigation', { name: 'Mục sự kiện' })).toBeNull();
  });
});

describe('EventWorkspace trên mobile', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    granted.add('catalog.events.reports.read');
    granted.add('catalog.events.attendees.read');
    apiFetch.mockResolvedValue([]);
    currentPath = '';
  });

  it('ô "Chọn mục" mở sheet các mục theo nhóm và đi tới mục được chọn', async () => {
    renderWorkspace();

    fireEvent.click(await screen.findByRole('button', { name: /Báo cáo.*mục/ }));
    const sheet = await screen.findByRole('dialog', { name: 'Chuyển mục trong sự kiện' });
    expect(within(sheet).getByText('Bán vé')).toBeInTheDocument();
    expect(within(sheet).getByRole('link', { name: 'Báo cáo' })).toHaveAttribute('aria-current', 'page');

    fireEvent.click(within(sheet).getByRole('link', { name: 'Tổng quan sự kiện' }));
    await waitFor(() => expect(currentPath).toBe('/my-events/e-1'));
    expect(screen.queryByRole('dialog', { name: 'Chuyển mục trong sự kiện' })).toBeNull();
  });

  it('không dùng hamburger trong sự kiện', async () => {
    renderWorkspace();
    await screen.findByRole('navigation', { name: 'Mục sự kiện' });
    expect(screen.queryByRole('button', { name: 'Mở menu' })).toBeNull();
  });

  it('sheet đổi sự kiện giữ nguyên mục đang xem', async () => {
    setCurrentOrganizationId('org-1');
    const event = (id: string, title: string) => ({ id, title, status: 2, startAt: '2099-01-01T13:00:00Z', endAt: '2099-01-01T15:00:00Z', timeZone: 'Asia/Ho_Chi_Minh', shows: [] });
    apiFetch.mockImplementation((url: string) => Promise.resolve(url.startsWith('/api/catalog/events/mine?')
      ? { items: [event('e-1', 'Đêm nhạc'), event('e-2', 'Hòa nhạc')], totalCount: 2, pageNumber: 1, pageSize: 100 }
      : []));
    renderWorkspace();

    fireEvent.click(await screen.findByRole('button', { name: 'Đổi sự kiện' }));
    const sheet = await screen.findByRole('dialog', { name: 'Đổi sự kiện' });
    expect(within(sheet).getByRole('button', { name: /Đêm nhạc/ })).toHaveAttribute('aria-current', 'true');
    fireEvent.click(within(sheet).getByRole('button', { name: /Hòa nhạc/ }));

    await waitFor(() => expect(currentPath).toBe('/my-events/e-2/reports'));
  });
});
