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

function getCorrelationId() {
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

export function useApiClient() {
  const { accessToken } = useAuth();

  async function handleProblem(response: Response) {
    let body: any = undefined;
    try {
      body = await response.json();
    } catch {
      // ignore parse errors
    }

    const problem = (body ?? {}) as ProblemDetails;
    const message = problem.detail ?? problem.title ?? `Request failed with ${response.status}`;
    const err: any = new Error(message);
    err.problem = problem;
    err.status = response.status;
    throw err;
  }

  async function createReservedHold(request: HoldRequest): Promise<HoldResponse> {
    const headers: Record<string, string> = {
      'Content-Type': 'application/json',
      'Idempotency-Key': request.idempotencyKey,
      'X-Correlation-ID': getCorrelationId(),
    };

    if (accessToken) {
      headers['Authorization'] = `Bearer ${accessToken}`;
    }

    const response = await fetch(`${apiBaseUrl}/api/holds/reserved`, {
      method: 'POST',
      headers,
      body: JSON.stringify(request),
    });

    if (!response.ok) {
      await handleProblem(response);
    }

    return await response.json() as HoldResponse;
  }

  return { createReservedHold };
}
