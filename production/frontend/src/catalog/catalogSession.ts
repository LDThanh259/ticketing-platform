import type { CatalogDisplayEvent } from './catalogUtils';

const STORAGE_KEY = 'ticketing.catalog.sessions.v2';
const MAX_SESSIONS = 5;
const MAX_STORAGE_LENGTH = 2_000_000;
const MAX_AGE = 15 * 60 * 1000;
const memorySessions = new Map<string, CatalogSession>();

export interface CatalogPosition {
  y: number;
  anchorId?: string;
  offset?: number;
}

export interface CatalogSession {
  key: string;
  updatedAt: number;
  events: CatalogDisplayEvent[];
  loadedPage: number;
  totalCount: number;
  hasNext: boolean;
  autoLoads: number;
  position: CatalogPosition;
}

function readSessions(): CatalogSession[] {
  try {
    const value: unknown = JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? '[]');
    if (!Array.isArray(value)) return [];
    return value.filter((entry): entry is CatalogSession =>
      entry && typeof entry.key === 'string'
      && Number.isFinite(entry.updatedAt) && entry.updatedAt <= Date.now()
      && Date.now() - entry.updatedAt < MAX_AGE
      && Number.isInteger(entry.loadedPage) && entry.loadedPage > 0
      && Number.isFinite(entry.totalCount) && entry.totalCount >= 0
      && typeof entry.hasNext === 'boolean'
      && Number.isInteger(entry.autoLoads) && entry.autoLoads >= 0
      && entry.position && Number.isFinite(entry.position.y)
      && (entry.position.anchorId === undefined || typeof entry.position.anchorId === 'string')
      && (entry.position.offset === undefined || Number.isFinite(entry.position.offset))
      && Array.isArray(entry.events) && entry.events.every((event: CatalogDisplayEvent) =>
        event && typeof event.id === 'string' && typeof event.title === 'string'
        && typeof event.startAt === 'string' && typeof event.endAt === 'string'
        && Array.isArray(event.shows) && Array.isArray(event.categories)));
  } catch {
    return [];
  }
}

export function readCatalogSession(key: string): CatalogSession | undefined {
  const memory = memorySessions.get(key);
  if (memory && Date.now() - memory.updatedAt < MAX_AGE && memory.updatedAt <= Date.now()) return memory;
  memorySessions.delete(key);
  return readSessions().find((entry) => entry.key === key);
}

export function clearCatalogSessions(): void {
  memorySessions.clear();
  try { sessionStorage.removeItem(STORAGE_KEY); } catch { /* Storage may be disabled. */ }
}

/** Storage is optional. Quota/privacy failures must never interrupt browsing. */
export function saveCatalogSession(session: CatalogSession): void {
  if (!session.loadedPage) return;
  memorySessions.delete(session.key);
  memorySessions.set(session.key, session);
  while (memorySessions.size > MAX_SESSIONS) memorySessions.delete(memorySessions.keys().next().value!);
  try {
    const entries = [session, ...readSessions().filter((entry) => entry.key !== session.key)].slice(0, MAX_SESSIONS);
    let serialized = JSON.stringify(entries);
    while (serialized.length > MAX_STORAGE_LENGTH && entries.length > 1) {
      entries.pop();
      serialized = JSON.stringify(entries);
    }
    if (serialized.length <= MAX_STORAGE_LENGTH) sessionStorage.setItem(STORAGE_KEY, serialized);
    else sessionStorage.removeItem(STORAGE_KEY);
  } catch {
    // Back navigation still restores from memory if storage is blocked or full.
  }
}

export function captureCatalogPosition(): CatalogPosition {
  const cards = document.querySelectorAll<HTMLElement>('[data-catalog-event]');
  const anchor = Array.from(cards).find((card) => card.getBoundingClientRect().bottom > 0);
  return {
    y: window.scrollY,
    anchorId: anchor?.dataset.catalogEvent,
    offset: anchor?.getBoundingClientRect().top,
  };
}

export function restoreCatalogPosition(position: CatalogPosition): void {
  const anchor = position.anchorId
    ? Array.from(document.querySelectorAll<HTMLElement>('[data-catalog-event]'))
      .find((card) => card.dataset.catalogEvent === position.anchorId)
    : undefined;
  const top = anchor && position.offset !== undefined
    ? window.scrollY + anchor.getBoundingClientRect().top - position.offset
    : position.y;
  window.scrollTo({ top: Math.max(0, top), left: 0, behavior: 'instant' });
}
