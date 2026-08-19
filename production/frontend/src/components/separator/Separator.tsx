import type { HTMLAttributes } from 'react';

export function HSeparator(props: HTMLAttributes<HTMLDivElement>) {
  return <div className="ui-separator ui-separator-h" {...props} />;
}

export function VSeparator(props: HTMLAttributes<HTMLDivElement>) {
  return <div className="ui-separator ui-separator-v" {...props} />;
}
