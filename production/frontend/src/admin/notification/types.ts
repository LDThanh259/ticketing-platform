/**
 * Shared types for the Notification admin section.
 *
 * Wire format notes (Ticketing.Notification module, ASP.NET Core default JSON):
 * - Enums travel as **numbers** (no JsonStringEnumConverter configured in backend):
 *   NotificationType 0=Order 1=Payment 2=System 3=Promotion 4=Security
 *   NotificationStatus 0=Created 1=Sent 2=Failed 3=Skipped 4=Expired 5=Processing
 *   NotificationPriority 0=Low 1=Normal 2=High
 *   DeviceType 0=Di động 1=Web
 * - Every endpoint wraps the payload in ApiResponse<T> -> { data, success, message }.
 */

/* ----------------------------- Enums / constants ----------------------------- */

export const NOTIFICATION_TYPES = [
  { value: 0, key: 'Order', label: 'Đơn hàng', icon: 'receipt' },
  { value: 1, key: 'Payment', label: 'Thanh toán', icon: 'credit-card' },
  { value: 2, key: 'System', label: 'Hệ thống', icon: 'settings' },
  { value: 3, key: 'Promotion', label: 'Khuyến mãi', icon: 'gift' },
  { value: 4, key: 'Security', label: 'Bảo mật', icon: 'lock' },
] as const;

export const NOTIFICATION_STATUSES = [
  { value: 0, key: 'Created', label: 'Tạo mới' },
  { value: 1, key: 'Sent', label: 'Đã gửi' },
  { value: 2, key: 'Failed', label: 'Thất bại' },
  { value: 3, key: 'Skipped', label: 'Bỏ qua' },
  { value: 4, key: 'Expired', label: 'Hết hạn' },
  { value: 5, key: 'Processing', label: 'Đang xử lý' },
] as const;

export const NOTIFICATION_PRIORITIES = [
  { value: 0, key: 'Low', label: 'Thấp' },
  { value: 1, key: 'Normal', label: 'Bình thường' },
  { value: 2, key: 'High', label: 'Cao' },
] as const;

export const DEVICE_TYPES = [
  { value: 0, key: 'Mobile', label: 'Di động' },
  { value: 1, key: 'Web', label: 'Web' },
] as const;

export function notificationTypeInfo(value: number | string | undefined | null) {
  const num = toNumber(value);
  return (
    NOTIFICATION_TYPES.find((t) => t.value === num) ?? {
      value: -1,
      key: String(value ?? ''),
      label: String(value ?? 'Không xác định'),
      icon: 'bell',
    }
  );
}

export function notificationStatusInfo(value: number | string | undefined | null) {
  const num = toNumber(value);
  return (
    NOTIFICATION_STATUSES.find((s) => s.value === num) ?? {
      value: -1,
      key: String(value ?? ''),
      label: String(value ?? 'Không xác định'),
    }
  );
}

export function priorityLabel(value: number | string | undefined | null): string {
  const num = toNumber(value);
  return (
    NOTIFICATION_PRIORITIES.find((p) => p.value === num)?.label ?? String(value ?? 'Bình thường')
  );
}

export function deviceTypeLabel(value: number | string | undefined | null): string {
  const num = toNumber(value);
  return DEVICE_TYPES.find((d) => d.value === num)?.label ?? String(value ?? '');
}

function toNumber(value: number | string | undefined | null): number {
  if (typeof value === 'number') return value;
  if (typeof value === 'string') {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : -1;
  }
  return -1;
}

/* ------------------------------- DTO shapes ------------------------------- */

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

export interface NotificationQueryItem {
  id: string;
  title?: string;
  content?: string;
  imageUrl?: string;
  type: number | string;
  status: number | string;
  isRead: boolean;
  actionCode?: string;
  /** Event sở hữu thông báo (null với thông báo hệ thống/identity). */
  eventId?: string | null;
  /** Người nhận của thông báo — ở phạm vi quản trị đây là người dùng được gửi tới. */
  recipientUserId?: string;
  recipientEmail?: string | null;
  recipientName?: string | null;
  createdAt: string;
}

/** Phạm vi dữ liệu backend trả cho màn hình quản trị (theo quyền của người gọi). */
export type NotificationAdminScope = 'personal' | 'organization' | 'system';

