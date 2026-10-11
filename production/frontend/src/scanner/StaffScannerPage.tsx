import { useCallback, useEffect, useRef, useState } from 'react';
import { Camera } from 'lucide-react';
import {
  createOfflineCheckInBundle,
  getOfflineTicketChanges,
  getMyCheckInScopes,
  submitCheckIn,
  syncOfflineCheckIns,
  type CheckInOutcome,
  type StaffCheckInScope,
} from '../shared/checkInApi';
import { QrCamera } from './QrCamera';
import {
  deleteOfflineBundle,
  addOfflineTicketChanges,
  enqueueOfflineScan,
  listOfflineScans,
  loadOfflineBundle,
  removeOfflineScans,
  saveOfflineBundle,
  verifyOfflineQr,
  type OfflineCheckInBundle,
  type OfflineQueuedScan,
} from './offlineScanner';
import './scanner.css';

const SCOPE_STORAGE_KEY = 'ticketbox:scanner-scope:v1';
const BUNDLE_STORAGE_KEY = 'ticketbox:scanner-offline-bundle:v1';
type ScannerOutcome = CheckInOutcome | {
  status: 'offlineQueued';
  ticketId: string;
  seatLabel?: string | null;
  scannedAt: string;
};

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
  const [offlineOutcome, setOfflineOutcome] = useState<ScannerOutcome | null>(null);
  const [offlineBundle, setOfflineBundle] = useState<OfflineCheckInBundle | null>(null);
  const [pendingOfflineCount, setPendingOfflineCount] = useState(0);
  const [isOnline, setIsOnline] = useState(navigator.onLine);
  const [offlineMessage, setOfflineMessage] = useState('');
  const [syncingOffline, setSyncingOffline] = useState(false);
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
  const offlineScope = offlineBundle && offlineBundle.showId === scope.showId && offlineBundle.gateId === scope.gateId
    ? { assignmentId: 'offline-bundle', showId: offlineBundle.showId, gateId: offlineBundle.gateId, gateCode: '', gateName: 'gói offline' }
    : undefined;
  const scanScope = selectedScope ?? offlineScope;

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
    const update = () => setIsOnline(navigator.onLine);
    window.addEventListener('online', update);
    window.addEventListener('offline', update);
    let cancelled = false;
    const loadSavedBundle = async () => {
      try {
        const id = localStorage.getItem(BUNDLE_STORAGE_KEY);
        if (!id) return;
        const saved = await loadOfflineBundle(id);
        if (cancelled || !saved) return;
        setOfflineBundle(saved);
        setScope((current) => current.showId && current.gateId
          ? current
          : { showId: saved.showId, gateId: saved.gateId });
        const queued = await listOfflineScans(saved.bundleId);
        if (!cancelled) setPendingOfflineCount(queued.length);
      } catch {
        if (!cancelled) setOfflineMessage('Không đọc được gói offline trên thiết bị.');
      }
    };
    void loadSavedBundle();
    return () => {
      cancelled = true;
      window.removeEventListener('online', update);
      window.removeEventListener('offline', update);
    };
  }, []);

  useEffect(() => {
    const bundleId = offlineBundle?.bundleId;
    if (!bundleId || !isOnline) return;
    let active = true;
    const refreshRevocations = async () => {
      try {
        const { changes } = await getOfflineTicketChanges(bundleId);
        if (!active || changes.length === 0) return;
        const updated = await addOfflineTicketChanges(bundleId, changes.map((change) => change.ticketId));
        if (active && updated) setOfflineBundle(updated);
      } catch {
        // Keep the last server-confirmed delta. The next online poll retries.
      }
    };
    void refreshRevocations();
    const timer = window.setInterval(() => void refreshRevocations(), 60_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [offlineBundle?.bundleId, isOnline]);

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
      if (!scanScope) {
        setCameraOpen(false);
        return;
      }
      if (!qrToken) return;

      setCameraError('');
      setCameraOpen(false);
      setBusy(true);
      busyRef.current = true;
      setOfflineOutcome(null);
      const scannedAt = new Date();

      const queueOffline = async () => {
        if (!offlineBundle || offlineBundle.showId !== scanScope.showId || offlineBundle.gateId !== scanScope.gateId) {
          setOutcome({ status: 'unconfirmed', reason: 'network' });
          return;
        }
        const verified = await verifyOfflineQr(qrToken, offlineBundle, scannedAt);
        if (!verified.valid) {
          setOutcome({ status: 'denied', code: verified.code });
          return;
        }
        const queued: OfflineQueuedScan = {
          eventId: crypto.randomUUID(), bundleId: offlineBundle.bundleId,
          ticketId: verified.ticket.ticketId, qrToken, scannedAt: scannedAt.toISOString(),
        };
        if (!await enqueueOfflineScan(queued)) {
          setOutcome({ status: 'denied', code: 'TICKET_ALREADY_USED' });
          return;
        }
        setOutcome(null);
        setOfflineOutcome({
          status: 'offlineQueued', ticketId: verified.ticket.ticketId,
          seatLabel: verified.ticket.seatLabel, scannedAt: queued.scannedAt,
        });
        setPendingOfflineCount((count) => count + 1);
        inFlightKey.current = null;
        inFlightToken.current = null;
        navigator.vibrate?.(35);
      };

      const key = retry && inFlightKey.current ? inFlightKey.current : crypto.randomUUID();
      inFlightKey.current = key;
      inFlightToken.current = qrToken;

      try {
        if (!isOnline) {
          await queueOffline();
        } else {
          const result = await submitCheckIn(
            { showId: scanScope.showId, gateId: scanScope.gateId, qrToken }, key
          );
          if (result.status === 'unconfirmed' && result.reason === 'network' && offlineBundle) {
            await queueOffline();
          } else {
            setOutcome(result);
          }

          if (result.status !== 'unconfirmed') {
            inFlightKey.current = null;
            inFlightToken.current = null;
            if (result.status === 'accepted') navigator.vibrate?.(35);
          }
        }
        // Clear the input after every response; retry state stays in refs and is never persisted.
        setToken('');
      } catch {
        setOutcome({ status: 'unconfirmed', reason: 'network' });
      } finally {
        setBusy(false);
        busyRef.current = false;
      }
    },
    [scanScope, offlineBundle, isOnline]
  );

  const downloadOfflineBundle = async () => {
    if (!selectedScope || pendingOfflineCount > 0 || busy) return;
    setOfflineMessage('Đang tải danh sách vé hợp lệ…');
    try {
      const bundle = await createOfflineCheckInBundle(selectedScope.showId, selectedScope.gateId);
      await saveOfflineBundle(bundle);
      if (offlineBundle && offlineBundle.bundleId !== bundle.bundleId) {
        await deleteOfflineBundle(offlineBundle.bundleId);
      }
      localStorage.setItem(BUNDLE_STORAGE_KEY, bundle.bundleId);
      setOfflineBundle(bundle);
      setOfflineMessage(`Đã lưu ${bundle.tickets.length.toLocaleString('vi-VN')} vé trên thiết bị, dùng đến ${formatTime(bundle.expiresAt)}.`);
    } catch {
      setOfflineMessage('Không tải được gói offline. Kiểm tra mạng hoặc phân công rồi thử lại.');
    }
  };

  const syncOfflineQueue = async () => {
    if (!offlineBundle || pendingOfflineCount === 0 || !isOnline || syncingOffline) return;
    setSyncingOffline(true);
    setOfflineMessage('Đang đồng bộ hàng đợi check-in…');
    try {
      const queued = await listOfflineScans(offlineBundle.bundleId);
      let processed = 0;
      let rejected = 0;
      let conflicts = 0;
      let warnings = 0;
      const errorCodes = new Set<string>();
      for (let start = 0; start < queued.length; start += 100) {
        const batch = queued.slice(start, start + 100);
        const response = await syncOfflineCheckIns(offlineBundle.bundleId, batch.map(({ eventId, qrToken, scannedAt }) => ({
          eventId, qrToken, scannedAt,
        })));
        const completed = response.items.filter((item) =>
          item.outcome === 'Accepted' || item.outcome === 'AlreadyUsed' || item.outcome === 'Conflict');
        await removeOfflineScans(completed.map((item) => item.eventId));
        processed += completed.length;
        conflicts += completed.filter((item) => item.outcome === 'Conflict').length;
        warnings += completed.filter((item) => (item.warnings?.length ?? 0) > 0).length;
        const unresolved = response.items.filter((item) =>
          item.outcome !== 'Accepted' && item.outcome !== 'AlreadyUsed' && item.outcome !== 'Conflict');
        rejected += unresolved.length;
        unresolved.forEach((item) => errorCodes.add(item.errorCode || 'UNKNOWN'));
      }
      setPendingOfflineCount(Math.max(0, queued.length - processed));
      setOfflineMessage(rejected > 0
        ? `Máy chủ đã xử lý ${processed} lượt (${conflicts} xung đột); ${rejected} lượt chưa được chấp nhận và vẫn giữ trên thiết bị. Mã lỗi: ${[...errorCodes].join(', ')}. Báo trưởng cổng để đối soát.`
        : `Đã đồng bộ ${processed} lượt (${conflicts} xung đột, ${warnings} lượt có cảnh báo thời gian/trạng thái). Kết quả theo cổng đã được máy chủ đối soát.`);
    } catch {
      setOfflineMessage('Chưa đồng bộ xong; các lượt đang chờ vẫn được giữ trên thiết bị.');
    } finally {
      setSyncingOffline(false);
    }
  };

  const clearOfflineBundle = async () => {
    if (!offlineBundle || pendingOfflineCount > 0 || !window.confirm('Xóa gói offline khỏi thiết bị này?')) return;
    await deleteOfflineBundle(offlineBundle.bundleId);
    localStorage.removeItem(BUNDLE_STORAGE_KEY);
    setOfflineBundle(null);
    setOfflineMessage('Đã xóa gói offline khỏi thiết bị.');
  };

  const openCamera = () => {
    if (busy || outcome?.status === 'unconfirmed') return;
    if (!scanScope || (scopesLoading && !offlineScope) || (scopesError && !offlineScope)) return;
    setCameraError('');
    setOutcome(null);
    setOfflineOutcome(null);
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
        <span className={isOnline ? 'scanner-online-badge' : 'scanner-offline-badge'}>
          <span aria-hidden="true" /> {isOnline ? 'Đang kết nối' : 'Ngoại tuyến'}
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
              {offlineScope ? `Gói offline · ${offlineBundle?.showId} · ${offlineBundle?.gateId}` : scopesLoading ? 'Đang tải phân công…' : 'Chọn suất diễn và cổng'}
            </option>
            {availableScopes.map((item) => (
              <option key={item.assignmentId} value={item.assignmentId}>
                Suất {item.showId} · Cổng {item.gateCode} — {item.gateName}
              </option>
            ))}
          </select>
        </label>
        {scopesError && !offlineScope ? (
          <p className="scanner-field-error" role="alert">{scopesError}</p>
        ) : !offlineScope && !scopesLoading && availableScopes.length === 0 ? (
          <p className="scanner-field-error" role="status">
            Tài khoản chưa có phân công check-in còn hiệu lực. Nhờ quản lý phân công suất diễn và cổng, rồi tải lại.
          </p>
        ) : null}
        <p className="scanner-hint">
          {offlineScope
            ? 'Đang dùng gói do máy chủ cấp trước đó. Lượt offline chờ đồng bộ mới được đối soát cuối.'
            : 'Danh sách lấy từ phân công của tài khoản. Máy chủ vẫn kiểm tra quyền ở mỗi lượt quét.'}
        </p>
        <button
          type="button"
          className="scanner-secondary scanner-scope-refresh"
          onClick={() => void loadScopes()}
          disabled={scopesLoading || busy || outcome?.status === 'unconfirmed'}
        >
          Tải lại phân công
        </button>
        {selectedScope && isOnline && (
          <button type="button" className="scanner-secondary" onClick={() => void downloadOfflineBundle()}
            disabled={busy || pendingOfflineCount > 0}>
            Tải gói offline · 12 giờ
          </button>
        )}
        {offlineScope && offlineBundle && <>
          <p className="scanner-hint">Gói có {offlineBundle.tickets.length.toLocaleString('vi-VN')} vé · còn hiệu lực đến {formatTime(offlineBundle.expiresAt)}.</p>
          {pendingOfflineCount === 0 && <button type="button" className="scanner-secondary" onClick={() => void clearOfflineBundle()}>Xóa gói offline khỏi thiết bị</button>}
        </>}
        {pendingOfflineCount > 0 && (
          <button type="button" className="scanner-secondary" onClick={() => void syncOfflineQueue()}
            disabled={!isOnline || syncingOffline}>
            {syncingOffline ? 'Đang đồng bộ…' : `Đồng bộ ${pendingOfflineCount} lượt offline`}
          </button>
        )}
        {offlineMessage && <p className="scanner-hint" role="status">{offlineMessage}</p>}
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
            <p>{isOnline ? 'Đưa mã QR vào giữa khung hình. Kết quả được xác nhận trực tiếp từ máy chủ.' : 'Đưa mã QR vào giữa khung hình. Vé hợp lệ trong gói offline sẽ được xếp hàng chờ đồng bộ.'}</p>
            <button
              type="button"
              className="scanner-primary"
              onClick={openCamera}
              disabled={busy || outcome?.status === 'unconfirmed' || !scanScope || (scopesLoading && !offlineScope) || (!!scopesError && !offlineScope)}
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
        {(outcome || offlineOutcome) && (
          <ScanResult outcome={offlineOutcome ?? outcome!} busy={busy} onRetry={retry} onNext={openCamera} />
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
  outcome: ScannerOutcome;
  busy: boolean;
  onRetry: () => void;
  onNext: () => void;
}) {
  if (outcome.status === 'offlineQueued') {
    return (
      <div className="scanner-result scanner-offline-result" role="status">
        <strong>Đã ghi cục bộ · chờ đồng bộ</strong>
        <span>Ghế: {outcome.seatLabel ?? 'Không gán ghế'}</span>
        <span className="scanner-muted">{formatTime(outcome.scannedAt)}</span>
        <span className="scanner-muted">Chưa phải xác nhận cuối của máy chủ. Vé bị thu hồi khi thiết bị offline vẫn có thể được nhận.</span>
        <button type="button" className="scanner-result-action" onClick={onNext}>Quét vé tiếp theo</button>
      </div>
    );
  }
  if (outcome.status === 'accepted') {
    const seat = outcome.accepted.seatLabel ?? 'Không gán ghế';
    return (
      <div className="scanner-result scanner-accepted" role="status">
        <strong>Vào cổng</strong>
        {outcome.accepted.eventName && <span>{outcome.accepted.eventName}</span>}
        {outcome.accepted.showStartAt && (
          <span className="scanner-muted">{formatTime(outcome.accepted.showStartAt)} · {outcome.accepted.venueName ?? 'Địa điểm chưa có'}</span>
        )}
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
    case 'SHOW_CANCELLED':
      return 'Suất diễn đã bị hủy. Không nhận vé tại cổng; vui lòng hướng khách đến quầy hỗ trợ.';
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
    case 'TICKET_NOT_IN_OFFLINE_SNAPSHOT':
      return 'Vé không có trong danh sách đã tải trước. Kết nối mạng hoặc liên hệ trưởng cổng.';
    default:
      return 'Không thể xác nhận vé. Vui lòng hỏi nhân viên cổng.';
  }
}

function formatTime(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleTimeString('vi-VN');
}
