import type { TicketQrPublicKey } from '../shared/checkInApi';

const DB_NAME = 'ticketbox-admission-offline-v1';
const DB_VERSION = 2;
const BUNDLE_STORE = 'bundles';
const QUEUE_STORE = 'queue';
const RESULT_STORE = 'results';
const KEY_STORE = 'keys';

export interface OfflineBundleTicket {
  ticketId: string;
  tokenVersion: number;
  seatLabel?: string | null;
  sectionId?: string | null;
}

export interface OfflineCheckInBundle {
  bundleId: string;
  staffUserId: string;
  showId: string;
  gateId: string;
  assignmentValidFrom: string;
  issuedAt: string;
  expiresAt: string;
  issuer: string;
  audience: string;
  publicKeys: TicketQrPublicKey[];
  tickets: OfflineBundleTicket[];
  /** Ticket ids whose version/status changed after this bundle was issued. */
  changedTicketIds?: string[];
}

export interface OfflineQueuedScan {
  eventId: string;
  bundleId: string;
  ticketId: string;
  qrToken: string;
  scannedAt: string;
}

export interface OfflineScanResult {
  eventId: string;
  bundleId: string;
  ticketId: string;
  outcome: 'Accepted' | 'Conflict';
  checkedInAt?: string | null;
  reconciledFromAcceptedAt?: string;
}

interface EncryptedRecord {
  iv: ArrayBuffer;
  ciphertext: ArrayBuffer;
}

export type OfflineQrCheck =
  | { valid: true; ticket: OfflineBundleTicket }
  | { valid: false; code: 'INVALID_TOKEN' | 'EXPIRED_TOKEN' | 'TICKET_NOT_IN_OFFLINE_SNAPSHOT' };

export async function verifyOfflineQr(
  token: string,
  bundle: OfflineCheckInBundle,
  _scannedAt = new Date()
): Promise<OfflineQrCheck> {
  try {
    // The scanner clock can be changed by the device owner. Verify time-bound claims against
    // the server-issued bundle time; record the device time separately for sync diagnostics.
    const validationAt = new Date(bundle.issuedAt);
    const parts = token.trim().split('.');
    if (parts.length !== 3) return { valid: false, code: 'INVALID_TOKEN' };
    const header = JSON.parse(new TextDecoder().decode(decodeBase64Url(parts[0]))) as Record<string, unknown>;
    const payload = JSON.parse(new TextDecoder().decode(decodeBase64Url(parts[1]))) as Record<string, unknown>;
    if (header.alg !== 'ES256' || typeof header.kid !== 'string' || header.kid !== payload.kid) {
      return { valid: false, code: 'INVALID_TOKEN' };
    }

    const key = bundle.publicKeys.find((candidate) => candidate.kid === header.kid);
    const at = validationAt.getTime();
    if (!key || key.algorithm !== 'ES256' || !key.acceptsVerification ||
      at < new Date(key.notBefore).getTime() - 60_000 ||
      (key.notAfter && at > new Date(key.notAfter).getTime() + 60_000)) {
      return { valid: false, code: 'INVALID_TOKEN' };
    }

    const publicKey = await crypto.subtle.importKey(
      'spki', toArrayBuffer(decodeBase64(key.publicKeySpkiBase64)),
      { name: 'ECDSA', namedCurve: 'P-256' }, false, ['verify']
    );
    const signatureValid = await crypto.subtle.verify(
      { name: 'ECDSA', hash: 'SHA-256' }, publicKey, toArrayBuffer(decodeBase64Url(parts[2])),
      toArrayBuffer(new TextEncoder().encode(`${parts[0]}.${parts[1]}`))
    );
    if (!signatureValid || payload.iss !== bundle.issuer || payload.aud !== bundle.audience ||
      typeof payload.showId !== 'string' || payload.showId.toLowerCase() !== bundle.showId.toLowerCase()) {
      return { valid: false, code: 'INVALID_TOKEN' };
    }

    const seconds = Math.floor(at / 1000);
    if (typeof payload.exp !== 'number' || payload.exp <= seconds - 60 ||
      typeof payload.iat !== 'number' || payload.iat > seconds + 60) {
      return { valid: false, code: 'EXPIRED_TOKEN' };
    }

    const ticket = bundle.tickets.find((candidate) => candidate.ticketId.toLowerCase() === String(payload.ticketId).toLowerCase());
    if (!ticket || ticket.tokenVersion !== payload.tokenVersion ||
      bundle.changedTicketIds?.includes(ticket.ticketId.toLowerCase())) {
      return { valid: false, code: 'TICKET_NOT_IN_OFFLINE_SNAPSHOT' };
    }
    return { valid: true, ticket };
  } catch {
    return { valid: false, code: 'INVALID_TOKEN' };
  }
}

