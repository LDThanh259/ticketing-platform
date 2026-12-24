import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { catalogApi, type PublicEventsQueryOptions } from '../shared/catalogApi';
import { toDisplayEvent } from './catalogUtils';
import {
  captureCatalogPosition, readCatalogSession, restoreCatalogPosition, saveCatalogSession,
  type CatalogSession,
} from './catalogSession';

const AUTO_LOAD_LIMIT = 2;

function emptySession(key: string): CatalogSession {
  return { key, events: [], loadedPage: 0, totalCount: 0, hasNext: false, autoLoads: 0, updatedAt: 0, position: { y: 0 } };
}

interface FeedState {
  session: CatalogSession;
  loading: boolean;
  error: boolean;
}

/** Pagination is local to the feed; router state only identifies a browsing session. */
export function useCatalogFeed(key: string, query: PublicEventsQueryOptions, enabled: boolean, invalidDates: boolean) {
  // Render restored cards on the first frame, before the scroll restoration effect runs.
  const initialState = useMemo<FeedState>(() => {
    const cached = enabled && !invalidDates ? readCatalogSession(key) : undefined;
    return { session: cached ?? emptySession(key), loading: !cached && !invalidDates, error: false };
  }, [key, enabled, invalidDates]);
  const [state, setState] = useState(initialState);
  const sessionRef = useRef(state.session);
  const activeRef = useRef(false);
  const requestRef = useRef<AbortController | null>(null);
  const restoringRef = useRef(false);
  const [restoredKey, setRestoredKey] = useState<string | null>(null);

  const fetchNext = useCallback(async (automatic = false) => {
    if (!activeRef.current || requestRef.current || (automatic && restoringRef.current)) return;
    const session = sessionRef.current;
    if (session.key !== key || (session.loadedPage > 0 && !session.hasNext)) return;
    if (automatic && session.autoLoads >= AUTO_LOAD_LIMIT) return;
    const controller = new AbortController();
    requestRef.current = controller;
    setState({ session, loading: true, error: false });
    try {
      const result = await catalogApi.getPublicEventsPaged({ ...query, page: session.loadedPage + 1, signal: controller.signal });
      if (controller.signal.aborted || !activeRef.current) return;
      const byId = new Map(session.events.map((event) => [event.id, event]));
      result.items.map(toDisplayEvent).forEach((event) => {
        // Keep already rendered cards (and their positions) stable until a fresh session.
        if (!byId.has(event.id)) byId.set(event.id, event);
      });
      const next: CatalogSession = {
        ...session,
        events: Array.from(byId.values()),
        loadedPage: session.loadedPage + 1,
        totalCount: result.totalCount,
        hasNext: result.hasNext && session.loadedPage + 1 < result.totalPages,
        autoLoads: session.autoLoads + (automatic ? 1 : 0),
        updatedAt: Date.now(),
        position: sessionRef.current.position,
      };
      sessionRef.current = next;
      saveCatalogSession(next);
      setState({ session: next, loading: false, error: false });
    } catch {
      if (!controller.signal.aborted && activeRef.current) setState({ session: sessionRef.current, loading: false, error: true });
    } finally {
      if (requestRef.current === controller) requestRef.current = null;
    }
  }, [key, query]);

  useEffect(() => {
    if (!enabled) return;
    activeRef.current = true;
    const session = initialState.session;
    sessionRef.current = session;
    setState(initialState);
    // Catalog owns scroll restoration. Wait until cached cards have been committed.
    restoringRef.current = true;
    const frame = requestAnimationFrame(() => {
      restoreCatalogPosition(session.position);
      restoringRef.current = false;
      setRestoredKey(key);
    });
    const capture = () => {
      if (!restoringRef.current) sessionRef.current = { ...sessionRef.current, position: captureCatalogPosition() };
    };
    const persist = () => {
      capture();
      saveCatalogSession(sessionRef.current);
    };
    let scrollFrame: number | null = null;
    const onScroll = () => {
      if (scrollFrame !== null) return;
      scrollFrame = requestAnimationFrame(() => { scrollFrame = null; capture(); });
    };
    window.addEventListener('scroll', onScroll, { passive: true });
    window.addEventListener('pagehide', persist);
    if (initialState.loading) void fetchNext();
    return () => {
      activeRef.current = false;
      requestRef.current?.abort();
      requestRef.current = null;
      cancelAnimationFrame(frame);
      window.removeEventListener('scroll', onScroll);
      if (scrollFrame !== null) cancelAnimationFrame(scrollFrame);
      window.removeEventListener('pagehide', persist);
      // Use the last captured position: the next route may already have scrolled.
      saveCatalogSession(sessionRef.current);
      restoringRef.current = false;
    };
  }, [key, enabled, initialState, fetchNext]);

  const rememberPosition = useCallback(() => {
    sessionRef.current = { ...sessionRef.current, position: captureCatalogPosition() };
    saveCatalogSession(sessionRef.current);
  }, []);

  const current = state.session.key === key && enabled ? state : initialState;
  return {
    events: current.session.events,
    totalCount: current.session.totalCount,
    hasNext: current.session.hasNext,
    loading: current.loading && current.session.loadedPage === 0,
    loadingMore: current.loading && current.session.loadedPage > 0,
    error: current.error,
    canAutoLoad: restoredKey === key && current.session.autoLoads < AUTO_LOAD_LIMIT,
    loadNextPage: fetchNext,
    rememberPosition,
  };
}
