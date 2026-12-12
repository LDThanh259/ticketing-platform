import { useEffect, useState } from 'react';
import { ImageOff } from 'lucide-react';
import { apiBaseUrl } from './apiClient.v2';
import { getCurrentOrganizationId } from './organizationContext';

/**
 * Resolve media with organization context when available, including public assets for guests.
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
    if (!mediaId) return () => { active = false; };

    const controller = new AbortController();
    void fetch(`${apiBaseUrl}/api/media/${encodeURIComponent(mediaId)}/download`, {
      credentials: 'include',
      // Public map images are available without organization context. The API
      // still enforces ownership and organization permissions for private media.
      headers: organizationId ? { 'X-Organization-Id': organizationId } : undefined,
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
        // Lỗi mạng cho ra TypeError với message tiếng Anh của trình duyệt ("Failed to
        // fetch", "NetworkError when attempting to fetch resource"). Lộ nguyên văn ra
        // UI là rò thông báo kỹ thuật cho người dùng cuối — chỉ MapMediaError là thông
        // điệp do chính ta soạn, mọi thứ khác phải thay bằng câu của sản phẩm.
        const message = error instanceof MapMediaError
          ? error.message
          : 'Không tải được ảnh. Có thể mất kết nối hoặc ảnh không còn tồn tại.';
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
    // Giữ nguyên khung (chiều cao do className của caller quyết định) thay vì trả về
    // <span> làm sụp layout. Chỉ đổi nội dung bên trong khung.
    return (
      <span
        role="img"
        aria-label={alt ? `${alt}: không tải được ảnh` : 'Không tải được ảnh'}
        title={resource.error}
        className="flex h-full w-full items-center justify-center gap-2 bg-[#1c212b] p-2 text-center text-[11px] leading-tight text-[#9ca3af]"
      >
        <ImageOff className="h-5 w-5 shrink-0" aria-hidden="true" />
        <span>Không tải được ảnh</span>
      </span>
    );
  }
  if (mediaId && !src && resource.status === 'loading') {
    // Khung giữ nguyên chiều cao trong lúc chờ — tránh nhảy layout.
    return <span aria-hidden="true" className="block h-full w-full bg-[#1c212b]" />;
  }
  return src ? <img src={src} alt={alt} {...props} /> : null;
}
