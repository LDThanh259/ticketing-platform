import { useCallback, useEffect, useRef, useState } from 'react';
import { BrowserQRCodeReader } from '@zxing/browser';
import { Camera, ImagePlus, QrCode } from 'lucide-react';
import {
  createOfflineCheckInBundle,
  getOfflineCheckInStatuses,
  getOfflineTicketChanges,
  getMyCheckInScopes,
  submitCheckIn,
  syncOfflineCheckIns,
  type CheckInOutcome,
  type StaffCheckInScope,
} from '../shared/checkInApi';
import { QrCamera } from './QrCamera';
import { useConfirm } from '../components/ui/ConfirmDialog';
import {
  deleteOfflineBundle,
  addOfflineTicketChanges,
  dismissOfflineConflicts,
  enqueueOfflineScan,
  listOfflineScanResults,
  listOfflineScans,
  loadOfflineBundle,
  removeOfflineScans,
  saveOfflineBundle,
  saveOfflineScanResults,
  pruneOfflineScanResults,
  updateOfflineScanResults,
  verifyOfflineQr,
  type OfflineCheckInBundle,
  type OfflineQueuedScan,
} from './offlineScanner';
import './scanner.css';

const SCOPE_STORAGE_KEY = 'ticketbox:scanner-scope:v1';
const BUNDLE_STORAGE_KEY = 'ticketbox:scanner-offline-bundle:v1';
const STATUS_POLL_CURSOR_KEY = 'ticketbox:scanner-status-cursor:v1';
const STATUS_POLL_BATCH_SIZE = 100;
const STATUS_POLL_BATCHES_PER_CYCLE = 10;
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
  const confirm = useConfirm();
  const [scope, setScope] = useState(loadScope);
  const [token, setToken] = useState('');
  const [cameraOpen, setCameraOpen] = useState(false);
  const [readingImage, setReadingImage] = useState(false);
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<CheckInOutcome | null>(null);
  const [offlineOutcome, setOfflineOutcome] = useState<ScannerOutcome | null>(null);
  const [offlineBundle, setOfflineBundle] = useState<OfflineCheckInBundle | null>(null);
  const [pendingOfflineCount, setPendingOfflineCount] = useState(0);
  const [isOnline, setIsOnline] = useState(navigator.onLine);
  const [offlineMessage, setOfflineMessage] = useState('');
  const [retroactiveConflictIds, setRetroactiveConflictIds] = useState<string[]>([]);
  const [syncingOffline, setSyncingOffline] = useState(false);
  const [availableScopes, setAvailableScopes] = useState<StaffCheckInScope[]>([]);
  const [scopesLoading, setScopesLoading] = useState(true);
  const [scopesError, setScopesError] = useState('');
  const [cameraError, setCameraError] = useState('');
  const [lastScanWasImage, setLastScanWasImage] = useState(false);
  const imageInputRef = useRef<HTMLInputElement>(null);
  const readingImageRef = useRef(false);
  const inFlightKey = useRef<string | null>(null);
  const inFlightToken = useRef<string | null>(null);
  const statusPollCursor = useRef<string | null>(null);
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
    let active = true;
    let refreshing = false;
    const refreshScanStatuses = async () => {
      if (refreshing) return;
      refreshing = true;
      try {
        let results = await listOfflineScanResults();
        if (!active) return;
        const showPendingNotice = () => setRetroactiveConflictIds(results
          .filter((result) => result.reconciledFromAcceptedAt)
          .map((result) => result.eventId));
        showPendingNotice();
        if (!isOnline) return;

        const accepted = results.filter((result) => result.outcome === 'Accepted')
          .sort((a, b) => a.eventId < b.eventId ? -1 : a.eventId > b.eventId ? 1 : 0);
        if (statusPollCursor.current === null) {
          try {
            statusPollCursor.current = localStorage.getItem(STATUS_POLL_CURSOR_KEY) ?? '';
          } catch {
            statusPollCursor.current = '';
          }
        }
        const firstAfterCursor = accepted.findIndex((result) => result.eventId > statusPollCursor.current!);
        const startIndex = firstAfterCursor < 0 ? 0 : firstAfterCursor;
        const scheduled = [...accepted.slice(startIndex), ...accepted.slice(0, startIndex)]
          .slice(0, STATUS_POLL_BATCH_SIZE * STATUS_POLL_BATCHES_PER_CYCLE);
        let pruned = false;
        for (let start = 0; start < scheduled.length; start += STATUS_POLL_BATCH_SIZE) {
          const batch = scheduled.slice(start, start + STATUS_POLL_BATCH_SIZE);
          const response = await getOfflineCheckInStatuses(batch.map((result) => result.eventId));
          if (!active) return;
          const current = new Map(batch.map((result) => [result.eventId, result.outcome]));
          const changed = response.items.filter((item) => current.get(item.eventId) !== item.outcome);
          if (changed.length > 0) {
            await updateOfflineScanResults(changed);
            results = await listOfflineScanResults();
            if (!active) return;
            showPendingNotice();
          }
          if (!pruned) {
            await pruneOfflineScanResults(response.serverNow);
            results = await listOfflineScanResults();
            if (!active) return;
            showPendingNotice();
            pruned = true;
          }
          statusPollCursor.current = batch[batch.length - 1].eventId;
          try {
            localStorage.setItem(STATUS_POLL_CURSOR_KEY, statusPollCursor.current);
          } catch {
            // The in-memory cursor still keeps this mounted scanner moving forward.
          }
        }
      } catch {
        // A later poll retries; local sync results remain available on this device.
      } finally {
        refreshing = false;
      }
    };
    void refreshScanStatuses();
    if (!isOnline) return () => { active = false; };
    const timer = window.setInterval(() => void refreshScanStatuses(), 60_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [isOnline]);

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
    if (!selectedScope || pendingOfflineCount > 0 || busy || readingImage) return;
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
    if (!offlineBundle || pendingOfflineCount === 0 || !isOnline || syncingOffline || readingImage) return;
    setSyncingOffline(true);
    setOfflineMessage('Đang đồng bộ hàng đợi check-in…');
    try {
      const queued = await listOfflineScans(offlineBundle.bundleId);
      let processed = 0;
      let rejected = 0;
      let invalidTimes = 0;
      let conflicts = 0;
      let warnings = 0;
      const errorCodes = new Set<string>();
      // Từ chối cuối cùng: máy chủ không bao giờ nhận các lượt này, giữ lại chỉ chặn việc xóa/tải gói mới.
      const terminalTimeErrors = new Set([
        'SCAN_TIME_OUTSIDE_BUNDLE', 'SCAN_TIME_OUTSIDE_ASSIGNMENT', 'STAFF_ACCESS_REVOKED',
      ]);
      for (let start = 0; start < queued.length; start += 100) {
        const batch = queued.slice(start, start + 100);
        const response = await syncOfflineCheckIns(offlineBundle.bundleId, batch.map(({ eventId, qrToken, scannedAt }) => ({
          eventId, qrToken, scannedAt,
        })));
        const isCompleted = (item: { outcome: string; errorCode?: string }) =>
          item.outcome === 'Accepted' || item.outcome === 'AlreadyUsed' || item.outcome === 'Conflict' ||
          (item.outcome === 'Rejected' && terminalTimeErrors.has(item.errorCode ?? ''));
        const completed = response.items.filter(isCompleted);
        const acceptedScans = new Map(batch.map((scan) => [scan.eventId, scan]));
        await saveOfflineScanResults(completed.filter((item) => item.outcome === 'Accepted')
          .flatMap((item) => {
            const scan = acceptedScans.get(item.eventId);
            return scan ? [{
              eventId: item.eventId, bundleId: offlineBundle.bundleId, ticketId: scan.ticketId,
              outcome: 'Accepted' as const, checkedInAt: item.checkedInAt,
            }] : [];
          }));
        await updateOfflineScanResults(completed.filter((item) => item.outcome === 'Conflict')
          .map((item) => ({
            eventId: item.eventId, outcome: 'Conflict' as const, checkedInAt: item.checkedInAt,
          })));
        await removeOfflineScans(completed.map((item) => item.eventId));
        processed += completed.length;
        invalidTimes += completed.filter((item) => terminalTimeErrors.has(item.errorCode ?? '')).length;
        conflicts += completed.filter((item) => item.outcome === 'Conflict').length;
        warnings += completed.filter((item) =>
          (item.warnings ?? []).some((warning) => warning !== 'SCANNED_AT_UNVERIFIED')).length;
        const unresolved = response.items.filter((item) => !isCompleted(item));
        rejected += unresolved.length;
        unresolved.forEach((item) => errorCodes.add(item.errorCode || 'UNKNOWN'));
      }
      setPendingOfflineCount(Math.max(0, queued.length - processed));
      const storedResults = await listOfflineScanResults();
      setRetroactiveConflictIds(storedResults
        .filter((result) => result.reconciledFromAcceptedAt)
        .map((result) => result.eventId));
      setOfflineMessage(rejected > 0
        ? `Máy chủ đã xử lý ${processed} lượt (${conflicts} xung đột, ${invalidTimes} lượt sai thời gian hoặc sau khi bị thu hồi quyền bị từ chối và xóa khỏi hàng đợi); ${rejected} lượt chưa được chấp nhận và vẫn giữ trên thiết bị. Mã lỗi: ${[...errorCodes].join(', ')}. Báo trưởng cổng để đối soát.`
        : invalidTimes > 0
          ? `Đã đồng bộ ${processed} lượt (${conflicts} xung đột). ${invalidTimes} lượt ngoài cửa sổ được phép hoặc sau khi bị thu hồi quyền đã bị từ chối và xóa khỏi hàng đợi.`
          : `Đã đồng bộ ${processed} lượt (${conflicts} xung đột, ${warnings} lượt có cảnh báo thời gian/trạng thái). Máy chủ chọn ScannedAt do thiết bị báo cáo sớm nhất; mốc này không xác minh được (best-effort).`);
    } catch {
      setOfflineMessage('Chưa đồng bộ xong; các lượt đang chờ vẫn được giữ trên thiết bị.');
    } finally {
      setSyncingOffline(false);
    }
  };

  const clearOfflineBundle = async () => {
    if (!offlineBundle || pendingOfflineCount > 0 || !(await confirm({
      title: 'Xóa gói offline?',
      description: 'Gói offline đã tải về sẽ bị xóa khỏi thiết bị này.',
      confirmLabel: 'Xóa gói',
      tone: 'danger',
    }))) return;
    await deleteOfflineBundle(offlineBundle.bundleId);
    localStorage.removeItem(BUNDLE_STORAGE_KEY);
    setOfflineBundle(null);
    setOfflineMessage('Đã xóa gói offline khỏi thiết bị.');
  };

  const openCamera = () => {
    if (busy || readingImageRef.current || outcome?.status === 'unconfirmed') return;
    if (!scanScope || (scopesLoading && !offlineScope) || (scopesError && !offlineScope)) return;
    setCameraError('');
    setOutcome(null);
    setOfflineOutcome(null);
    setLastScanWasImage(false);
    setCameraOpen(true);
  };

  const scanQrImage = async (file: File) => {
    if (busyRef.current || readingImageRef.current || outcome?.status === 'unconfirmed') return;
    setCameraError('');
    setOutcome(null);
    setOfflineOutcome(null);
    setLastScanWasImage(false);
    if (file.type && !file.type.startsWith('image/')) {
      setCameraError('Vui lòng chọn tệp ảnh có chứa mã QR.');
      return;
    }
    if (!scanScope) {
      setCameraError('Hãy chọn suất diễn và cổng trước khi soát vé.');
      return;
    }

    readingImageRef.current = true;
    setReadingImage(true);
    setCameraOpen(false);
    let imageUrl: string | null = null;
    try {
      imageUrl = URL.createObjectURL(file);
      const result = await new BrowserQRCodeReader().decodeFromImageUrl(imageUrl);
      readingImageRef.current = false;
      setReadingImage(false);
      setLastScanWasImage(true);
      await submitToken(result.getText());
    } catch {
      setCameraError('Không đọc được mã QR trong ảnh. Hãy chọn ảnh rõ nét, không bị cắt và thử lại.');
    } finally {
      if (imageUrl) URL.revokeObjectURL(imageUrl);
      readingImageRef.current = false;
      setReadingImage(false);
    }
  };

  const returnToScanOptions = () => {
    setCameraError('');
    setOutcome(null);
    setOfflineOutcome(null);
    setLastScanWasImage(false);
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
            disabled={busy || readingImage || outcome?.status === 'unconfirmed' || scopesLoading || availableScopes.length === 0}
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
            ? 'ScannedAt do thiết bị báo cáo, không xác minh được. Mốc sớm nhất thắng theo best-effort; chỉnh giờ có thể đổi cổng/người được ghi nhận.'
            : 'Danh sách lấy từ phân công của tài khoản. Máy chủ vẫn kiểm tra quyền ở mỗi lượt quét.'}
        </p>
        <button
          type="button"
          className="scanner-secondary scanner-scope-refresh"
          onClick={() => void loadScopes()}
          disabled={scopesLoading || busy || readingImage || outcome?.status === 'unconfirmed'}
        >
          Tải lại phân công
        </button>
        {selectedScope && isOnline && (
          <button type="button" className="scanner-secondary" onClick={() => void downloadOfflineBundle()}
            disabled={busy || readingImage || pendingOfflineCount > 0}>
            Tải gói offline · 12 giờ
          </button>
        )}
        {offlineScope && offlineBundle && <>
          <p className="scanner-hint">Gói có {offlineBundle.tickets.length.toLocaleString('vi-VN')} vé · còn hiệu lực đến {formatTime(offlineBundle.expiresAt)}.</p>
          {pendingOfflineCount === 0 && <button type="button" className="scanner-secondary" onClick={() => void clearOfflineBundle()} disabled={busy || readingImage}>Xóa gói offline khỏi thiết bị</button>}
        </>}
        {pendingOfflineCount > 0 && (
          <button type="button" className="scanner-secondary" onClick={() => void syncOfflineQueue()}
            disabled={!isOnline || syncingOffline || readingImage}>
            {syncingOffline ? 'Đang đồng bộ…' : `Đồng bộ ${pendingOfflineCount} lượt offline`}
          </button>
        )}
        {offlineMessage && <p className="scanner-hint" role="status">{offlineMessage}</p>}
        {retroactiveConflictIds.length > 0 && <>
          <p className="scanner-field-error" role="alert">
            Máy chủ đã đối soát lại {retroactiveConflictIds.length} lượt offline trước đây từ được nhận thành xung đột. Báo trưởng cổng để xử lý.
          </p>
          <button type="button" className="scanner-secondary" onClick={() => {
            void dismissOfflineConflicts(retroactiveConflictIds).then(() => setRetroactiveConflictIds([]));
          }}>
            Đã xem kết quả đối soát
          </button>
        </>}
      </section>

      <section className="scanner-workspace" aria-label="Quét mã QR vé">
        {cameraOpen ? (
          <QrCamera
            onCode={(qrToken) => {
              setLastScanWasImage(false);
              void submitToken(qrToken);
            }}
            onError={(message) => setCameraError(message)}
            onClose={() => setCameraOpen(false)}
          />
        ) : (
          <div className="scanner-ready">
            <div className="scanner-camera-icon" aria-hidden="true">
              <QrCode size={28} />
            </div>
            <h2>Sẵn sàng soát vé</h2>
            <p>
              {isOnline
                ? 'Chọn ảnh chứa mã QR hoặc quét bằng camera. Kết quả được xác nhận trực tiếp từ máy chủ.'
                : 'Chọn ảnh chứa mã QR hoặc quét bằng camera. Vé hợp lệ trong gói offline sẽ được xếp hàng chờ đồng bộ.'}
              {' '}Ảnh được đọc trên thiết bị, không tải lên máy chủ.
            </p>
            <input
              ref={imageInputRef}
              id="scanner-qr-image"
              className="scanner-file-input"
              type="file"
              accept="image/*"
              aria-label="Chọn ảnh chứa mã QR"
              disabled={busy || readingImage || outcome?.status === 'unconfirmed'}
              onChange={(event) => {
                const file = event.currentTarget.files?.[0];
                event.currentTarget.value = '';
                if (file) void scanQrImage(file);
              }}
            />
            <button
              type="button"
              className="scanner-primary"
              onClick={() => imageInputRef.current?.click()}
              aria-controls="scanner-qr-image"
              disabled={busy || readingImage || outcome?.status === 'unconfirmed' || !scanScope || (scopesLoading && !offlineScope) || (!!scopesError && !offlineScope)}
            >
              <ImagePlus size={20} aria-hidden="true" />
              Tải ảnh QR lên
            </button>
            <button
              type="button"
              className="scanner-secondary"
              onClick={openCamera}
              disabled={busy || readingImage || outcome?.status === 'unconfirmed' || !scanScope || (scopesLoading && !offlineScope) || (!!scopesError && !offlineScope)}
            >
              <Camera size={20} aria-hidden="true" />
              Mở camera quét vé
            </button>
          </div>
        )}
        {readingImage && (
          <p className="scanner-checking" role="status" aria-live="polite">
            Đang đọc mã QR trong ảnh…
          </p>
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
          <ScanResult
            outcome={offlineOutcome ?? outcome!}
            busy={busy}
            onRetry={retry}
            onNext={lastScanWasImage ? returnToScanOptions : openCamera}
          />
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
          disabled={busy || readingImage || outcome?.status === 'unconfirmed'}
        />
        <button
          type="button"
          className="scanner-secondary"
          onClick={() => {
            setLastScanWasImage(false);
            void submitToken(token);
          }}
          disabled={busy || readingImage || outcome?.status === 'unconfirmed' || token.trim() === ''}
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
        <span className="scanner-muted">Chưa phải xác nhận cuối. ScannedAt do thiết bị báo cáo và không thể xác minh. Vé bị thu hồi khi offline vẫn có thể được nhận.</span>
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
