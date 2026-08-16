import type { HTMLAttributes, ReactNode } from 'react';

export interface CardProps extends HTMLAttributes<HTMLDivElement> {
  variant?: 'default' | 'glass' | 'flat';
  children: ReactNode;
}

export function Card({ variant = 'default', children, className, ...rest }: CardProps) {
  const classes = ['card', variant !== 'default' ? `card-${variant}` : '', className ?? '']
    .filter(Boolean)
    .join(' ');
  return (
    <div className={classes} {...rest}>
      {children}
    </div>
  );
}
