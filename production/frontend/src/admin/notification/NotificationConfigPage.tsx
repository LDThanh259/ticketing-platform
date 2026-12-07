import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { organizationHeaders } from '../../shared/organizationContext';
import { ApiError } from '../../shared/apiTypes';
import { useAuth } from '../../shared/auth';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { EmailHtmlEditor, EmailHtmlPreview, EmailHtmlPreviewButton } from './EmailHtmlEditor';
import { DataState, PageHeader } from '../ui';
import {
  effectiveSourceLabel,
  NOTIFICATION_CONFIG_SCOPES,
  type NotificationConfig,
  type NotificationConfigCapabilities,
  type NotificationConfigEventDto,
  type NotificationConfigKeysResponse,
  type NotificationKeyDto,
  type NotificationScopeConfig,
  type SaveNotificationConfigBody,
} from './types';
import './notification-config.css';

/** Mã quyền khớp SeedCatalog của backend. */
const PERMISSION_EVENT_DEFAULTS = 'notification.templates.event-defaults.manage';
const PERMISSION_EVENT = 'notification.templates.event.manage';
const PERMISSION_SYSTEM = 'notification.templates.system.manage';

const SCOPE_SYSTEM = 0;
const SCOPE_EVENT_DEFAULT = 1;
const SCOPE_EVENT_SPECIFIC = 2;

/** Nội dung đang soạn trong form — khởi tạo từ cấu hình đã lưu của phạm vi đang chọn. */
interface Draft {
  enabled: boolean;
  language: string;
  pushEnabled: boolean;
  emailEnabled: boolean;
  smsEnabled: boolean;
  pushTitle: string;
  pushContent: string;
  pushImageUrl: string;
  emailSubject: string;
  emailHtmlContent: string;
  emailInlineImageUrl: string;
  smsTextContent: string;
}

const EMPTY_DRAFT: Draft = {
  enabled: true,
  language: 'vi',
  pushEnabled: true,
  emailEnabled: true,
  smsEnabled: false,
  pushTitle: '',
  pushContent: '',
  pushImageUrl: '',
  emailSubject: '',
  emailHtmlContent: '',
  emailInlineImageUrl: '',
  smsTextContent: '',
};

/**
 * Gọi API cấu hình thông báo — LUÔN kèm `X-Organization-Id`.
 *
 * `apiFetch` chỉ tự gắn header tổ chức cho `/api/v1/session`. Các endpoint này thì không:
 * `AuthorizationDecisionService` từ chối mọi quyền org-scoped khi request không mang org id,
 * nên thiếu header thì ban tổ chức không bao giờ vượt qua được `notification.templates.event.manage`
 * và cả trang cấu hình sẽ 403. Header đã có sẵn trong `options` thì giữ nguyên (ưu tiên rõ ràng).
 */
function configFetch<T>(path: string, options: RequestInit = {}): Promise<T> {
  const headers = new Headers(options.headers);
  for (const [key, value] of Object.entries(organizationHeaders() as Record<string, string>)) {
    if (!headers.has(key)) headers.set(key, value);
  }
  return apiFetch<T>(path, { ...options, headers });
}

function draftFrom(config: NotificationScopeConfig | null): Draft {
  if (!config) return { ...EMPTY_DRAFT };
  return {
    enabled: config.enabled,
    language: config.language || 'vi',
    pushEnabled: config.pushEnabled,
    emailEnabled: config.emailEnabled,
    smsEnabled: config.smsEnabled,
    pushTitle: config.pushTitle ?? '',
    pushContent: config.pushContent ?? '',
    pushImageUrl: config.pushImageUrl ?? '',
    emailSubject: config.emailSubject ?? '',
    emailHtmlContent: config.emailHtmlContent ?? '',
    emailInlineImageUrl: config.emailInlineImageUrl ?? '',
    smsTextContent: config.smsTextContent ?? '',
  };
}

/** Biến `{{X}}` dùng trong nội dung soạn — dùng để cảnh báo biến chưa khai báo. */
function usedVariables(text: string): string[] {
  return [...text.matchAll(/\{\{\s*([A-Za-z0-9_.]+)\s*\}\}/g)].map((m) => m[1]);
}

function hasMalformedToken(text: string): boolean {
  return /\{\{(?!\s*[A-Za-z0-9_.]+\s*\}\})/.test(text);
}

/** Các field nội dung — tất cả đều là chuỗi nên gộp một hàm cập nhật. */
type DraftTextField =
  | 'pushTitle'
  | 'pushContent'
  | 'pushImageUrl'
  | 'emailSubject'
  | 'emailHtmlContent'
  | 'emailInlineImageUrl'
  | 'smsTextContent';

const DRAFT_FIELDS: { field: DraftTextField; label: string }[] = [
  { field: 'pushTitle', label: 'Tiêu đề push' },
  { field: 'pushContent', label: 'Nội dung push' },
  { field: 'pushImageUrl', label: 'Ảnh push (URL)' },
  { field: 'emailSubject', label: 'Tiêu đề email' },
  { field: 'emailHtmlContent', label: 'Nội dung email (HTML)' },
  { field: 'emailInlineImageUrl', label: 'Ảnh nhúng email (URL)' },
  { field: 'smsTextContent', label: 'Nội dung SMS' },
];

