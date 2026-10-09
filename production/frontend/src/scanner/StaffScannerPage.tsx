import { useCallback, useEffect, useRef, useState } from 'react';
import { Camera } from 'lucide-react';
import {
  getMyCheckInScopes,
  submitCheckIn,
  type CheckInOutcome,
  type StaffCheckInScope,
} from '../shared/checkInApi';
import { QrCamera } from './QrCamera';
import './scanner.css';

const SCOPE_STORAGE_KEY = 'ticketbox:scanner-scope:v1';

/**
 * FRONTEND-028 — Máy quét vé ở cổng.
 *
 * QR chỉ tồn tại trong bộ nhớ. Chỉ server được quyết định Accepted; nếu mất mạng, vé hiện
 * "chưa xác nhận" và lần thử lại giữ nguyên Idempotency-Key để không ghi check-in hai lần.
 */
export function StaffScannerPage() {
  const [scope, setScope] = useState(loadScope);
  const [token, setToken] = useState('');
  const [cameraOpen, setCameraOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<CheckInOutcome | null>(null);
  const [availableScopes, setAvailableScopes] = useState<StaffCheckInScope[]>([]);
  const [scopesLoading, setScopesLoading] = useState(true);
  const [scopesError, setScopesError] = useState('');
  const [cameraError, setCameraError] = useState('');
  const inFlightKey = useRef<string | null>(null);
  const inFlightToken = useRef<string | null>(null);
  const busyRef = useRef(false);
  const selectedScope = availableScopes.find(
    (item) => item.showId === scope.showId && item.gateId === scope.gateId
  );

  const loadScopes = useCallback(async (signal?: AbortSignal) => {
    setScopesLoading(true);
    setScopesError('');
    try {
      const items = await getMyCheckInScopes(signal);
      setAvailableScopes(items);
      setScope((current) => {
        const saved = items.find(
          (item) => item.showId === current.showId && item.gateId === current.gateId
        );
        const selected = saved ?? (items.length === 1 ? items[0] : undefined);
        return selected
          ? { showId: selected.showId, gateId: selected.gateId }
          : { showId: '', gateId: '' };
      });
    } catch {
      if (!signal?.aborted) {
        setAvailableScopes([]);
        setScope({ showId: '', gateId: '' });
        setScopesError('Không tải được danh sách phân công. Kiểm tra đăng nhập hoặc mạng rồi tải lại.');
      }
    } finally {
      if (!signal?.aborted) setScopesLoading(false);
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void loadScopes(controller.signal);
    return () => controller.abort();
  }, [loadScopes]);

  useEffect(() => {
    try {
      localStorage.setItem(SCOPE_STORAGE_KEY, JSON.stringify(scope));
    } catch {
      // The scanner still works when the browser disables local storage; staff can re-enter IDs.
    }
  }, [scope]);

  const submitToken = useCallback(
    async (rawToken: string, retry = false) => {
      if (busyRef.current) return;
      const qrToken = rawToken.trim();
      if (!selectedScope) {
        setCameraOpen(false);
        return;
      }
      if (!qrToken) return;

      setCameraError('');
      setCameraOpen(false);
      setBusy(true);
      busyRef.current = true;

      const key = retry && inFlightKey.current ? inFlightKey.current : crypto.randomUUID();
      inFlightKey.current = key;
      inFlightToken.current = qrToken;

      try {
        const result = await submitCheckIn(
          { showId: selectedScope.showId, gateId: selectedScope.gateId, qrToken },
          key
        );
        setOutcome(result);

        if (result.status !== 'unconfirmed') {
          inFlightKey.current = null;
          inFlightToken.current = null;
          if (result.status === 'accepted') navigator.vibrate?.(35);
        }
        // Clear the input after every response; retry state stays in refs and is never persisted.
        setToken('');
      } finally {
        setBusy(false);
        busyRef.current = false;
      }
    },
    [selectedScope]
  );

  const openCamera = () => {
    if (busy || outcome?.status === 'unconfirmed') return;
    if (!selectedScope || scopesLoading || scopesError) return;
    setCameraError('');
    setOutcome(null);
    setCameraOpen(true);
  };

  const retry = () => {
    const pendingToken = inFlightToken.current;
    if (pendingToken) void submitToken(pendingToken, true);
  };

  return (
    <main className="page scanner">
      <header className="scanner-header">
        <div>
          <p className="scanner-eyebrow">TICKETBOX · CỔNG VÀO</p>
          <h1>Quét vé</h1>
        </div>
        <span className="scanner-online-badge">
          <span aria-hidden="true" /> Cần mạng
        </span>
      </header>

      <section className="scanner-scope" aria-labelledby="scanner-scope-title">
        <h2 id="scanner-scope-title">Ca đang quét</h2>
        <label className="scanner-scope-select" htmlFor="scanner-assignment">
          Suất diễn và cổng được phân công
          <select
            id="scanner-assignment"
            value={selectedScope?.assignmentId ?? ''}
            onChange={(event) => {
              const selected = availableScopes.find((item) => item.assignmentId === event.target.value);
              setScope(selected
                ? { showId: selected.showId, gateId: selected.gateId }
                : { showId: '', gateId: '' });
            }}
            disabled={busy || outcome?.status === 'unconfirmed' || scopesLoading || availableScopes.length === 0}
          >
            <option value="">
              {scopesLoading ? 'Đang tải phân công…' : 'Chọn suất diễn và cổng'}
            </option>
            {availableScopes.map((item) => (
              <option key={item.assignmentId} value={item.assignmentId}>
                Suất {item.showId} · Cổng {item.gateCode} — {item.gateName}
              </option>
            ))}
          </select>
        </label>
        {scopesError ? (
          <p className="scanner-field-error" role="alert">{scopesError}</p>
        ) : !scopesLoading && availableScopes.length === 0 ? (
          <p className="scanner-field-error" role="status">
            Tài khoản chưa có phân công check-in còn hiệu lực. Nhờ quản lý phân công suất diễn và cổng, rồi tải lại.
          </p>
        ) : null}
        <p className="scanner-hint">
          Danh sách lấy từ phân công của tài khoản. Máy chủ vẫn kiểm tra quyền ở mỗi lượt quét.
        </p>
        <button
          type="button"
          className="scanner-secondary scanner-scope-refresh"
          onClick={() => void loadScopes()}
          disabled={scopesLoading || busy || outcome?.status === 'unconfirmed'}
        >
          Tải lại phân công
        </button>
      </section>

      <section className="scanner-workspace" aria-label="Quét mã QR vé">
        {cameraOpen ? (
          <QrCamera
            onCode={(qrToken) => void submitToken(qrToken)}
            onError={(message) => setCameraError(message)}
            onClose={() => setCameraOpen(false)}
          />
        ) : (
          <div className="scanner-ready">
            <div className="scanner-camera-icon" aria-hidden="true">
              <Camera size={28} />
            </div>
            <h2>Sẵn sàng soát vé</h2>
            <p>Đưa mã QR vào giữa khung hình. Kết quả được xác nhận trực tiếp từ máy chủ.</p>
            <button
              type="button"
              className="scanner-primary"
              onClick={openCamera}
              disabled={busy || outcome?.status === 'unconfirmed' || !selectedScope || scopesLoading || !!scopesError}
            >
              <Camera size={20} aria-hidden="true" />
              Mở camera quét vé
            </button>
          </div>
        )}
        {cameraError && (
          <p className="scanner-camera-error" role="alert">
            {cameraError}
          </p>
        )}
      </section>

      {busy && (
        <p className="scanner-checking" role="status" aria-live="polite">
          Đang xác nhận vé…
        </p>
      )}

      <div aria-live="polite" aria-atomic="true">
        {outcome && (
          <ScanResult outcome={outcome} busy={busy} onRetry={retry} onNext={openCamera} />
        )}
      </div>

      <details className="scanner-manual">
        <summary>Không mở được camera? Nhập mã QR thủ công</summary>
        <label htmlFor="scanner-token">Nội dung mã QR</label>
        <textarea
          id="scanner-token"
          value={token}
          onChange={(event) => setToken(event.target.value)}
          placeholder="Dán nội dung QR tại đây"
          autoComplete="off"
          spellCheck={false}
          rows={3}
          disabled={busy || outcome?.status === 'unconfirmed'}
        />
        <button
          type="button"
          className="scanner-secondary"
          onClick={() => void submitToken(token)}
          disabled={busy || outcome?.status === 'unconfirmed' || token.trim() === ''}
        >
          Gửi mã để kiểm tra
        </button>
      </details>
    </main>
  );
}

function loadScope(): { showId: string; gateId: string } {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(SCOPE_STORAGE_KEY) ?? '{}');
    if (value && typeof value === 'object') {
      const saved = value as Record<string, unknown>;
      return {
        showId: typeof saved.showId === 'string' ? saved.showId : '',
        gateId: typeof saved.gateId === 'string' ? saved.gateId : '',
      };
    }
  } catch {
    // Ignore malformed or unavailable local storage and let staff enter the scope manually.
  }
  return { showId: '', gateId: '' };
}

