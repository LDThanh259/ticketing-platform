import { useEffect } from 'react';
import type { ReactNode } from 'react';

export function ScrollToTop({ children }: { children: ReactNode }) {
  useEffect(() => {
    window.scrollTo(0, 0);
  }, []);

  return <>{children}</>;
}
