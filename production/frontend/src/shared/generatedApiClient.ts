import type { components, paths } from './api.generated';
import { apiFetch } from './apiClient.v2';
export { ApiError } from './apiTypes';

export type ProblemDetails = components['schemas']['Problem'];
export type Session = components['schemas']['Session'];
export type OutboxBacklog = components['schemas']['OutboxBacklog'];

export type ApiClientOptions = {
  signal?: AbortSignal;
  headers?: Record<string, string>;
};

export function createApiClient(options: ApiClientOptions = {}) {
  return {
    getSession: (signal?: AbortSignal) =>
      apiFetch<Session>('/api/v1/session', { ...options, signal: signal ?? options.signal }),
    refreshSession: (signal?: AbortSignal) =>
      apiFetch<paths['/session/refresh']['post']['responses']['200']['content']['application/json']>(
        '/api/v1/session/refresh', { ...options, method: 'POST', signal: signal ?? options.signal }),
    getOutboxBacklog: (signal?: AbortSignal) =>
      apiFetch<OutboxBacklog>('/api/v1/outbox/backlog', { ...options, signal: signal ?? options.signal }),
  };
}
