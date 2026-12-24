import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrganizerTicketsManagementPage } from './OrganizerPortfolioOverviewPage';

const { getPortfolioAttendees, getPortfolioOverview } = vi.hoisted(() => ({
  getPortfolioAttendees: vi.fn(),
  getPortfolioOverview: vi.fn(),
}));

vi.mock('../shared/organizerApi', () => ({ organizerApi: { getPortfolioAttendees, getPortfolioOverview } }));
vi.mock('../shared/auth', () => ({
  useAuth: () => ({ hasPermission: () => true, logout: vi.fn(() => Promise.resolve()) }),
}));
vi.mock('./OrganizerLayout', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./OrganizerLayout')>();
  return { ...actual, default: ({ children }: { children: React.ReactNode }) => <div>{children}</div> };
});

const ticket = {
  ticketId: '77c0e4aa-1111-2222-3333-444455556666',
  showId: 'show-1',
  orderId: 'a3f9c2d1-0000-0000-0000-000000000000',
  seatLabel: 'A-12',
  status: 0,
  issuedAt: '2026-12-20T01:14:00Z',
  checkedIn: false,
  buyerEmail: 'minh***@yahoo.com',
  eventId: 'event-1',
  eventTitle: 'Đêm nhạc mùa đông',
  showStartAt: '2026-12-31T13:00:00Z',
};

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/my-events/tickets']}>
      <Routes>
        <Route path="/my-events/tickets" element={<OrganizerTicketsManagementPage />} />
        <Route path="/my-events/:eventId/attendees" element={<p>event attendees route</p>} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('Tra cứu vé (tầng tổ chức)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    getPortfolioOverview.mockRejectedValue(new Error('no reports access'));
    getPortfolioAttendees.mockResolvedValue({
      events: [{ eventId: 'event-1', title: 'Đêm nhạc mùa đông', timeZone: 'Asia/Ho_Chi_Minh' }],
      tickets: { items: [ticket], totalCount: 1, page: 1, pageSize: 25 },
    });
  });

  it('mở chi tiết vé tại chỗ thay vì nhảy vào sự kiện', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Tra cứu vé' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Mở check-in' })).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Xem vé 77C0E4AA' }));
    const drawer = await screen.findByRole('dialog', { name: '77C0E4AA' });
    expect(within(drawer).getByText('A-12')).toBeInTheDocument();
    expect(within(drawer).getByText('Chưa vào cổng')).toBeInTheDocument();

    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('chỉ sang sự kiện khi bấm nút ghi rõ "Mở trong sự kiện"', async () => {
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Xem vé 77C0E4AA' }));
    const drawer = await screen.findByRole('dialog', { name: '77C0E4AA' });
    fireEvent.click(within(drawer).getByRole('link', { name: /Mở trong sự kiện/ }));

    expect(await screen.findByText('event attendees route')).toBeInTheDocument();
  });
});
