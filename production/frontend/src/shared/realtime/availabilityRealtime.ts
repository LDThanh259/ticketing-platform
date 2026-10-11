/**
 * Realtime availability client (đề án refactor SSE → SignalR — bước C).
 *
 * Transport mặc định: SignalR qua AvailabilityHub (/hubs/availability).
 * - Auth: cookie session hiện có của app (credentials: 'include') — KHÔNG dùng
 *   accessTokenFactory vì API dùng session cookie, không phải bearer token.
 * - Automatic reconnect: [0, 2s, 5s, 10s, 30s].
 * - Sau onreconnected: fetch snapshot REST rồi SubscribeShow lại (C.3).
 * - Nhận event: bỏ qua change có version <= localVersion (C.4);
 *   malformed / sequence gap → fetch lại snapshot (C.5).
 * - Đổi show: subscribe show MỚI trước, unsubscribe show cũ SAU (C.6).
 *
 * Rollback: đặt localStorage 'availability.transport' = 'sse' (hoặc env
 * VITE_AVAILABILITY_TRANSPORT=sse) để quay về SSE stream cũ trong thời gian migration.
 */

import * as signalR from '@microsoft/signalr';

import { apiBaseUrl, apiFetch } from '../apiClient.v2';
import type { AvailabilitySnapshot } from '../inventoryApi';

// ---------------------------------------------------------------------------
// Contracts (mirror AvailabilityHub server contract)
// ---------------------------------------------------------------------------

export interface AvailabilityChangedMessage {
  targetType: 'Seat' | 'Bucket';
  targetId: string;
  newStatus: string;
  availableCount?: number | null;
  version: number;
}

export interface AvailabilityChangedBatchMessage {
  showId: string;
  sequence: number;
  changes: AvailabilityChangedMessage[];
}

export type { AvailabilitySnapshot } from '../inventoryApi';

export interface AvailabilityRealtimeOptions {
  /** Được gọi cho từng change hợp lệ (đã qua dedupe version) để update UI. */
  onChange: (change: AvailabilityChangedMessage) => void;
  /** Được gọi sau khi snapshot REST được nạp/áp lại (initial load, resync, reconnect). */
  onSnapshot: (snapshot: AvailabilitySnapshot) => void;
  /** Optional: log lỗi/mức chi tiết cho observability FE. */
  onDiagnostic?: (event: AvailabilityDiagnostic) => void;
}

export type AvailabilityDiagnosticKind =
  | 'connected'
  | 'reconnecting'
  | 'reconnected'
  | 'closed'
  | 'resync'
  | 'stale-skipped'
  | 'malformed';

export interface AvailabilityDiagnostic {
  kind: AvailabilityDiagnosticKind;
  detail?: string;
}

/** Interface chung cho cả SignalR client và SSE fallback (rollback path). */
export interface AvailabilityRealtime {
  /**
   * Nạp snapshot (initial load trước khi render ghế), kết nối transport và
   * subscribe show. Idempotent nếu show đã được subscribe.
   */
  start(showId: string): Promise<void>;
  /**
   * Đổi sang show khác: subscribe show mới THÀNH CÔNG trước rồi mới
   * unsubscribe show cũ — tránh khoảng trống nhận event khi đổi show.
   */
  switchShow(showId: string): Promise<void>;
  /** Fetch lại snapshot REST và áp vào UI (gap recovery). */
  resync(): Promise<void>;
  stop(): Promise<void>;
  readonly currentShowId?: string;
}

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

function diag(options: AvailabilityRealtimeOptions, kind: AvailabilityDiagnosticKind, detail?: string): void {
  try {
    options.onDiagnostic?.({ kind, detail });
  } catch {
    // callback người dùng lỗi không được làm chết pipeline realtime
  }
}

async function fetchSnapshot(showId: string): Promise<AvailabilitySnapshot> {
  return apiFetch<AvailabilitySnapshot>(`/api/inventory/shows/${encodeURIComponent(showId)}/availability`);
}

/**
 * Validate cấu trúc batch từ server — payload malformed phải dẫn tới resync,
 * không được đưa dữ liệu bẩn vào UI.
 */
function isValidBatch(value: unknown): value is AvailabilityChangedBatchMessage {
  if (value === null || typeof value !== 'object') return false;
  const msg = value as Partial<AvailabilityChangedBatchMessage>;
  return (
    typeof msg.showId === 'string' &&
    typeof msg.sequence === 'number' &&
    Number.isFinite(msg.sequence) &&
    Array.isArray(msg.changes) &&
    msg.changes.every(
      (c) =>
        c !== null &&
        typeof c === 'object' &&
        typeof (c as Partial<AvailabilityChangedMessage>).targetId === 'string' &&
        typeof (c as Partial<AvailabilityChangedMessage>).version === 'number',
    )
  );
}

