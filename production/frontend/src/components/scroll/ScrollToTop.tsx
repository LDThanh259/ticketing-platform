import { useEffect } from 'react';
import type { ReactNode } from 'react';
import { useLocation } from 'react-router-dom';

/**
 * Scrolls the window to the top whenever the route (pathname or search)
 * changes, except catalog which restores its own feed and scroll position.
 * Must be rendered inside a Router. Without this, react-router
 * keeps the previous page's scroll position when navigating, so a card
 * clicked near the bottom of the home page opens the detail page already
 * scrolled to the bottom.
 */
export function ScrollToTop({ children }: { children: ReactNode }) {
  const { pathname, search } = useLocation();

  useEffect(() => {
    // ⚠️ tailwind.css sets `scroll-behavior: smooth` on <html>, which would
    // make window.scrollTo animate from whatever position the previous page
    // was at. Using behavior: 'instant' (Chrome ≥ 132) or the manual
    // fallback forces an immediate jump to the top.
    if ('scrollRestoration' in history) {
      history.scrollRestoration = 'manual';
    }
    if (pathname === '/catalog') return;
    window.scrollTo({ top: 0, left: 0, behavior: 'instant' as ScrollBehavior });
  }, [pathname, search]);

  return <>{children}</>;
}
