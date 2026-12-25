import { apiFetch } from './apiClient.v2';
import type { PagedResult } from './catalogApi';
import { getCurrentOrganizationId } from './organizationContext';

const BASE = '/api/catalog/events';

/** Quyền của người dùng trên một sự kiện (`GET /{eventId}/access`). */
export interface EventAccessDto {
  eventId: string;
  organizationId: string;
  title: string;
  sources: string[];
  roles: string[];
  permissions: string[];
  membershipId?: string | null;
  membershipSource?: string | null;
  membershipExpiresAt?: string | null;
  membershipSuspended?: boolean;
}

export interface EventMemberDto {
  id: string;
  eventId: string;
  userId: string;
  email?: string | null;
  displayName?: string | null;
  source: string;
  roles: string[];
  permissions: string[];
  status: string;
  joinedAt: string;
  expiresAt?: string | null;
  assignedBy: string;
  rowVersion: number;
}

export interface InheritedEventManagerDto {
  userId: string;
  email?: string | null;
  displayName?: string | null;
}

export interface EventMemberListDto {
  members: EventMemberDto[];
  inheritedManagers: InheritedEventManagerDto[];
}

export interface EventMemberCandidateDto {
  userId: string;
  email?: string | null;
  displayName?: string | null;
}

export interface EventStaffMemberDto {
  eventMemberId: string;
  userId: string;
  email?: string | null;
  displayName?: string | null;
  source: string;
  expiresAt?: string | null;
}

export interface RevokeEventMemberResult {
  eventMemberId: string;
  revokedAt?: string | null;
  affectedShifts: number;
}

/** Vai trò mở ở Đợt 1 (`EventRoleCodes.Assignable`). */
export const ASSIGNABLE_EVENT_ROLES = ['event_manager', 'event_scanner'] as const;

export const EVENT_ROLE_LABELS: Record<string, string> = {
  event_manager: 'Quản lý sự kiện',
  event_sales: 'Bán vé',
  event_accountant: 'Kế toán',
  event_gate_manager: 'Quản lý cổng',
  event_scanner: 'Soát vé',
};

/** Quyền mỗi vai trò cấp (khớp `EventPermissionMatrix`), để xem trước trước khi lưu. */
export const EVENT_ROLE_PERMISSIONS: Record<string, string[]> = {
  event_manager: ['event.read', 'event.update', 'event.shows.manage', 'event.tickettypes.manage', 'event.maps.edit', 'event.media.upload'],
  event_scanner: ['event.scanner.eligible'],
};

export const EVENT_PERMISSION_LABELS: Record<string, string> = {
  'event.read': 'Xem sự kiện',
  'event.update': 'Sửa thông tin sự kiện',
  'event.shows.manage': 'Quản lý suất diễn',
  'event.tickettypes.manage': 'Quản lý hạng vé',
  'event.maps.edit': 'Sửa sơ đồ chỗ ngồi',
  'event.media.upload': 'Tải ảnh sự kiện',
  'event.scanner.eligible': 'Được xếp ca soát vé',
};

/**
 * Header tổ chức nếu đang chọn. Các endpoint nhân sự xét quyền ở cấp sự kiện nên không bắt
 * buộc header: người chỉ được phân công vào sự kiện vẫn gọi được.
 */
function orgHeaders(): Record<string, string> {
  const id = getCurrentOrganizationId();
  return id ? { 'X-Organization-Id': id } : {};
}

const json = { 'Content-Type': 'application/json' };
const path = (eventId: string, suffix = '') => `${BASE}/${encodeURIComponent(eventId)}${suffix}`;

export const eventStaffApi = {
  getAccess(eventId: string, signal?: AbortSignal): Promise<EventAccessDto> {
    return apiFetch<EventAccessDto>(path(eventId, '/access'), { headers: orgHeaders(), signal });
  },

  getAssigned(page = 1, pageSize = 50, signal?: AbortSignal): Promise<PagedResult<EventAccessDto>> {
    return apiFetch<PagedResult<EventAccessDto>>(`${BASE}/assigned?page=${page}&pageSize=${pageSize}`, { headers: orgHeaders(), signal });
  },

  listMembers(eventId: string, signal?: AbortSignal): Promise<EventMemberListDto> {
    return apiFetch<EventMemberListDto>(path(eventId, '/members'), { headers: orgHeaders(), signal });
  },

  listCandidates(eventId: string, signal?: AbortSignal): Promise<EventMemberCandidateDto[]> {
    return apiFetch<EventMemberCandidateDto[]>(path(eventId, '/members/candidates'), { headers: orgHeaders(), signal });
  },

  assign(eventId: string, body: { userId: string; roles: string[]; expiresAt?: string | null }): Promise<EventMemberDto> {
    return apiFetch<EventMemberDto>(path(eventId, '/members'), {
      method: 'POST', headers: { ...orgHeaders(), ...json }, body: JSON.stringify(body),
    });
  },

  update(eventId: string, memberId: string, body: { roles?: string[]; expiresAt?: string | null; clearExpiry?: boolean; rowVersion: number }): Promise<EventMemberDto> {
    return apiFetch<EventMemberDto>(path(eventId, `/members/${encodeURIComponent(memberId)}`), {
      method: 'PATCH', headers: { ...orgHeaders(), ...json }, body: JSON.stringify(body),
    });
  },

  revoke(eventId: string, memberId: string, rowVersion: number, dryRun = false): Promise<RevokeEventMemberResult> {
    const query = `?rowVersion=${rowVersion}${dryRun ? '&dryRun=true' : ''}`;
    return apiFetch<RevokeEventMemberResult>(path(eventId, `/members/${encodeURIComponent(memberId)}${query}`), {
      method: 'DELETE', headers: orgHeaders(),
    });
  },

  /** Người xếp được ca soát vé. Flag tắt thì endpoint trả 404. */
  listScanners(eventId: string, signal?: AbortSignal): Promise<EventStaffMemberDto[]> {
    return apiFetch<EventStaffMemberDto[]>(path(eventId, '/staff'), { headers: orgHeaders(), signal });
  },
};