// ---------------------------------------------------------------------------
// SignalR client (transport đích)
// ---------------------------------------------------------------------------

export class AvailabilitySignalRClient implements AvailabilityRealtime {
  private connection: signalR.HubConnection | null = null;
  private _currentShowId?: string;

  /** Sequence cuối theo show trên publisher — 0 nghĩa là chưa có baseline. */
  private lastSequence = 0;
  private lifecycle = 0;

  /** Version lớn nhất đã thấy theo targetId — chống event cũ ghi đè event mới (C.4). */
  private versions = new Map<string, number>();

  constructor(private readonly options: AvailabilityRealtimeOptions) {}

  get currentShowId(): string | undefined {
    return this._currentShowId;
  }

  async start(showId: string): Promise<void> {
    const lifecycle = ++this.lifecycle;
    await this.stopConnection();
    if (lifecycle !== this.lifecycle) return;
    const connection = this.buildConnection();
    this.registerHandlers(connection, showId, lifecycle);
    this.connection = connection;

    try {
      await connection.start();
      if (lifecycle !== this.lifecycle || this.connection !== connection) return;
      diag(this.options, 'connected');

      // Join trước snapshot; buffer event trong lúc đọc để không mất thay đổi nằm
      // giữa response snapshot và thời điểm subscribe.
      this._currentShowId = showId;
      await connection.invoke('SubscribeShow', showId);
      if (lifecycle !== this.lifecycle || this.connection !== connection) {
        await this.disposeConnection(connection, showId);
        return;
      }
      await this.applySnapshot(showId, () => lifecycle === this.lifecycle && this.connection === connection);
    } catch (error) {
      if (lifecycle === this.lifecycle && this.connection === connection) await this.stopConnection();
      throw error;
    }
  }

  async switchShow(showId: string): Promise<void> {
    if (!this.connection || !this._currentShowId || this._currentShowId === showId) {
      if (this._currentShowId === showId) return;
      await this.stop();
      await this.start(showId);
      return;
    }

    const previousShowId = this._currentShowId;

    // Subscribe show MỚI trước — chỉ unsubscribe show cũ sau khi subscribe thành công.
    this._currentShowId = showId;
    this.resetPerShowState();
    try {
      await this.connection.invoke('SubscribeShow', showId);
    } catch (error) {
      this._currentShowId = previousShowId;
      throw error;
    }
    await this.applySnapshot(showId);

    try {
      await this.connection.invoke('UnsubscribeShow', previousShowId);
    } catch (error) {
      // Unsubscribe cũ fail không ảnh hưởng tính đúng đắn: server tự dọn khi disconnect,
      // và group cũ không còn được xử lý vì currentShowId đã đổi.
      diag(this.options, 'malformed', `unsubscribe old show failed: ${String(error)}`);
    }
  }

  async resync(): Promise<void> {
    if (!this._currentShowId) return;
    diag(this.options, 'resync');
    await this.applySnapshot(this._currentShowId);
  }

  async stop(): Promise<void> {
    this.lifecycle++;
    await this.stopConnection();
  }

  private async stopConnection(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    const showId = this._currentShowId;
    this._currentShowId = undefined;
    if (connection) await this.disposeConnection(connection, showId);
    this.snapshotting = false;
    this.pendingChanges = [];
  }

  private async disposeConnection(connection: signalR.HubConnection, showId?: string): Promise<void> {
    if (showId && connection.state === signalR.HubConnectionState.Connected) {
      try { await connection.invoke('UnsubscribeShow', showId); } catch { /* Stop closes the server group regardless. */ }
    }
    await connection.stop();
  }

  // -------------------------------------------------------------------------

  private buildConnection(): signalR.HubConnection {
    return new signalR.HubConnectionBuilder()
      .withUrl(`${apiBaseUrl}/hubs/availability`)
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();
  }

