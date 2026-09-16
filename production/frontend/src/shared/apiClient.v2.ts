import { ApiError, type ApiProblemDetails } from './apiTypes';

export const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000';

export interface ApiResponseEnvelope<T> {
  success?: boolean;
  data?: T;
  error?: {
    code?: string;
    message?: string;
    correlationId?: string;
  };
}

function getCorrelationId(): string {
  try {
    const existing = sessionStorage.getItem('X-Correlation-ID');
    if (existing) return existing;
    const id = crypto.randomUUID?.() ?? Math.random().toString(36).slice(2);
    sessionStorage.setItem('X-Correlation-ID', id);
    return id;
  } catch {
    return Math.random().toString(36).slice(2);
  }
}

function readCsrfToken(): string | undefined {
  const match = document.cookie.match(/(?:^|; )XSRF-TOKEN=([^;]*)/);
  return match ? decodeURIComponent(match[1]) : undefined;
}

async function ensureCsrfToken(): Promise<string | undefined> {
  const existing = readCsrfToken();
  if (existing) return existing;

  await fetch(`${apiBaseUrl}/health/live`, { credentials: 'include' });
  return readCsrfToken();
}

export async function apiFetch<T>(path: string, options: RequestInit = {}): Promise<T> {
  const headers: Record<string, string> = {
    Accept: 'application/json',
    'X-Correlation-ID': getCorrelationId(),
    ...((options.headers as Record<string, string> | undefined) ?? {}),
  };

  const method = (options.method ?? 'GET').toUpperCase();
  if (method !== 'GET' && method !== 'HEAD' && method !== 'OPTIONS') {
    if (!headers['Content-Type'] && options.body && typeof options.body === 'string') {
      headers['Content-Type'] = 'application/json';
    }
    const csrf = await ensureCsrfToken();
    if (csrf) {
      headers['X-XSRF-TOKEN'] = csrf;
    }
  }

  const response = await fetch(`${apiBaseUrl}${path}`, {
    ...options,
    method,
    credentials: 'include',
    headers,
  });

  const correlation = response.headers.get('X-Correlation-ID');
  if (correlation) {
    try {
      sessionStorage.setItem('X-Correlation-ID', correlation);
    } catch {
      // ignore
    }
  }

  if (!response.ok) {
    let problem: ApiProblemDetails | undefined;
    let retryAfterSeconds: number | undefined;

    if (response.status === 429) {
      const retryHeader = response.headers.get('Retry-After');
      if (retryHeader) {
        retryAfterSeconds = parseInt(retryHeader, 10);
      }
    }

    try {
      problem = (await response.json()) as ApiProblemDetails;
    } catch {
      // ignore JSON parse error
    }

    const message =
      problem?.detail ?? problem?.title ?? `Request failed with status ${response.status}`;
    throw new ApiError(response.status, message, problem, retryAfterSeconds);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const body = (await response.json()) as ApiResponseEnvelope<T> | T;
  if (body && typeof body === 'object' && 'data' in body) {
    return (body as ApiResponseEnvelope<T>).data as T;
  }

  return body as T;
}
