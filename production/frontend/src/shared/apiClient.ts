import { apiFetch } from './apiClient.v2';

export interface ProblemDetails {
  title?: string;
  status?: number;
  detail?: string;
  correlationId?: string;
}

export interface HoldRequest {
  showId: string;
  inventoryUnitIds: string[];
  idempotencyKey: string;
}

export interface HoldResponse {
  holdId: string;
  expiresAt: string;
}

export * from './apiClient.v2';

export function useApiClient() {
  function createReservedHold(request: HoldRequest): Promise<HoldResponse> {
    return apiFetch('/api/holds/reserved', {
      method: 'POST',
      headers: { 'Idempotency-Key': request.idempotencyKey },
      body: JSON.stringify(request),
    });
  }
  return { createReservedHold };
}
