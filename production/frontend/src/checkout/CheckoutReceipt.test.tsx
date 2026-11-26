import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PaidTicketReceipt } from './CheckoutReceipt';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ticketApi, type TicketView } from '../shared/ticketApi';

vi.mock('qrcode.react', () => ({
  QRCodeCanvas: ({ value }: { value: string }) => <span data-testid="receipt-qr">{value}</span>,
}));

const order: OrderView = {
  orderId: 'paid-order',
  holdId: 'hold-1',
  status: 'Paid',
  amountMinor: 4944,
  currency: 'USD',
  expiresAt: '2026-01-01T00:00:00Z',
  createdAt: '2026-01-01T00:00:00Z',
  ticketSubtotalMinor: 4944,
  buyerTotalMinor: 4944,
  platformFeeMinor: 0,
  vatOnFeeMinor: 0,
  feeBearer: 'Organizer',
  feePolicyId: 'policy',
  feePolicyVersion: 1,
  items: [
    { ticketTypeId: 'standard', ticketTypeName: 'Standard', quantity: 2, unitPriceMinor: 2472 },
  ],
  showStartAt: '2030-12-14T03:00:00Z',
};
const ticket: TicketView = {
  ticketId: 'first-ticket',
  orderId: order.orderId,
  orderItemId: 'item-1',
  ordinal: 1,
  showId: 'show-1',
  status: 'Issued',
  tokenVersion: 1,
  seatLabel: null,
  createdAt: order.createdAt,
};
const second = { ...ticket, ticketId: 'second-ticket', ordinal: 2, seatLabel: 'A12' };
const qrFor = (item: TicketView) => ({
  ticketId: item.ticketId,
  showId: item.showId,
  token: `PRIVATE-${item.ticketId}`,
  kid: 'key-1',
  expiresAt: '2031-01-01T00:00:00Z',
});

beforeEach(() => {
  vi.spyOn(bookingApi, 'getOrderReceipt').mockResolvedValue({
    buyerFullName: 'Người mua',
    buyerEmail: 'buyer@example.test',
    buyerPhone: null,
  });
  vi.spyOn(ticketApi, 'list').mockResolvedValue({ items: [ticket, second], hasMore: false });
  vi.spyOn(ticketApi, 'qr').mockImplementation(async (id) =>
    qrFor(id === second.ticketId ? second : ticket)
  );
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.useRealTimers();
});

function open() {
  return render(
    <MemoryRouter>
      <PaidTicketReceipt
        order={order}
        eventTitle="Concert"
        showTime="14/12/2030 · 10:00"
        locationName="City Hall"
        locationAddress=""
      />
    </MemoryRouter>
  );
}