  private registerHandlers(connection: signalR.HubConnection, initialShowId: string, lifecycle: number): void {
    connection.on('AvailabilityBatch', (message: unknown) => {
      if (lifecycle === this.lifecycle && connection === this.connection) this.handleBatch(message);
    });

    connection.onreconnecting((error) => {
      diag(this.options, 'reconnecting', String(error ?? ''));
      // Kết nối rớt ⇒ có thể mất event: đánh dấu cần baseline mới.
      this.lastSequence = 0;
    });

    connection.onreconnected(async () => {
      if (lifecycle !== this.lifecycle || connection !== this.connection) return;
      try {
        // Join trước snapshot; applySnapshot buffer event trong khi lấy baseline.
        const showId = this._currentShowId ?? initialShowId;
        await connection.invoke('SubscribeShow', showId);
        await this.applySnapshot(showId, () => lifecycle === this.lifecycle && connection === this.connection);
        diag(this.options, 'reconnected');
      } catch (error) {
        diag(this.options, 'malformed', `reconnect resync failed: ${String(error)}`);
      }
    });

    connection.onclose((error) => {
      if (lifecycle !== this.lifecycle || connection !== this.connection) return;
      diag(this.options, 'closed', String(error ?? ''));
    });
  }

  private handleBatch(message: unknown): void {
    if (!isValidBatch(message)) {
      // Malformed → fetch snapshot (C.5).
      diag(this.options, 'malformed', 'invalid AvailabilityBatch payload');
      void this.resync().catch(() => undefined);
      return;
    }

    // Event của show cũ (sau switchShow) phải bị bỏ qua.
    if (message.showId !== this._currentShowId) return;

    // Sequence gap (bỏ nhảy số) ⇒ có event mất trên đường truyền → resync (C.5).
    if (this.lastSequence !== 0 && message.sequence > this.lastSequence + 1) {
      diag(this.options, 'malformed', `sequence gap ${this.lastSequence} -> ${message.sequence}`);
      this.lastSequence = message.sequence; // tránh resync lặp liên tục trong lúc gap kéo dài
      void this.resync().catch(() => undefined);
      return;
    }

    // Trùng/lùi (retry của publisher) → bỏ qua, không resync.
    if (this.lastSequence !== 0 && message.sequence <= this.lastSequence) return;
    this.lastSequence = message.sequence;

    if (this.snapshotting) {
      this.pendingChanges.push(...message.changes);
      return;
    }
    this.applyChanges(message.changes);
  }

  private snapshotting = false;
  private pendingChanges: AvailabilityChangedMessage[] = [];

  private applyChanges(changes: AvailabilityChangedMessage[]): void {
    for (const change of changes) {
      const key = change.targetId;
      const knownVersion = this.versions.get(key);
      if (knownVersion !== undefined && change.version <= knownVersion) {
        // Version cũ đến sau version mới không được ghi đè (C.4).
        diag(this.options, 'stale-skipped', `${change.targetType} ${key}`);
        continue;
      }

      this.versions.set(key, change.version);
      try {
        this.options.onChange(change);
      } catch {
        // UI handler lỗi — vẫn tiếp tục các change còn lại.
      }
    }
  }

  private resetPerShowState(): void {
    this.lastSequence = 0;
    this.versions.clear();
  }

  private async applySnapshot(showId: string, isActive: () => boolean = () => true): Promise<void> {
    this.snapshotting = true;
    this.pendingChanges = [];
    try {
      const snapshot = await fetchSnapshot(showId);
      if (!isActive()) return;
      const latestSequence = this.lastSequence;
      this.resetPerShowState();
      this.lastSequence = latestSequence;
      for (const seat of snapshot.seats ?? []) this.versions.set(seat.id, seat.version);
      for (const bucket of snapshot.buckets ?? []) this.versions.set(bucket.id, bucket.version);
      this.options.onSnapshot(snapshot);
      const pending = this.pendingChanges;
      this.pendingChanges = [];
      this.snapshotting = false;
      this.applyChanges(pending);
    } catch (error) {
      if (!isActive()) return;
      this.snapshotting = false;
      this.pendingChanges = [];
      throw error;
    }
  }
}

// ---------------------------------------------------------------------------
// SSE fallback (rollback path trong thời gian migration — đề án §8 bước 5)
// ---------------------------------------------------------------------------

export class AvailabilitySseFallback implements AvailabilityRealtime {
  private eventSource: EventSource | null = null;
  private _currentShowId?: string;
  private versions = new Map<string, number>();
  private snapshotting = false;
  private pendingChanges: AvailabilityChangedMessage[] = [];

  constructor(private readonly options: AvailabilityRealtimeOptions) {}

  get currentShowId(): string | undefined {
    return this._currentShowId;
  }

  async start(showId: string): Promise<void> {
    await this.openStream(showId);
  }

  async switchShow(showId: string): Promise<void> {
    if (this._currentShowId === showId) return;
    const previous = this.eventSource;
    const previousShowId = this._currentShowId;

    // Mở stream show mới TRƯỚC khi đóng stream cũ (tương ứng C.6).
    await this.openStream(showId);

    previous?.close();
    void previousShowId;
  }