export async function saveOfflineBundle(bundle: OfflineCheckInBundle): Promise<void> {
  const db = await openDatabase();
  const encrypted = await encryptJson(db, bundle);
  await withStore(db, BUNDLE_STORE, 'readwrite', (store) => store.put({ bundleId: bundle.bundleId, ...encrypted }));
}

export async function deleteOfflineBundle(bundleId: string): Promise<void> {
  const db = await openDatabase();
  await withStore(db, BUNDLE_STORE, 'readwrite', (store) => store.delete(bundleId));
}

export async function saveOfflineScanResults(results: OfflineScanResult[]): Promise<void> {
  if (results.length === 0) return;
  const db = await openDatabase();
  const stored = await Promise.all(results.map(async (result) => ({
    eventId: result.eventId,
    ...await encryptJson(db, result),
  })));
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(RESULT_STORE, 'readwrite');
    const store = transaction.objectStore(RESULT_STORE);
    for (const result of stored) store.put(result);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB save failed'));
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
}

export async function listOfflineScanResults(): Promise<OfflineScanResult[]> {
  const db = await openDatabase();
  const stored = await withStore<(EncryptedRecord & { eventId: string })[]>(
    db, RESULT_STORE, 'readonly', (store) => store.getAll()
  );
  return Promise.all(stored.map((item) => decryptJson<OfflineScanResult>(db, item)));
}

export async function updateOfflineScanResults(
  updates: { eventId: string; outcome: 'Accepted' | 'Conflict'; checkedInAt?: string | null }[]
): Promise<void> {
  const db = await openDatabase();
  const updated = await Promise.all(updates.map(async (update) => {
    const stored = await withStore<(EncryptedRecord & { eventId: string }) | undefined>(
      db, RESULT_STORE, 'readonly', (store) => store.get(update.eventId)
    );
    if (!stored) return null;
    const result = await decryptJson<OfflineScanResult>(db, stored);
    const changedToConflict = result.outcome === 'Accepted' && update.outcome === 'Conflict';
    const next: OfflineScanResult = {
      ...result,
      outcome: update.outcome,
      checkedInAt: update.checkedInAt,
      ...(changedToConflict ? { reconciledFromAcceptedAt: new Date().toISOString() } : {}),
    };
    return { eventId: next.eventId, ...await encryptJson(db, next) };
  }));
  const records = updated.filter((record): record is NonNullable<typeof record> => record !== null);
  if (records.length === 0) return;
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(RESULT_STORE, 'readwrite');
    const store = transaction.objectStore(RESULT_STORE);
    for (const record of records) store.put(record);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB update failed'));
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
}

export async function dismissOfflineConflicts(eventIds: string[]): Promise<void> {
  await removeOfflineScanResults(eventIds);
}

