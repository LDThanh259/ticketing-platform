import { apiFetch } from './apiClient.v2';
import { requireOrganizationHeaders } from './organizationContext';

export interface AdmissionShow {
  showId: string;
  startAt: string;
  endAt: string;
  status: number;
}

export interface AdmissionShowList {
  eventId: string;
  eventTitle: string;
  items: AdmissionShow[];
}

export interface AdmissionGate {
  id: string;
  showId: string;
  code: string;
  name: string;
  status: 'Active' | 'Inactive';
}

export interface AdmissionStaffMember {
  userId: string;
  email?: string | null;
  displayName?: string | null;
}

export interface GateAssignment {
  id: string;
  staffUserId: string;
  showId: string;
  gateId: string;
  validFrom: string;
  validUntil?: string | null;
  revokedAt?: string | null;
}

const orgHeaders = () => requireOrganizationHeaders();

export const admissionApi = {
  getEventShows(eventId: string, signal?: AbortSignal): Promise<AdmissionShowList> {
    return apiFetch<AdmissionShowList>(`/api/catalog/events/${encodeURIComponent(eventId)}/admission-shows`, {
      headers: orgHeaders(), signal,
    });
  },

  async getActiveStaff(signal?: AbortSignal): Promise<AdmissionStaffMember[]> {
    const result = await apiFetch<{ items: AdmissionStaffMember[] }>(
      '/api/admission/internal/organizations/members', { headers: orgHeaders(), signal },
    );
    return result.items;
  },

  async getGates(showId: string, signal?: AbortSignal): Promise<AdmissionGate[]> {
    const result = await apiFetch<{ items: AdmissionGate[] }>(
      `/api/admission/internal/shows/${encodeURIComponent(showId)}/gates`, { headers: orgHeaders(), signal },
    );
    return result.items;
  },

  async getAssignments(showId: string, signal?: AbortSignal): Promise<GateAssignment[]> {
    const result = await apiFetch<{ items: GateAssignment[] }>(
      `/api/admission/internal/assignments?showId=${encodeURIComponent(showId)}`, { headers: orgHeaders(), signal },
    );
    return result.items;
  },

  createGate(showId: string, code: string, name: string): Promise<AdmissionGate> {
    return apiFetch<AdmissionGate>(`/api/admission/internal/shows/${encodeURIComponent(showId)}/gates`, {
      method: 'POST', headers: { ...orgHeaders(), 'Content-Type': 'application/json' },
      body: JSON.stringify({ code, name }),
    });
  },

  setGateActive(gateId: string, active: boolean): Promise<AdmissionGate> {
    return apiFetch<AdmissionGate>(`/api/admission/internal/gates/${encodeURIComponent(gateId)}/${active ? 'activate' : 'deactivate'}`, {
      method: 'POST', headers: orgHeaders(),
    });
  },

  /** `window` trống: ca bắt đầu ngay và hết khi suất kết thúc (máy chủ tự tính). */
  grantAssignment(
    showId: string, gateId: string, staffUserId: string,
    window: { validFrom?: string | null; validUntil?: string | null } = {},
  ): Promise<GateAssignment> {
    return apiFetch<GateAssignment>('/api/admission/internal/assignments', {
      method: 'POST', headers: { ...orgHeaders(), 'Content-Type': 'application/json' },
      body: JSON.stringify({
        staffUserId, showId, gateId,
        ...(window.validFrom ? { validFrom: window.validFrom } : {}),
        ...(window.validUntil ? { validUntil: window.validUntil } : {}),
      }),
    });
  },

  revokeAssignment(assignmentId: string): Promise<unknown> {
    return apiFetch(`/api/admission/internal/assignments/${encodeURIComponent(assignmentId)}/revoke`, {
      method: 'POST', headers: orgHeaders(),
    });
  },
};
