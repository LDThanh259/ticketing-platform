import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { organizationHeaders } from '../../shared/organizationContext';
import { ApiError } from '../../shared/apiTypes';
import { useAuth } from '../../shared/auth';
import { DataState, PageHeader } from '../ui';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { EmailHtmlEditor, EmailHtmlPreviewButton } from './EmailHtmlEditor';
import {
  effectiveSourceLabel,
  NOTIFICATION_CONFIG_SCOPES,
  scopeLabel,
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
  const [channel, setChannel] = useState<'push' | 'email' | 'sms'>('push');

  useEffect(() => {
    selectedKeyRef.current = selectedKey;
  }, [selectedKey]);

  const [config, setConfig] = useState<NotificationConfig | null>(null);
  const [draft, setDraft] = useState<Draft>(EMPTY_DRAFT);
  const [dirty, setDirty] = useState(false);

  const [loading, setLoading] = useState(true);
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
  }, []);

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
    if (key === selectedKey) return;
    if (!(await confirmLeaveDraft())) return;
    setSelectedKey(key);
  };

  const selectScope = async (value: number) => {
    if (value === scope) return;
    if (!(await confirmLeaveDraft())) return;
    setScope(value);
  };

  const selectEvent = async (value: string) => {
    if (value === eventId) return;
    if (!(await confirmLeaveDraft())) return;
    setEventId(value);
  };

  // ------------------------------------------------------------------
  // Lưu / huỷ
  // ------------------------------------------------------------------
  const handleSave = async () => {
    if (!selectedKey || validationIssues.length > 0) return;
    // Chặn ở đây nữa chứ không chỉ khoá nút: đường gọi khác (Enter, autofill) cũng
    // không được gửi `eventId` rỗng lên backend.
    if (scope === SCOPE_EVENT_SPECIFIC && !eventId) return;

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
      const next = draftFrom(data.config);
      setConfig(data);
      setDraft(next);
      savedDraftRef.current = next;
      setDirty(false);
      setSaved(true);
    } catch (err: unknown) {
      setSaveError(messageOf(err, 'Không lưu được cấu hình.'));
    } finally {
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

  if (loading) {
    return (
      <section className="t-stack" aria-labelledby="ntf-config-title">
        <PageHeader
          eyebrow="Thông báo"
          title={<span id="ntf-config-title">Cấu hình nội dung</span>}
        />
        <DataState tone="loading" title="Đang tải cấu hình…" />
      </section>
    );
  }

  return (
    <section className="t-stack" aria-labelledby="ntf-config-title">
      <PageHeader
        eyebrow="Thông báo"
        title={<span id="ntf-config-title">Cấu hình nội dung</span>}
        description="Quản lý phạm vi, kênh gửi và mẫu nội dung tiếng Việt."
      />
      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      {!hasPermission(PERMISSION_SYSTEM) &&
        !hasPermission(PERMISSION_EVENT_DEFAULTS) &&
        !hasPermission(PERMISSION_EVENT) && (
          <div className="ntfc-readonly" role="status">
            Bạn chưa được cấp quyền cấu hình thông báo nào.
          </div>
        )}

      <div className="t-stack pen-config-layout">
        <div className="pen-toolbar">
          <label>
            Tìm thông báo
            <input
              className="form-input"
              id="ntfc-key-search"
              type="search"
              value={keyQuery}
              onChange={(event) => setKeyQuery(event.target.value)}
              placeholder="Nhập tên hoặc mã thông báo…"
            />
          </label>
          <label>
            Loại thông báo
            <select
              className="form-select"
              value={selectedKey}
              onChange={(event) => {
                void selectKey(event.target.value);
              }}
            >
              {[...eventKeys, ...systemKeys].some((key) => key.key === selectedKey) ? null : (
                <option value={selectedKey}>
                  {config?.displayName || selectedKey || 'Chọn thông báo'}
                </option>
              )}
              <optgroup label="Thông báo sự kiện">
                {eventKeys.map((key) => (
                  <option key={key.key} value={key.key}>
                    {key.displayName} · {key.key}
                  </option>
                ))}
              </optgroup>
              <optgroup label="Thông báo hệ thống">
                {systemKeys.map((key) => (
                  <option key={key.key} value={key.key}>
                    {key.displayName} · {key.key}
                  </option>
                ))}
              </optgroup>
            </select>
          </label>
        </div>
        {/* ---------------- Cấu hình ---------------- */}
        <div className="t-panel">
          <div className="t-panel-hd">
            <div>
              <div className="t-panel-t">{config?.displayName ?? 'Cấu hình'}</div>
              <div className="t-panel-x">
                <code>{selectedKey || '—'}</code> · Phạm vi: {scopeLabel(scope)}
              </div>
            </div>
            <SourceBadge
              source={config?.effectiveSource}
              inherited={config?.config === null}
              suppressed={config?.effectiveSuppressed ?? false}
            />
          </div>

          <div className="t-panel-bd t-stack">
            {/* Cảnh báo luôn hiện trong lúc còn bản nháp: điều hướng sang mục khác
                (sidebar) không đi qua confirmLeaveDraft, nên đây là chỗ duy nhất
                người dùng thấy được là mình còn thay đổi chưa lưu. */}
            {dirty && (
              <div className="ui-warning-banner" role="status">
                Có thay đổi chưa lưu. Tải lại trang hoặc rời màn hình bây giờ sẽ mất các thay đổi
                này.
              </div>
            )}

            {/* Chọn phạm vi */}
            {availableScopes.length === 0 ? (
              // Ví dụ: admin chỉ có quyền hệ thống mà đang mở một key sự kiện.
              <div className="ntfc-readonly" role="status">
                Bạn không có quyền cấu hình thông báo này.{' '}
                {allowedScopes.length === 1 && allowedScopes[0] === SCOPE_SYSTEM
                  ? 'Phạm vi hệ thống chỉ dành cho admin.'
                  : 'Phạm vi sự kiện cần quyền cấu hình thông báo sự kiện.'}
              </div>
            ) : (
              <fieldset className="ntfc-scopes">
                <legend className="t-lab">Phạm vi cấu hình</legend>
                <div className="t-seg" role="group" aria-label="Phạm vi cấu hình">
                  {availableScopes.map((s) => (
                    <button
                      key={s.value}
                      type="button"
                      aria-pressed={scope === s.value}
                      onClick={() => selectScope(s.value)}
                    >
                      {s.label}
                    </button>
                  ))}
                </div>
              </fieldset>
            )}

            {/* Chọn event — bắt buộc với phạm vi riêng sự kiện */}
            {scope === SCOPE_EVENT_SPECIFIC && !eventSelected && (
              <div className="ntfc-readonly" role="status">
                Chưa chọn được sự kiện nào để cấu hình. Phạm vi riêng sự kiện cần một sự kiện cụ thể
                — chọn sự kiện ở danh sách bên trái, hoặc liên hệ quản trị viên tổ chức nếu tổ chức
                chưa có sự kiện nào.
              </div>
            )}

            {scope === SCOPE_EVENT_SPECIFIC && events.length > 0 && (
              // Một control duy nhất cho `eventId`. Bản cũ có thêm một input readOnly
              // nói "chọn sự kiện ở danh sách bên trái" — danh sách bên trái là các
              // KEY thông báo, không phải sự kiện, nên chỉ dẫn đó sai.
              <div className="form-group">
                <label className="form-label" htmlFor="ntfc-event-select">
                  Sự kiện
                </label>
                <select
                  id="ntfc-event-select"
                  className="form-select"
                  value={eventId}
                  onChange={(e) => selectEvent(e.target.value)}
                >
                  {events.map((e) => (
                    <option key={e.eventId} value={e.eventId}>
                      {e.title}
                    </option>
                  ))}
                </select>
              </div>
            )}

            {!canManageScope && (
              <div className="ntfc-readonly" role="status">
                Bạn chỉ có quyền xem cấu hình của phạm vi này.
              </div>
            )}

            {configLoading ? (
              <p className="t-muted" role="status">
                Đang tải cấu hình…
              </p>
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
                    Thông báo này đang tắt ở phạm vi đã chọn: hệ thống không gửi và không dùng
                    template mặc định.
                  </div>
                )}

                {/* Bảng tổng lỗi nằm TRƯỚC các ô và có liên kết tới từng ô lỗi — bản tóm tắt
                    không thay thế lỗi tại chỗ, mà để người dùng bàn phím nhảy thẳng tới ô. */}
                {validationIssues.length > 0 && (
                  <div className="ui-error-banner" role="alert" tabIndex={-1} id="ntfc-issues">
                    <ul className="ntfc-issues">
                      {DRAFT_FIELDS.filter(({ field }) => fieldIssues.has(field)).map(
                        ({ field }) => (
                          <li key={field}>
                            <a
                              href={`#ntfc-${field}`}
                              onClick={(e) => {
                                e.preventDefault();
                                setChannel(
                                  field.startsWith('email')
                                    ? 'email'
                                    : field.startsWith('sms')
                                      ? 'sms'
                                      : 'push'
                                );
                                requestAnimationFrame(() =>
                                  document.getElementById(`ntfc-${field}`)?.focus()
                                );
                              }}
                            >
                              {fieldIssues.get(field)}
                            </a>
                          </li>
                        )
                      )}
                    </ul>
                  </div>
                )}

                <fieldset className="ntfc-form" disabled={!canManageScope}>
                  <legend className="t-lab">Cấu hình gửi</legend>

                  <label className="ntfc-check">
                    <input
                      type="checkbox"
                      checked={draft.enabled}
                      onChange={(e) => updateFlag('enabled', e.target.checked)}
                    />
                    <span>
                      Gửi thông báo này
                      <span className="form-hint">
                        Tắt ở phạm vi riêng sự kiện nghĩa là không gửi và không dùng template mặc
                        định.
                      </span>
                    </span>
                  </label>

                  <div className="t-grid12">
                    <div className="t-c6">
                      <div className="form-group">
                        {/* Select chứ không phải ô nhập tự do: gõ sai "vn"/"vi-VN" là
                            backend không gửi được, mà lỗi chỉ lộ ra lúc gửi thật. */}
                        <label className="form-label" htmlFor="ntfc-language">
                          Ngôn ngữ
                        </label>
                        <select
                          id="ntfc-language"
                          className="form-select"
                          value={draft.language}
                          onChange={(e) => updateLanguage(e.target.value)}
                        >
                          {/* Giữ nguyên giá trị lạ do backend trả về để không âm thầm
                              đổi payload khi lưu. */}
                          {!['vi', 'en'].includes(draft.language) && (
                            <option value={draft.language}>{draft.language}</option>
                          )}
                          <option value="vi">Tiếng Việt</option>
                          <option value="en">English</option>
                        </select>
                        <span className="form-hint">Ngôn ngữ của nội dung soạn dưới đây.</span>
                      </div>
                    </div>
                    <div className="t-c6">
                      <fieldset className="ntfc-channels">
                        <legend className="t-lab">Kênh gửi</legend>
                        <label className="ntfc-check">
                          <input
                            type="checkbox"
                            checked={draft.pushEnabled}
                            onChange={(e) => updateFlag('pushEnabled', e.target.checked)}
                          />
                          <span>Push</span>
                        </label>
                        <label className="ntfc-check">
                          <input
                            type="checkbox"
                            checked={draft.emailEnabled}
                            onChange={(e) => updateFlag('emailEnabled', e.target.checked)}
                          />
                          <span>Email</span>
                        </label>
                        <label className="ntfc-check">
                          <input
                            type="checkbox"
                            checked={draft.smsEnabled}
                            onChange={(e) => updateFlag('smsEnabled', e.target.checked)}
                          />
                          <span>SMS</span>
                        </label>
                      </fieldset>
                    </div>
                  </div>

                  <div className="pen-channel-tabs" role="tablist" aria-label="Nội dung theo kênh">
                    {(['push', 'email', 'sms'] as const).map((value) => (
                      <button
                        type="button"
                        className="btn btn-secondary"
                        role="tab"
                        aria-selected={channel === value}
                        aria-controls={`ntfc-channel-${value}`}
                        key={value}
                        onClick={() => setChannel(value)}
                      >
                        {value === 'push' ? 'Push' : value === 'email' ? 'Email' : 'SMS'}
                      </button>
                    ))}
                  </div>
                  <div
                    role="tabpanel"
                    id={`ntfc-channel-${channel}`}
                    aria-label={`Nội dung ${channel}`}
                  >
                    {DRAFT_FIELDS.filter(({ field }) => field.startsWith(channel)).map(
                      ({ field, label }) => {
                        const issue = fieldIssues.get(field);
                        if (field === 'emailHtmlContent') {
                          return (
                            <div key={field}>
                              <EmailHtmlEditor
                                id={`ntfc-${field}`}
                                label={label}
                                value={draft.emailHtmlContent}
                                onChange={(value) => updateText(field, value)}
                                errorId={issue ? `ntfc-${field}-error` : undefined}
                                invalid={Boolean(issue)}
                              />
                              {issue ? (
                                <span id={`ntfc-${field}-error`} className="ntfc-field-error">
                                  {issue}
                                </span>
                              ) : null}
                            </div>
                          );
                        }
                        return (
                          <div key={field} className="form-group">
                            <label className="form-label" htmlFor={`ntfc-${field}`}>
                              {label}
                            </label>
                            {field === 'pushContent' ? (
                              <textarea
                                id={`ntfc-${field}`}
                                className={issue ? 'form-input ntfc-invalid' : 'form-input'}
                                rows={4}
                                value={draft[field]}
                                aria-invalid={issue ? true : undefined}
                                aria-describedby={issue ? `ntfc-${field}-error` : undefined}
                                onChange={(e) => updateText(field, e.target.value)}
                              />
                            ) : (
                              <input
                                id={`ntfc-${field}`}
                                className={issue ? 'form-input ntfc-invalid' : 'form-input'}
                                value={draft[field]}
                                aria-invalid={issue ? true : undefined}
                                aria-describedby={issue ? `ntfc-${field}-error` : undefined}
                                onChange={(e) => updateText(field, e.target.value)}
                              />
                            )}
                            {issue ? (
                              <span id={`ntfc-${field}-error`} className="ntfc-field-error">
                                {issue}
                              </span>
                            ) : null}
                          </div>
                        );
                      }
                    )}
                  </div>
                  <div className="form-group">
                    <span className="form-label">Biến hợp lệ</span>
                    <div className="ntfc-vars">
                      {(config?.variables ?? []).length === 0 ? (
                        <span className="form-hint">Thông báo này không dùng biến.</span>
                      ) : (
                        (config?.variables ?? []).map((v) => (
                          <code key={v} className="ntfc-var">
                            {`{{${v}}}`}
                          </code>
                        ))
                      )}
                    </div>
                  </div>
                </fieldset>

                {config?.preview && (
                  <section className="ntfc-preview" aria-labelledby="ntfc-preview-title">
                    <h3 id="ntfc-preview-title" className="t-lab">
                      Xem trước theo cấu hình hiệu lực
                    </h3>
                    {config.preview.pushTitle && (
                      <p className="ntfc-preview-title">{config.preview.pushTitle}</p>
                    )}
                    {config.preview.pushContent && <p>{config.preview.pushContent}</p>}
                    {config.preview.emailSubject && (
                      <p>
                        <strong>Email:</strong> {config.preview.emailSubject}
                      </p>
                    )}
                    {/* HTML không đổ thẳng vào <pre>: bản xem trước chạy trong iframe
                        sandbox, script trong nội dung không thực thi. */}
                    {config.preview.emailBody && (
                      <EmailHtmlPreviewButton
                        html={config.preview.emailBody}
                        label="Xem trước email"
                        title="Email theo cấu hình hiệu lực"
                      />
                    )}
                    {config.preview.smsContent && (
                      <p>
                        <strong>SMS:</strong> {config.preview.smsContent}
                      </p>
                    )}
                  </section>
                )}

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
          </div>

          {/* Thanh thao tác NẰM NGOÀI lưới .t-stack của phần thân: item sticky trong
              grid chỉ dịch được trong grid-area của chính nó nên sẽ không dính. Ô
              flex column của .t-panel cho nó cả chiều cao panel để bám đáy viewport. */}
          {!configLoading && (
            <div className="t-panel-actions ntfc-actions">
              {dirty && (
                <span className="ntfc-dirty" role="status">
                  Có thay đổi chưa lưu
                </span>
              )}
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
                disabled={!canManageScope || saving || !dirty || validationIssues.length > 0}
              >
                {saving ? 'Đang lưu…' : 'Lưu cấu hình'}
              </button>
            </div>
          )}
        </div>
      </div>
    </section>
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
