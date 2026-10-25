import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventWorkspace from './EventWorkspace';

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

  it('"Sự kiện của tôi" điều hướng thật thay vì bấm không phản hồi', async () => {
    renderWorkspace();
    const button = await screen.findByRole('button', { name: /Sự kiện của tôi/ });

    // Đây là điều kiện tiên quyết: nút KHÔNG được disabled.
    expect(button).toBeEnabled();
    fireEvent.click(button);
    await waitFor(() => expect(currentPath).toBe('/my-events'));
  });

  it('sidebar tô sáng "Sự kiện của tôi", không phải "Quản lý báo cáo"', async () => {
    renderWorkspace();

    // Workspace là nội dung CỦA một sự kiện trong danh sách. Báo cáo chỉ là tab cấp hai.
    // Nếu sidebar tô sáng "Quản lý báo cáo" ở cả ba tab thì sidebar và tab trong trang
    // sẽ chỉ về hai hướng khác nhau.
    const mine = await screen.findByRole('button', { name: /Sự kiện của tôi/ });
    expect(mine).toHaveClass('text-[#22c55e]');
    expect(screen.queryByRole('button', { name: /Quản lý báo cáo/ })).toBeNull();
  });

  it('báo cáo vẫn mở được qua tab cấp hai trong workspace', async () => {
    renderWorkspace();

    const tab = await screen.findByRole('link', { name: 'Báo cáo' });
    expect(tab).toHaveAttribute('href', '/my-events/e-1/reports');
  });
});

describe('EventWorkspace phân quyền tab', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    currentPath = '';
  });

  it('ẩn tab Thành viên khi thiếu quyền người tham dự', async () => {
    // Route /attendees bị guard bằng catalog.events.attendees.read — hiện tab thì bấm là
    // bị chặn, tệ hơn là không thấy.
    granted.clear();
    granted.add('catalog.events.reports.read');
    renderWorkspace();

    await screen.findByRole('link', { name: 'Tổng quan' });
    expect(screen.queryByRole('link', { name: 'Khách tham dự' })).toBeNull();
    expect(screen.getByRole('link', { name: 'Báo cáo' })).toBeInTheDocument();
  });

  it('ẩn Tổng quan và Báo cáo khi chỉ có quyền người tham dự', async () => {
    granted.clear();
    granted.add('catalog.events.attendees.read');
    renderWorkspace();

    await screen.findByRole('link', { name: 'Khách tham dự' });
    expect(screen.queryByRole('link', { name: 'Tổng quan' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Báo cáo' })).toBeNull();
  });

  it.each([
    'identity.users.read.org',
    'identity.roles.manage.org',
    'identity.organizations.read.global',
    'identity.organizations.manage.global',
  ])('shows the Team tab for %s and keeps the event org in its link', async (permission) => {
    granted.clear();
    granted.add(permission);
    render(<MemoryRouter initialEntries={['/org/org-2/events/e-4']}><Routes>
      <Route path="/org/:orgId/events/:eventId" element={<EventWorkspace eventId="e-4" title="Event" activeTab="overview"><span>content</span></EventWorkspace>} />
    </Routes></MemoryRouter>);

    const team = await screen.findByRole('link', { name: 'Thành viên' });
    expect(team).toHaveAttribute('href', '/org/org-2/events/e-4/team');
  });

  it('không có quyền nào thì nói rõ thay vì để trang trắng', async () => {
    granted.clear();
    renderWorkspace();

    expect(await screen.findByText(/Bạn chưa có quyền xem mục này/)).toBeInTheDocument();
    expect(screen.queryByRole('navigation', { name: 'Mục sự kiện' })).toBeNull();
  });
});
