import { useEffect } from 'react';
import type { ReactNode } from 'react';

export function RTLLayout({ children }: { children: ReactNode }) {
  useEffect(() => {
    document.documentElement.dir = 'rtl';
    return () => {
      document.documentElement.dir = 'ltr';
    };
  }, []);

  return <>{children}</>;
}
