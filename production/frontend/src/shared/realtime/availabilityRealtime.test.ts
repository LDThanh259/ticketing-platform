import { afterEach, expect, it, vi } from 'vitest';
import { AvailabilitySignalRClient, type AvailabilitySnapshot } from './availabilityRealtime';

type FakeConnection = {
  state: number;
  handlers: Record<string, (...args: unknown[]) => void>;
  start: ReturnType<typeof vi.fn>;
  invoke: ReturnType<typeof vi.fn>;
  stop: ReturnType<typeof vi.fn>;
  on: ReturnType<typeof vi.fn>;
  onreconnecting: ReturnType<typeof vi.fn>;
  onreconnected: ReturnType<typeof vi.fn>;
  onclose: ReturnType<typeof vi.fn>;
  reconnecting: (...args: unknown[]) => void;
  reconnected: (...args: unknown[]) => Promise<void>;
};

const fake = vi.hoisted(() => ({ connections: [] as FakeConnection[], order: [] as string[], startPending: false, resolveStart: undefined as (() => void) | undefined }));

vi.mock('@microsoft/signalr', () => ({
  LogLevel: { Warning: 2 },
  HubConnectionState: { Connected: 1 },
  HubConnectionBuilder: class {
    withUrl() { return this; }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() {
      const connection: FakeConnection = {
        state: 1,
        handlers: {},
        reconnecting: () => {},
        reconnected: async () => {},
        start: vi.fn(() => {
          fake.order.push('connect');
          return fake.startPending ? new Promise<void>((resolve) => { fake.resolveStart = resolve; }) : Promise.resolve();
        }),
        invoke: vi.fn(async (method: string, showId: string) => { fake.order.push(`${method}:${showId}`); }),
        stop: vi.fn(async () => { fake.order.push('stop'); }),
        on: vi.fn((name: string, handler: (...args: unknown[]) => void) => { connection.handlers[name] = handler; }),
        onreconnecting: vi.fn((handler: (...args: unknown[]) => void) => { connection.reconnecting = handler; }),
        onreconnected: vi.fn((handler: (...args: unknown[]) => Promise<void>) => { connection.reconnected = handler; }),
        onclose: vi.fn(),
      };
      fake.connections.push(connection);
      return connection;
    }
  },
}));

afterEach(() => { vi.unstubAllGlobals(); fake.connections = []; fake.order = []; fake.startPending = false; fake.resolveStart = undefined; });

function snapshot(showId: string): AvailabilitySnapshot {
  return { showId, snapshotVersion: 1, serverTime: '2026-09-26T00:00:00Z', seats: [], buckets: [] };
}
function response(value: unknown) {
  return new Response(JSON.stringify({ success: true, data: value }), { headers: { 'Content-Type': 'application/json' } });
}

it('subscribes before taking its baseline and resubscribes with a fresh snapshot after reconnect', async () => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    fake.order.push(`snapshot:${url.includes('/show-2/') ? 'show-2' : 'show-1'}`);
    return response(snapshot(url.includes('/show-2/') ? 'show-2' : 'show-1'));
  }));
  const snapshots: string[] = [];
  const client = new AvailabilitySignalRClient({ onChange: vi.fn(), onSnapshot: (value) => snapshots.push(value.showId) });
  await client.start('show-1');
  expect(fake.order.slice(0, 3)).toEqual(['connect', 'SubscribeShow:show-1', expect.stringMatching(/^snapshot:/)]);
  expect(snapshots).toEqual(['show-1']);

  await fake.connections[0].reconnected();
  expect(fake.order.slice(-2)).toEqual(['SubscribeShow:show-1', 'snapshot:show-1']);
  expect(snapshots).toEqual(['show-1', 'show-1']);
  await client.stop();
  expect(fake.order.slice(-2)).toEqual(['UnsubscribeShow:show-1', 'stop']);
});

it('ignores a buffered GA event older than the bucket version in the snapshot', async () => {
  const baseline: AvailabilitySnapshot = { ...snapshot('show'), snapshotVersion: 3, buckets: [{ id: 'bucket', ticketTypeId: 'ticket', version: 3, available: 1 }] };
  vi.stubGlobal('fetch', vi.fn(async () => {
    fake.connections[0].handlers.AvailabilityBatch({ showId: 'show', sequence: 1, changes: [{ targetType: 'Bucket', targetId: 'bucket', newStatus: 'Held', availableCount: 4, version: 2 }] });
    return response(baseline);
  }));
  const onChange = vi.fn();
  let rendered: AvailabilitySnapshot | undefined;
  const client = new AvailabilitySignalRClient({ onChange, onSnapshot: (value) => { rendered = value; } });
  await client.start('show');

  expect(rendered?.buckets[0]).toEqual({ id: 'bucket', ticketTypeId: 'ticket', version: 3, available: 1 });
  expect(onChange).not.toHaveBeenCalled();
  await client.stop();
});

it('switches the active show and ignores batches from the old show', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => response(snapshot('show-1'))));
  const onChange = vi.fn();
  const client = new AvailabilitySignalRClient({ onChange, onSnapshot: vi.fn() });
  await client.start('show-1');
  await client.switchShow('show-2');
  fake.connections[0].handlers.AvailabilityBatch({ showId: 'show-1', sequence: 1, changes: [{ targetType: 'Seat', targetId: 'seat', newStatus: 'Sold', version: 2 }] });
  expect(onChange).not.toHaveBeenCalled();
  expect(fake.order).toContain('SubscribeShow:show-2');
  expect(fake.order).toContain('UnsubscribeShow:show-1');
  await client.stop();
});

it('closes a connection when cleanup runs while start is pending, without subscribing later', async () => {
  fake.startPending = true;
  vi.stubGlobal('fetch', vi.fn(async () => response(snapshot('show'))));
  const client = new AvailabilitySignalRClient({ onChange: vi.fn(), onSnapshot: vi.fn() });
  const starting = client.start('show');
  await vi.waitFor(() => expect(fake.connections).toHaveLength(1));
  const connection = fake.connections[0];

  await client.stop();
  fake.resolveStart?.();
  await starting;

  expect(connection.stop).toHaveBeenCalledOnce();
  expect(connection.invoke).not.toHaveBeenCalledWith('SubscribeShow', 'show');
  expect(fake.order).not.toContain('snapshot:show');
});
