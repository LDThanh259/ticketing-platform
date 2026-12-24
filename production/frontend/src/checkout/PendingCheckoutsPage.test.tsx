import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { PendingCheckoutView } from '../shared/bookingApi';
import { checkoutStorage } from './checkoutStorage';
import { PendingCheckoutsPage } from './PendingCheckoutsPage';
import { canResume, pendingRemainingMs, prepareResume } from './pendingCheckouts';

const SERVER_NOW = '2026-12-24T10:00:00.000Z';
const at = (ms: number) => new Date(Date.parse(SERVER_NOW) + ms).toISOString();

function item(overrides: Partial<PendingCheckoutView>): PendingCheckoutView {
  return {
    holdId: 'hold-1', orderId: null, stage: 'BuyerInfo', status: 'Active',
    expiresAt: at(5 * 60_000), createdAt: at(-10 * 60_000),
    eventId: 'event-1', showId: 'show-1', eventName: 'Đêm nhạc mùa đông',
    showStartAt: '2026-12-31T13:00:00Z', venueName: 'Nhà hát Bến Thành',
    currency: 'VND', amountMinor: 700_000, amountIsEstimate: true,
    lines: [{ ticketTypeName: 'Phổ thông', quantity: 2, unitPriceMinor: 350_000, seatLabels: [] }],
    ...overrides,
  };
}

const raw = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
  status, headers: { 'Content-Type': 'application/json' },
});
const fetchMock = vi.fn();

function Location() {
  const { pathname } = useLocation();
  return <output data-testid="location">{pathname}</output>;
}

function renderPage(items: PendingCheckoutView[]) {
  fetchMock.mockImplementation((input: RequestInfo | URL) =>
    String(input).includes('/api/booking/pending-checkouts')
      ? raw({ items, serverTime: SERVER_NOW })
      : raw({}));
  return render(
    <MemoryRouter initialEntries={['/account/pending']}>
      <Location />
      <Routes>
        <Route path="/account/pending" element={<PendingCheckoutsPage />} />
        <Route path="/checkout/:holdId" element={<p>checkout</p>} />
      </Routes>
    </MemoryRouter>,
  );
}

beforeEach(() => {
  sessionStorage.clear();
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

describe('pendingCheckouts', () => {
  it('counts down from server time and never resumes an expired item', () => {
    const loadedAt = 1_000;
    const active = item({});
    expect(pendingRemainingMs(active, SERVER_NOW, loadedAt, loadedAt + 60_000)).toBe(4 * 60_000);
    expect(pendingRemainingMs(active, SERVER_NOW, loadedAt, loadedAt + 6 * 60_000)).toBe(0);
    expect(pendingRemainingMs(item({ status: 'Expired' }), SERVER_NOW, loadedAt, loadedAt)).toBe(0);
    expect(canResume(active, 0)).toBe(false);
    expect(canResume(item({ showId: null }), 60_000)).toBe(false);
    expect(canResume(active, 60_000)).toBe(true);
  });

  it('writes the pointers CheckoutPage restores from', () => {
    checkoutStorage.rememberOrder({ orderId: 'stale-order', holdId: 'other-hold' });
    expect(prepareResume(item({}))).toBe('/checkout/hold-1');
    expect(checkoutStorage.hold()).toEqual({ holdId: 'hold-1', showId: 'show-1', eventId: 'event-1' });
    expect(checkoutStorage.order()).toBeNull();

    prepareResume(item({ holdId: 'hold-2', orderId: 'order-2', stage: 'Payment', status: 'PendingPayment' }));
    expect(checkoutStorage.order()).toEqual({ orderId: 'order-2', holdId: 'hold-2' });
  });
});

describe('PendingCheckoutsPage', () => {
  it('lists each step left with a countdown and resumes the payment step', async () => {
    renderPage([
      item({ holdId: 'hold-pay', orderId: 'order-pay', stage: 'Payment', status: 'PendingPayment',
        eventName: 'La Maritza', amountMinor: 2_572_800, amountIsEstimate: false }),
      item({ holdId: 'hold-info', eventName: 'Workshop gốm' }),
    ]);

    const payment = (await screen.findByRole('heading', { name: 'La Maritza' })).closest('article')!;
    expect(within(payment).getByText('Chờ thanh toán')).toBeTruthy();
    expect(within(payment).getByText('Còn bước Thanh toán')).toBeTruthy();
    expect(within(payment).getByText('Tổng thanh toán, đã gồm phí')).toBeTruthy();
    expect(within(payment).getByLabelText(/Còn khoảng \d+ phút giữ chỗ/)).toBeTruthy();

    const info = screen.getByRole('heading', { name: 'Workshop gốm' }).closest('article')!;
    expect(within(info).getByText('Còn bước Thông tin nhận vé')).toBeTruthy();
    expect(within(info).getByText('Tạm tính, phí tính ở bước tiếp theo')).toBeTruthy();

    fireEvent.click(within(payment).getByRole('button', { name: /Tiếp tục thanh toán/ }));
    expect(screen.getByTestId('location').textContent).toBe('/checkout/hold-pay');
    expect(checkoutStorage.order()).toEqual({ orderId: 'order-pay', holdId: 'hold-pay' });
  });

  it('shows expired items plainly and offers no way to continue them', async () => {
    renderPage([item({ holdId: 'hold-old', status: 'Expired', expiresAt: at(-30 * 60_000), eventName: 'Hòa nhạc năm mới' })]);

    const card = (await screen.findByRole('heading', { name: 'Hòa nhạc năm mới' })).closest('article')!;
    expect(within(card).getByText('Đã hết hạn')).toBeTruthy();
    expect(within(card).getByText(/Vé đã được mở bán lại/)).toBeTruthy();
    expect(within(card).queryByRole('button')).toBeNull();
    expect(within(card).getByRole('link', { name: /Chọn vé lại/ }).getAttribute('href')).toBe('/event/event-1');
    expect(checkoutStorage.hold()).toBeNull();
  });

  it('explains when nothing is on hold', async () => {
    renderPage([]);
    expect(await screen.findByText('Không có đơn nào đang giữ chỗ')).toBeTruthy();
  });

  it('keeps a retry when the list cannot load', async () => {
    fetchMock.mockImplementation(() => raw({ title: 'boom' }, 500));
    render(<MemoryRouter><PendingCheckoutsPage /></MemoryRouter>);
    expect(await screen.findByText('Chưa tải được đơn đang chờ')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Thử lại' })).toBeTruthy();
  });
});
