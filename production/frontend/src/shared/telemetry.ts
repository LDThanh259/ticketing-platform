const releaseId = import.meta.env.VITE_RELEASE_ID ?? 'local-dev';

export function captureException(err: unknown, context?: Record<string, unknown>) {
  // Telemetry stub: in production forward to external telemetry with privacy redaction
  const payload = {
    releaseId,
    timestamp: new Date().toISOString(),
    error: typeof err === 'string' ? err : (err as any)?.message ?? String(err),
    context,
  };
  // For now, log to console; replace with network call to telemetry pipeline
  console.error('Telemetry capture', payload);
}

export function getReleaseId(){ return releaseId; }
