import type { ReactNode } from 'react';
import { Default } from './Default';

export function AuthLayout({ children }: { children: ReactNode }) {
  return <Default>{children}</Default>;
}
