import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useParams } from 'react-router-dom';
import { useAuth } from './auth';
import { ApiError } from './apiTypes';
import { eventStaffApi, type EventAccessDto } from './eventStaffApi';
import { LoadingState } from '../components/ui/LoadingState';
import { ForbiddenPage } from './RouteStates';

/**
 * - `loading`: đang hỏi `/access`.
 * - `ready`: có danh sách quyền trên sự kiện.
 * - `disabled`: không có quyền nào trên sự kiện (404/403): chỉ xét quyền tổ chức. Endpoint này
 *   chạy cả khi flag EventMembershipV1 tắt (trả quyền của người tạo), nên không cho biết flag.
 * - `error`: lỗi mạng hoặc 5xx; không đoán quyền.
 */
export type EventAccessStatus = 'loading' | 'ready' | 'disabled' | 'error';

export interface EventAccessState {
  eventId: string;
  status: EventAccessStatus;
  access: EventAccessDto | null;
  /** Có quyền sự kiện này không. Không xét quyền tổ chức: dùng `useEventCan` cho cả hai. */
  has: (permission: string) => boolean;
}

const EventAccessContext = createContext<EventAccessState | null>(null);

function useLoadEventAccess(eventId: string): EventAccessState {
  const { isAuthenticated, session } = useAuth();
  const subject = session?.subject;
  const [state, setState] = useState<{ eventId: string; subject?: string; status: EventAccessStatus; access: EventAccessDto | null }>(
    { eventId, subject, status: 'loading', access: null },
  );

  useEffect(() => {
    if (!eventId || !isAuthenticated) return undefined;
    // Đổi sự kiện hoặc đổi người: hủy request cũ và bỏ quyền của sự kiện trước.
    const controller = new AbortController();
    setState({ eventId, subject, status: 'loading', access: null });
    eventStaffApi.getAccess(eventId, controller.signal)
      .then((access) => {
        if (!controller.signal.aborted) setState({ eventId, subject, status: 'ready', access });
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        const status = error instanceof ApiError && (error.status === 404 || error.status === 403) ? 'disabled' : 'error';
        setState({ eventId, subject, status, access: null });
      });
    return () => controller.abort();
  }, [eventId, subject, isAuthenticated]);

  const current = state.eventId === eventId && state.subject === subject ? state : { eventId, subject, status: 'loading' as const, access: null };
  return useMemo(() => {
    const permissions = new Set(current.access?.permissions ?? []);
    return { eventId, status: current.status, access: current.access, has: (permission: string) => permissions.has(permission) };
  }, [eventId, current.status, current.access]);
}

/** Cấp quyền trên một sự kiện cho menu, route guard và từng nút thao tác bên dưới. */
export function EventAccessProvider({ eventId, children }: { eventId: string; children: ReactNode }) {
  const value = useLoadEventAccess(eventId);
  return <EventAccessContext.Provider value={value}>{children}</EventAccessContext.Provider>;
}

export function useEventAccess(): EventAccessState | null {
  return useContext(EventAccessContext);
}

export interface EventPermissionRule {
  /** Quyền tổ chức theo quy tắc cũ; có một mã là đủ. */
  orgPermission?: string | string[];
  /** Quyền trên sự kiện (`event.*`). */
  eventPermission?: string | string[];
}

function anyOf(keys: string | string[] | undefined, test: (key: string) => boolean): boolean {
  if (!keys) return false;
  return (Array.isArray(keys) ? keys : [keys]).some(test);
}

/**
 * Hàm kiểm tra quyền kết hợp: quyền tổ chức (như trước) hoặc quyền trên sự kiện hiện tại.
 * `pending` là true khi chưa có quyền tổ chức và `/access` chưa trả lời.
 */
export function useEventCan(): { can: (rule: EventPermissionRule) => boolean; pending: boolean } {
  const { hasPermission } = useAuth();
  const event = useEventAccess();
  return useMemo(() => ({
    can: (rule: EventPermissionRule) =>
      anyOf(rule.orgPermission, hasPermission) || (event?.status === 'ready' && anyOf(rule.eventPermission, event.has)),
    pending: event?.status === 'loading',
  }), [hasPermission, event]);
}

/** Chặn route theo quyền tổ chức hoặc quyền sự kiện; dùng bên trong `EventAccessProvider`. */
export function EventPermissionGate({ children, ...rule }: EventPermissionRule & { children: ReactNode }) {
  const { can, pending } = useEventCan();
  if (can(rule)) return <>{children}</>;
  if (pending) return <main className="page"><LoadingState label="Đang kiểm tra quyền trên sự kiện..." /></main>;
  return <ForbiddenPage />;
}

/**
 * Route guard cho trang gắn với một sự kiện nhưng nằm ngoài workspace (form sửa, sơ đồ). Đọc
 * id sự kiện từ tham số route; chưa có id (tạo mới) thì chỉ xét quyền tổ chức.
 */
export function EventRoute({ param = 'id', children, ...rule }: EventPermissionRule & { param?: string; children: ReactNode }) {
  const params = useParams();
  const eventId = params[param];
  if (!eventId) return <EventPermissionGate orgPermission={rule.orgPermission}>{children}</EventPermissionGate>;
  return (
    <EventAccessProvider eventId={eventId}>
      <EventPermissionGate {...rule}>{children}</EventPermissionGate>
    </EventAccessProvider>
  );
}
