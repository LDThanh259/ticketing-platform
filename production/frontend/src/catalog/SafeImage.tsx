import { useState } from 'react';

/**
 * Renders media that may be missing or undeliverable (e.g. anonymous guests
 * until Media exposes a public route) as a stable placeholder instead of a
 * broken image or an empty hole.
 */
export function SafeImage({ src, alt, className, fallback = '🎟️' }: {
  src?: string;
  alt: string;
  className?: string;
  fallback?: string;
}) {
  const [failed, setFailed] = useState(false);
  if (!src || failed) {
    return (
      <div role="img" aria-label={alt}
        className={`grid place-items-center bg-accent-soft text-5xl ${className ?? ''}`}>
        {fallback}
      </div>
    );
  }
  return <img src={src} alt={alt} className={className} onError={() => setFailed(true)} />;
}
