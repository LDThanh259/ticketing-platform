const STORAGE_KEY = 'ticketing.currentOrganizationId';

export function getCurrentOrganizationId(): string | undefined {
  if (typeof window === 'undefined') return undefined;
  const value = window.localStorage.getItem(STORAGE_KEY)?.trim();
  return value || undefined;
}

export function setCurrentOrganizationId(id: string | null): void {
  if (typeof window === 'undefined') return;
  if (id?.trim()) window.localStorage.setItem(STORAGE_KEY, id.trim());
  else window.localStorage.removeItem(STORAGE_KEY);
  window.dispatchEvent(new CustomEvent('ticketing:organization-changed', { detail: id?.trim() || null }));
}

export function organizationHeaders(): HeadersInit {
  const id = getCurrentOrganizationId();
  return id ? { 'X-Organization-Id': id } : {};
}

export function requireOrganizationHeaders(): HeadersInit {
  const id = getCurrentOrganizationId();
  if (!id) throw new Error('Vui lòng chọn organization trước khi quản lý catalog.');
  return { 'X-Organization-Id': id };
}
