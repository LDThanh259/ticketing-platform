import { useEffect, useState } from 'react';
import { apiBaseUrl } from './apiClient.v2';
import { getCurrentOrganizationId } from './organizationContext';

/**
 * Resolve a private media asset with the same organization context as API calls.
 * Browsers do not let <img> attach X-Organization-Id, so a blob URL is used
 * after the authenticated fetch succeeds.
 */
export function mediaIdFromDownloadUrl(url?: string): string | undefined {
  if (typeof url !== 'string' || !url) return undefined;
  const match = url.match(/\/api\/media\/([^/?]+)\/download(?:[?#].*)?$/i);
  if (!match?.[1]) return undefined;
  try {
    return decodeURIComponent(match[1]);
  } catch {
    return undefined;
  }
}

export type ScopedMediaStatus = 'idle' | 'loading' | 'ready' | 'error';

export interface ScopedMediaResource {
  url?: string;
  status: ScopedMediaStatus;
  error?: string;
  statusCode?: number;
}

/** Resolve a private media asset and keep an actionable status.  The previous
 * URL-only hook intentionally hid failures, which made an expired map look
 * like a missing background. */
export function useScopedMediaResource(mediaId?: string): ScopedMediaResource {
  const organizationId = getCurrentOrganizationId();
  const [resource, setResource] = useState<ScopedMediaResource>({ status: 'idle' });

  useEffect(() => {
    let objectUrl: string | undefined;
    let active = true;
    setResource(mediaId ? { status: 'loading' } : { status: 'idle' });
    if (!mediaId || !organizationId) return () => { active = false; };

    const controller = new AbortController();
    void fetch(`${apiBaseUrl}/api/media/${encodeURIComponent(mediaId)}/download`, {
      credentials: 'include',
      headers: { 'X-Organization-Id': organizationId },
      signal: controller.signal,
    })
      .then((response) => {
        if (!response.ok) {
          const statusCode = response.status;
          const message = statusCode === 404
            ? 'Ảnh nền không tồn tại (404).'
            : statusCode === 410
              ? 'Ảnh nền đã hết hạn (410).'
              : statusCode === 403
                ? 'Ảnh nền không thuộc organization hiện tại hoặc đã hết quyền truy cập.'
                : `Không tải được ảnh nền (${statusCode}).`;
          const error = new MapMediaError(message, statusCode);
          throw error;
        }
        return response.blob();
      })
      .then((blob) => {
        if (!active) return;
        if (typeof URL.createObjectURL !== 'function') {
          setResource({ status: 'error', error: 'Trình duyệt không hỗ trợ tải ảnh nền.' });
          return;
        }
        objectUrl = URL.createObjectURL(blob);
        setResource({ url: objectUrl, status: 'ready' });
      })
      .catch((error: unknown) => {
        if (!active || controller.signal.aborted) return;
        const statusCode = error instanceof MapMediaError ? error.statusCode : undefined;
        const message = error instanceof Error
          ? error.message
          : 'Không tải được ảnh nền. Vui lòng tải lại ảnh.';
        setResource({ status: 'error', error: message, statusCode });
      });

    return () => {
      active = false;
      controller.abort();
      if (objectUrl && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(objectUrl);
    };
  }, [mediaId, organizationId]);

  return resource;
}

class MapMediaError extends Error {
  constructor(message: string, readonly statusCode: number) {
    super(message);
    this.name = 'MapMediaError';
  }
}

export function useScopedMediaUrl(mediaId?: string): string | undefined {
  return useScopedMediaResource(mediaId).url;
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
  const resource = useScopedMediaResource(mediaId);
  const localPreview = fallbackSrc && /^(blob:|data:)/i.test(fallbackSrc) ? fallbackSrc : undefined;
  const src = mediaId ? (localPreview ?? resource.url) : fallbackSrc;
  if (mediaId && !src && resource.status === 'error') {
    return <span role="alert" className="text-xs text-red-400">{resource.error}</span>;
  }
  return src ? <img src={src} alt={alt} {...props} /> : null;
}
