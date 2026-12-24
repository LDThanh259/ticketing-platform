import { ApiError, type ApiProblemDetails } from './apiTypes';
import { organizationHeaders } from './organizationContext';

// Paths below include /api (and BFF /auth). Accept the documented /api setting
// as well as an origin/root prefix, without producing /api/api or /api/auth.
export const apiBaseUrl = (import.meta.env.VITE_API_BASE_URL ?? '')
  .trim().replace(/\/+$/, '').replace(/\/api$/, '');
export const SESSION_UNAUTHORIZED_EVENT = 'ticketing:session-unauthorized';

export interface ApiResponseEnvelope<T> {
  success?: boolean;
  data?: T;
  error?: ApiProblemDetails;
  message?: string;
}

export function apiUrl(path: string): string {
  if (!path.startsWith('/') || path.startsWith('//') || path.includes('\\')) {
    throw new ApiError(0, 'Đường dẫn API không hợp lệ.');
  }
  return `${apiBaseUrl}${path}`;
}

export function statusMessage(status: number): string {
  switch (status) {
    case 401: return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
    case 403: return 'Bạn không có quyền thực hiện thao tác này.';
    case 404: return 'Không tìm thấy tài nguyên yêu cầu.';
    case 409: return 'Dữ liệu đã thay đổi hoặc thao tác bị xung đột. Vui lòng tải lại.';
    case 429: return 'Đã gửi quá nhiều yêu cầu. Vui lòng thử lại sau.';
    case 0: return 'Không thể kết nối máy chủ. Vui lòng thử lại.';
    default: return 'Yêu cầu không thành công. Vui lòng thử lại.';
  }
}

function readCsrfToken(): string | undefined {
  const match = document.cookie.match(/(?:^|;\s*)XSRF-TOKEN=([^;]*)/);
  try { return match ? decodeURIComponent(match[1]) : undefined; }
  catch { return undefined; }
}

let csrfBootstrap: Promise<void> | undefined;
async function ensureCsrfToken(signal?: AbortSignal | null): Promise<string> {
  if (!readCsrfToken()) {
    // One safe GET for simultaneous mutations. Never replay a failed mutation.
    csrfBootstrap ??= apiFetch<void>('/health/live').then(() => undefined)
      .finally(() => { csrfBootstrap = undefined; });
    await csrfBootstrap;
  }
  signal?.throwIfAborted();
  const token = readCsrfToken();
  if (!token) throw new ApiError(400, 'Không khởi tạo được CSRF cookie. Kiểm tra cấu hình cùng host với API.');
  return token;
}

function retryAfter(value: string | null): number | undefined {
  if (!value) return undefined;
  const seconds = /^\d+$/.test(value) ? Number(value) : (Date.parse(value) - Date.now()) / 1000;
  return Number.isFinite(seconds) ? Math.max(0, Math.ceil(seconds)) : undefined;
}

export async function apiFetch<T>(path: string, options: RequestInit = {}): Promise<T> {
  const url = apiUrl(path);
  options.signal?.throwIfAborted();
  const headers = new Headers(options.headers);
  if (path.startsWith('/api/v1/session') && options.headers === undefined && !headers.has('X-Organization-Id')) {
    const organization = organizationHeaders();
    Object.entries(organization).forEach(([key, value]) => headers.set(key, String(value)));
  }
  if (!headers.has('Accept')) headers.set('Accept', 'application/json');
  if (!headers.has('X-Correlation-ID')) headers.set('X-Correlation-ID', crypto.randomUUID());
  const method = (options.method ?? 'GET').toUpperCase();
  if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
    if (!headers.has('Content-Type') && typeof options.body === 'string') {
      headers.set('Content-Type', 'application/json');
    }
    headers.set('X-XSRF-TOKEN', await ensureCsrfToken(options.signal));
  }

  let response: Response;
  try {
    response = await fetch(url, { ...options, method, credentials: 'include', headers });
  } catch (error) {
    if (options.signal?.aborted || (error instanceof DOMException && error.name === 'AbortError')) throw error;
    throw new ApiError(0, statusMessage(0));
  }
  // Account login failures are not proof that an existing BFF session expired.
  if (response.status === 401 && !path.startsWith('/api/v1/account/')) {
    window.dispatchEvent(new Event(SESSION_UNAUTHORIZED_EVENT));
  }
  if (response.ok && (response.status === 204 || method === 'HEAD')) return undefined as T;

  const text = await response.text();
  let body: unknown;
  try { body = text ? JSON.parse(text) : undefined; }
  catch {
    if (response.ok && response.headers.get('content-type')?.includes('json')) {
      throw new ApiError(response.status, 'Phản hồi máy chủ không hợp lệ.');
    }
    // Health bootstrap may be text/plain. Never include raw HTML/text in errors.
  }
  const object = body && typeof body === 'object' ? body as ApiResponseEnvelope<T> & ApiProblemDetails : undefined;
  if (!response.ok || object?.success === false || response.headers.get('content-type')?.includes('application/problem+json')) {
    // Payment module trả JSON thường `{ error: "code", ...flags }` (không phải problem+json),
    // ví dụ `retryWithNewIdempotencyKey`. Giữ CẢ object thay vì chỉ giữ chuỗi `error`, nếu không
    // client mất các cờ đi kèm. Với mọi shape khác (problem+json, envelope `error` là object)
    // hành vi giữ nguyên.
    const inner = object?.error;
    const problem = typeof inner === 'string' ? { ...object, error: inner } : (inner ?? object);
    throw new ApiError(response.status,
      problem?.message ?? problem?.detail ?? problem?.title ?? statusMessage(response.status),
      problem, retryAfter(response.headers.get('Retry-After')));
  }
  if (object && 'data' in object) return object.data as T;
  return body as T;
}

/**
 * Tải một file (CSV, ...) với cùng cookie và header như `apiFetch`. Lỗi máy chủ được chuyển thành
 * `ApiError` như các request JSON. Trả về blob cùng tên file từ `Content-Disposition`.
 */
export async function apiDownload(path: string, options: RequestInit = {}): Promise<{ blob: Blob; fileName: string | null }> {
  const headers = new Headers(options.headers);
  if (!headers.has('X-Correlation-ID')) headers.set('X-Correlation-ID', crypto.randomUUID());
  let response: Response;
  try {
    response = await fetch(apiUrl(path), { ...options, method: 'GET', credentials: 'include', headers });
  } catch (error) {
    if (options.signal?.aborted || (error instanceof DOMException && error.name === 'AbortError')) throw error;
    throw new ApiError(0, statusMessage(0));
  }
  if (response.status === 401) window.dispatchEvent(new Event(SESSION_UNAUTHORIZED_EVENT));
  if (!response.ok) {
    let problem: ApiProblemDetails | undefined;
    try { problem = await response.json() as ApiProblemDetails; } catch { problem = undefined; }
    throw new ApiError(response.status, problem?.detail ?? problem?.title ?? statusMessage(response.status), problem);
  }
  const disposition = response.headers.get('content-disposition') ?? '';
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
  return { blob: await response.blob(), fileName: match ? decodeURIComponent(match[1]!) : null };
}
