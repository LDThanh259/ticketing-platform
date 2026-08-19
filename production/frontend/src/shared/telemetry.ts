const releaseId = import.meta.env.VITE_RELEASE_ID ?? 'local-dev';

function getErrorMessage(err: unknown): string {
  if (typeof err === 'string') return err;
  if (err instanceof Error) return err.message;
  return String(err);
}

export function captureException(err: unknown, context?: Record<string, unknown>) {
  // Telemetry stub: in production forward to external telemetry with privacy redaction
  const payload = {
    releaseId,
    timestamp: new Date().toISOString(),
    error: getErrorMessage(err),
    context,
  };
  // For now, log to console; replace with network call to telemetry pipeline
  console.error('Telemetry capture', payload);
}

export function getReleaseId(){ return releaseId; }
