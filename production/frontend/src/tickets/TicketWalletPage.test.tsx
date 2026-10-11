import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TicketWalletPage } from './TicketWalletPage';

// Mã QR thật chỉ là SVG trộn từ token — không assert được vào nội dung. Thay bằng bản in
// token ra text để test kiểm được đúng thứ nguy hiểm: mã của vé nào đang hiển thị.
vi.mock('qrcode.react', () => ({
  QRCodeCanvas: ({ value }: { value: string }) => <div data-testid="qr-value">{value}</div>,
}));

/**
 * FRONTEND-027 — test ví vé.
 *
 * <p>Trọng tâm của các test này là những điều client KHÔNG ĐƯỢC tự kết luận: không bịa trạng thái
 * `used`, không coi ghế null là vé GA, không rò token QR ra URL/log/storage.</p>
 */

const TICKET = {
  ticketId: 'ticket-1', orderId: 'order-1', orderItemId: 'item-1', ordinal: 1,
  showId: 'show-1', status: 'Issued', tokenVersion: 1, seatLabel: 'B-3', sectionId: 'section-1',
  createdAt: '2026-10-01T09:00:00Z',
};
const QR_TOKEN = 'header.payload.signature-do-not-leak';

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, extra: Record<string, unknown>) =>
  new Response(JSON.stringify({ status, error: 'conflict', ...extra }), {
    status, headers: { 'Content-Type': 'application/json' },
  });

