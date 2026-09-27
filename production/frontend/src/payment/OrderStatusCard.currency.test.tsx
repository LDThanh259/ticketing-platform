import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { OrderStatusCard } from './OrderStatusCard';
import type { OrderView } from '../shared/bookingApi';

vi.mock('../components/ui/LoadingState', () => ({
  LoadingState: ({ label }: { label: string }) => <p>{label}</p>,
}));

const fetchMock = vi.fn();

function orderOf(overrides: Partial<OrderView> = {}): OrderView {
  return {
    orderId: 'order-1',
    holdId: 'hold-1',
    status: 'PendingPayment',
    amountMinor: 500000,
    currency: 'VND',
    expiresAt: '2026-10-01T10:15:00Z',
    createdAt: '2026-10-01T10:01:00Z',
    items: [{ ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 500000 }],
    ...overrides,
  } as OrderView;
}

function renderCard(order: OrderView) {
  fetchMock.mockImplementation(async () =>
    new Response(JSON.stringify(order), { status: 200, headers: { 'Content-Type': 'application/json' } }),
  );
  return render(
    <MemoryRouter>
      <OrderStatusCard orderId="order-1" />
    </MemoryRouter>,
  );
}

describe('OrderStatusCard — số tiền theo currency của server', () => {
  beforeEach(() => {
    document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it('hiển thị VND không có phần thập phân', async () => {
    renderCard(orderOf());

    // 500.000 ₫ — VND là 0 chữ số thập phân, KHÔNG được thêm `,00` vào.
    expect(await screen.findByText(/500\.000\s*₫/)).toBeInTheDocument();
    expect(screen.getByText(/500\.000\s*₫/).textContent).not.toMatch(/,00/);
  });

  it('hiển thị USD theo đúng quy tắc 2 chữ số và nhãn của loại tiền', async () => {
    renderCard(orderOf({ currency: 'USD', amountMinor: 50000000, items: [
      { ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 50000000 },
    ] }));

    // 50.000.000 cent = 500.000,00 USD — vi-VN dùng `.` hàng nghìn và `,` thập phân.
    expect(await screen.findByText(/500\.000,00\s*US\$/)).toBeInTheDocument();
  });

  it('hiển thị EUR theo currency của order, không hardcode VND', async () => {
    // 1234 cent = 12,34 major — kiểm tra đúng quy tắc chia 100 của loại 2 chữ số.
    renderCard(orderOf({ currency: 'EUR', amountMinor: 1234, items: [
      { ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 1234 },
    ] }));

    expect(await screen.findByText(/12,34\s*€/)).toBeInTheDocument();
  });

  it('hiển thị GBP theo currency của order, không hardcode VND', async () => {
    renderCard(orderOf({ currency: 'GBP', amountMinor: 1234, items: [
      { ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 1234 },
    ] }));

    expect(await screen.findByText(/12,34\s*£/)).toBeInTheDocument();
  });

  it('bỏ phần thập phân zero khi currency đó có 0 chữ số', async () => {
    renderCard(orderOf({ currency: 'VND', amountMinor: 12500 }));

    // 12.500 ₫, không phải 12.500,00 ₫.
    expect(await screen.findByText(/^12\.500\s*₫$/)).toBeInTheDocument();
  });
});
