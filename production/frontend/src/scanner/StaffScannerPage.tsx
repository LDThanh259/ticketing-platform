import { useCallback, useRef, useState } from 'react';
import { submitCheckIn, type CheckInOutcome } from '../shared/checkInApi';
import './scanner.css';

/**
 * FRONTEND-028 — Máy quét vé ở cổng.
 *
 * <p><b>Chỉ server được quyết định Accepted.</b> UI hiển thị đúng những gì API trả về; khi
 * không xác nhận được (mạng, timeout, 5xx) màn hình nói "chưa xác nhận" chứ không phải "hợp lệ".
 * Một màn hình báo nhầm "vào được" thì cổng mở ra không kiểm soát — đó là lỗi an ninh, không phải
 * lỗi UI.</p>
 *
 * <p><b>Online-only, không có hàng đợi offline.</b> Vé chưa được server xác nhận thì chưa vào
 * cổng; buffer offline sẽ biến máy quét thành nơi phát hành quyền vào cửa khi mạng chết.</p>
 *
 * <p><b>Chống quét trùng.</b> Một vé được giữ trên màn hình sau khi quét để nhân viên không bấm
 * lại; mỗi lần quét mới có Idempotency-Key riêng, retry của CÙNG lần quét thì dùng lại key cũ.</p>
 */
export function StaffScannerPage() {
  const [token, setToken] = useState('');
  const [showId, setShowId] = useState('');
  const [gateId, setGateId] = useState('');
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<CheckInOutcome | null>(null);
  const [showError, setShowError] = useState('');
  const [gateError, setGateError] = useState('');
  // Key của lần quét ĐANG CHẠY. Retry sau timeout dùng lại đúng key này; lần quét mới thì reset.
  const inFlightKey = useRef<string | null>(null);

  const scan = useCallback(async (retryOf?: string) => {
    if (busy) return;
    if (!showId.trim()) { setShowError('Chọn suất diễn trước khi quét.'); return; }
    if (!gateId.trim()) { setGateError('Chọn cổng trước khi quét.'); return; }
    if (!token.trim()) return;
    setShowError('');
    setGateError('');
    setBusy(true);

    const key = retryOf ?? inFlightKey.current ?? crypto.randomUUID();
    inFlightKey.current = key;

    try {
      const result = await submitCheckIn(
        { showId: showId.trim(), gateId: gateId.trim(), qrToken: token.trim() },
        key,
      );
      setOutcome(result);
      // Chỉ xoá key và mã khi server ĐÃ trả lời. Nếu không xác nhận được thì giữ key để thử lại
      // đúng lần quét này — key mới ở đây là quét lại vé, tức mất đúng tính chất idempotent của D1.
      if (result.status !== 'unconfirmed') {
        inFlightKey.current = null;
        setToken('');
      }
    } finally {
      setBusy(false);
    }
  }, [busy, gateId, showId, token]);

  return (
    <main className="page scanner">
      <h1>Quét vé</h1>

      <form
        className="scanner-form"
        onSubmit={(event) => { event.preventDefault(); void scan(); }}
      >
        <label htmlFor="scanner-show">
          Suất diễn
          <input
            id="scanner-show"
            value={showId}
            onChange={(event) => setShowId(event.target.value)}
            placeholder="UUID suất diễn được phân công"
            aria-invalid={showError ? true : undefined}
          />
          {showError && <span className="scanner-field-error">{showError}</span>}
        </label>

        <label htmlFor="scanner-gate">
          Cổng
          <input
            id="scanner-gate"
            value={gateId}
            onChange={(event) => setGateId(event.target.value)}
            placeholder="UUID cổng được phân công"
            aria-invalid={gateError ? true : undefined}
          />
          {gateError && <span className="scanner-field-error">{gateError}</span>}
        </label>

        <label htmlFor="scanner-token">
          Mã vé
          <input
            id="scanner-token"
            value={token}
            onChange={(event) => setToken(event.target.value)}
            placeholder="Dán hoặc quét nội dung mã QR"
            autoComplete="off"
            spellCheck={false}
          />
        </label>

        <button type="submit" className="btn btn-primary" disabled={busy || token.trim() === ''}>
          {busy ? 'Đang kiểm tra…' : 'Quét vé'}
        </button>
      </form>

      <div aria-live="polite" aria-atomic="true">
        {outcome && <ScanResult outcome={outcome} busy={busy} onRetry={() => void scan(inFlightKey.current ?? undefined)} />}
      </div>
    </main>
  );
}

