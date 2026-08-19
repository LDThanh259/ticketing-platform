import { createContext, useContext, useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';

export interface RtlContextValue {
  isRtl: boolean;
  setRtl: (value: boolean) => void;
}

const RtlContext = createContext<RtlContextValue | null>(null);

export function RtlProvider({ children }: { children: ReactNode }) {
  const [isRtl, setIsRtl] = useState(false);

  useEffect(() => {
    document.documentElement.dir = isRtl ? 'rtl' : 'ltr';
  }, [isRtl]);

  const value = useMemo(() => ({ isRtl, setRtl: setIsRtl }), [isRtl]);
  return <RtlContext.Provider value={value}>{children}</RtlContext.Provider>;
}

export function useRtl(): RtlContextValue {
  const value = useContext(RtlContext);
  if (!value) {
    throw new Error('useRtl must be used inside RtlProvider');
  }
  return value;
}
