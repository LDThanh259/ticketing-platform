import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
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
      return raw({ ticketId: TICKET.ticketId, showId: TICKET.showId, token: QR_TOKEN, kid: 'k1', expiresAt: '2031-01-01T00:00:00Z', seatLabel: 'B-3' });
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
            <Route path=":ticketId" element={<TicketDetailPage />} />
            <Route path=":ticketId/qr" element={<TicketQrPage />} />
          </Route>
        </Routes>
      </AccountLanguageProvider>
    </MemoryRouter>
  );
}

describe('TicketWalletPage', () => {
  it('lists separate purchases of the same event and collapses orders without prefetching QR', async () => {
    const other = { ...TICKET, ticketId: 'ticket-2', ordinal: 1, seatLabel: 'C-8', orderId: 'order-2' };
    fetchMock.mockImplementation((input: RequestInfo | URL) => String(input).includes('/api/v1/me/tickets')
      ? raw({ items: [TICKET, other], hasMore: false })
      : raw({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
    renderWallet();
    const first = await screen.findByRole('article', { name: 'Đơn hàng order-1' });
    const second = screen.getByRole('article', { name: 'Đơn hàng order-2' });
    expect(within(first).getByRole('button', { name: 'Thu gọn đơn hàng order-1' })).toHaveAttribute('aria-expanded', 'true');
    expect(within(second).queryByRole('link', { name: /Chi tiết & mã QR/ })).not.toBeInTheDocument();
    fireEvent.click(within(second).getByRole('button', { name: 'Mở rộng đơn hàng order-2' }));
    expect(within(second).getByRole('link', { name: /Chi tiết & mã QR/ })).toHaveAttribute('href', '/account/tickets/ticket-2?tab=all');
    expect(within(second).getByText('C-8')).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Thu gọn tất cả' }));
    expect(screen.queryByRole('link', { name: /Chi tiết & mã QR/ })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Mở rộng tất cả' }));
    expect(screen.getAllByRole('link', { name: /Chi tiết & mã QR/ })).toHaveLength(2);
    expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/qr'))).toBe(false);
  });

  it('opens the combined details and QR page for a ticket in another order', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/qr')) return raw({ ticketId: 'other-show-ticket', showId: 'show-2', token: QR_TOKEN, expiresAt: '2031-01-01T00:00:00Z' });
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [TICKET, { ...TICKET, orderId: 'order-2', ticketId: 'other-show-ticket', showId: 'show-2', eventName: 'Second show', seatLabel: 'D-4' }], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    });
    renderWallet();
    fireEvent.click(await screen.findByRole('button', { name: 'Mở rộng đơn hàng order-2' }));
    fireEvent.click(within(screen.getByRole('article', { name: 'Đơn hàng order-2' })).getByRole('link', { name: /Chi tiết & mã QR/ }));
    expect(await screen.findByTestId('qr-value')).toHaveTextContent(QR_TOKEN);
    const detail = screen.getByRole('region', { name: 'Chi tiết & mã QR' });
    expect(within(detail).getByRole('heading', { name: 'Second show' })).toBeVisible();
    expect(within(detail).getByText('D-4')).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(document.body.style.overflow).toBe('');
  });
  it('opens and dismisses the filter sheet and restores body scrolling', async () => {
    renderWallet();
    await screen.findByRole('heading', { name: 'Concert night' });
    fireEvent.click(screen.getByRole('button', { name: 'Bộ lọc' }));
    expect(screen.getByRole('dialog', { name: 'Bộ lọc' })).toBeInTheDocument();
    expect(document.body.style.overflow).toBe('hidden');
    fireEvent(screen.getByRole('dialog'), new Event('cancel', { bubbles: true, cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(document.body.style.overflow).toBe('');
    expect(screen.getByTestId('location')).toHaveTextContent('/account/tickets?tab=all');
  });

  it('preserves the already loaded tickets when a later page fails and can retry it', async () => {
    let pages = 0;
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      if (!String(input).includes('/api/v1/me/tickets')) return raw({ items: [], totalCount: 0, page: 1, pageSize: 20 });
      pages++;
      if (pages === 1) return raw({ items: [TICKET], hasMore: true, nextCursor: 'older' });
      if (pages === 2) return raw({ message: 'offline' }, 503);
      return raw({ items: [TICKET, { ...TICKET, ticketId: 'ticket-2', ordinal: 2 }], hasMore: false });
    });
    renderWallet();
    fireEvent.click(await screen.findByRole('button', { name: 'Tải thêm vé' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Không tải thêm được vé');
    expect(screen.getByRole('heading', { name: 'Concert night' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tải thêm vé' }));
    await screen.findByRole('link', { name: /Chi tiết & mã QR: Vé số 2/ });
    expect(screen.getAllByRole('link', { name: /Chi tiết & mã QR/ })).toHaveLength(2);
  });

  it('moves between tickets in the same order and fetches only the selected token', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/qr')) {
        const id = url.includes('/ticket-2/') ? 'ticket-2' : 'ticket-1';
        return raw({ ticketId: id, showId: TICKET.showId, token: `secret-${id}`, kid: 'k1', expiresAt: '2031-01-01T00:00:00Z' });
      }
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [TICKET, { ...TICKET, ticketId: 'ticket-2', ordinal: 2 }], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    });
    renderWallet('/account/tickets/ticket-1/qr?tab=all');
    expect(await screen.findByTestId('qr-value')).toHaveTextContent('secret-ticket-1');
    expect(screen.getByRole('button', { name: 'Vé trước' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Vé tiếp theo' }));
    await waitFor(() => expect(screen.getByTestId('qr-value')).toHaveTextContent('secret-ticket-2'));
    expect(screen.getByTestId('location')).toHaveTextContent('/ticket-2?tab=all');
    expect(screen.getByRole('button', { name: 'Vé tiếp theo' })).toBeDisabled();
  });

  it('rejects a mismatched QR response instead of displaying another ticket token', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/qr')) return raw({ ticketId: 'another-ticket', showId: 'another-show', token: QR_TOKEN });
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [TICKET], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    });
    renderWallet('/account/tickets/ticket-1/qr');
    await screen.findByRole('alert');
    expect(screen.queryByTestId('qr-value')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tải mã QR mới' })).toBeInTheDocument();
  });

  it('renders compact list data from the owner-scoped ticket API', async () => {
    renderWallet();
    expect(await screen.findByRole('heading', { name: 'Concert night' })).toBeTruthy();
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
    await screen.findByRole('heading', { name: 'Concert night' });
    fireEvent.click(screen.getByRole('button', { name: /Sắp tới/ }));
    expect(screen.getByTestId('location').textContent).toContain('tab=upcoming');
  });

  it('filters by the show date and keeps date filters while opening the ticket and QR', async () => {
    const showDate = new Date(TICKET.showStartAt);
    const dateValue = `${showDate.getFullYear()}-${String(showDate.getMonth() + 1).padStart(2, '0')}-${String(showDate.getDate()).padStart(2, '0')}`;
    renderWallet(`/account/tickets?tab=all&from=${dateValue}&to=${dateValue}`);

    expect(await screen.findByRole('heading', { name: 'Concert night' })).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: /Chi tiết & mã QR: Vé số 1/ }));
    await screen.findByRole('region', { name: 'Chi tiết & mã QR' });
    expect(screen.getByTestId('location').textContent).toContain(`from=${dateValue}`);

    await screen.findByTestId('qr-value');
    expect(screen.getByTestId('location').textContent).toContain(`/ticket-1?tab=all&from=${dateValue}&to=${dateValue}`);
  });

  it('filters the wallet by show date and can clear the range', async () => {
    renderWallet();
    await screen.findByRole('heading', { name: 'Concert night' });
    fireEvent.click(screen.getByRole('button', { name: 'Bộ lọc' }));
    fireEvent.change(screen.getByLabelText('Suất diễn từ ngày'), { target: { value: '2099-01-01' } });
    expect(await screen.findByText('Không có vé nào.')).toBeTruthy();
    expect(screen.getByTestId('location').textContent).toContain('from=2099-01-01');
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Xóa ngày lọc' }));
    fireEvent.click(screen.getByRole('button', { name: 'Áp dụng' }));
    expect(await screen.findByRole('heading', { name: 'Concert night' })).toBeTruthy();
  });

  it('refreshes the wallet while a paid order is waiting for ticket issuance', async () => {
    let ticketRequests = 0;
    const intervals: (() => void)[] = [];
    vi.spyOn(window, 'setInterval').mockImplementation((handler: TimerHandler) => {
      if (typeof handler === 'function') intervals.push(handler as () => void);
      return intervals.length as unknown as ReturnType<typeof window.setInterval>;
    });
    vi.spyOn(window, 'clearInterval').mockImplementation(() => undefined);
    const paidAt = new Date().toISOString();
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes('/api/v1/me/tickets')) {
        ticketRequests += 1;
        return ticketRequests === 1 ? raw({ items: [], hasMore: false }) : raw({ items: [TICKET], hasMore: false });
      }
      if (url.includes('/api/booking/orders')) {
        return raw({ items: [{ orderId: 'order-1', status: 'Paid', createdAt: paidAt, paidAt }], totalCount: 1, page: 1, pageSize: 20 });
      }
      return raw({});
    });
    renderWallet();

    expect(await screen.findByText('Đơn đã thanh toán. Ví sẽ tự làm mới khi vé được cấp.')).toBeTruthy();
    await act(async () => { intervals[intervals.length - 1]?.(); });
    expect(await screen.findByRole('heading', { name: 'Concert night' })).toBeTruthy();
    expect(ticketRequests).toBe(2);
  });

  it('checks later order pages before deciding no paid order is waiting for ticket issuance', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [], hasMore: false });
      if (url.includes('/api/booking/orders')) {
        const page = Number(new URL(url, window.location.origin).searchParams.get('page'));
        const items = page === 1
          ? Array.from({ length: 20 }, (_, index) => ({ orderId: `cancelled-${index}`, status: 'Cancelled' }))
          : [{ orderId: 'paid-order-later-page', status: 'Paid', createdAt: new Date().toISOString() }];
        return raw({ items, totalCount: 21, page, pageSize: 20 });
      }
      return raw({});
    });

    renderWallet();

    expect(await screen.findByText('Đơn đã thanh toán. Ví sẽ tự làm mới khi vé được cấp.')).toBeTruthy();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/booking/orders?page=2&pageSize=20'))).toBe(true);
  });

  it('bounds issuance lookup to the 60 newest orders', async () => {
    const requestedPages: number[] = [];
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [], hasMore: false });
      if (url.includes('/api/booking/orders')) {
        const page = Number(new URL(url, window.location.origin).searchParams.get('page'));
        requestedPages.push(page);
        return raw({
          items: Array.from({ length: 20 }, (_, index) => ({ orderId: `cancelled-${page}-${index}`, status: 'Cancelled' })),
          totalCount: 1000,
          page,
          pageSize: 20,
        });
      }
      return raw({});
    });

    renderWallet();

    expect(await screen.findByRole('link', { name: 'Khám phá sự kiện' })).toBeTruthy();
    expect(requestedPages).toEqual([1, 2, 3]);
  });

  it('shows ticket details from a direct link and loads older pages until found', async () => {
    const older = { ...TICKET, ticketId: 'ticket-older', ordinal: 2 };
    let requests = 0;
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      if (String(input).endsWith('/qr')) return raw({ ticketId: older.ticketId, showId: older.showId, token: QR_TOKEN, expiresAt: '2031-01-01T00:00:00Z' });
      if (String(input).includes('/api/v1/me/tickets')) {
        requests += 1;
        return requests === 1
          ? raw({ items: [], nextCursor: 'older', hasMore: true })
          : raw({ items: [older], nextCursor: null, hasMore: false });
      }
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
    });
    renderWallet('/account/tickets/ticket-older');
    const detail = await screen.findByRole('region', { name: 'Chi tiết & mã QR' });
    expect(within(detail).getByText('ticket-older')).toBeTruthy();
    expect(within(detail).getByText('City Hall')).toBeTruthy();
    expect(requests).toBe(2);
  });

  it('redirects the old URL with replace semantics', async () => {
    renderWallet('/my-tickets');
    expect(await screen.findByRole('heading', { name: 'Vé của tôi' })).toBeTruthy();
    expect(screen.getByTestId('location').textContent).toBe('/account/tickets');
  });

  it('opens a combined detail page with no-store and keeps its token out of URLs and storage', async () => {
    renderWallet('/account/tickets/ticket-1/qr');
    expect(await screen.findByTestId('qr-value')).toBeTruthy();
    expect(screen.getByRole('region', { name: 'Mã QR vào cổng' })).toBeTruthy();
    const qrRequest = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/api/v1/me/tickets/ticket-1/qr'));
    expect(qrRequest?.[1]?.cache).toBe('no-store');
    const storedValues = [sessionStorage, localStorage]
      .flatMap((storage) => Array.from({ length: storage.length }, (_, index) => storage.getItem(storage.key(index) ?? '') ?? ''))
      .join('\n');
    expect(storedValues).not.toContain(QR_TOKEN);
    expect(screen.getByTestId('location').textContent).not.toContain(QR_TOKEN);
    expect(fetchMock.mock.calls.every(([url]) => !String(url).includes(QR_TOKEN))).toBe(true);
  });

  it('retries QR loading after a server error', async () => {
    let qrRequests = 0;
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/qr')) {
        qrRequests += 1;
        return qrRequests === 1
          ? raw({ errorCode: 'QR_NOT_CONFIGURED' }, 503)
          : raw({ ticketId: TICKET.ticketId, showId: TICKET.showId, token: QR_TOKEN, kid: 'k1', expiresAt: '2031-01-01T00:00:00Z' });
      }
      if (url.includes('/api/v1/me/tickets')) return raw({ items: [TICKET], hasMore: false });
      if (url.includes('/api/booking/orders')) return raw({ items: [], totalCount: 0, page: 1, pageSize: 100 });
      return raw({});
    });
    renderWallet('/account/tickets/ticket-1/qr');
    expect(await screen.findByRole('alert')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Tải mã QR mới' }));
    expect(await screen.findByTestId('qr-value')).toBeTruthy();
    expect(qrRequests).toBe(2);
  });

  it('hides the QR in the background and requires a fresh code on return', async () => {
    renderWallet('/account/tickets/ticket-1/qr');
    expect(await screen.findByTestId('qr-value')).toBeTruthy();
    const hidden = vi.spyOn(document, 'hidden', 'get');
    hidden.mockReturnValue(true);
    fireEvent(document, new Event('visibilitychange'));
    expect(screen.queryByTestId('qr-value')).toBeNull();
    expect(screen.getByText(/mã QR đã được ẩn/i)).toBeTruthy();
    hidden.mockRestore();
    fireEvent.click(screen.getByRole('button', { name: 'Tải mã QR mới' }));
    expect(await screen.findByTestId('qr-value')).toBeTruthy();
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

  it('keeps revoked ticket details available without requesting a QR', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => String(input).includes('/api/v1/me/tickets')
      ? raw({ items: [{ ...TICKET, status: 'Revoked' }], hasMore: false })
      : raw({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
    renderWallet('/account/tickets/ticket-1');
    expect(await screen.findByRole('alert')).toHaveTextContent('Vé đã bị thu hồi');
    expect(screen.getByText('ticket-1')).toBeVisible();
    expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/qr'))).toBe(false);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('does not display an expired QR and offers a fresh code on the same detail page', async () => {
    fetchMock.mockImplementation((input: RequestInfo | URL) => {
      if (String(input).endsWith('/qr')) return raw({ ticketId: TICKET.ticketId, showId: TICKET.showId, token: QR_TOKEN, expiresAt: '2000-01-01T00:00:00Z' });
      if (String(input).includes('/api/v1/me/tickets')) return raw({ items: [TICKET], hasMore: false });
      return raw({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    });
    renderWallet('/account/tickets/ticket-1');
    expect(await screen.findByText('Mã QR đã hết hạn. Tải mã mới để vào cổng.')).toBeVisible();
    expect(screen.queryByTestId('qr-value')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tải mã QR mới' })).toBeVisible();
  });

  it('never labels tickets as used because admission status is absent', async () => {
    renderWallet();
    await screen.findByRole('heading', { name: 'Concert night' });
    expect(screen.queryByText(/đã dùng|đã soát/i)).toBeNull();
  });

  it('returns from the combined detail page to the order list', async () => {
    renderWallet('/account/tickets/ticket-1/qr');
    await screen.findByTestId('qr-value');
    fireEvent.click(screen.getByRole('button', { name: 'Quay lại vé của tôi' }));
    await waitFor(() => expect(screen.getByTestId('location').textContent).toBe('/account/tickets'));
  });
});