export function notificationScopeLabel(scope: string | undefined): string {
  switch (scope) {
    case 'system':
      return 'Toàn hệ thống';
    case 'organization':
      return 'Sự kiện của tổ chức';
    default:
      return 'Tài khoản hiện tại';
  }
}

export interface NotificationStats {
  totalNotifications: number;
  unreadCount: number;
  sentCount: number;
  failedCount: number;
  /** Phạm vi backend áp dụng cho các số này — cùng phạm vi với danh sách. */
  scope?: NotificationAdminScope | string;
  byType: Record<string, number>;
  byStatus: Record<string, number>;
}

export interface NotificationContentDto {
  pushTitle?: string;
  pushContent?: string;
  pushImageUrl?: string;
  emailSubject?: string;
  emailBody?: string;
  emailImageUrl?: string;
  smsContent?: string;
}

export interface NotificationResponse {
  id: string;
  content: NotificationContentDto;
  type: number | string;
  status: number | string;
  priority: number | string;
  isRead: boolean;
  readAt?: string;
  createdAt: string;
  data: Record<string, unknown>;
  actionCode?: string;
  payload?: Record<string, unknown>;
  attachments: unknown[];
}

export interface NotificationPreview {
  pushTitle?: string;
  pushContent?: string;
  emailSubject?: string;
  emailBody?: string;
  smsContent?: string;
}

export interface TemplateDto {
  id: string;
  code: string;
  name: string;
  currentVersion: number;
  isActive: boolean;
  isPushEnabled: boolean;
  isEmailEnabled: boolean;
  isSmsEnabled: boolean;
}

export interface TemplateVersionDto {
  id: string;
  templateId: string;
  version: number;
  pushTitle?: string;
  pushContent?: string;
  pushImageUrl?: string;
  emailSubject?: string;
  emailHtmlContent?: string;
  emailInlineImageUrl?: string;
  smsTextContent?: string;
  variables?: string[];
  language?: string;
}

export interface TemplateDetailDto extends TemplateDto {
  versions: TemplateVersionDto[];
}

export interface NotificationPreference {
  notificationType: number | string;
  enableApp: boolean;
  enableWeb: boolean;
  enableEmail: boolean;
}

export interface DeviceTokenDto {
  id: string;
  tokenHint: string;
  deviceType: number | string;
  platform: string;
  appVersion: string;
  lastUsedAt: string;
}

/* ------------------------- Scoped notification config ------------------------- */

/**
 * Phạm vi cấu hình. Khớp enum `NotificationTemplateScope` của backend
 * (Notification.Domain.Entities):
 * 0 = System, 1 = EventDefault, 2 = EventSpecific.
 */
export const NOTIFICATION_CONFIG_SCOPES = [
  { value: 0, key: 'System', label: 'Hệ thống' },
  { value: 1, key: 'EventDefault', label: 'Mặc định sự kiện' },
  { value: 2, key: 'EventSpecific', label: 'Riêng sự kiện' },
] as const;

export type NotificationConfigScope = 0 | 1 | 2;

export function scopeLabel(value: number): string {
  return NOTIFICATION_CONFIG_SCOPES.find((s) => s.value === value)?.label ?? '—';
}

/** Nguồn cấu hình đang có hiệu lực (lowercase từ backend). */
export const EFFECTIVE_SOURCE_LABELS: Record<string, string> = {
  eventspecific: 'Riêng sự kiện',
  eventdefault: 'Mặc định hệ thống',
  system: 'Mặc định hệ thống',
};

export function effectiveSourceLabel(source: string | null | undefined): string {
  if (!source) return 'Chưa có cấu hình';
  return EFFECTIVE_SOURCE_LABELS[source.toLowerCase()] ?? source;
}

export interface NotificationKeyDto {
  key: string;
  displayName: string;
  /** 0 = System, 1 = Event (khớp NotificationKeyGroup của backend). */
  group: number;
  variables: string[];
}

export interface NotificationKeyGroupDto {
  group: 'event' | 'system' | string;
  keys: NotificationKeyDto[];
}

export interface NotificationConfigCapabilities {
  canManageSystem: boolean;
  canManageEventDefaults: boolean;
  canManageEvent: boolean;
}

