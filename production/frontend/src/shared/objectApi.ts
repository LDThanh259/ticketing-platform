import { apiFetch } from './apiClient.v2';
import { requireOrganizationHeaders } from './organizationContext';

export interface DuplicateObjectResult {
  objectType: string;
  id: string;
}

export const objectApi = {
  duplicate(objectType: string, id: string): Promise<DuplicateObjectResult> {
    return apiFetch<DuplicateObjectResult>(
      `/api/objects/${encodeURIComponent(objectType)}/${encodeURIComponent(id)}/duplicate`,
      { method: 'POST', headers: requireOrganizationHeaders() }
    );
  },
};
