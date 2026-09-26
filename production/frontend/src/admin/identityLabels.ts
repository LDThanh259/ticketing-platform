/** UI labels for identity scope values; request and state values stay unchanged. */
export const IDENTITY_SCOPE_LABELS: Record<string, string> = {
  global: 'Toàn hệ thống',
  organization: 'Tổ chức',
  both: 'Toàn hệ thống và tổ chức',
};

export function identityScopeLabel(scope: string): string {
  return IDENTITY_SCOPE_LABELS[scope] ?? 'Phạm vi khác';
}