export interface NotificationScopeConfig {
  enabled: boolean;
  language: string;
  pushEnabled: boolean;
  emailEnabled: boolean;
  smsEnabled: boolean;
  pushTitle?: string;
  pushContent?: string;
  pushImageUrl?: string;
  emailSubject?: string;
  emailHtmlContent?: string;
  emailInlineImageUrl?: string;
  smsTextContent?: string;
  variables: string[];
  version: number;
  updatedAt?: string;
}

export interface NotificationConfigPreview {
  pushTitle?: string;
  pushContent?: string;
  emailSubject?: string;
  emailBody?: string;
  smsContent?: string;
}

export interface NotificationConfig {
  key: string;
  displayName: string;
  group: number;
  scope: number;
  eventId?: string | null;
  canManage: boolean;
  variables: string[];
  /** null = phạm vi này chưa có cấu hình riêng. */
  config: NotificationScopeConfig | null;
  effectiveSource?: string | null;
  inheritedFrom?: string | null;
  effectiveSuppressed: boolean;
  preview?: NotificationConfigPreview | null;
}

export interface NotificationConfigEventDto {
  eventId: string;
  title: string;
}

export interface NotificationConfigKeysResponse {
  groups: NotificationKeyGroupDto[];
  capabilities: NotificationConfigCapabilities;
}

export interface SaveNotificationConfigBody {
  key: string;
  scope: number;
  eventId?: string | null;
  enabled: boolean;
  language: string;
  pushEnabled: boolean;
  emailEnabled: boolean;
  smsEnabled: boolean;
  pushTitle?: string;
  pushContent?: string;
  pushImageUrl?: string;
  emailSubject?: string;
  emailHtmlContent?: string;
  emailInlineImageUrl?: string;
  smsTextContent?: string;
}

export interface PreviewNotificationConfigBody {
  key: string;
  scope: number;
  eventId?: string | null;
  data?: Record<string, string>;
}

/* ------------------------------- Body builders ------------------------------- */

export interface ComposeNotificationBody {
  templateCode: string;
  data: Record<string, unknown>;
  type: number;
  priority: number;
  actionCode?: string;
  payload?: Record<string, unknown>;
  attachments: unknown[];
}

export interface ScheduleNotificationBody {
  templateCode: string;
  data: Record<string, unknown>;
  type: number;
  scheduledAt: string;
  actionCode?: string;
  payload?: Record<string, unknown>;
  attachments: unknown[];
}

export function buildComposeBody(
  templateCode: string,
  dataJson: string,
  typeValue: number,
  priorityValue: number,
  actionCode: string,
  payloadJson: string
): ComposeNotificationBody {
  return {
    templateCode,
    data: parseJsonObject(dataJson, 'dữ liệu'),
    type: typeValue,
    priority: priorityValue,
    actionCode: actionCode || undefined,
    payload: payloadJson.trim() ? parseJsonObject(payloadJson, 'dữ liệu bổ sung') : undefined,
    attachments: [],
  };
}

export function buildScheduleBody(
  templateCode: string,
  dataJson: string,
  typeValue: number,
  scheduledAt: string,
  actionCode: string,
  payloadJson: string
): ScheduleNotificationBody {
  return {
    templateCode,
    data: parseJsonObject(dataJson, 'dữ liệu'),
    type: typeValue,
    scheduledAt: new Date(scheduledAt).toISOString(),
    actionCode: actionCode || undefined,
    payload: payloadJson.trim() ? parseJsonObject(payloadJson, 'dữ liệu bổ sung') : undefined,
    attachments: [],
  };
}

export function parseJsonObject(json: string, fieldName: string): Record<string, unknown> {
  const trimmed = json.trim();
  if (!trimmed) return {};
  const parsed: unknown = JSON.parse(trimmed);
  if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
    throw new Error(`${fieldName} phải là một JSON object, ví dụ: {"key": "value"}`);
  }
  return parsed as Record<string, unknown>;
}

export function scaffoldDataFromVariables(variables: string[] | undefined): string {
  if (!variables || variables.length === 0) return '{}';
  const obj: Record<string, string> = {};
  for (const v of variables) {
    obj[v] = '';
  }
  return JSON.stringify(obj, null, 2);
}