describe('Checkout success receipt', () => {
  it('shows the actual receipt and missing seat snapshot without inventing GA, email delivery or a payment provider', async () => {
    open();
    await screen.findByRole('button', { name: 'Vé 2' });
    expect(screen.getByText('Vị trí chưa cập nhật')).toBeInTheDocument();
    expect(screen.getByText('buyer@example.test')).toBeInTheDocument();
    expect(screen.queryByText(/^GA$|PayPal|VNPay|đã được gửi tới/i)).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Mở ví vé của tôi' })).toHaveAttribute(
      'href',
      '/account/tickets'
    );
    expect(screen.queryByRole('button', { name: /PDF|Gửi lại email/ })).not.toBeInTheDocument();
    expect(ticketApi.qr).not.toHaveBeenCalled();
  });

  it('loads QR on demand and clears it when switching tickets', async () => {
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Hiện mã QR' }));
    expect(await screen.findByTestId('receipt-qr')).toHaveTextContent('PRIVATE-first-ticket');
    fireEvent.click(screen.getByRole('button', { name: 'Vé 2' }));
    expect(screen.queryByTestId('receipt-qr')).not.toBeInTheDocument();
    expect(ticketApi.qr).toHaveBeenCalledTimes(1);
    expect(screen.getByText('A12')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Hiện mã QR' }));
    expect(await screen.findByTestId('receipt-qr')).toHaveTextContent('PRIVATE-second-ticket');
    expect(ticketApi.qr).toHaveBeenLastCalledWith(second.ticketId, expect.any(AbortSignal));
  });

  it('clears a QR on backgrounding and requests a fresh token on reopening', async () => {
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Hiện mã QR' }));
    await screen.findByTestId('receipt-qr');
    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    fireEvent(document, new Event('visibilitychange'));
    expect(screen.queryByTestId('receipt-qr')).not.toBeInTheDocument();
    hidden.mockRestore();
    fireEvent.click(screen.getByRole('button', { name: 'Hiện mã QR' }));
    await screen.findByTestId('receipt-qr');
    expect(ticketApi.qr).toHaveBeenCalledTimes(2);
  });

  it('never displays a QR response belonging to another ticket', async () => {
    vi.mocked(ticketApi.qr).mockResolvedValue(qrFor(second));
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Hiện mã QR' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Chưa tải được mã QR');
    expect(screen.queryByTestId('receipt-qr')).not.toBeInTheDocument();
  });

  it('ignores a late QR response after the selected ticket changes', async () => {
    let resolve!: (value: ReturnType<typeof qrFor>) => void;
    vi.mocked(ticketApi.qr).mockImplementationOnce(
      () =>
        new Promise((done) => {
          resolve = done;
        })
    );
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Hiện mã QR' }));
    fireEvent.click(screen.getByRole('button', { name: 'Vé 2' }));
    await act(async () => {
      resolve(qrFor(ticket));
    });
    expect(screen.queryByTestId('receipt-qr')).not.toBeInTheDocument();
  });

  it('finds this order on later ticket pages and excludes revoked or unrelated tickets', async () => {
    vi.mocked(ticketApi.list)
      .mockResolvedValueOnce({
        items: [
          { ...ticket, orderId: 'another-order' },
          { ...second, status: 'Revoked' },
        ],
        hasMore: true,
        nextCursor: 'older',
      })
      .mockResolvedValueOnce({ items: [ticket, second], hasMore: false });
    open();
    await screen.findByRole('button', { name: 'Vé 2' });
    expect(ticketApi.list).toHaveBeenNthCalledWith(2, expect.any(AbortSignal), 'older', 100);
    expect(
      within(screen.getByRole('navigation', { name: 'Chọn vé đã đặt' })).getAllByRole('button')
    ).toHaveLength(2);
  });

  it('keeps tickets available if the optional buyer receipt cannot be loaded', async () => {
    vi.mocked(bookingApi.getOrderReceipt).mockRejectedValue(new Error('offline'));
    open();
    await screen.findByRole('button', { name: 'Hiện mã QR' });
    expect(screen.getByText(/email nhận vé đã cung cấp/)).toBeInTheDocument();
    expect(screen.queryByText('buyer@example.test')).not.toBeInTheDocument();
  });

  it('retries a failed ticket list without losing the paid order', async () => {
    vi.mocked(ticketApi.list).mockRejectedValueOnce(new Error('offline'));
    open();
    expect(await screen.findByText('Chưa tải được vé')).toBeInTheDocument();
    expect(screen.getByText('Đã thanh toán')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    await screen.findByRole('button', { name: 'Hiện mã QR' });
    expect(ticketApi.list).toHaveBeenCalledTimes(2);
  });

  it('bounds issuance retries and reports pending issuance without fabricating QR', async () => {
    vi.useFakeTimers();
    vi.mocked(ticketApi.list).mockResolvedValue({ items: [], hasMore: false });
    open();
    await act(async () => {
      await vi.advanceTimersByTimeAsync(17_100);
    });
    expect(ticketApi.list).toHaveBeenCalledTimes(4);
    expect(screen.getByText('Vé đang được phát hành')).toBeInTheDocument();
    expect(ticketApi.qr).not.toHaveBeenCalled();
    expect(screen.queryByRole('button', { name: 'Hiện mã QR' })).not.toBeInTheDocument();
  });

  it('preserves the existing print action', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    open();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Vé 1' })).toBeInTheDocument());
    fireEvent.click(screen.getByRole('button', { name: 'In vé' }));
    expect(print).toHaveBeenCalledOnce();
  });
});
