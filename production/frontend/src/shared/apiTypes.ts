/**
 * Shared HTTP error/type primitives used by the API client and the auth
 * context. Kept in its own module so both `auth.tsx` and `apiClient.v2.ts`
 * can import it without creating an import cycle.
 *
 * Server error responses are RFC 7807 problem+json (see ApiProblem) with
 * fixed lowercase keys:
 *   { type, title, status, code: number, message, correlationId, detail? }
 */
export interface ApiProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  /** Fixed lowercase key: numeric business error code (ApiProblem). */
  code?: string | number;
  /** Fixed lowercase key: generic message (resx) or controller message. */
  message?: string;
  detail?: string;
  correlationId?: string;
  instance?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
  /**
   * Module trả JSON thường thay vì problem+json dùng chuỗi này làm discriminator
   * (Payment: `order_not_payable`, `approval_url_unavailable`, …). Các field anh em
   * của body vẫn được giữ lại — ví dụ `retryWithNewIdempotencyKey`.
   */
  error?: string;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem?: ApiProblemDetails;
  readonly retryAfterSeconds?: number;

  constructor(
    status: number,
    message: string,
    problem?: ApiProblemDetails,
    retryAfterSeconds?: number
  ) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
    this.retryAfterSeconds = retryAfterSeconds;
  }
}
