import { useEffect, useRef } from 'react';
import { useLocation } from 'react-router-dom';

/** Protects dirty settings forms on reload, in-app links, and browser Back. */
export function useAccountNavigationWarning(
  shouldWarn: boolean,
  message: string,
  options: { blockNavigation?: boolean; onBlocked?: () => void } = {}
) {
  const location = useLocation();
  const shouldWarnRef = useRef(shouldWarn);
  const messageRef = useRef(message);
  const blockRef = useRef(options.blockNavigation ?? false);
  const onBlockedRef = useRef(options.onBlocked);
  const currentRef = useRef({
    url: `${location.pathname}${location.search}${location.hash}`,
    state: window.history.state,
  });
  shouldWarnRef.current = shouldWarn;
  messageRef.current = message;
  blockRef.current = options.blockNavigation ?? false;
  onBlockedRef.current = options.onBlocked;
  currentRef.current = {
    url: `${location.pathname}${location.search}${location.hash}`,
    state: window.history.state,
  };

  useEffect(() => {
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      if (!shouldWarnRef.current) return;
      event.preventDefault();
      event.returnValue = '';
    };

    const onClick = (event: MouseEvent) => {
      if (!shouldWarnRef.current || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      const target = event.target;
      if (!(target instanceof Element)) return;
      const link = target.closest<HTMLAnchorElement>('a[href]');
      if (!link || link.target || link.hasAttribute('download')) return;
      const next = new URL(link.href, window.location.href);
      if (next.origin !== window.location.origin) return;
      const current = new URL(window.location.href);
      if (next.pathname === current.pathname && next.search === current.search && next.hash === current.hash) return;
      if (blockRef.current) {
        event.preventDefault();
        event.stopImmediatePropagation();
        onBlockedRef.current?.();
        return;
      }
      if (!window.confirm(messageRef.current)) {
        event.preventDefault();
        event.stopImmediatePropagation();
      }
    };

    const onPopState = (event: PopStateEvent) => {
      if (!shouldWarnRef.current) return;
      if (!blockRef.current && window.confirm(messageRef.current)) return;
      event.stopImmediatePropagation();
      window.history.pushState(currentRef.current.state, '', currentRef.current.url);
      if (blockRef.current) onBlockedRef.current?.();
    };

    window.addEventListener('beforeunload', onBeforeUnload);
    window.addEventListener('popstate', onPopState, true);
    document.addEventListener('click', onClick, true);
    return () => {
      window.removeEventListener('beforeunload', onBeforeUnload);
      window.removeEventListener('popstate', onPopState, true);
      document.removeEventListener('click', onClick, true);
    };
  }, []);
}