export async function pruneOfflineScanResults(serverNow: string): Promise<void> {
  const now = Date.parse(serverNow);
  if (!Number.isFinite(now)) return;
  const results = await listOfflineScanResults();
  // Bundles live at most 12 hours and accept sync through a 7-day grace period. Eight days
  // after the server accepted a scan, no remaining bundle snapshot can change its winner.
  const cutoff = now - 8 * 24 * 60 * 60 * 1000;
  await removeOfflineScanResults(results.filter((result) =>
    result.outcome === 'Accepted' && result.checkedInAt && Date.parse(result.checkedInAt) < cutoff
  ).map((result) => result.eventId));
}

async function removeOfflineScanResults(eventIds: string[]): Promise<void> {
  if (eventIds.length === 0) return;
  const db = await openDatabase();
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(RESULT_STORE, 'readwrite');
    const store = transaction.objectStore(RESULT_STORE);
    for (const id of eventIds) store.delete(id);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB delete failed'));
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
}

export async function addOfflineTicketChanges(bundleId: string, ticketIds: string[]): Promise<OfflineCheckInBundle | null> {
  const bundle = await loadOfflineBundle(bundleId);
  if (!bundle || ticketIds.length === 0) return bundle;
  bundle.changedTicketIds = [...new Set([
    ...(bundle.changedTicketIds ?? []),
    ...ticketIds.map((id) => id.toLowerCase()),
  ])];
  await saveOfflineBundle(bundle);
  return bundle;
}

/** IndexedDB data is only obfuscated at rest: same-origin code can access its CryptoKey. */
export async function clearOfflineData(): Promise<void> {
  const db = await openDatabase();
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction([BUNDLE_STORE, QUEUE_STORE, RESULT_STORE, KEY_STORE], 'readwrite');
    transaction.objectStore(BUNDLE_STORE).clear();
    transaction.objectStore(QUEUE_STORE).clear();
    transaction.objectStore(RESULT_STORE).clear();
    transaction.objectStore(KEY_STORE).clear();
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB clear failed'));
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
  db.close();
  try {
    localStorage.removeItem('ticketbox:scanner-offline-bundle:v1');
    localStorage.removeItem('ticketbox:scanner-status-cursor:v1');
  } catch {
    // IndexedDB cleanup is the important part; storage may be disabled by browser policy.
  }
}

export async function loadOfflineBundle(bundleId: string): Promise<OfflineCheckInBundle | null> {
  const db = await openDatabase();
  const stored = await withStore<(EncryptedRecord & { bundleId: string }) | undefined>(
    db, BUNDLE_STORE, 'readonly', (store) => store.get(bundleId)
  );
  return stored ? decryptJson<OfflineCheckInBundle>(db, stored) : null;
}

export async function enqueueOfflineScan(scan: OfflineQueuedScan): Promise<boolean> {
  const db = await openDatabase();
  const existing = await withStore<OfflineQueuedScan[]>(db, QUEUE_STORE, 'readonly', (store) =>
    store.index('bundleId').getAll(scan.bundleId));
  const decoded = await Promise.all(existing.map((item) => decryptJson<OfflineQueuedScan>(db, item as OfflineQueuedScan & EncryptedRecord)));
  if (decoded.some((item) => item.ticketId.toLowerCase() === scan.ticketId.toLowerCase())) return false;
  const encrypted = await encryptJson(db, scan);
  await withStore(db, QUEUE_STORE, 'readwrite', (store) => store.put({
    eventId: scan.eventId, bundleId: scan.bundleId, ticketId: scan.ticketId, ...encrypted,
  }));
  return true;
}

export async function listOfflineScans(bundleId: string): Promise<OfflineQueuedScan[]> {
  const db = await openDatabase();
  const stored = await withStore<(EncryptedRecord & { eventId: string; bundleId: string; ticketId: string })[]>(
    db, QUEUE_STORE, 'readonly', (store) => store.index('bundleId').getAll(bundleId)
  );
  return Promise.all(stored.map((item) => decryptJson<OfflineQueuedScan>(db, item)));
}

export async function getOfflineScanCount(): Promise<number> {
  const db = await openDatabase();
  return withStore(db, QUEUE_STORE, 'readonly', (store) => store.count());
}

