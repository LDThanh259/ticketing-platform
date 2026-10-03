import { useCallback, useEffect, useRef, useState } from 'react';
import { QRCodeCanvas } from 'qrcode.react';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { formatDateOnly, formatTimeOnly } from '../catalog/catalogUtils';
import { ApiError } from '../shared/apiTypes';
import {
  ticketApi,
  ticketQrErrorCode,
  type TicketQr,
  type TicketView,
} from '../shared/ticketApi';
import './ticketWallet.css';

type ListPhase = 'loading' | 'ready' | 'error';
type QrPhase = 'idle' | 'loading' | 'ready' | 'error';

/**
 * FRONTEND-027 — Ví vé của người đã đăng nhập.
 *
 * <p><b>Client không bao giờ kết luận vé còn hiệu lực.</b> Trạng thái hiển thị đều lấy từ API:
 * danh sách vé cho `status`, mã QR cho trạng thái dùng được. Không có trạng thái `used` — D11 giữ
 * wallet không phụ thuộc Admission, nên hiện "đã dùng" ở đây là bịa dữ liệu. Nếu sau này owner mở
 * D11, phải sửa contract API trước rồi mới hiện ở đây.</p>
 *
 * <p><b>Token QR không được đưa vào URL, log, analytics hay storage bền vững.</b> Lỗi QR hiển
 * thị bằng thông điệp viết tay, không in mã lỗi của server ra màn hình người dùng.</p>
 */