type Channel = 'push' | 'email' | 'sms';
const CHANNELS = [
  { value: 'push', label: 'Push' },
  { value: 'email', label: 'Email' },
  { value: 'sms', label: 'SMS' },
] as const;
const CHANNEL_FIELDS: Record<Channel, DraftTextField[]> = {
  push: ['pushTitle', 'pushContent', 'pushImageUrl'],
  email: ['emailSubject', 'emailHtmlContent', 'emailInlineImageUrl'],
  sms: ['smsTextContent'],
};
function channelOf(field: DraftTextField): Channel {
  return field.startsWith('push') ? 'push' : field.startsWith('email') ? 'email' : 'sms';
}
function sampleValue(key: string): string {
  const samples: Record<string, string> = {
    EventName: 'Đêm nhạc mùa hè',
    BookingCode: 'BK-MINHHOA',
    OrderCode: 'DH-MINHHOA',
    Quantity: '2',
    TotalAmount: '1.200.000',
    Currency: 'VND',
    Username: 'Nguyễn An',
  };
  return samples[key] ?? `Minh họa ${key}`;
}
function ConfigTabs({
  id,
  label,
  value,
  items,
  onChange,
  className = '',
}: {
  id: string;
  label: string;
  value: string;
  items: readonly { value: string; label: string }[];
  onChange: (value: string) => void;
  className?: string;
}) {
  const navigate = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    let next: number;
    if (event.key === 'ArrowRight') next = (index + 1) % items.length;
    else if (event.key === 'ArrowLeft') next = (index - 1 + items.length) % items.length;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = items.length - 1;
    else return;
    event.preventDefault();
    onChange(items[next].value);
    document.getElementById(`${id}-${items[next].value}-tab`)?.focus();
  };
  return (
    <div className={`ntfc-tabs ${className}`} role="tablist" aria-label={label}>
      {items.map((item, index) => (
        <button
          type="button"
          key={item.value}
          role="tab"
          id={`${id}-${item.value}-tab`}
          aria-controls={`${id}-${item.value}-panel`}
          aria-selected={value === item.value}
          tabIndex={value === item.value ? 0 : -1}
          onKeyDown={(event) => navigate(event, index)}
          onClick={() => onChange(item.value)}
        >
          {item.label}
        </button>
      ))}
    </div>
  );
}

