import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';

export interface TransparentMenuItem {
  label: string;
  icon?: ReactNode;
  onClick?: () => void;
  destructive?: boolean;
}

export interface TransparentMenuProps {
  icon?: ReactNode;
  items?: TransparentMenuItem[];
  ariaLabel?: string;
}

export function TransparentMenu({
  icon = '⋯',
  items = [],
  ariaLabel = 'Open menu',
}: TransparentMenuProps) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const handlePointerDown = (event: PointerEvent) => {
      if (ref.current && !ref.current.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('pointerdown', handlePointerDown);
    return () => document.removeEventListener('pointerdown', handlePointerDown);
  }, [open]);

  return (
    <div className="ui-menu" ref={ref}>
      <button
        type="button"
        className="ui-menu-btn"
        aria-label={ariaLabel}
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
      >
        {icon}
      </button>
      {open ? (
        <div className="ui-menu-list" role="menu">
          {items.map((item) => (
            <button
              type="button"
              key={item.label}
              role="menuitem"
              className={item.destructive ? 'ui-menu-item ui-menu-item-danger' : 'ui-menu-item'}
              onClick={() => {
                setOpen(false);
                item.onClick?.();
              }}
            >
              {item.icon}
              <span>{item.label}</span>
            </button>
          ))}
        </div>
      ) : null}
    </div>
  );
}