export async function removeOfflineScans(eventIds: string[]): Promise<void> {
  const db = await openDatabase();
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(QUEUE_STORE, 'readwrite');
    const store = transaction.objectStore(QUEUE_STORE);
    for (const id of eventIds) store.delete(id);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error ?? new Error('IndexedDB delete failed'));
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
}

function openDatabase(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, DB_VERSION);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(BUNDLE_STORE)) db.createObjectStore(BUNDLE_STORE, { keyPath: 'bundleId' });
      if (!db.objectStoreNames.contains(QUEUE_STORE)) {
        const queue = db.createObjectStore(QUEUE_STORE, { keyPath: 'eventId' });
        queue.createIndex('bundleId', 'bundleId');
      }
      if (!db.objectStoreNames.contains(RESULT_STORE)) db.createObjectStore(RESULT_STORE, { keyPath: 'eventId' });
      if (!db.objectStoreNames.contains(KEY_STORE)) db.createObjectStore(KEY_STORE, { keyPath: 'id' });
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error ?? new Error('IndexedDB unavailable'));
  });
}

async function encryptJson(db: IDBDatabase, value: unknown): Promise<EncryptedRecord> {
  const key = await encryptionKey(db, true);
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const ciphertext = await crypto.subtle.encrypt(
    { name: 'AES-GCM', iv: toArrayBuffer(iv) }, key, toArrayBuffer(new TextEncoder().encode(JSON.stringify(value)))
  );
  return { iv: toArrayBuffer(iv), ciphertext };
}

async function decryptJson<T>(db: IDBDatabase, record: EncryptedRecord): Promise<T> {
  const key = await encryptionKey(db, false);
  if (!key) throw new Error('Offline encryption key is missing');
  const plaintext = await crypto.subtle.decrypt(
    { name: 'AES-GCM', iv: toArrayBuffer(new Uint8Array(record.iv)) }, key, record.ciphertext
  );
  return JSON.parse(new TextDecoder().decode(plaintext)) as T;
}

async function encryptionKey(db: IDBDatabase, create: true): Promise<CryptoKey>;
async function encryptionKey(db: IDBDatabase, create: false): Promise<CryptoKey | null>;
async function encryptionKey(db: IDBDatabase, create: boolean): Promise<CryptoKey | null> {
  const stored = await withStore<{ id: string; key: CryptoKey } | undefined>(
    db, KEY_STORE, 'readonly', (store) => store.get('queue-key')
  );
  if (stored) return stored.key;
  if (!create) return null;

  const key = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
  try {
    await withStore(db, KEY_STORE, 'readwrite', (store) => store.add({ id: 'queue-key', key }));
    return key;
  } catch {
    const winner = await withStore<{ id: string; key: CryptoKey } | undefined>(
      db, KEY_STORE, 'readonly', (store) => store.get('queue-key')
    );
    if (winner) return winner.key;
    throw new Error('Offline encryption key could not be persisted');
  }
}

function withStore<T = IDBValidKey | undefined>(
  db: IDBDatabase,
  name: string,
  mode: IDBTransactionMode,
  operation: (store: IDBObjectStore) => IDBRequest<T>
): Promise<T> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(name, mode);
    const request = operation(transaction.objectStore(name));
    let result: T;
    request.onsuccess = () => { result = request.result; };
    request.onerror = () => reject(request.error ?? new Error('IndexedDB operation failed'));
    transaction.oncomplete = () => resolve(result);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB transaction aborted'));
  });
}

function decodeBase64Url(value: string): Uint8Array {
  const base64 = value.replace(/-/g, '+').replace(/_/g, '/');
  return decodeBase64(base64 + '='.repeat((4 - base64.length % 4) % 4));
}

function decodeBase64(value: string): Uint8Array {
  return Uint8Array.from(atob(value), (char) => char.charCodeAt(0));
}

function toArrayBuffer(bytes: Uint8Array): ArrayBuffer {
  return bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
}