export function NotificationConfigPage() {
  const confirm = useConfirm();
  const { hasPermission } = useAuth();

  const [keys, setKeys] = useState<NotificationKeyDto[]>([]);
  const [capabilities, setCapabilities] = useState<NotificationConfigCapabilities | null>(null);
  const [events, setEvents] = useState<NotificationConfigEventDto[]>([]);
  const [scope, setScope] = useState<number>(SCOPE_SYSTEM);
  const [eventId, setEventId] = useState<string>('');
  const [selectedKey, setSelectedKey] = useState<string>('');
  const selectedKeyRef = useRef(selectedKey);
  /** Từ khoá lọc danh sách key bên trái — N key thì N hàng là quá dài để cuộn tay. */
  const [keyQuery, setKeyQuery] = useState('');
  const [channel, setChannel] = useState<Channel>('push');
  const [view, setView] = useState<'editor' | 'preview'>('editor');
  const insertionRef = useRef<{ field: DraftTextField; start: number; end: number } | null>(null);
  const savingRef = useRef(false);

  useEffect(() => {
    selectedKeyRef.current = selectedKey;
  }, [selectedKey]);

  const [config, setConfig] = useState<NotificationConfig | null>(null);
  const [draft, setDraft] = useState<Draft>(EMPTY_DRAFT);
  const [dirty, setDirty] = useState(false);

  const [loading, setLoading] = useState(true);
  const [catalogAttempt, setCatalogAttempt] = useState(0);
  const [configLoading, setConfigLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [saving, setSaving] = useState(false);

  // Lưu draft đang soạn để "huỷ" khôi phục đúng trạng thái trước khi sửa.
  const savedDraftRef = useRef<Draft>(EMPTY_DRAFT);

  // Quyền ghi của NGƯỜI GỌI trên một phạm vi, đọc từ `capabilities` mà backend trả kèm
  // danh sách key. Dùng chung cho cả `canManageScope` lẫn bộ lọc phạm vi — tách riêng hai
  // chỗ dễ lệch nhau và sinh ra nút bấm được rồi mới 403/400.
  function capabilityFor(caps: NotificationConfigCapabilities | null, value: number): boolean {
    if (value === SCOPE_SYSTEM) return caps?.canManageSystem ?? false;
    if (value === SCOPE_EVENT_DEFAULT) return caps?.canManageEventDefaults ?? false;
    return caps?.canManageEvent ?? false;
  }

  // Phạm vi hợp lệ cho một key = NHÓM của key ∩ QUYỀN của người gọi.
  // Key hệ thống chỉ cấu hình ở phạm vi System, key sự kiện chỉ ở EventDefault/EventSpecific —
  // backend NormalizeScope từ chối lệch (400), nên hiện nút sẽ lỗi là hiện ra đúng thứ
  // không dùng được.
  const allowedScopes = useMemo<readonly number[]>(
    () =>
      keys.find((k) => k.key === selectedKey)?.group === 0
        ? [SCOPE_SYSTEM]
        : [SCOPE_EVENT_DEFAULT, SCOPE_EVENT_SPECIFIC],
    [keys, selectedKey]
  );

  // Bộ lọc phạm vi dùng `capabilities` theo TỪNG phạm vi — không dùng `config.canManage`:
  // đó là câu trả lời cho phạm vi đang tải, không phải cho phạm vi X. Lấy nhầm sẽ khiến
  // người dùng không thấy phạm vi mà mình đang có quyền.
  const availableScopes = NOTIFICATION_CONFIG_SCOPES.filter(
    (s) => allowedScopes.includes(s.value) && capabilityFor(capabilities, s.value)
  );

  // Phạm vi riêng sự kiện bắt buộc có event. Chưa chọn được event (tổ chức chưa có
  // sự kiện nào) thì không có gì để ghi — backend sẽ từ chối `eventId` rỗng. Khoá form
  // ngay từ đầu thay vì để người dùng soạn xong mới nhận 400.
  const needsEvent = scope === SCOPE_EVENT_SPECIFIC;
  const eventSelected = !needsEvent || Boolean(eventId);

  // Quyền ghi cho phạm vi đang chọn. Ba điều kiện phải đồng thời đúng:
  //   1) phạm vi này được phép với nhóm của key, 2) người gọi có quyền trên phạm vi đó,
  //   3) khi đã có cấu hình từ server thì tin `canManage` của chính response đó — backend
  //      đã tính cả event scope, đây mới là câu trả lời chính thức cho bản ghi này.
  const canManageScope = useMemo(
    () =>
      eventSelected &&
      availableScopes.some((s) => s.value === scope) &&
      (config ? config.canManage : capabilityFor(capabilities, scope)),
    [scope, capabilities, config, availableScopes, eventSelected]
  );

  // ------------------------------------------------------------------
  // Load danh mục key + quyền
  // ------------------------------------------------------------------
  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);

    configFetch<NotificationConfigKeysResponse>('/api/notification-config/keys')
      .then(async (data) => {
        if (cancelled) return;
        // Chỉ hiện key thuộc phạm vi người gọi có quyền. Backend cũng lọc cùng quy tắc;
        // giữ kiểm tra phía UI để không lộ key nếu response từ proxy/cache bị cũ.
        const flat = data.groups
          .filter((group) =>
            group.group === 'system'
              ? data.capabilities.canManageSystem
              : data.capabilities.canManageEventDefaults || data.capabilities.canManageEvent
          )
          .flatMap((group) => group.keys);
        setKeys(flat);
        setCapabilities(data.capabilities);

        if (data.capabilities.canManageEvent) {
          const orgEvents = await configFetch<NotificationConfigEventDto[]>(
            '/api/notification-config/events'
          );
          if (cancelled) return;
          setEvents(orgEvents);
          setEventId((current) => current || orgEvents[0]?.eventId || '');
        }

        const first = flat[0];
        setSelectedKey((current) => current || (first?.key ?? ''));

        // Chọn key VÀ phạm vi hợp lệ của key đó trong cùng một lần cập nhật. Nếu để
        // scope ban đầu lọt qua một nhịp rồi mới nhảy sang phạm vi đúng, `loadConfig`
        // chạy hai lần và lần thứ hai xoá mất thay đổi người dùng vừa gõ.
        if (!selectedKeyRef.current && first) {
          setScope(
            first.group === 0
              ? SCOPE_SYSTEM
              : data.capabilities.canManageEventDefaults
                ? SCOPE_EVENT_DEFAULT
                : SCOPE_EVENT_SPECIFIC
          );
        }
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setError(err instanceof Error ? err.message : 'Không tải được danh sách thông báo.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [catalogAttempt]);

  // ------------------------------------------------------------------
  // Load cấu hình của key đang chọn trong phạm vi đang chọn
  // ------------------------------------------------------------------
  // Số thứ tự của lần tải gần nhất. Mỗi lần gọi loadConfig đều tăng, và mọi phản hồi
  // đến muộn hơn số hiện tại đều bị bỏ — nếu không, yêu cầu của key cũ có thể quay lại
  // sau yêu cầu mới hơn và ghi đè config/draft của key đang chọn.
  const loadSeqRef = useRef(0);

  const loadConfig = useCallback(async () => {
    // Tăng ở đầu, TRƯỚC mọi return sớm: nếu lựa chọn mới không tải được gì
    // (chưa chọn event) thì yêu cầu đang bay cũng phải bị vô hiệu hoá.
    const seq = ++loadSeqRef.current;
    if (!selectedKey) return;
    // Phạm vi chưa hợp lệ với nhóm của key: đừng gọi. Effect sẽ nhảy sang phạm vi hợp
    // lệ ngay sau, và gọi thừa ở đây vừa là request chắc chắn bị backend từ chối (400)
    // vừa khiến người dùng thấy biểu mẫu nhấp nháy tải lại hai lần khi chuyển key.
    if (!allowedScopes.includes(scope)) return;
    if (scope === SCOPE_EVENT_SPECIFIC && !eventId) return;

    setConfigLoading(true);
    setConfig(null);
    setDraft({ ...EMPTY_DRAFT });
    savedDraftRef.current = { ...EMPTY_DRAFT };
    setDirty(false);
    setError(null);
    setSaved(false);
    setSaveError(null);

    const params = new URLSearchParams({
      key: selectedKey,
      scope: String(scope),
    });
    if (scope === SCOPE_EVENT_SPECIFIC && eventId) params.set('eventId', eventId);

    try {
      const data = await configFetch<NotificationConfig>(
        `/api/notification-config/config?${params}`
      );
      if (seq !== loadSeqRef.current) return;
      const next = draftFrom(data.config);
      setConfig(data);
      setDraft(next);
      savedDraftRef.current = next;
      setDirty(false);
    } catch (err: unknown) {
      if (seq !== loadSeqRef.current) return;
      setConfig(null);
      setError(messageOf(err, 'Không tải được cấu hình thông báo.'));
    } finally {
      if (seq === loadSeqRef.current) setConfigLoading(false);
    }
  }, [selectedKey, scope, eventId, allowedScopes]);

  useEffect(() => {
    void loadConfig();
  }, [loadConfig]);

  // ------------------------------------------------------------------
  // Cảnh báo rời trang khi còn thay đổi chưa lưu
  // ------------------------------------------------------------------
  useEffect(() => {
    if (!dirty) return;
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [dirty]);

  // ------------------------------------------------------------------
  // Validate phía client — backend vẫn validate lại, đây chỉ để báo sớm.
  // Lỗi gắn theo FIELD (không phải chuỗi rời) để mỗi ô nhập hiện lỗi ngay tại chỗ
  // qua aria-describedby, còn bảng tổng ở trên chỉ là bản tóm tắt có liên kết tới ô.
  // ------------------------------------------------------------------
  const fieldIssues = useMemo(() => {
    const allowed = new Set(config?.variables ?? []);
    const issues = new Map<DraftTextField, string>();

    for (const { field, label } of DRAFT_FIELDS) {
      const value = draft[field];
      if (!value) continue;
      if (hasMalformedToken(value)) {
        issues.set(field, `${label}: cú pháp {{...}} không hợp lệ.`);
        continue;
      }
      const unknown = [...new Set(usedVariables(value))].filter((v) => !allowed.has(v));
      if (unknown.length > 0) {
        issues.set(field, `${label}: biến chưa khai báo — ${unknown.join(', ')}.`);
      }
    }

    return issues;
  }, [draft, config]);

  const validationIssues = useMemo(() => [...fieldIssues.values()], [fieldIssues]);

  const updateText = (field: DraftTextField, value: string) => {
    setDraft((current) => ({ ...current, [field]: value }));
    setDirty(true);
    setSaved(false);
  };

  const updateFlag = (
    field: 'enabled' | 'pushEnabled' | 'emailEnabled' | 'smsEnabled',
    value: boolean
  ) => {
    setDraft((current) => ({ ...current, [field]: value }));
    setDirty(true);
    setSaved(false);
  };

  const updateLanguage = (value: string) => {
    setDraft((current) => ({ ...current, language: value }));
    setDirty(true);
    setSaved(false);
  };

  // ------------------------------------------------------------------
  // Đổi lựa chọn khi còn bản nháp chưa lưu
  // ------------------------------------------------------------------
  // Chỉ chặn được các lần đổi key/phạm vi/sự kiện TRONG trang này: điều hướng sang
  // mục khác do sidebar đảm nhiệm nên không đi qua đây (beforeunload chỉ bắt được
  // tải lại/đóng tab). Vì vậy banner "có thay đổi chưa lưu" luôn hiện trong lúc
  // dirty, và copy dưới đây nói đúng những gì thực sự được chặn.
  const confirmLeaveDraft = async (): Promise<boolean> =>
    !dirty ||
    (await confirm({
      title: 'Bỏ bản nháp chưa lưu?',
      description:
        'Đổi thông báo, phạm vi hoặc sự kiện sẽ làm mất các thay đổi hiện tại. Bạn có muốn tiếp tục?',
      confirmLabel: 'Bỏ thay đổi',
      cancelLabel: 'Tiếp tục chỉnh sửa',
      tone: 'danger',
    }));

  const selectKey = async (key: string) => {
    if (savingRef.current || key === selectedKey) return;
    if (!(await confirmLeaveDraft())) return;
    setSelectedKey(key);
  };

  const selectScope = async (value: number) => {
    if (savingRef.current || value === scope) return;
    if (!(await confirmLeaveDraft())) return;
    setScope(value);
  };

  const selectEvent = async (value: string) => {
    if (savingRef.current || value === eventId) return;
    if (!(await confirmLeaveDraft())) return;
    setEventId(value);
  };

  // ------------------------------------------------------------------
  // Lưu / huỷ
  // ------------------------------------------------------------------
  const handleSave = async () => {
    if (
      !selectedKey ||
      !config ||
      !canManageScope ||
      savingRef.current ||
      configLoading ||
      validationIssues.length > 0
    )
      return;
    // Chặn ở đây nữa chứ không chỉ khoá nút: đường gọi khác (Enter, autofill) cũng
    // không được gửi `eventId` rỗng lên backend.
    if (scope === SCOPE_EVENT_SPECIFIC && !eventId) return;

    savingRef.current = true;
    const saveLoadSeq = loadSeqRef.current;
    setSaving(true);
    setSaveError(null);
    setSaved(false);

    const body: SaveNotificationConfigBody = {
      key: selectedKey,
      scope,
      eventId: scope === SCOPE_EVENT_SPECIFIC ? eventId : null,
      enabled: draft.enabled,
      language: draft.language,
      pushEnabled: draft.pushEnabled,
      emailEnabled: draft.emailEnabled,
      smsEnabled: draft.smsEnabled,
      pushTitle: draft.pushTitle,
      pushContent: draft.pushContent,
      pushImageUrl: draft.pushImageUrl,
      emailSubject: draft.emailSubject,
      emailHtmlContent: draft.emailHtmlContent,
      emailInlineImageUrl: draft.emailInlineImageUrl,
      smsTextContent: draft.smsTextContent,
    };

    try {
      const data = await configFetch<NotificationConfig>('/api/notification-config/config', {
        method: 'PUT',
        body: JSON.stringify(body),
      });
      if (saveLoadSeq !== loadSeqRef.current) return;
      const next = draftFrom(data.config);
      setConfig(data);
      setDraft(next);
      savedDraftRef.current = next;
      setDirty(false);
      setSaved(true);
    } catch (err: unknown) {
      if (saveLoadSeq !== loadSeqRef.current) return;
      setSaveError(messageOf(err, 'Không lưu được cấu hình.'));
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const handleDiscard = () => {
    setDraft(savedDraftRef.current);
    setDirty(false);
    setSaveError(null);
    setSaved(false);
  };

  // ------------------------------------------------------------------
  // Render
  // ------------------------------------------------------------------
  // Lọc theo TÊN hoặc MÃ: người dùng nhớ "booking" chứ không nhớ key đầy đủ.
  const keyTerm = keyQuery.trim().toLocaleLowerCase('vi-VN');
  const matchesKey = (k: NotificationKeyDto) =>
    !keyTerm ||
    k.displayName.toLocaleLowerCase('vi-VN').includes(keyTerm) ||
    k.key.toLocaleLowerCase('vi-VN').includes(keyTerm);

  const eventKeys = keys.filter((k) => k.group === 1 && matchesKey(k));
  const systemKeys = keys.filter((k) => k.group === 0 && matchesKey(k));

  // Chuyển sang key thuộc nhóm khác thì phạm vi đang chọn có thể không còn hợp lệ —
  // nhảy về phạm vi hợp lệ đầu tiên thay vì để người dùng bấm Lưu rồi nhận 400.
  useEffect(() => {
    if (allowedScopes.length > 0 && !allowedScopes.includes(scope)) {
      setScope(allowedScopes[0]);
    }
  }, [allowedScopes, scope]);

  const metadataVariables =
    config?.variables ?? keys.find((key) => key.key === selectedKey)?.variables ?? [];
  const previewValues = Object.fromEntries(metadataVariables.map((key) => [key, sampleValue(key)]));
  const renderDraftText = (text: string) =>
    text.replace(
      /\{\{\s*([A-Za-z0-9_.]+)\s*\}\}/g,
      (token, key: string) => previewValues[key] ?? token
    );

  const selectChannel = (next: string) => {
    setChannel(next as Channel);
    insertionRef.current = null;
  };

  const rememberSelection = (target: EventTarget) => {
    if (!(target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement)) return;
    const field = target.id.replace('ntfc-', '') as DraftTextField;
    if (!DRAFT_FIELDS.some((item) => item.field === field)) return;
    insertionRef.current = {
      field,
      start: target.selectionStart ?? target.value.length,
      end: target.selectionEnd ?? target.value.length,
    };
  };

  const insertVariable = (key: string) => {
    if (!canManageScope || saving || configLoading) return;
    const selection = insertionRef.current;
    const field =
      selection && channelOf(selection.field) === channel
        ? selection.field
        : CHANNEL_FIELDS[channel][0];
    const current = draft[field];
    const start = selection?.field === field ? selection.start : current.length;
    const end = selection?.field === field ? selection.end : current.length;
    const token = `{{${key}}}`;
    updateText(field, current.slice(0, start) + token + current.slice(end));
    insertionRef.current = { field, start: start + token.length, end: start + token.length };
    requestAnimationFrame(() => {
      const target = document.getElementById(`ntfc-${field}`);
      if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement) {
        target.focus();
        target.setSelectionRange(start + token.length, start + token.length);
      }
    });
  };

  if (loading) {
    return (
      <section className="t-stack ntfc-page">
        <PageHeader
          title="Cấu hình nội dung"
          description="Quản lý phạm vi, kênh gửi và mẫu nội dung thông báo."
        />
        <DataState tone="loading" title="Đang tải danh sách thông báo…" />
      </section>
    );
  }

  return (
    <section className="t-stack ntfc-page" aria-labelledby="ntf-config-title">
      <PageHeader
        eyebrow="Thông báo / Cấu hình nội dung"
        title={<span id="ntf-config-title">Cấu hình nội dung</span>}
        description="Quản lý phạm vi, kênh gửi và mẫu nội dung thông báo."
      />
      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
          <button
            type="button"
            className="btn btn-secondary"
            onClick={() => {
              if (!selectedKey) setCatalogAttempt((attempt) => attempt + 1);
              else void loadConfig();
            }}
          >
            Thử lại
          </button>
        </div>
      )}
      {!hasPermission(PERMISSION_SYSTEM) &&
        !hasPermission(PERMISSION_EVENT_DEFAULTS) &&
        !hasPermission(PERMISSION_EVENT) && (
          <div className="ntfc-readonly" role="status">
            Bạn chưa được cấp quyền cấu hình thông báo nào.
          </div>
        )}

      <div className="ntfc-selection">
        <div className="form-group">
          <label className="form-label" htmlFor="ntfc-key-select">
            Loại thông báo
          </label>
          <select
            id="ntfc-key-select"
            className="form-select"
            value={selectedKey}
            disabled={saving || keys.length === 0}
            onChange={(event) => void selectKey(event.target.value)}
          >
            {keys.length === 0 && <option value="">Chưa có loại thông báo</option>}
            {[
              { group: 1, label: 'Thông báo sự kiện' },
              { group: 0, label: 'Thông báo hệ thống' },
            ].map(({ group, label }) => (
              <optgroup key={group} label={label}>
                {keys
                  .filter((key) => key.group === group)
                  .map((key) => (
                    <option key={key.key} value={key.key}>
                      {key.displayName} · {key.key}
                    </option>
                  ))}
              </optgroup>
            ))}
          </select>
        </div>
        <fieldset className="ntfc-scopes">
          <legend className="form-label">Phạm vi cấu hình</legend>
          <div className="t-seg" role="group" aria-label="Phạm vi cấu hình">
            {availableScopes.map((item) => (
              <button
                key={item.value}
                type="button"
                disabled={saving}
                aria-pressed={scope === item.value}
                onClick={() => void selectScope(item.value)}
              >
                {item.label}
              </button>
            ))}
          </div>
          {availableScopes.length === 0 && (
            <p className="ntfc-readonly">Bạn không có quyền cấu hình thông báo này.</p>
          )}
        </fieldset>
        {needsEvent && events.length > 0 && (
          <div className="form-group">
            <label className="form-label" htmlFor="ntfc-event-select">
              Sự kiện
            </label>
            <select
              id="ntfc-event-select"
              className="form-select"
              value={eventId}
              disabled={saving}
              onChange={(event) => void selectEvent(event.target.value)}
            >
              {events.map((event) => (
                <option key={event.eventId} value={event.eventId}>
                  {event.title}
                </option>
              ))}
            </select>
          </div>
        )}
      </div>

      <details className="ntfc-key-browser">
        <summary>Tìm trong danh sách thông báo</summary>
        <div className="ntfc-key-filter">
          <label className="form-label" htmlFor="ntfc-key-search">
            Tìm thông báo
          </label>
          <input
            id="ntfc-key-search"
            className="form-input"
            type="search"
            value={keyQuery}
            onChange={(event) => setKeyQuery(event.target.value)}
            placeholder="Nhập tên hoặc mã thông báo…"
            autoComplete="off"
          />
        </div>
        <div className="ntfc-key-scroll">
          <KeyGroup
            title="Thông báo sự kiện"
            items={eventKeys}
            selectedKey={selectedKey}
            onSelect={selectKey}
            disabled={saving}
          />
          <KeyGroup
            title="Thông báo hệ thống"
            items={systemKeys}
            selectedKey={selectedKey}
            onSelect={selectKey}
            disabled={saving}
          />
          {keyTerm && eventKeys.length === 0 && systemKeys.length === 0 && (
            <p className="ntfc-key-empty" role="status">
              Không có thông báo nào khớp “{keyQuery.trim()}”.
            </p>
          )}
        </div>
      </details>

      <SourceBadge
        source={config?.effectiveSource}
        inherited={config?.config === null}
        suppressed={config?.effectiveSuppressed ?? false}
      />
      {needsEvent && !eventSelected && (
        <div className="ntfc-readonly" role="status">
          Chưa chọn được sự kiện nào để cấu hình. Phạm vi riêng sự kiện cần một sự kiện cụ thể.
        </div>
      )}
      {!canManageScope && (
        <div className="ntfc-readonly" role="status">
          Bạn chỉ có quyền xem cấu hình của phạm vi này.
        </div>
      )}
      {dirty && (
        <div className="ui-warning-banner" role="status">
          Có thay đổi chưa lưu. Tải lại trang hoặc rời màn hình bây giờ sẽ mất các thay đổi này.
        </div>
      )}
      {configLoading ? (
        <DataState tone="loading" title="Đang tải cấu hình…" />
      ) : (
        <>
          {config?.config === null && config?.inheritedFrom && (
            <div className="ntfc-inherit" role="status">
              Sự kiện chưa có cấu hình riêng cho thông báo này — đang kế thừa{' '}
              <strong>{effectiveSourceLabel(config.inheritedFrom)}</strong>.
            </div>
          )}
          {config?.effectiveSuppressed && (
            <div className="ui-error-banner" role="alert">
              Thông báo này đang tắt ở phạm vi đã chọn: hệ thống không gửi và không dùng template
              mặc định.
            </div>
          )}
          {validationIssues.length > 0 && (
            <div className="ui-error-banner" role="alert" tabIndex={-1} id="ntfc-issues">
              <ul className="ntfc-issues">
                {DRAFT_FIELDS.filter(({ field }) => fieldIssues.has(field)).map(({ field }) => (
                  <li key={field}>
                    <a
                      href={`#ntfc-${field}`}
                      onClick={(event) => {
                        event.preventDefault();
                        setView('editor');
                        selectChannel(channelOf(field));
                        requestAnimationFrame(() =>
                          document.getElementById(`ntfc-${field}`)?.focus()
                        );
                      }}
                    >
                      {fieldIssues.get(field)}
                    </a>
                  </li>
                ))}
              </ul>
            </div>
          )}
          <ConfigTabs
            id="ntfc-view"
            className="ntfc-view-tabs"
            label="Chế độ nội dung"
            value={view}
            items={[
              { value: 'editor', label: 'Soạn thảo' },
              { value: 'preview', label: 'Xem trước' },
            ]}
            onChange={(next) => setView(next as 'editor' | 'preview')}
          />
          <div className="ntfc-workbench" data-view={view}>
            <div
              className="ntfc-editor-pane t-panel"
              id="ntfc-view-editor-panel"
              role="tabpanel"
              aria-labelledby="ntfc-view-editor-tab"
            >
              <ConfigTabs
                id="ntfc-channel"
                label="Nội dung theo kênh"
                value={channel}
                items={CHANNELS}
                onChange={selectChannel}
              />
              <fieldset
                className="ntfc-form"
                disabled={!canManageScope || saving || !config}
                onFocus={(event) => rememberSelection(event.target)}
                onSelect={(event) => rememberSelection(event.target)}
              >
                <legend className="t-sr">Cấu hình gửi</legend>
                <label className="ntfc-check">
                  <input
                    type="checkbox"
                    checked={draft.enabled}
                    onChange={(event) => updateFlag('enabled', event.target.checked)}
                  />
                  <span>
                    Gửi thông báo này
                    <span className="form-hint">
                      Tắt ở phạm vi riêng sự kiện sẽ chặn gửi và không dùng mẫu mặc định.
                    </span>
                  </span>
                </label>
                <div className="form-group">
                  <label className="form-label" htmlFor="ntfc-language">
                    Ngôn ngữ
                  </label>
                  <select
                    id="ntfc-language"
                    className="form-select"
                    value={draft.language}
                    onChange={(event) => updateLanguage(event.target.value)}
                  >
                    {!['vi', 'en'].includes(draft.language) && (
                      <option value={draft.language}>{draft.language}</option>
                    )}
                    <option value="vi">Tiếng Việt</option>
                    <option value="en">English</option>
                  </select>
                </div>
                <fieldset className="ntfc-channels">
                  <legend className="form-label">Kênh gửi</legend>
                  {CHANNELS.map((item) => (
                    <label className="ntfc-check" key={item.value}>
                      <input
                        type="checkbox"
                        checked={draft[`${item.value}Enabled`]}
                        onChange={(event) =>
                          updateFlag(`${item.value}Enabled`, event.target.checked)
                        }
                      />
                      <span>{item.label}</span>
                    </label>
                  ))}
                </fieldset>
                <div className="ntfc-variable-toolbar">
                  <span className="form-label">Chèn biến</span>
                  <span className="form-hint">
                    {metadataVariables.length} biến có sẵn · Chèn tại vị trí con trỏ.
                  </span>
                  <div className="ntfc-vars">
                    {metadataVariables.length === 0 ? (
                      <span className="form-hint">Thông báo này không dùng biến.</span>
                    ) : (
                      metadataVariables.map((key) => (
                        <button
                          type="button"
                          key={key}
                          className="ntfc-var"
                          onClick={() => insertVariable(key)}
                        >{`{{${key}}}`}</button>
                      ))
                    )}
                  </div>
                </div>
                {CHANNELS.map((item) => (
                  <div
                    key={item.value}
                    id={`ntfc-channel-${item.value}-panel`}
                    role="tabpanel"
                    aria-labelledby={`ntfc-channel-${item.value}-tab`}
                    hidden={channel !== item.value}
                    className="ntfc-channel-panel"
                  >
                    {DRAFT_FIELDS.filter(({ field }) => channelOf(field) === item.value).map(
                      ({ field, label }) => {
                        const issue = fieldIssues.get(field);
                        return (
                          <div key={field} className="form-group">
                            {field === 'emailHtmlContent' ? (
                              <EmailHtmlEditor
                                id={`ntfc-${field}`}
                                label={label}
                                value={draft[field]}
                                onChange={(value) => updateText(field, value)}
                                errorId={issue ? `ntfc-${field}-error` : undefined}
                                invalid={Boolean(issue)}
                              />
                            ) : (
                              <>
                                <label className="form-label" htmlFor={`ntfc-${field}`}>
                                  {label}
                                </label>
                                {field === 'pushContent' || field === 'smsTextContent' ? (
                                  <textarea
                                    id={`ntfc-${field}`}
                                    className={issue ? 'form-input ntfc-invalid' : 'form-input'}
                                    rows={5}
                                    value={draft[field]}
                                    aria-invalid={issue ? true : undefined}
                                    aria-describedby={issue ? `ntfc-${field}-error` : undefined}
                                    onChange={(event) => updateText(field, event.target.value)}
                                  />
                                ) : (
                                  <input
                                    id={`ntfc-${field}`}
                                    className={issue ? 'form-input ntfc-invalid' : 'form-input'}
                                    value={draft[field]}
                                    aria-invalid={issue ? true : undefined}
                                    aria-describedby={issue ? `ntfc-${field}-error` : undefined}
                                    onChange={(event) => updateText(field, event.target.value)}
                                  />
                                )}
                              </>
                            )}
                            {issue && (
                              <span id={`ntfc-${field}-error`} className="ntfc-field-error">
                                {issue}
                              </span>
                            )}
                          </div>
                        );
                      }
                    )}
                  </div>
                ))}
              </fieldset>
              <div className="ntfc-actions t-panel-actions">
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={handleDiscard}
                  disabled={!dirty || saving}
                >
                  Huỷ
                </button>
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={() => void handleSave()}
                  disabled={
                    !canManageScope || !config || saving || !dirty || validationIssues.length > 0
                  }
                >
                  {saving ? 'Đang lưu…' : 'Lưu cấu hình'}
                </button>
              </div>
            </div>
            <aside
              className="ntfc-preview-pane t-panel"
              id="ntfc-view-preview-panel"
              role="tabpanel"
              aria-labelledby="ntfc-view-preview-tab"
            >
              <h2>Xem trước trực tiếp</h2>
              <span className="ntfc-demo-label">Dữ liệu minh họa</span>
              <p className="form-hint">
                Nội dung thay đổi theo bản nháp đang soạn. Bản xem trước không lưu hay gửi thông
                báo.
              </p>
              {!draft.enabled || !draft[`${channel}Enabled`] ? (
                <p className="ntfc-readonly">
                  Kênh này đang tắt. Nội dung dưới đây chỉ để xem trước.
                </p>
              ) : null}
              <div className="ntfc-live-preview" lang={draft.language}>
                {channel === 'push' && (
                  <>
                    <p className="ntfc-preview-title">
                      {renderDraftText(draft.pushTitle) || 'Chưa có tiêu đề push'}
                    </p>
                    <p>{renderDraftText(draft.pushContent) || 'Chưa có nội dung push'}</p>
                  </>
                )}
                {channel === 'email' && (
                  <>
                    <p className="ntfc-preview-title">
                      {renderDraftText(draft.emailSubject) || 'Chưa có tiêu đề email'}
                    </p>
                    <EmailHtmlPreview
                      html={renderDraftText(draft.emailHtmlContent)}
                      title="Email bản nháp · Dữ liệu minh họa"
                    />
                  </>
                )}
                {channel === 'sms' && (
                  <p>{renderDraftText(draft.smsTextContent) || 'Chưa có nội dung SMS'}</p>
                )}
              </div>
              {metadataVariables.length > 0 && (
                <div>
                  <h3 className="form-label">Giá trị dùng để xem trước</h3>
                  <dl className="ntfc-sample-values">
                    {metadataVariables.map((key) => (
                      <div key={key}>
                        <dt>{key}</dt>
                        <dd>{previewValues[key]}</dd>
                      </div>
                    ))}
                  </dl>
                </div>
              )}
              {config?.preview && (
                <details className="ntfc-saved-preview">
                  <summary>Xem trước theo cấu hình đã lưu</summary>
                  <p className="form-hint">
                    Kết quả từ máy chủ theo cấu hình hiệu lực đã lưu; không thay đổi theo bản nháp.
                  </p>
                  <section className="ntfc-preview" aria-label="Cấu hình đã lưu">
                    {config.preview.pushTitle && (
                      <p className="ntfc-preview-title">{config.preview.pushTitle}</p>
                    )}
                    {config.preview.pushContent && <p>{config.preview.pushContent}</p>}
                    {config.preview.emailSubject && (
                      <p>
                        <strong>Email:</strong> {config.preview.emailSubject}
                      </p>
                    )}
                    {config.preview.emailBody && (
                      <EmailHtmlPreviewButton
                        html={config.preview.emailBody}
                        label="Xem email đã lưu"
                        title="Email theo cấu hình hiệu lực"
                      />
                    )}
                    {config.preview.smsContent && (
                      <p>
                        <strong>SMS:</strong> {config.preview.smsContent}
                      </p>
                    )}
                  </section>
                </details>
              )}
            </aside>
          </div>
          {saveError && (
            <div className="ui-error-banner" role="alert">
              {saveError}
            </div>
          )}
          {saved && !dirty && (
            <div className="event-review-success" role="status">
              Đã lưu cấu hình.
            </div>
          )}
        </>
      )}
    </section>
  );
}

function KeyGroup({
  title,
  items,
  selectedKey,
  onSelect,
  disabled = false,
}: {
  title: string;
  items: NotificationKeyDto[];
  selectedKey: string;
  onSelect: (key: string) => void;
  disabled?: boolean;
}) {
  if (items.length === 0) return null;
  return (
    <div className="ntfc-group">
      <div className="ntfc-group-h">{title}</div>
      <ul className="ntfc-keys">
        {items.map((k) => (
          <li key={k.key}>
            <button
              type="button"
              className="ntfc-key"
              disabled={disabled}
              aria-current={selectedKey === k.key ? 'true' : undefined}
              onClick={() => onSelect(k.key)}
            >
              <span className="ntfc-key-name">{k.displayName}</span>
              <code className="ntfc-key-code">{k.key}</code>
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}

function SourceBadge({
  source,
  inherited,
  suppressed,
}: {
  source?: string | null;
  inherited: boolean;
  suppressed: boolean;
}) {
  const label = suppressed
    ? 'Đang tắt ở phạm vi này'
    : inherited
      ? `Kế thừa: ${effectiveSourceLabel(source)}`
      : `Đang dùng: ${effectiveSourceLabel(source)}`;

  return (
    <span className="t-bd" data-kind="source" data-st={suppressed ? 4 : inherited ? 2 : 1}>
      {label}
    </span>
  );
}

function messageOf(error: unknown, fallback: string): string {
  if (error instanceof ApiError) return error.message;
  if (error instanceof Error) return error.message;
  return fallback;
}
