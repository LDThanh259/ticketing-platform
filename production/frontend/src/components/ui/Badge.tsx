import type { HTMLAttributes, ReactNode } from 'react';

export type BadgeTone = 'accent' | 'active' | 'locked' | 'banned' | 'disabled';

export interface BadgeProps extends HTMLAttributes<HTMLSpanElement> {
  tone?: BadgeTone;
  removable?: boolean;
  children: ReactNode;
}

/**
 * Shared admin Badge — accent-soft background, radius-full, small text.
 * Tone maps to the existing .badge-* classes; theming lives in admin.css.
 */
export function Badge({ tone = 'accent', removable = false, children, className, ...rest }: BadgeProps) {
  const classes = [
    'badge',
    tone !== 'accent' ? `badge-${tone}` : 'badge-accent',
    removable ? 'badge-removable' : '',
    className ?? '',
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <span className={classes} {...rest}>
      {children}
    </span>
  );
}
