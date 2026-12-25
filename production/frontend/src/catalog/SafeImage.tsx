import { useState } from 'react';

/**
 * Renders media that may be missing or undeliverable (e.g. anonymous guests
 * until Media exposes a public route) as a stable placeholder instead of a
 * broken image or an empty hole.
 */
export function SafeImage({ src, srcSet, sizes, alt, className, fallback = '🎟️', priority = false }: {
  src?: string;
  srcSet?: string;
  sizes?: string;
  alt: string;
  className?: string;
  fallback?: string;
  /** Ảnh LCP (banner đầu trang): tải ngay với ưu tiên cao thay vì lazy. */
  priority?: boolean;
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
  return (
    <img
      src={src}
      srcSet={srcSet}
      sizes={srcSet ? sizes : undefined}
      alt={alt}
      className={className}
      loading={priority ? 'eager' : 'lazy'}
      decoding="async"
      {...{ fetchpriority: priority ? 'high' : 'auto' }}
      onError={() => setFailed(true)}
    />
  );
}
