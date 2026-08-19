import type { components, paths } from './api.generated';

export type ProblemDetails = components['schemas']['Problem'];
export type Session = components['schemas']['Session'];
export type OutboxBacklog = components['schemas']['OutboxBacklog'];

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? '';

export class ApiError extends Error {
  readonly status: number;
  readonly problem?: ProblemDetails;

  constructor(status: number, message: string, problem?: ProblemDetails) {
    super(message);
    this.status = status;
    this.problem = problem;
  }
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

async function parseProblem(response: Response): Promise<ProblemDetails | undefined> {
  try {
    return (await response.json()) as ProblemDetails;
  } catch {
    return undefined;
  }
}

export type ApiClientOptions = {
  signal?: AbortSignal;
  headers?: Record<string, string>;
};

export function createApiClient(options: ApiClientOptions = {}) {
  async function request<T>(
    path: string,
    init: RequestInit & { method?: string } = {},
  ): Promise<T> {
    const headers: Record<string, string> = {
      Accept: 'application/json',
      'X-Correlation-ID': getCorrelationId(),
      ...(options.headers ?? {}),
      ...((init.headers as Record<string, string> | undefined) ?? {}),
    };

    const method = (init.method ?? 'GET').toUpperCase();
    if (method !== 'GET' && method !== 'HEAD' && method !== 'OPTIONS') {
      const csrf = readCsrfToken();
      if (csrf) {
        headers['X-XSRF-TOKEN'] = csrf;
      }
    }

    const requestSignal = init.signal ?? options.signal;
    const controller = new AbortController();
    const onAbort = () => controller.abort();
    if (requestSignal) {
      if (requestSignal.aborted) {
        controller.abort();
      } else {
        requestSignal.addEventListener('abort', onAbort, { once: true });
      }
    }

    try {
      const response = await fetch(`${apiBaseUrl}${path}`, {
        ...init,
        method,
        credentials: 'include',
        headers,
        signal: controller.signal,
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
        const problem = await parseProblem(response);
        throw new ApiError(
          response.status,
          problem?.detail ?? problem?.title ?? `Request failed with ${response.status}`,
          problem,
        );
      }

      if (response.status === 204) {
        return undefined as T;
      }

      return (await response.json()) as T;
    } finally {
      requestSignal?.removeEventListener('abort', onAbort);
    }
  }

  return {
    getSession: (signal?: AbortSignal) =>
      request<Session>('/api/v1/session', { signal: signal ?? options.signal }),
    refreshSession: (signal?: AbortSignal) =>
      request<paths['/session/refresh']['post']['responses']['200']['content']['application/json']>(
        '/api/v1/session/refresh',
        { method: 'POST', signal: signal ?? options.signal },
      ),
    getOutboxBacklog: (signal?: AbortSignal) =>
      request<OutboxBacklog>('/api/v1/outbox/backlog', { signal: signal ?? options.signal }),
  };
}
