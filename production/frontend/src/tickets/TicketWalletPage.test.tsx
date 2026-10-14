import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AccountLanguageProvider } from '../auth/AccountSettingsContext';
import { TicketDetailPage, TicketQrPage, TicketWalletListPage, TicketWalletPage } from './TicketWalletPage';

vi.mock('qrcode.react', () => ({
  QRCodeCanvas: ({ value }: { value: string }) => <div data-testid="qr-value">{value}</div>,
}));

const TICKET = {
  ticketId: 'ticket-1', orderId: 'order-1', orderItemId: 'item-1', ordinal: 1,
  showId: 'show-1', status: 'Issued', tokenVersion: 1, seatLabel: 'B-3', sectionId: 'section-1',
  eventName: 'Concert night', showStartAt: new Date(Date.now() + 5 * 86_400_000).toISOString(),
  venueName: 'City Hall', createdAt: '2026-10-01T09:00:00Z',
};
const QR_TOKEN = 'header.payload.signature-do-not-leak';
const raw = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
  status, headers: { 'Content-Type': 'application/json' },
});
const fetchMock = vi.fn();

beforeEach(() => {
  sessionStorage.clear();
  localStorage.clear();
  localStorage.setItem('ticketbox.account.locale', 'vi');
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = String(input);
    if (url.includes('/api/v1/me/tickets') && url.endsWith('/qr')) {
      return raw({ ticketId: TICKET.ticketId, showId: TICKET.showId, token: QR_TOKEN, kid: 'k1', expiresAt: '2026-10-01T09:00:00Z', seatLabel: 'B-3' });
    }
    if (url.includes('/api/v1/me/tickets')) return raw({ items: [TICKET], nextCursor: null, hasMore: false });
    if (url.includes('/api/booking/orders')) return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    return raw({});
  });
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

function Location() {
  const { pathname, search } = useLocation();
  return <output data-testid="location">{pathname}{search}</output>;
}

function renderWallet(initial = '/account/tickets?tab=all') {
  return render(
    <MemoryRouter initialEntries={[initial]}>
      <AccountLanguageProvider>
        <Location />
        <Routes>
          <Route path="/my-tickets" element={<Navigate to="/account/tickets" replace />} />
          <Route path="/account/tickets" element={<TicketWalletPage />}>
            <Route index element={<TicketWalletListPage />} />
            <Route path=":ticketId" element={<TicketDetailPage />}>
              <Route path="qr" element={<TicketQrPage />} />
            </Route>
          </Route>
        </Routes>
      </AccountLanguageProvider>
    </MemoryRouter>
  );
}

describe('TicketWalletPage', () => {
  it('renders compact list data from the owner-scoped ticket API', async () => {
    renderWallet();
    expect(await screen.findByText('Concert night')).toBeTruthy();
    expect(screen.getByText('B-3')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Vé của tôi' })).toBeTruthy();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/v1/me/tickets'))).toBe(true);
  });

  it('keeps a ticket with a missing seat snapshot without claiming it is GA', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [{ ...TICKET, seatLabel: null, sectionId: null }], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    });
    renderWallet();
    expect(await screen.findByText('Chưa có dữ liệu ghế')).toBeTruthy();
    expect(screen.queryByText(/GA/i)).toBeNull();
  });

  it('offers upcoming, started, and revoked tabs through the URL', async () => {
    renderWallet();
    await screen.findByText('Concert night');
    fireEvent.click(screen.getByRole('button', { name: /Sắp tới/ }));
    expect(screen.getByTestId('location').textContent).toContain('tab=upcoming');
  });

  it('shows ticket details from a direct link and loads older pages until found', async () => {
    const older = { ...TICKET, ticketId: 'ticket-older', ordinal: 2 };
    let requests = 0;
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      if (String(input).includes('/api/v1/me/tickets')) {
        requests += 1;
        return requests === 1
          ? raw({ items: [], nextCursor: 'older', hasMore: true })
          : raw({ items: [older], nextCursor: null, hasMore: false });
      }
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    });
    renderWallet('/account/tickets/ticket-older');
    expect(await screen.findByText('ticket-older')).toBeTruthy();
    expect(screen.getByText('City Hall')).toBeTruthy();
    expect(requests).toBe(2);
  });

  it('redirects the old URL with replace semantics', async () => {
    renderWallet('/my-tickets');
    expect(await screen.findByRole('heading', { name: 'Vé của tôi' })).toBeTruthy();
    expect(screen.getByTestId('location').textContent).toBe('/account/tickets');
  });

  it('opens a route-based QR modal with no-store and keeps its token out of URLs and storage', async () => {
    renderWallet('/account/tickets/ticket-1/qr');
    expect(await screen.findByTestId('qr-value')).toBeTruthy();
    expect(screen.getByRole('dialog', { name: 'Mã QR vào cổng' })).toBeTruthy();
    const qrRequest = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/api/v1/me/tickets/ticket-1/qr'));
    expect(qrRequest?.[1]?.cache).toBe('no-store');
    const storedValues = [sessionStorage, localStorage]
      .flatMap((storage) => Array.from({ length: storage.length }, (_, index) => storage.getItem(storage.key(index) ?? '') ?? ''))
      .join('\n');
    expect(storedValues).not.toContain(QR_TOKEN);
    expect(screen.getByTestId('location').textContent).not.toContain(QR_TOKEN);
    expect(fetchMock.mock.calls.every(([url]) => !String(url).includes(QR_TOKEN))).toBe(true);
  });

  it('does not offer QR for a revoked ticket', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      if (String(input).includes('/api/v1/me/tickets')) return raw({ items: [{ ...TICKET, status: 'Revoked' }], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    });
    renderWallet();
    expect((await screen.findAllByText('Đã thu hồi')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('link', { name: 'Mở mã QR' })).toBeNull();
  });

  it('never labels tickets as used because admission status is absent', async () => {
    renderWallet();
    await screen.findByText('Concert night');
    expect(screen.queryByText(/đã dùng|đã soát/i)).toBeNull();
  });

  it('returns from the QR modal to the ticket detail route when closed', async () => {
    renderWallet('/account/tickets/ticket-1/qr');
    await screen.findByTestId('qr-value');
    fireEvent.click(screen.getByRole('button', { name: 'Đóng' }));
    await waitFor(() => expect(screen.getByTestId('location').textContent).toBe('/account/tickets/ticket-1'));
  });
});
