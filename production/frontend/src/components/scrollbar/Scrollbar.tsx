import type { CSSProperties, HTMLAttributes } from 'react';

export interface ScrollbarRenderProps extends HTMLAttributes<HTMLDivElement> {
  style?: CSSProperties;
}

export function renderTrack({ style, ...props }: ScrollbarRenderProps) {
  const trackStyle: CSSProperties = {
    position: 'absolute',
    width: 6,
    opacity: 0,
    background: 'transparent',
    bottom: 2,
    top: 2,
    borderRadius: 3,
    right: 0,
    ...style,
  };
  return <div style={trackStyle} {...props} />;
}

export function renderThumb({ style, ...props }: ScrollbarRenderProps) {
  const thumbStyle: CSSProperties = {
    borderRadius: 15,
    background: 'rgba(222, 222, 222, 0.1)',
    ...style,
  };
  return <div style={thumbStyle} {...props} />;
}

export function renderView({ style, ...props }: ScrollbarRenderProps) {
  const viewStyle: CSSProperties = {
    marginBottom: -22,
    ...style,
  };
  return <div style={viewStyle} {...props} />;
}

export function Scrollbars({
  children,
  style,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div
      className={['ui-scrollbar', className ?? ''].filter(Boolean).join(' ')}
      style={style}
      {...props}
    >
      {children}
    </div>
  );
}