function ScanResult({
  outcome,
  busy,
  onRetry,
}: {
  outcome: CheckInOutcome;
  busy: boolean;
  onRetry: () => void;
}) {
  if (outcome.status === 'accepted') {
    const seat = outcome.accepted.seatLabel ?? 'Không gán ghế';
    return (
      <div className="scanner-result scanner-accepted" role="status">
        <strong>Vào cổng</strong>
        <span>Ghế: {seat}</span>
        <span className="scanner-muted">{formatTime(outcome.accepted.checkedInAt)}</span>
      </div>
    );
  }

  if (outcome.status === 'unconfirmed') {
    // D6 fail-closed: 503 QR_KEYS_UNAVAILABLE nghĩa là dồng chủ xác minh chưa sẵn sàng, KHÔNG
    // phải kết luận gì về vé. Bấm "Thử lại" lúc đó chỉ đổi một lỗi không tự hết thành nhiều
    // lần gọi vô ích — nên nhân viên được báo đúng việc cần làm: gọi quản trị viên cổng.
    const keysUnavailable = outcome.errorCode === 'QR_KEYS_UNAVAILABLE';
    // Hết phiên: bấm "Thử lại" chỉ dùng lại chính token hết hạn đó, nên hiện nút là bắt nhân viên
    // quét lại vô ích. Bảo họ đăng nhập lại — vé chưa hề bị quét.
    const sessionExpired = outcome.reason === 'auth';
    return (
      <div className="scanner-result scanner-unconfirmed" role="alert">
        <strong>{sessionExpired ? 'Hết phiên nhân viên' : 'Chưa xác nhận'}</strong>
        <span>
          {sessionExpired
            ? 'Phiên đăng nhập đã hết hạn. Vé CHƯA được quét và CHƯA bị từ chối — hãy đăng nhập lại rồi quét lại vé này.'
            : keysUnavailable
              ? 'Dịch vụ xác minh vé đang không sẵn sàng. Vé CHƯA được ghi nhận và CHƯA bị từ chối — hãy báo quản trị viên cổng, không xử lý vé này.'
              : 'Máy chủ chưa trả lời. Vé CHƯA được ghi nhận — kiểm tra mạng rồi thử lại; thử lại sẽ dùng lại đúng lần quét này nên không thể quét trùng.'}
        </span>
        {!keysUnavailable && !sessionExpired && (
          <button type="button" className="btn btn-secondary" onClick={onRetry} disabled={busy}>
            Thử lại
          </button>
        )}
      </div>
    );
  }

  return (
    <div className="scanner-result scanner-denied" role="alert">
      <strong>Từ chối vào cổng</strong>
      <span>{deniedMessage(outcome.code)}</span>
      {outcome.firstCheckedInAt && (
        <span className="scanner-muted">Lần quét đầu: {formatTime(outcome.firstCheckedInAt)}</span>
      )}
    </div>
  );
}

/**
 * Thông điệp viết tay theo mã lỗi của server. Không in message/mã lỗi thô lên màn hình cổng:
 * màn hình này có thể bị người ngoài nhìn thấy, và chi tiết kỹ thuật ở đó chỉ phục vụ kẻ dò lỗi.
 */
function deniedMessage(code: Extract<CheckInOutcome, { status: 'denied' }>['code']): string {
  switch (code) {
    case 'TICKET_ALREADY_USED': return 'Vé này đã được quét trước đó.';
    case 'TICKET_REVOKED': return 'Vé đã bị thu hồi.';
    case 'WRONG_SHOW': return 'Vé không thuộc suất diễn đang quét.';
    case 'EXPIRED_TOKEN': return 'Mã vé đã hết hạn. Vui lòng liên hệ quầy vé.';
    case 'INVALID_TOKEN': return 'Mã vé không hợp lệ.';
    case 'CHECKIN_FORBIDDEN': return 'Bạn chưa được phân công quét vé ở cổng này.';
    case 'IDEMPOTENCY_IN_PROGRESS': return 'Yêu cầu đang được xử lý, vui lòng thử lại sau vài giây.';
    case 'IDEMPOTENCY_KEY_REUSED': return 'Lỗi thiết bị quét — vui lòng báo cho quản lý.';
    case 'RATE_LIMITED': return 'Quá nhiều lượt quét liên tiếp, vui lòng tạm dừng.';
    default: return 'Không thể xác nhận vé. Vui lòng hỏi nhân viên cổng.';
  }
}

function formatTime(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleTimeString('vi-VN');
}