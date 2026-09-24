import { useEffect, useState } from 'react';
import { apiBaseUrl } from './apiClient.v2';
import { getCurrentOrganizationId } from './organizationContext';

/**
 * Resolve a private media asset with the same organization context as API calls.
 * Browsers do not let <img> attach X-Organization-Id, so a blob URL is used
 * after the authenticated fetch succeeds.
 */
export function mediaIdFromDownloadUrl(url?: string): string | undefined {
  if (!url) return undefined;
  const match = url.match(/\/api\/media\/([^/?]+)\/download(?:[?#].*)?$/i);
  return match?.[1] ? decodeURIComponent(match[1]) : undefined;
}

export function useScopedMediaUrl(mediaId?: string): string | undefined {
  const organizationId = getCurrentOrganizationId();
  const [url, setUrl] = useState<string>();

  useEffect(() => {
    let objectUrl: string | undefined;
    let active = true;
    setUrl(undefined);
    if (!mediaId || !organizationId) return () => { active = false; };

    const controller = new AbortController();
    void fetch(`${apiBaseUrl}/api/media/${encodeURIComponent(mediaId)}/download`, {
      credentials: 'include',
      headers: { 'X-Organization-Id': organizationId },
      signal: controller.signal,
    })
      .then((response) => {
        if (!response.ok) throw new Error(`Media download failed (${response.status}).`);
        return response.blob();
      })
      .then((blob) => {
        if (!active || typeof URL.createObjectURL !== 'function') return;
        objectUrl = URL.createObjectURL(blob);
        setUrl(objectUrl);
      })
      .catch(() => {
        // Keep the existing placeholder/fallback when a private asset is unavailable.
      });

    return () => {
      active = false;
      controller.abort();
      if (objectUrl && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(objectUrl);
    };
  }, [mediaId, organizationId]);

  return url;
}

interface ScopedMediaImageProps extends Omit<React.ImgHTMLAttributes<HTMLImageElement>, 'src'> {
  mediaId?: string;
  /** A local blob/data preview is safe to use before the server URL resolves. */
  fallbackSrc?: string;
}

export default function ScopedMediaImage({
  mediaId,
  fallbackSrc,
  alt,
  ...props
}: ScopedMediaImageProps) {
  const scopedUrl = useScopedMediaUrl(mediaId);
  const localPreview = fallbackSrc && /^(blob:|data:)/i.test(fallbackSrc) ? fallbackSrc : undefined;
  const src = mediaId ? (localPreview ?? scopedUrl) : fallbackSrc;
  return src ? <img src={src} alt={alt} {...props} /> : null;
}
