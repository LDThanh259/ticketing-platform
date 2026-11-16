import { useEffect, useRef } from 'react';
import { useLocation } from 'react-router-dom';
import { useConfirm } from '../components/ui/ConfirmDialog';

const confirmedLinkClicks = new WeakSet<HTMLAnchorElement>();
let allowConfirmedPopstate = false;

/** Protects dirty settings forms on reload, in-app links, and browser Back. */
export function useAccountNavigationWarning(
  shouldWarn: boolean,
  message: string,
  options: { blockNavigation?: boolean; onBlocked?: () => void } = {}
) {
  const location = useLocation();
  const confirm = useConfirm();
  const confirmRef = useRef(confirm);
  const shouldWarnRef = useRef(shouldWarn);
  const messageRef = useRef(message);
  const blockRef = useRef(options.blockNavigation ?? false);
  const onBlockedRef = useRef(options.onBlocked);
  confirmRef.current = confirm;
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
      if (confirmedLinkClicks.has(link)) return;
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
      event.preventDefault();
      event.stopImmediatePropagation();
      void confirmRef.current({
        title: 'Rời trang khi còn thay đổi chưa lưu?',
        description: messageRef.current,
        confirmLabel: 'Rời trang',
        cancelLabel: 'Ở lại',
        tone: 'danger',
      }).then((confirmed) => {
        if (!confirmed) return;
        confirmedLinkClicks.add(link);
        try {
          link.click();
        } finally {
          confirmedLinkClicks.delete(link);
        }
      });
    };

    const onPopState = (event: PopStateEvent) => {
      if (allowConfirmedPopstate) {
        queueMicrotask(() => { allowConfirmedPopstate = false; });
        return;
      }
      if (!shouldWarnRef.current) return;
      event.stopImmediatePropagation();
      window.history.pushState(currentRef.current.state, '', currentRef.current.url);
      if (blockRef.current) onBlockedRef.current?.();
      else {
        void confirmRef.current({
          title: 'Rời trang khi còn thay đổi chưa lưu?',
          description: messageRef.current,
          confirmLabel: 'Rời trang',
          cancelLabel: 'Ở lại',
          tone: 'danger',
        }).then((confirmed) => {
          if (!confirmed) return;
          allowConfirmedPopstate = true;
          window.history.go(-1);
        });
      }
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
