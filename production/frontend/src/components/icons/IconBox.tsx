import type { HTMLAttributes, ReactNode } from 'react';

export interface IconBoxProps extends HTMLAttributes<HTMLDivElement> {
  children: ReactNode;
}

export function IconBox({ children, className, ...rest }: IconBoxProps) {
  return (
    <div className={['ui-iconbox', className ?? ''].filter(Boolean).join(' ')} {...rest}>
      {children}
    </div>
  );
}
