import { createContext, useContext, useMemo, useState } from 'react';
import type { ReactNode } from 'react';

export interface SidebarContextValue {
  toggleSidebar: boolean;
  setToggleSidebar: (value: boolean) => void;
}

const SidebarContext = createContext<SidebarContextValue | null>(null);

export function SidebarProvider({ children }: { children: ReactNode }) {
  const [toggleSidebar, setToggleSidebar] = useState(false);
  const value = useMemo(() => ({ toggleSidebar, setToggleSidebar }), [toggleSidebar]);
  return <SidebarContext.Provider value={value}>{children}</SidebarContext.Provider>;
}

export function useSidebar(): SidebarContextValue {
  const value = useContext(SidebarContext);
  if (!value) {
    throw new Error('useSidebar must be used inside SidebarProvider');
  }
  return value;
}