function ScanResult({
  outcome,
  busy,
  onRetry,
  onNext,
}: {
  outcome: CheckInOutcome;
  busy: boolean;
  onRetry: () => void;
  onNext: () => void;
}) {
  if (outcome.status === 'accepted') {
    const seat = outcome.accepted.seatLabel ?? 'Không gán ghế';
    return (
      <div className="scanner-result scanner-accepted" role="status">
        <strong>Vào cổng</strong>
        <span>Ghế: {seat}</span>
        <span className="scanner-muted">{formatTime(outcome.accepted.checkedInAt)}</span>
        <button type="button" className="scanner-result-action" onClick={onNext}>
          Quét vé tiếp theo
        </button>
      </div>
    );
  }

  if (outcome.status === 'unconfirmed') {
    const keysUnavailable = outcome.errorCode === 'QR_KEYS_UNAVAILABLE';
    const sessionExpired = outcome.reason === 'auth';
    const stillProcessing = outcome.reason === 'processing';
    const rateLimited = outcome.reason === 'rate-limited';
    return (
      <div className="scanner-result scanner-unconfirmed" role="alert">
        <strong>{sessionExpired ? 'Hết phiên nhân viên' : 'Chưa xác nhận'}</strong>
        <span>
          {sessionExpired
            ? 'Phiên đăng nhập đã hết hạn. Vé CHƯA được quét và CHƯA bị từ chối — hãy đăng nhập lại rồi quét lại vé này.'
            : keysUnavailable
              ? 'Dịch vụ xác minh vé đang không sẵn sàng. Vé CHƯA được ghi nhận và CHƯA bị từ chối — hãy báo quản trị viên cổng, không xử lý vé này.'
              : stillProcessing
                ? `Lượt quét vẫn đang được xử lý. Đợi khoảng ${outcome.retryAfterSeconds ?? 2} giây rồi thử lại lượt này.`
                : rateLimited
                  ? `Máy quét đang tạm giới hạn. Đợi ${outcome.retryAfterSeconds ?? 2} giây rồi thử lại lượt này.`
                  : 'Máy chủ chưa trả lời. Vé CHƯA được ghi nhận — kiểm tra mạng rồi thử lại; thử lại sẽ dùng lại đúng lượt quét này.'}
        </span>
        {!keysUnavailable && !sessionExpired && (
          <button type="button" className="scanner-result-action" onClick={onRetry} disabled={busy}>
            Thử lại lượt quét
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
      <button type="button" className="scanner-result-action" onClick={onNext}>
        Quét vé khác
      </button>
    </div>
  );
}

function deniedMessage(code: Extract<CheckInOutcome, { status: 'denied' }>['code']): string {
  switch (code) {
    case 'TICKET_ALREADY_USED':
      return 'Vé này đã được quét trước đó.';
    case 'TICKET_REVOKED':
      return 'Vé đã bị thu hồi.';
    case 'WRONG_SHOW':
      return 'Vé không thuộc suất diễn đang quét.';
    case 'EXPIRED_TOKEN':
      return 'Mã vé đã hết hạn. Vui lòng liên hệ quầy vé.';
    case 'INVALID_TOKEN':
      return 'Mã vé không hợp lệ.';
    case 'CHECKIN_FORBIDDEN':
      return 'Bạn chưa được phân công quét vé ở cổng này.';
    case 'IDEMPOTENCY_IN_PROGRESS':
      return 'Yêu cầu đang được xử lý, vui lòng thử lại sau vài giây.';
    case 'IDEMPOTENCY_KEY_REUSED':
      return 'Lỗi thiết bị quét — vui lòng báo cho quản lý.';
    case 'RATE_LIMITED':
      return 'Quá nhiều lượt quét liên tiếp, vui lòng tạm dừng.';
    default:
      return 'Không thể xác nhận vé. Vui lòng hỏi nhân viên cổng.';
  }
}

function formatTime(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleTimeString('vi-VN');
}
