import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { StaffScannerPage } from './StaffScannerPage';

/**
 * FRONTEND-028 — test máy quét.
 *
 * <p>Ba bất biến quan trọng nhất, và chúng đều là bất biến AN TOÀN:</p>
 * <ul>
 *   <li>chỉ server được quyết định Accepted;</li>
 *   <li>timeout KHÔNG được hiện thành công;</li>
 *   <li>retry giữ nguyên Idempotency-Key của lần quét đó.</li>
 * </ul>
 */

const SHOW = 'show-1';
const GATE = 'gate-1';
const TOKEN = 'header.payload.signature';

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, extra: Record<string, unknown>) =>
  new Response(JSON.stringify({ error: 'Conflict', ...extra }), {
    status, headers: { 'Content-Type': 'application/json' },
  });

const fetchMock = vi.fn();
beforeEach(() => {
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  vi.stubGlobal('crypto', { ...globalThis.crypto, randomUUID: () => 'key-fixed-for-test' });
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

/** Bấm nút Quét vé sau khi điền đủ suất diễn/cổng/mã. */
async function scan(token = TOKEN) {
  fireEvent.change(screen.getByLabelText('Suất diễn'), { target: { value: SHOW } });
  fireEvent.change(screen.getByLabelText('Cổng'), { target: { value: GATE } });
  fireEvent.change(screen.getByLabelText('Mã vé'), { target: { value: token } });
  fireEvent.click(screen.getByRole('button', { name: 'Quét vé' }));
}

const postCalls = () =>
  fetchMock.mock.calls
    .map((call) => ({ url: String(call[0]), init: call[1] as RequestInit | undefined }))
    .filter((call) => call.url.endsWith('/api/admission/check-ins'));

/** apiClient gửi headers qua Headers object, nên đọc bằng API của Headers chứ không ép kiểu. */
const idempotencyKeyOf = (call: { init?: RequestInit }) =>
  new Headers(call.init?.headers).get('Idempotency-Key');

describe('StaffScannerPage', () => {
  it('Accepted: hiển thị vào cổng kèm ghế từ server', async () => {
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-1', showId: SHOW, gateId: GATE, seatLabel: 'B-3', sectionId: 'section-1',
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Vào cổng')).toBeTruthy();
    expect(screen.getByText(/Ghế: B-3/)).toBeTruthy();
    const [call] = postCalls();
    expect(JSON.parse(String(call.init?.body))).toEqual({ showId: SHOW, gateId: GATE, qrToken: TOKEN });
  });

  it('Accepted với ghế null: nói "Không gán ghế", không đoán là vé GA', async () => {
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 't', showId: SHOW, gateId: GATE, seatLabel: null, sectionId: null,
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Vào cổng')).toBeTruthy();
    expect(screen.getByText(/Không gán ghế/)).toBeTruthy();
    expect(screen.queryByText(/GA/i)).toBeNull();
  });

  it('AlreadyUsed: từ chối vào cổng kèm thời điểm quét đầu', async () => {
    fetchMock.mockResolvedValueOnce(problem(409, {
      errorCode: 'TICKET_ALREADY_USED', firstCheckedInAt: '2026-10-01T09:55:00Z',
    }));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Từ chối vào cổng')).toBeTruthy();
    expect(screen.getByText('Vé này đã được quét trước đó.')).toBeTruthy();
    expect(screen.queryByText('Vào cổng')).toBeNull();
  });

  it.each([
    [409, 'TICKET_REVOKED', 'Vé đã bị thu hồi.'],
    [422, 'WRONG_SHOW', 'Vé không thuộc suất diễn đang quét.'],
    [422, 'INVALID_TOKEN', 'Mã vé không hợp lệ.'],
    [422, 'EXPIRED_TOKEN', 'Mã vé đã hết hạn. Vui lòng liên hệ quầy vé.'],
    [403, 'CHECKIN_FORBIDDEN', 'Bạn chưa được phân công quét vé ở cổng này.'],
  ])('mã %i/%s hiển thị đúng thông điệp từ chối', async (status, code, message) => {
    fetchMock.mockResolvedValueOnce(problem(status as number, { errorCode: code }));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText(message as string)).toBeTruthy();
  });

  it('mạng lỗi: báo CHƯA XÁC NHẬN, tuyệt đối không hiện vào cổng', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Chưa xác nhận')).toBeTruthy();
    expect(screen.queryByText('Vào cổng')).toBeNull();
  });

  it('lỗi máy chủ 5xx: cũng là chưa xác nhận, không phải từ chối', async () => {
    fetchMock.mockResolvedValueOnce(raw({ message: 'boom' }, 500));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Chưa xác nhận')).toBeTruthy();
    expect(screen.queryByText('Từ chối vào cổng')).toBeNull();
    // 500 có thể tự hết nên vẫn cho thử lại.
    expect(screen.getByRole('button', { name: 'Thử lại' })).toBeTruthy();
  });

  it('D6: 503 QR_KEYS_UNAVAILABLE — bảo nhân viên gọi quản trị viên, không bấm thử lại mãi', async () => {
    // Vé chưa bị từ chối, chỉ là CHƯA xác minh được. Hiện "Từ chối vào cổng" ở đây là nói dối
    // khách; hiện "thử lại" thì đẩy người vào một lỗi cấu hình không tự hết.
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'ServiceUnavailable', errorCode: 'QR_KEYS_UNAVAILABLE' }), {
        status: 503, headers: { 'Content-Type': 'application/json' },
      }));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Chưa xác nhận')).toBeTruthy();
    expect(screen.queryByText('Vào cổng')).toBeNull();
    expect(screen.queryByText('Từ chối vào cổng')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Thử lại' })).toBeNull();
    expect(screen.getByText(/không sẵn sàng/i)).toBeTruthy();
  });

  it('hết phiên nhân viên (401): báo đúng lỗi phiên, KHÔNG bảo khách bị từ chối', async () => {
    // 401 nghĩa là server dừng ở bước xác thực, chưa hề xem vé. Hiện "Từ chối vào cổng" ở đây
    // là nói dối khách và khiến nhân viên chặn nhầm một vé hợp lệ.
    fetchMock.mockResolvedValueOnce(raw({ message: 'unauthorized' }, 401));
    render(<StaffScannerPage />);
    await scan();

    expect(await screen.findByText('Hết phiên nhân viên')).toBeTruthy();
    expect(screen.queryByText('Từ chối vào cổng')).toBeNull();
    expect(screen.queryByText('Vào cổng')).toBeNull();
    // Thử lại chỉ dùng lại đúng token với phiên đã hết nên vô ích — không bấm được vào bẫy đó.
    expect(screen.queryByRole('button', { name: 'Thử lại' })).toBeNull();
    expect(screen.getByText(/đăng nhập lại/i)).toBeTruthy();
  });

  it('retry sau timeout giữ NGUYÊN Idempotency-Key của lần quét đó', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    render(<StaffScannerPage />);
    await scan();
    await screen.findByText('Chưa xác nhận');

    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 't', showId: SHOW, gateId: GATE, seatLabel: 'A-1',
      checkedAt: '2026-10-01T10:00:00Z', checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    await screen.findByText('Vào cổng');

    const keys = postCalls().map(idempotencyKeyOf);
    expect(keys).toHaveLength(2);
    expect(keys[1]).toBe(keys[0]);
  });

  it('hai lần quét liên tiếp dùng hai key khác nhau', async () => {
    fetchMock.mockResolvedValue(raw({
      ticketId: 't', showId: SHOW, gateId: GATE, seatLabel: null,
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    let uuid = 0;
    vi.stubGlobal('crypto', {
      ...globalThis.crypto,
      randomUUID: () => `key-${++uuid}`,
    });
    render(<StaffScannerPage />);
    await scan();
    await screen.findByText('Vào cổng');
    await scan();
    await waitFor(() => expect(postCalls()).toHaveLength(2));

    const keys = postCalls().map(idempotencyKeyOf);
    expect(keys[0]).not.toBe(keys[1]);
  });

  it('thiếu suất diễn/cổng thì chưa gọi API', async () => {
    render(<StaffScannerPage />);
    fireEvent.change(screen.getByLabelText('Mã vé'), { target: { value: TOKEN } });
    fireEvent.click(screen.getByRole('button', { name: 'Quét vé' }));

    expect(await screen.findByText('Chọn suất diễn trước khi quét.')).toBeTruthy();
    expect(postCalls()).toHaveLength(0);
  });

  it('không log token ra console', async () => {
    const spy = vi.spyOn(console, 'log').mockImplementation(() => {});
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 't', showId: SHOW, gateId: GATE, seatLabel: null,
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await scan();
    await screen.findByText('Vào cổng');

    const printed = [...spy.mock.calls, ...warn.mock.calls].map((args) => String(args[0] ?? '')).join('\n');
    expect(printed).not.toContain(TOKEN);
    spy.mockRestore();
    warn.mockRestore();
  });
});