import { useAuth } from './auth';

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

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000';

// Re-export updated API client implementation — see apiClient.v2.ts
export * from './apiClient.v2';

export function useApiClient() {
  const { accessToken } = useAuth();

  async function createReservedHold(request: HoldRequest): Promise<HoldResponse> {
    const response = await fetch(`${apiBaseUrl}/api/holds/reserved`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Idempotency-Key': request.idempotencyKey,
        ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
      },
      body: JSON.stringify(request),
    });

    if (!response.ok) {
      const problem = await response.json() as ProblemDetails;
      throw new Error(problem.detail ?? problem.title ?? `Request failed with ${response.status}`);
    }

    return await response.json() as HoldResponse;
  }

  return { createReservedHold };
}
