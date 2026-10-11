import { useCallback, useEffect, useRef, useState } from 'react';
import { QRCodeCanvas } from 'qrcode.react';
import {
  Armchair,
  ArrowUpRight,
  CalendarDays,
  ChevronDown,
  ChevronUp,
  QrCode,
  Ticket as TicketIcon,
  XCircle,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { formatDateOnly, formatTimeOnly } from '../catalog/catalogUtils';
import { ApiError } from '../shared/apiTypes';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ticketApi, ticketQrErrorCode, type TicketQr, type TicketView } from '../shared/ticketApi';
import './ticketWallet.css';

type ListPhase = 'loading' | 'ready' | 'error';
type QrPhase = 'idle' | 'loading' | 'ready' | 'error';
type TicketFilter = 'all' | 'Issued' | 'Revoked';
const ISSUANCE_SUPPORT_AFTER_MS = 10 * 60_000;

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
  const [orders, setOrders] = useState<OrderView[]>([]);
  const [listError, setListError] = useState('');
  const [reload, setReload] = useState(0);
  const [clockNow, setClockNow] = useState(Date.now());
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [hasMore, setHasMore] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [loadMoreError, setLoadMoreError] = useState('');
  const [filter, setFilter] = useState<TicketFilter>('all');
  const paginationRequest = useRef<AbortController | null>(null);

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
    setTickets([]);
    setNextCursor(null);
    setHasMore(false);
    setLoadMoreError('');
    paginationRequest.current?.abort();
    setLoadingMore(false);

    ticketApi
      .list(controller.signal, null, 100)
      .then((page) => {
        if (!active) return;
        setTickets(page.items ?? []);
        setNextCursor(page.nextCursor ?? null);
        setHasMore(page.hasMore);
        setPhase('ready');
      })
      .catch((error: unknown) => {
        if (!active || controller.signal.aborted) return;
        // 401 do apiClient bắn event toàn cục để điều hướng đăng nhập; trang không cần tự xử lý.
        setListError(
          error instanceof ApiError && error.status === 401 ? '' : 'Không tải được danh sách vé.'
        );
        setPhase('error');
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, [reload]);

  useEffect(() => {
    const controller = new AbortController();
    bookingApi.listOrders(1, 100, controller.signal)
      .then((page) => setOrders(page.items ?? []))
      .catch(() => { /* The ticket wallet remains usable if order history is unavailable. */ });
    return () => controller.abort();
  }, [reload]);

  const paidOrdersWithoutTickets = orders.filter(
    (order) => order.status === 'Paid' && !tickets.some((ticket) => ticket.orderId === order.orderId)
  );
  const overdueIssuanceOrders = paidOrdersWithoutTickets.filter((order) =>
    clockNow - Date.parse(order.paidAt ?? order.createdAt) >= ISSUANCE_SUPPORT_AFTER_MS
  );

  useEffect(() => {
    if (paidOrdersWithoutTickets.length === 0) return;
    const timer = window.setInterval(() => setClockNow(Date.now()), 15_000);
    return () => window.clearInterval(timer);
  }, [paidOrdersWithoutTickets.length]);

  useEffect(() => {
    if (phase !== 'ready' || paidOrdersWithoutTickets.length === 0) return;
    let active = true;
    let refreshing = false;
    const refresh = async () => {
      if (refreshing) return;
      refreshing = true;
      try {
        const [ticketPage, orderPage] = await Promise.all([
          ticketApi.list(undefined, null, 100),
          bookingApi.listOrders(1, 100),
        ]);
        if (!active) return;
        setTickets((current) => {
          const refreshedIds = new Set((ticketPage.items ?? []).map((ticket) => ticket.ticketId));
          return [
            ...(ticketPage.items ?? []),
            ...current.filter((ticket) => !refreshedIds.has(ticket.ticketId)),
          ];
        });
        setOrders(orderPage.items ?? []);
      } catch {
        // Keep the current wallet visible and retry at the next interval.
      } finally {
        refreshing = false;
      }
    };
    const timer = window.setInterval(() => void refresh(), 10_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [phase, paidOrdersWithoutTickets.length]);

  const loadMore = useCallback(async () => {
    if (!nextCursor || !hasMore || loadingMore) return;
    paginationRequest.current?.abort();
    const controller = new AbortController();
    paginationRequest.current = controller;
    setLoadingMore(true);
    setLoadMoreError('');
    try {
      const page = await ticketApi.list(controller.signal, nextCursor, 100);
      if (controller.signal.aborted) return;
      setTickets((current) => {
        const seen = new Set(current.map((ticket) => ticket.ticketId));
        return [...current, ...page.items.filter((ticket) => !seen.has(ticket.ticketId))];
      });
      setNextCursor(page.nextCursor ?? null);
      setHasMore(page.hasMore);
    } catch {
      if (!controller.signal.aborted) setLoadMoreError('Không tải thêm được vé. Vui lòng thử lại.');
    } finally {
      if (!controller.signal.aborted) setLoadingMore(false);
    }
  }, [hasMore, loadingMore, nextCursor]);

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
  useEffect(
    () => () => {
      qrRequest.current?.abort();
      paginationRequest.current?.abort();
    },
    []
  );

  const issuedCount = tickets.filter((ticket) => ticket.status === 'Issued').length;
  const revokedCount = tickets.filter((ticket) => ticket.status === 'Revoked').length;
  const visibleTickets = tickets.filter((ticket) => filter === 'all' || ticket.status === filter);

  return (
    <main className="ticket-wallet">
      <header className="ticket-wallet-hero">
        <div className="ticket-wallet-hero-copy">
          <span className="ticket-wallet-eyebrow">
            <span aria-hidden="true" /> VÍ VÉ ĐIỆN TỬ
          </span>
          <h1>
            Vé của bạn,
            <br />
            <span>sẵn sàng lên đường.</span>
          </h1>
          <p>Tất cả vé đã mua ở cùng một nơi. Mở mã QR khi bạn đến cổng.</p>
        </div>
        <div className="ticket-wallet-hero-art" aria-hidden="true">
          <div className="ticket-wallet-art-ring" />
          <div className="ticket-wallet-art-pass ticket-wallet-art-pass--back" />
          <div className="ticket-wallet-art-pass ticket-wallet-art-pass--front">
            <div className="ticket-wallet-art-label">
              <TicketIcon />
              <span>VÉ ĐIỆN TỬ</span>
            </div>
            <div className="ticket-wallet-art-perforation" />
            <div className="ticket-wallet-art-bars" />
          </div>
        </div>
        <Link className="ticket-wallet-explore" to="/">
          Khám phá sự kiện <ArrowUpRight aria-hidden="true" />
        </Link>
      </header>

      {phase === 'loading' && <LoadingState />}
      {phase === 'error' && listError && (
        <ErrorState message={listError} onRetry={() => setReload((n) => n + 1)} />
      )}
      {phase === 'ready' && tickets.length === 0 && (
        <EmptyState
          title={paidOrdersWithoutTickets.length > 0 ? 'Đang phát hành vé' : 'Chưa có vé nào'}
          hint={paidOrdersWithoutTickets.length > 0
            ? overdueIssuanceOrders.length > 0
              ? `Vé chưa được cấp sau 10 phút. Liên hệ hỗ trợ và cung cấp mã đơn ${overdueIssuanceOrders[0].orderId}.`
              : 'Đơn hàng đã thanh toán. Ví sẽ tự làm mới khi vé được cấp.'
            : 'Vé sẽ xuất hiện sau khi bạn mua vé cho một sự kiện.'}
        />
      )}

      {phase === 'ready' && tickets.length > 0 ? (
        <>
          {paidOrdersWithoutTickets.length > 0 && (
            <p className="ticket-wallet-pending" role="status" aria-live="polite">
              {overdueIssuanceOrders.length > 0
                ? `Vé chưa được cấp sau 10 phút. Liên hệ hỗ trợ với mã đơn: ${overdueIssuanceOrders.map((order) => order.orderId).join(', ')}.`
                : paidOrdersWithoutTickets.length === 1
                  ? 'Đơn hàng đã thanh toán đang được phát hành vé. Ví sẽ tự làm mới.'
                  : `${paidOrdersWithoutTickets.length} đơn hàng đã thanh toán đang được phát hành vé. Ví sẽ tự làm mới.`}
            </p>
          )}
          <section className="ticket-wallet-summary" aria-label="Tổng quan vé đã tải">
            <div className="ticket-wallet-summary-card ticket-wallet-summary-total">
              <span className="ticket-wallet-summary-icon">
                <TicketIcon aria-hidden="true" />
              </span>
              <span>
                <small>VÉ ĐÃ TẢI</small>
                <strong>{tickets.length}</strong>
              </span>
            </div>
            <div className="ticket-wallet-summary-card ticket-wallet-summary-stat ticket-wallet-summary-stat--active">
              <span className="ticket-wallet-summary-icon">
                <QrCode aria-hidden="true" />
              </span>
              <span>
                <small>TRẠNG THÁI</small>
                <strong>{issuedCount}</strong>
                <span>Còn hiệu lực</span>
              </span>
            </div>
            <div className="ticket-wallet-summary-card ticket-wallet-summary-stat ticket-wallet-summary-stat--revoked">
              <span className="ticket-wallet-summary-icon">
                <XCircle aria-hidden="true" />
              </span>
              <span>
                <small>TRẠNG THÁI</small>
                <strong>{revokedCount}</strong>
                <span>Đã thu hồi</span>
              </span>
            </div>
            {hasMore ? (
              <p className="ticket-wallet-summary-note">Số lượng tính trên vé đã tải.</p>
            ) : null}
          </section>

          <div className="ticket-wallet-list-heading">
            <div>
              <span className="ticket-wallet-section-label">THƯ VIỆN CỦA BẠN</span>
              <h2>Danh sách vé</h2>
            </div>
            <p>Mã QR được tải riêng khi mở từng vé.</p>
          </div>

          <nav className="ticket-wallet-filters" aria-label="Lọc vé">
            {(
              [
                ['all', 'Tất cả', tickets.length],
                ['Issued', 'Còn hiệu lực', issuedCount],
                ['Revoked', 'Đã thu hồi', revokedCount],
              ] as const
            ).map(([value, label, count]) => (
              <button
                key={value}
                type="button"
                className={
                  filter === value ? 'ticket-wallet-filter is-active' : 'ticket-wallet-filter'
                }
                aria-pressed={filter === value}
                onClick={() => setFilter(value)}
              >
                {label}
                <span>{count}</span>
              </button>
            ))}
          </nav>

          {visibleTickets.length === 0 ? (
            <p className="ticket-wallet-filter-empty">Không có vé nào trong nhóm này.</p>
          ) : (
            <ul className="ticket-wallet-list">
              {visibleTickets.map((ticket) => (
                <li
                  key={ticket.ticketId}
                  className={`ticket-wallet-item ${ticket.status === 'Revoked' ? 'is-revoked' : ''}`}
                >
                  <article className="ticket-wallet-card-main">
                    <div className="ticket-wallet-head">
                      <h3 className="ticket-wallet-type">
                        <TicketIcon aria-hidden="true" /> Vé {ticket.ordinal}
                      </h3>
                      <TicketStatusBadge status={ticket.status} />
                    </div>

                    <div className="ticket-wallet-show">
                      <span>SỰ KIỆN</span>
                      <strong title={ticket.eventName ?? ticket.showId}>
                        {ticket.eventName || `Mã suất · ${ticket.showId}`}
                      </strong>
                      {ticket.showStartAt && (
                        <small>
                          {formatDateOnly(ticket.showStartAt)} · {formatTimeOnly(ticket.showStartAt)}
                          {ticket.venueName ? ` · ${ticket.venueName}` : ''}
                        </small>
                      )}
                    </div>

                    <dl className="ticket-wallet-meta">
                      <div>
                        <dt>
                          <Armchair aria-hidden="true" /> Ghế
                        </dt>
                        {/* null = vé không có snapshot. KHÔNG suy ra là vé GA từ null (D10a). */}
                        <dd>{ticket.seatLabel ?? 'Không gán ghế'}</dd>
                      </div>
                      <div>
                        <dt>
                          <CalendarDays aria-hidden="true" /> Ngày tạo vé
                        </dt>
                        <dd>
                          {formatDateOnly(ticket.createdAt)} · {formatTimeOnly(ticket.createdAt)}
                        </dd>
                      </div>
                    </dl>

                    {ticket.status === 'Revoked' ? (
                      <p className="ticket-wallet-revoked">
                        <XCircle aria-hidden="true" /> Vé đã bị thu hồi và không thể sử dụng.
                      </p>
                    ) : (
                      <button
                        type="button"
                        className="ticket-wallet-qr-button"
                        onClick={() =>
                          openTicketId === ticket.ticketId ? closeQr() : openQr(ticket.ticketId)
                        }
                        aria-expanded={openTicketId === ticket.ticketId}
                        aria-controls={`ticket-qr-${ticket.ticketId}`}
                      >
                        <QrCode aria-hidden="true" />
                        {openTicketId === ticket.ticketId ? 'Ẩn mã QR' : 'Hiện mã QR'}
                        {openTicketId === ticket.ticketId ? (
                          <ChevronUp aria-hidden="true" />
                        ) : (
                          <ChevronDown aria-hidden="true" />
                        )}
                      </button>
                    )}

                    {openTicketId === ticket.ticketId && (
                      <div
                        className="ticket-wallet-qr"
                        id={`ticket-qr-${ticket.ticketId}`}
                        aria-live="polite"
                      >
                        {qrPhase === 'loading' && <LoadingState />}
                        {qrPhase === 'error' && (
                          <ErrorState title="Không hiển thị được mã QR" message={qrError} />
                        )}
                        {qrPhase === 'ready' && qr && (
                          <>
                            <span className="ticket-wallet-qr-label">MÃ QR VÀO CỔNG</span>
                            <div
                              className="ticket-wallet-qr-code"
                              role="img"
                              aria-label={`Mã QR vào cổng cho vé ${ticket.ordinal}`}
                            >
                              <QRCodeCanvas value={qr.token} size={240} marginSize={1} />
                            </div>
                            <p className="ticket-wallet-qr-hint">
                              Đưa mã này tới quầy để soát vé. Mã chỉ dùng được cho suất diễn này.
                            </p>
                          </>
                        )}
                      </div>
                    )}
                  </article>
                </li>
              ))}
            </ul>
          )}

          {loadMoreError ? (
            <p className="ticket-wallet-load-error" role="alert">
              {loadMoreError}
            </p>
          ) : null}
          {hasMore ? (
            <button
              className="ticket-wallet-load-more"
              type="button"
              onClick={() => void loadMore()}
              disabled={loadingMore}
              aria-busy={loadingMore}
            >
              {loadingMore ? 'Đang tải vé…' : 'Tải thêm vé'}
            </button>
          ) : null}
        </>
      ) : null}
    </main>
  );
}

function TicketStatusBadge({ status }: { status: TicketView['status'] }) {
  const revoked = status === 'Revoked';
  return (
    <span
      className={`ticket-wallet-status ${revoked ? 'ticket-wallet-status--revoked' : 'ticket-wallet-status--active'}`}
    >
      {revoked ? 'Đã thu hồi' : 'Còn hiệu lực'}
    </span>
  );
}

/** Thông điệp do VIẾT TAY theo mã lỗi; không in mã lỗi hay message của server cho người dùng. */
function qrMessage(error: unknown): string {
  switch (ticketQrErrorCode(error)) {
    case 'TICKET_REVOKED':
      return 'Vé đã bị thu hồi nên không có mã QR.';
    case 'SHOW_CANCELLED':
      return 'Suất diễn đã bị huỷ. Vui lòng xem thông tin hoàn tiền.';
    case 'TICKET_SHOW_UNAVAILABLE':
      return 'Suất diễn không còn khả dụng. Vui lòng liên hệ quầy vé.';
    case 'QR_NOT_CONFIGURED':
      return 'Dịch vụ mã QR chưa sẵn sàng. Vui lòng thử lại sau.';
    case 'NOT_FOUND':
      return 'Không tìm thấy vé này trong tài khoản của bạn.';
    default:
      return error instanceof ApiError && error.status === 401
        ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
        : 'Không lấy được mã QR. Vui lòng thử lại.';
  }
}