  async resync(): Promise<void> {
    if (!this._currentShowId) return;
    diag(this.options, 'resync');
    this.snapshotting = true;
    this.pendingChanges = [];
    try {
      const snapshot = await fetchSnapshot(this._currentShowId);
      const pending = this.pendingChanges;
      this.pendingChanges = [];
      this.seedFromSnapshot(snapshot);
      this.options.onSnapshot(snapshot);
      this.snapshotting = false;
      for (const change of pending) this.applySseChange(change);
    } catch (error) {
      this.snapshotting = false;
      this.pendingChanges = [];
      throw error;
    }
  }

  async stop(): Promise<void> {
    this.eventSource?.close();
    this.eventSource = null;
    this._currentShowId = undefined;
    this.snapshotting = false;
    this.pendingChanges = [];
  }

  // -------------------------------------------------------------------------

  private async openStream(showId: string): Promise<void> {
    this.eventSource?.close();

    const source = new EventSource(
      `${apiBaseUrl}/api/inventory/shows/${encodeURIComponent(showId)}/availability-stream`,
      { withCredentials: true },
    );

    let initialSettled = false;
    let readyResolve!: () => void;
    const streamReady = new Promise<void>((resolve) => { readyResolve = resolve; });
    const readyTimeout = setTimeout(() => { initialSettled = true; readyResolve(); }, 5000);
    source.onopen = () => {
      const isReconnect = initialSettled;
      diag(this.options, isReconnect ? 'reconnected' : 'connected');
      if (!initialSettled) {
        initialSettled = true;
        clearTimeout(readyTimeout);
        readyResolve();
      } else {
        void this.resync().catch(() => undefined);
      }
    };
    source.onerror = () => {
      // EventSource tự reconnect; sau reconnect bắt buộc resync để không stale.
      diag(this.options, 'reconnecting', 'sse error');
      if (!initialSettled) {
        initialSettled = true;
        clearTimeout(readyTimeout);
        readyResolve();
      }
    };
    source.onmessage = (event: MessageEvent<string>) => { if (this.eventSource === source) this.handleSsePayload(event.data); };

    this.eventSource = source;
    this._currentShowId = showId;
    await streamReady;
    if (this.eventSource === source) await this.resync();
  }

  private handleSsePayload(data: string | undefined): void {
    if (!data) return;
    try {
      const change = JSON.parse(data) as AvailabilityChangedMessage;
      if (typeof change.targetId !== 'string' || typeof change.version !== 'number' || !['Seat', 'Bucket'].includes(change.targetType)) throw new Error('bad shape');
      if (this.snapshotting) this.pendingChanges.push(change);
      else this.applySseChange(change);
    } catch (error) {
      diag(this.options, 'malformed', String(error));
      void this.resync().catch(() => undefined);
    }
  }

  private seedFromSnapshot(snapshot: AvailabilitySnapshot): void {
    this.versions.clear();
    for (const seat of snapshot.seats ?? []) {
      this.versions.set(seat.id, seat.version);
    }
    for (const bucket of snapshot.buckets ?? []) this.versions.set(bucket.id, bucket.version);
  }

  private applySseChange(change: AvailabilityChangedMessage): void {
    const knownVersion = this.versions.get(change.targetId);
    if (knownVersion !== undefined && change.version <= knownVersion) {
      diag(this.options, 'stale-skipped', change.targetId);
      return;
    }
    this.versions.set(change.targetId, change.version);
    this.options.onChange(change);
  }
}

// ---------------------------------------------------------------------------
// Factory + feature flag (rollout đề án §8: bật SignalR bằng feature flag)
// ---------------------------------------------------------------------------

export type AvailabilityTransportFlag = 'signalr' | 'sse';

export function resolveAvailabilityTransport(): AvailabilityTransportFlag {
  let flag: string | undefined;
  try {
    flag = localStorage.getItem('availability.transport') ?? undefined;
  } catch {
    // localStorage có thể bị chặn (private mode) — fallback xuống env.
  }
  flag ??= import.meta.env.VITE_AVAILABILITY_TRANSPORT as string | undefined;
  return flag === 'sse' ? 'sse' : 'signalr';
}

export function createAvailabilityRealtime(options: AvailabilityRealtimeOptions): AvailabilityRealtime {
  return resolveAvailabilityTransport() === 'sse'
    ? new AvailabilitySseFallback(options)
    : new AvailabilitySignalRClient(options);
}