const fetchMock = vi.fn();
beforeEach(() => {
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  sessionStorage.clear();
  localStorage.clear();
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

const urls = () => fetchMock.mock.calls.map((call) => String(call[0]));
const renderWallet = () => render(<MemoryRouter><TicketWalletPage /></MemoryRouter>);

describe('TicketWalletPage', () => {
  it('tải danh sách vé và hiển thị snapshot ghế từ API', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    renderWallet();

    expect(await screen.findByText('Vé 1')).toBeTruthy();
    expect(screen.getByText('B-3')).toBeTruthy();
    // URL không mang actorId: API lấy actor từ session.
    expect(urls()[0]).toContain('/api/v1/me/tickets');
    expect(urls()[0]).not.toContain('actor');
  });

  it('hiển thị empty state khi không có vé', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [], hasMore: false }));
    renderWallet();

    expect(await screen.findByText('Chưa có vé nào')).toBeTruthy();
  });

  it('báo lỗi và cho thử lại khi API hỏng', async () => {
    fetchMock.mockResolvedValueOnce(problem(500, {}));
    renderWallet();

    expect(await screen.findByText('Không tải được danh sách vé.')).toBeTruthy();
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByText('Vé 1')).toBeTruthy();
  });

  it('vé đã thu hồi: không hiện nút mã QR', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [{ ...TICKET, status: 'Revoked' }], hasMore: false }));
    renderWallet();

    expect((await screen.findAllByText('Đã thu hồi')).length).toBeGreaterThan(0);
    expect(screen.getByText(/đã bị thu hồi/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Hiện mã QR' })).toBeNull();
  });

  it('vé không có ghế: nói "Không gán ghế", không suy ra là vé GA', async () => {
    fetchMock.mockResolvedValueOnce(raw({
      items: [{ ...TICKET, seatLabel: null, sectionId: null }], hasMore: false,
    }));
    renderWallet();

    expect(await screen.findByText('Không gán ghế')).toBeTruthy();
    expect(screen.queryByText(/GA/i)).toBeNull();
  });

  it('không bao giờ hiện trạng thái "đã dùng" — API chưa cung cấp', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    renderWallet();

    await screen.findByText('Vé 1');
    expect(screen.queryByText(/đã dùng/i)).toBeNull();
    expect(screen.queryByText(/Đã soát/i)).toBeNull();
  });

  it('lấy QR theo endpoint riêng và không lưu token vào storage/URL', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    renderWallet();
    await screen.findByText('Vé 1');

    fetchMock.mockResolvedValueOnce(raw({
      ticketId: TICKET.ticketId, showId: TICKET.showId, token: QR_TOKEN, kid: 'k1',
      expiresAt: '2026-10-01T09:00:00Z', seatLabel: 'B-3',
    }));
    fireEvent.click(screen.getByRole('button', { name: 'Hiện mã QR' }));

    await waitFor(() => expect(urls().some((u) => u.endsWith('/api/v1/me/tickets/ticket-1/qr'))).toBe(true));
    await waitFor(() => expect(screen.getByText(/Đưa mã này tới quầy/)).toBeTruthy());

    // Token chỉ tồn tại trong state của phiên; không nằm trong storage bền vững.
    expect(sessionStorage.length).toBe(0);
    expect(localStorage.length).toBe(0);
    expect(urls().every((url) => !url.includes(QR_TOKEN))).toBe(true);
    expect(document.cookie).not.toContain(QR_TOKEN);
  });

  it('QR lỗi: thông điệp viết tay, không in mã lỗi của server', async () => {
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    renderWallet();
    await screen.findByText('Vé 1');

    fetchMock.mockResolvedValueOnce(problem(409, { errorCode: 'TICKET_REVOKED', detail: 'internal detail' }));
    fireEvent.click(screen.getByRole('button', { name: 'Hiện mã QR' }));

    expect(await screen.findByText('Vé đã bị thu hồi nên không có mã QR.')).toBeTruthy();
    expect(screen.queryByText(/internal detail/)).toBeNull();
  });

  // Mã lỗi phải khớp TicketingProblem.cs từng ký tự: `NOT_FOUND` chứ không phải `TICKET_NOT_FOUND`.
  it.each([
    [404, 'NOT_FOUND', 'Không tìm thấy vé này trong tài khoản của bạn.'],
    [409, 'SHOW_CANCELLED', 'Suất diễn đã bị huỷ. Vui lòng xem thông tin hoàn tiền.'],
    [409, 'TICKET_SHOW_UNAVAILABLE', 'Suất diễn không còn khả dụng. Vui lòng liên hệ quầy vé.'],
    [503, 'QR_NOT_CONFIGURED', 'Dịch vụ mã QR chưa sẵn sàng. Vui lòng thử lại sau.'],
  ])('QR lỗi %i/%s hiển thị đúng thông điệp', async (status, code, message) => {
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET], hasMore: false }));
    renderWallet();
    await screen.findByText('Vé 1');

    fetchMock.mockResolvedValueOnce(problem(status as number, { errorCode: code }));
    fireEvent.click(screen.getByRole('button', { name: 'Hiện mã QR' }));

    expect(await screen.findByText(message as string)).toBeTruthy();
  });

  it('mở vé khác khi vé trước đang tải: QR của vé cũ không được đè lên vé mới', async () => {
    const second = { ...TICKET, ticketId: 'ticket-2', ordinal: 2, seatLabel: 'B-4' };
    fetchMock.mockResolvedValueOnce(raw({ items: [TICKET, second], hasMore: false }));
    renderWallet();
    await screen.findByText('Vé 1');

    // Vé A được yêu cầu nhưng cố tình chậm trả lời; vé B trả ngay.
    let resolveA: (value: Response) => void = () => {};
    const slowA = new Promise<Response>((resolve) => { resolveA = resolve; });

    fetchMock.mockImplementationOnce(() => slowA);
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-2', showId: TICKET.showId, token: 'token-of-B', kid: 'k1',
      expiresAt: '2026-10-01T09:00:00Z', seatLabel: 'B-4',
    }));

    const buttons = screen.getAllByRole('button', { name: 'Hiện mã QR' });
    fireEvent.click(buttons[0]);
    fireEvent.click(buttons[1]);

    await waitFor(() => expect(screen.getByText(/Đưa mã này tới quầy/)).toBeTruthy());

    // Phản hồi chậm của vé A về sau: không được thay thế mã đang hiển thị của vé B.
    resolveA(raw({
      ticketId: TICKET.ticketId, showId: TICKET.showId, token: 'token-of-A', kid: 'k1',
      expiresAt: '2026-10-01T09:00:00Z', seatLabel: 'B-3',
    }));

    await waitFor(() => expect(screen.getByTestId('qr-value').textContent).toBe('token-of-B'));
    expect(screen.getByTestId('qr-value').textContent).not.toContain('token-of-A');
  });
});