export function TicketWalletPage() {
  const [phase, setPhase] = useState<ListPhase>('loading');
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [listError, setListError] = useState('');
  const [reload, setReload] = useState(0);

  const [openTicketId, setOpenTicketId] = useState<string | null>(null);
  const [qrPhase, setQrPhase] = useState<QrPhase>('idle');
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [qrError, setQrError] = useState('');
  const qrRequest = useRef<AbortController | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    let active = true;
    setPhase('loading');
    setListError('');

    ticketApi.list(controller.signal)
      .then((page) => {
        if (!active) return;
        setTickets(page.items ?? []);
        setPhase('ready');
      })
      .catch((error: unknown) => {
        if (!active || controller.signal.aborted) return;
        // 401 do apiClient bắn event toàn cục để điều hướng đăng nhập; trang không cần tự xử lý.
        setListError(error instanceof ApiError && error.status === 401 ? '' : 'Không tải được danh sách vé.');
        setPhase('error');
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, [reload]);

  const openQr = useCallback(async (ticketId: string) => {
    // Mỗi lần mở vé có một lần hủy riêng: mở vé A rồi nhanh tay mở vé B thì phải bỏ kết quả A,
    // không phải đợi nó về rồi đè lên B. Sai ở đây là khiến người dùng đưa nhầm mã vé này cho
    // nhân viên cổng — mã QR là thứ duy nhất họ kiểm tra, nên "đúng về mặt kỹ thuật, sai về mặt vé"
    // là lỗi nghiêm trọng, không phải lỗi hiển thị.
    qrRequest.current?.abort();
    const controller = new AbortController();
    qrRequest.current = controller;

    setOpenTicketId(ticketId);
    setQrPhase('loading');
    setQr(null);
    setQrError('');

    try {
      // Token chỉ nằm trong state của phiên này; không lưu xuống storage bền vững.
      const result = await ticketApi.qr(ticketId, controller.signal);
      if (controller.signal.aborted) return;
      // Chốt chặn cuối: vé đã đóng trong lúc chờ thì đừng giữ kết quả của nó.
      if (result.ticketId !== ticketId) return;
      setQr(result);
      setQrPhase('ready');
    } catch (error: unknown) {
      if (controller.signal.aborted) return;
      setQrError(qrMessage(error));
      setQrPhase('error');
    }
  }, []);

  const closeQr = useCallback(() => {
    qrRequest.current?.abort();
    qrRequest.current = null;
    setOpenTicketId(null);
    setQr(null);
    setQrPhase('idle');
    setQrError('');
  }, []);

  // Rời trang thì huỷ nốt lần đang tải, tránh setState sau unmount.
  useEffect(() => () => qrRequest.current?.abort(), []);

  return (
    <main className="page ticket-wallet">
      <h1>Vé của tôi</h1>

      {phase === 'loading' && <LoadingState />}
      {phase === 'error' && listError && (
        <ErrorState message={listError} onRetry={() => setReload((n) => n + 1)} />
      )}
      {phase === 'ready' && tickets.length === 0 && (
        <EmptyState
          title="Chưa có vé nào"
          hint="Vé sẽ xuất hiện sau khi bạn mua vé cho một sự kiện."
        />
      )}

      <ul className="ticket-wallet-list">
        {tickets.map((ticket) => (
          <li key={ticket.ticketId} className="ticket-wallet-item">
            <div className="ticket-wallet-head">
              <strong>Vé {ticket.ordinal}</strong>
              <TicketStatusBadge status={ticket.status} />
            </div>

            <dl className="ticket-wallet-meta">
              <div>
                <dt>Suất diễn</dt>
                <dd>{ticket.showId}</dd>
              </div>
              <div>
                <dt>Ghế</dt>
                {/* null = vé không có snapshot. KHÔNG suy ra là vé GA từ null (D10a). */}
                <dd>{ticket.seatLabel ?? 'Không gán ghế'}</dd>
              </div>
              <div>
                <dt>Ngày</dt>
                <dd>
                  {formatDateOnly(ticket.createdAt)} {formatTimeOnly(ticket.createdAt)}
                </dd>
              </div>
            </dl>

            {ticket.status === 'Revoked' ? (
              <p className="ticket-wallet-revoked">Vé này đã bị thu hồi và không thể sử dụng.</p>
            ) : (
              <button
                type="button"
                className="btn btn-secondary"
                onClick={() => (openTicketId === ticket.ticketId ? closeQr() : openQr(ticket.ticketId))}
                aria-expanded={openTicketId === ticket.ticketId}
              >
                {openTicketId === ticket.ticketId ? 'Ẩn mã QR' : 'Hiện mã QR'}
              </button>
            )}

            {openTicketId === ticket.ticketId && (
              <div className="ticket-wallet-qr">
                {qrPhase === 'loading' && <LoadingState />}
                {qrPhase === 'error' && <ErrorState title="Không hiển thị được mã QR" message={qrError} />}
                {qrPhase === 'ready' && qr && (
                  <>
                    <QRCodeCanvas value={qr.token} size={240} marginSize={1} />
                    <p className="ticket-wallet-qr-hint">
                      Đưa mã này tới quầy để soát vé. Mã chỉ dùng được cho suất diễn này.
                    </p>
                  </>
                )}
              </div>
            )}
          </li>
        ))}
      </ul>
    </main>
  );
}

function TicketStatusBadge({ status }: { status: TicketView['status'] }) {
  const revoked = status === 'Revoked';
  return (
    <span className={revoked ? 'badge badge-danger' : 'badge badge-success'}>
      {revoked ? 'Đã thu hồi' : 'Còn hiệu lực'}
    </span>
  );
}

/** Thông điệp do VIẾT TAY theo mã lỗi; không in mã lỗi hay message của server cho người dùng. */
function qrMessage(error: unknown): string {
  switch (ticketQrErrorCode(error)) {
    case 'TICKET_REVOKED': return 'Vé đã bị thu hồi nên không có mã QR.';
    case 'SHOW_CANCELLED': return 'Suất diễn đã bị huỷ. Vui lòng xem thông tin hoàn tiền.';
    case 'TICKET_SHOW_UNAVAILABLE': return 'Suất diễn không còn khả dụng. Vui lòng liên hệ quầy vé.';
    case 'QR_NOT_CONFIGURED': return 'Dịch vụ mã QR chưa sẵn sàng. Vui lòng thử lại sau.';
    case 'NOT_FOUND': return 'Không tìm thấy vé này trong tài khoản của bạn.';
    default:
      return error instanceof ApiError && error.status === 401
        ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
        : 'Không lấy được mã QR. Vui lòng thử lại.';
  }
}