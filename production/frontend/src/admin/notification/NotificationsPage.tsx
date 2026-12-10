import { useCallback, useEffect, useRef, useState } from 'react';
import { Check, Eye, RefreshCw, Search, Send, SlidersHorizontal } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { organizationHeaders } from '../../shared/organizationContext';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { Field, Modal, PageHeader, Pagination, StatusBadge, hintId } from '../ui';
import { EmailHtmlPreviewButton } from './EmailHtmlEditor';
import {
  NOTIFICATION_TYPES,
  NOTIFICATION_PRIORITIES,
  notificationScopeLabel,
  notificationTypeInfo,
  notificationStatusInfo,
  type NotificationQueryItem,
  type NotificationStats,
  type NotificationPreview,
  type TemplateDto,
  type PagedResult,
  buildComposeBody,
  buildScheduleBody,
  scaffoldDataFromVariables,
} from './types';
import './notifications.css';

const PAGE_SIZE = 15;

function formatStat(value: number | undefined, loading: boolean): string {
  return loading || value === undefined ? '—' : value.toLocaleString('vi-VN');
}

export function NotificationsPage() {
  // Soạn thông báo dùng template phạm vi HỆ THỐNG, mà backend chỉ cho admin đọc — nên
  // ẩn nút cho người thiếu quyền. Hộp thư của chính người dùng vẫn mở cho mọi phiên.
  const { hasPermission } = useAuth();
  const confirm = useConfirm();
  const canCompose = hasPermission('notification.templates.system.manage');

  const [items, setItems] = useState<NotificationQueryItem[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(1);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  // Trước đây lỗi tải và phản hồi "đã lên lịch" đi qua alert(): chặn cả tab,
  // không copy được, không có nút thử lại. Hai banner trong trang thay thế.
  const [notice, setNotice] = useState<string | null>(null);

  // Filters (draft = input values, applied = committed on "Lọc")
  const [searchDraft, setSearchDraft] = useState('');
  const [isReadDraft, setIsReadDraft] = useState('');
  const [typeDraft, setTypeDraft] = useState('');
  const [search, setSearch] = useState('');
  const [isReadFilter, setIsReadFilter] = useState('');
  const [typeFilter, setTypeFilter] = useState('');

  // Stats
  const [stats, setStats] = useState<NotificationStats | null>(null);
  const [statsLoading, setStatsLoading] = useState(true);

  // Compose modal
  const [composeOpen, setComposeOpen] = useState(false);
  const [templates, setTemplates] = useState<TemplateDto[]>([]);
  const [templateId, setTemplateId] = useState('');
  const [templateCode, setTemplateCode] = useState('');
  const [dataJson, setDataJson] = useState('{}');
  const [payloadJson, setPayloadJson] = useState('');
  const [actionCode, setActionCode] = useState('');
  const [typeValue, setTypeValue] = useState(1);
  const [priorityValue, setPriorityValue] = useState(1);
  const [scheduledAt, setScheduledAt] = useState('');
  const [preview, setPreview] = useState<NotificationPreview | null>(null);
  const [composeError, setComposeError] = useState<string | null>(null);
  const [sending, setSending] = useState(false);

  // Chi tiết: nội dung trong bảng bị cắt còn 2 dòng, cả thân thông báo chỉ đọc
  // được ở đây.
  const [detail, setDetail] = useState<NotificationQueryItem | null>(null);
  const closeDetail = useCallback(() => setDetail(null), []);

  // `dirty` / `sending` giữ trong ref vì Modal (../ui) chạy lại effect bẫy focus
  // mỗi khi `onClose` đổi phiên bản; nếu để state ở đây thì ký tự đầu tiên trong
  // ô nhập sẽ đẩy focus về đầu hộp thoại. Hàm đóng phải luôn ổn định.
  const guards = useRef({ dirty: false, sending: false, confirmingClose: false });
  const markDirty = () => {
    guards.current.dirty = true;
  };

  const closeCompose = useCallback(async () => {
    if (guards.current.sending || guards.current.confirmingClose) return;
    guards.current.confirmingClose = true;
    try {
      if (
        guards.current.dirty &&
        !(await confirm({
          title: 'Bỏ nội dung đang soạn?',
          description: 'Nội dung chưa gửi sẽ bị mất.',
          confirmLabel: 'Bỏ nội dung',
          cancelLabel: 'Tiếp tục chỉnh sửa',
          tone: 'danger',
        }))
      )
        return;
      setComposeOpen(false);
    } finally {
      guards.current.confirmingClose = false;
    }
  }, [confirm]);

  const loadStats = useCallback(async () => {
    setStatsLoading(true);
    try {
      const data = await apiFetch<NotificationStats>('/api/notifications/stats', {
        headers: organizationHeaders(),
      });
      setStats(data);
    } catch {
      setStats(null);
    } finally {
      setStatsLoading(false);
    }
  }, []);

  const loadNotifications = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const params = new URLSearchParams({
        page: page.toString(),
        pageSize: PAGE_SIZE.toString(),
      });
      if (search.trim()) params.append('search', search.trim());
      if (isReadFilter) params.append('isRead', isReadFilter);
      if (typeFilter) params.append('type', typeFilter);

      const res = await apiFetch<PagedResult<NotificationQueryItem>>(
        `/api/notifications/query?${params.toString()}`,
        { headers: organizationHeaders() },
      );
      setItems(res.items);
      setTotalCount(res.totalCount);
      setTotalPages(Math.max(1, res.totalPages));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tải được danh sách thông báo');
    } finally {
      setLoading(false);
    }
  }, [page, search, isReadFilter, typeFilter]);

  useEffect(() => {
    loadNotifications();
    loadStats();
  }, [loadNotifications, loadStats]);

  const applyFilters = () => {
    setSearch(searchDraft);
    setIsReadFilter(isReadDraft);
    setTypeFilter(typeDraft);
    setPage(1);
  };

  const resetFilters = () => {
    setSearchDraft('');
    setIsReadDraft('');
    setTypeDraft('');
    setSearch('');
    setIsReadFilter('');
    setTypeFilter('');
    setPage(1);
  };

  const markAsRead = async (item: NotificationQueryItem) => {
    if (item.isRead) return;
    try {
      await apiFetch(`/api/notifications/${item.id}/read`, {
        method: 'PUT',
        headers: organizationHeaders(),
      });
      loadNotifications();
      loadStats();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Đánh dấu đã đọc thất bại');
    }
  };

  /* ------------------------- Compose / Send / Schedule ------------------------- */

  const openCompose = async () => {
    guards.current.dirty = false;
    setNotice(null);
    setComposeError(null);
    setPreview(null);
    setDataJson('{}');
    setPayloadJson('');
    setActionCode('');
    setTemplateId('');
    setTemplateCode('');
    setScheduledAt('');
    setComposeOpen(true);
    try {
      const data = await apiFetch<TemplateDto[]>('/api/notification-templates');
      setTemplates(data);
      if (data.length > 0) {
        selectTemplate(data[0]);
      }
    } catch (err) {
      setComposeError(
        'Không tải được danh sách mẫu thông báo: ' +
          (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    }
  };

  const selectTemplate = async (template: TemplateDto) => {
    setTemplateId(template.id);
    setTemplateCode(template.code);
    try {
      const detail = await apiFetch<{ versions: { variables?: string[] }[] }>(
        `/api/notification-templates/${template.id}`
      );
      const current = detail.versions?.find((v) => v.variables) ?? detail.versions?.[0];
      setDataJson(scaffoldDataFromVariables(current?.variables));
    } catch {
      setDataJson('{}');
    }
  };

  const handleTemplateChange = (value: string) => {
    // Template do người dùng chọn, không phải template tự nạp khi mở hộp thoại.
    markDirty();
    const template = templates.find((t) => t.id === value);
    if (template) {
      selectTemplate(template);
    }
  };

  const handlePreview = async () => {
    setComposeError(null);
    if (!templateCode) {
      setComposeError('Vui lòng chọn mẫu thông báo');
      return;
    }
    try {
      const result = await apiFetch<NotificationPreview>('/api/notifications/preview', {
        method: 'POST',
        body: JSON.stringify({ templateCode, data: JSON.parse(dataJson || '{}') }),
      });
      setPreview(result);
    } catch (err) {
      setComposeError(
        'Xem trước thất bại: ' +
          (err instanceof Error ? err.message : 'lỗi không xác định') +
          ' — kiểm tra lại cú pháp JSON của phần dữ liệu.'
      );
    }
  };

  const handleSend = async () => {
    if (guards.current.sending || !canCompose) return;
    setComposeError(null);
    setSending(true);
    guards.current.sending = true;
    try {
      const body = buildComposeBody(
        templateCode,
        dataJson,
        typeValue,
        priorityValue,
        actionCode,
        payloadJson
      );
      await apiFetch('/api/notifications', {
        method: 'POST',
        body: JSON.stringify(body),
      });
      guards.current.dirty = false;
      setComposeOpen(false);
      loadNotifications();
      loadStats();
    } catch (err) {
      setComposeError(
        'Gửi thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      guards.current.sending = false;
      setSending(false);
    }
  };

  const handleSchedule = async () => {
    if (guards.current.sending || !canCompose) return;
    setComposeError(null);
    if (!scheduledAt) {
      setComposeError('Vui lòng chọn thời gian lên lịch gửi');
      return;
    }
    setSending(true);
    guards.current.sending = true;
    try {
      const body = buildScheduleBody(
        templateCode,
        dataJson,
        typeValue,
        scheduledAt,
        actionCode,
        payloadJson
      );
      await apiFetch('/api/notifications/schedule', {
        method: 'POST',
        body: JSON.stringify(body),
      });
      guards.current.dirty = false;
      setComposeOpen(false);
      loadStats();
      setNotice('Đã lên lịch gửi thông báo.');
    } catch (err) {
      setComposeError(
        'Lên lịch thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      guards.current.sending = false;
      setSending(false);
    }
  };

  /* ---------------------------------- Render ---------------------------------- */

  const detailType = detail ? notificationTypeInfo(detail.type) : null;
  const detailStatus = detail ? notificationStatusInfo(detail.status) : null;

  const columns: DataTableColumn<NotificationQueryItem>[] = [
    {
      key: 'message',
      header: 'Thông báo',
      render: (n) => {
        const type = notificationTypeInfo(n.type);
        return (
          <div>
            <div className={`ntf-message-title${n.isRead ? ' is-read' : ''}`}>
              {n.title || '(không có tiêu đề)'}
            </div>
            <div className="ntf-message-content">{n.content || '—'}</div>
            <div style={{ marginTop: '0.3rem' }}>
              <span className={`ntf-badge ntf-badge-${type.key.toLowerCase()}`}>{type.label}</span>
            </div>
          </div>
        );
      },
    },
    {
      key: 'recipient',
      header: 'Người nhận',
      render: (n) => (
        <div>
          <div>{n.recipientName || n.recipientEmail || '—'}</div>
          {n.recipientName && n.recipientEmail ? (
            <div className="ntf-message-content">{n.recipientEmail}</div>
          ) : null}
          {n.eventId ? (
            <div className="ntf-message-content">Event: {n.eventId.slice(0, 8).toUpperCase()}</div>
          ) : null}
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Trạng thái',
      render: (n) => {
        const status = notificationStatusInfo(n.status);
        return (
          <div>
            <span className={`ntf-status ntf-status-${status.key.toLowerCase()}`}>
              {status.label}
            </span>
          </div>
        );
      },
    },
    {
      key: 'createdAt',
      header: 'Thời gian',
      render: (n) => (
        <time className="ntf-created-at" dateTime={n.createdAt}>
          {new Date(n.createdAt).toLocaleString('vi-VN')}
        </time>
      ),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (n) => (
        // Hàng mở được bằng chuột/cảm ứng; nút "Chi tiết" là đường bấm bằng
        // bàn phím, hai nút còn lại chặn lan truyền để không mở hộp thoại.
        <div className="flex flex-wrap items-center gap-2">
          {n.isRead ? (
            <StatusBadge tone="success">Đã đọc</StatusBadge>
          ) : (
            <>
              <StatusBadge>Chưa đọc</StatusBadge>
              <button
                type="button"
                className="btn btn-secondary btn-sm ntf-read-action"
                onClick={(event) => {
                  event.stopPropagation();
                  void markAsRead(n);
                }}
              >
                <Check className="t-ic t-ic-s" aria-hidden="true" />
                Đánh dấu đã đọc
              </button>
            </>
          )}
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={(event) => {
              event.stopPropagation();
              setDetail(n);
            }}
          >
            Chi tiết
          </button>
        </div>
      ),
    },
  ];

  const hasActiveFilters = Boolean(search || isReadFilter || typeFilter);

  return (
    <section className="t-stack ntf-page">
      <PageHeader
        eyebrow="Thông báo"
        title="Trung tâm thông báo"
        description="Theo dõi trạng thái gửi và quản lý nội dung gửi tới tài khoản."
        actions={
          <>
            <button
              className="btn btn-secondary"
              onClick={() => {
                setNotice(null);
                loadNotifications();
                loadStats();
              }}
              disabled={loading || statsLoading}
            >
              <RefreshCw
                className={loading || statsLoading ? 'ntf-spinning' : ''}
                aria-hidden="true"
              />
              Làm mới
            </button>
            {canCompose && (
              <button className="btn btn-accent" onClick={openCompose}>
                <Send aria-hidden="true" /> Soạn thông báo
              </button>
            )}
          </>
        }
      />

      <div className="t-kpis" aria-label="Thống kê thông báo">
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng thông báo</span>
          <strong className="t-kpi-v">{formatStat(stats?.totalNotifications, statsLoading)}</strong>
          <span className="t-kpi-d">{notificationScopeLabel(stats?.scope)}</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Chưa đọc</span>
          <strong className="t-kpi-v">{formatStat(stats?.unreadCount, statsLoading)}</strong>
          <span className="t-kpi-d">Cần theo dõi</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đã gửi thành công</span>
          <strong className="t-kpi-v">{formatStat(stats?.sentCount, statsLoading)}</strong>
          <span className="t-kpi-d">Gửi thành công</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Gửi thất bại</span>
          <strong className="t-kpi-v">{formatStat(stats?.failedCount, statsLoading)}</strong>
          <span className="t-kpi-d">Cần kiểm tra</span>
        </div>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      {notice && (
        <div className="ui-success-banner" role="status">
          {notice}
        </div>
      )}

      <form
        className="t-panel ntf-filter-panel"
        onSubmit={(event) => {
          event.preventDefault();
          applyFilters();
        }}
      >
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">
              <SlidersHorizontal aria-hidden="true" /> Tìm và lọc thông báo
            </h2>
            <div className="t-panel-x">Lọc theo nội dung, trạng thái đã đọc và loại thông báo.</div>
          </div>
          {hasActiveFilters && <span className="ntf-filter-count">Đang áp dụng bộ lọc</span>}
        </div>
        <div className="t-panel-bd">
          <div className="ntf-filter-grid">
            <div className="form-group ntf-search-field">
              <label className="form-label" htmlFor="ntf-search">
                Từ khóa
              </label>
              <div className="ntf-input-with-icon">
                <Search aria-hidden="true" />
                <input
                  id="ntf-search"
                  className="form-input"
                  value={searchDraft}
                  placeholder="Tìm theo tiêu đề hoặc nội dung"
                  onChange={(e) => setSearchDraft(e.target.value)}
                />
              </div>
            </div>
            <div className="form-group">
              <label className="form-label" htmlFor="ntf-read">
                Trạng thái đọc
              </label>
              <select
                id="ntf-read"
                className="form-select"
                value={isReadDraft}
                onChange={(e) => setIsReadDraft(e.target.value)}
              >
                <option value="">Tất cả</option>
                <option value="true">Đã đọc</option>
                <option value="false">Chưa đọc</option>
              </select>
            </div>
            <div className="form-group">
              <label className="form-label" htmlFor="ntf-type">
                Loại thông báo
              </label>
              <select
                id="ntf-type"
                className="form-select"
                value={typeDraft}
                onChange={(e) => setTypeDraft(e.target.value)}
              >
                <option value="">Tất cả</option>
                {NOTIFICATION_TYPES.map((t) => (
                  <option key={t.value} value={t.key}>
                    {t.label}
                  </option>
                ))}
              </select>
            </div>
            <button className="btn btn-primary" type="submit">
              <Search aria-hidden="true" /> Lọc
            </button>
            {hasActiveFilters && (
              <button className="btn btn-secondary" type="button" onClick={resetFilters}>
                Xóa bộ lọc
              </button>
            )}
          </div>
        </div>
      </form>

      <DataTable
        title="Danh sách thông báo"
        subtitle={`${totalCount.toLocaleString('vi-VN')} thông báo`}
        columns={columns}
        rows={items}
        rowKey={(n) => n.id}
        onRowClick={(n) => setDetail(n)}
        loading={loading}
        loadingText="Đang tải thông báo…"
        emptyMessage={
          hasActiveFilters
            ? 'Không có thông báo phù hợp. Hãy điều chỉnh bộ lọc.'
            : 'Chưa có thông báo nào.'
        }
      />

      <Pagination
        page={page}
        pageCount={totalPages}
        onChange={(next) => {
          if (!loading) setPage(next);
        }}
        summary={`Trang ${page} / ${totalPages} · ${totalCount.toLocaleString('vi-VN')} thông báo`}
      />

      {/* Compose / Send / Schedule modal */}
      <Modal
        open={composeOpen}
        onClose={closeCompose}
        title="Soạn và gửi thông báo"
        description="Gửi ngay hoặc lên lịch. Nội dung mẫu được điền bằng các giá trị dữ liệu ở trên."
        size="lg"
        footer={
          <>
            <button
              type="button"
              className="btn btn-secondary"
              onClick={closeCompose}
              disabled={sending}
            >
              Hủy
            </button>
            <button
              type="button"
              className="btn btn-secondary"
              onClick={handleSchedule}
              disabled={sending}
            >
              Lên lịch
            </button>
            <button
              type="button"
              className="btn ntf-btn-primary"
              onClick={handleSend}
              disabled={sending}
            >
              <Send aria-hidden="true" /> {sending ? 'Đang gửi…' : 'Gửi ngay'}
            </button>
          </>
        }
      >
        {composeError && (
          <div className="ui-error-banner" role="alert">
            {composeError}
          </div>
        )}

        <div className="grid gap-4">
          <div className="ntf-grid-2">
            <Field
              label="Mẫu thông báo"
              htmlFor="ntf-template"
              required
              hint={
                <>
                  Mã mẫu: <code>{templateCode || '—'}</code>
                </>
              }
            >
              <select
                id="ntf-template"
                value={templateId}
                onChange={(e) => handleTemplateChange(e.target.value)}
                aria-describedby={hintId('ntf-template')}
              >
                {templates.length === 0 && <option value="">Chưa có mẫu thông báo…</option>}
                {templates.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.code} — {t.name} (v{t.currentVersion})
                  </option>
                ))}
              </select>
            </Field>
            <div className="ntf-grid-2">
              <Field label="Loại" htmlFor="ntf-compose-type">
                <select
                  id="ntf-compose-type"
                  value={typeValue}
                  onChange={(e) => {
                    markDirty();
                    setTypeValue(Number(e.target.value));
                  }}
                >
                  {NOTIFICATION_TYPES.map((t) => (
                    <option key={t.value} value={t.value}>
                      {t.label}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Ưu tiên" htmlFor="ntf-compose-priority">
                <select
                  id="ntf-compose-priority"
                  value={priorityValue}
                  onChange={(e) => {
                    markDirty();
                    setPriorityValue(Number(e.target.value));
                  }}
                >
                  {NOTIFICATION_PRIORITIES.map((p) => (
                    <option key={p.value} value={p.value}>
                      {p.label}
                    </option>
                  ))}
                </select>
              </Field>
            </div>
          </div>

          <Field
            label="Dữ liệu (JSON)"
            htmlFor="ntf-data-json"
            required
            hint="Các biến trong mẫu thông báo sẽ được thay bằng giá trị ở đây."
          >
            <textarea
              id="ntf-data-json"
              className="form-input"
              value={dataJson}
              onChange={(e) => {
                markDirty();
                setDataJson(e.target.value);
              }}
              spellCheck={false}
              placeholder='{"Username": "ngocanh", "Otp": "123456"}'
              aria-describedby={hintId('ntf-data-json')}
            />
          </Field>

          <div className="ntf-grid-2">
            <Field label="Mã thao tác (không bắt buộc)" htmlFor="ntf-action-code">
              <input
                id="ntf-action-code"
                value={actionCode}
                placeholder="booking.detail / ticket.view..."
                onChange={(e) => {
                  markDirty();
                  setActionCode(e.target.value);
                }}
              />
            </Field>
            <Field label="Dữ liệu bổ sung (JSON, không bắt buộc)" htmlFor="ntf-payload-json">
              <input
                id="ntf-payload-json"
                value={payloadJson}
                placeholder='{"orderId": "..."}'
                spellCheck={false}
                onChange={(e) => {
                  markDirty();
                  setPayloadJson(e.target.value);
                }}
              />
            </Field>
          </div>

          <div className="ntf-grid-2">
            <div className="flex items-end">
              <button
                type="button"
                className="btn btn-secondary"
                onClick={handlePreview}
                disabled={sending}
              >
                <Eye aria-hidden="true" /> Xem trước nội dung
              </button>
            </div>
            <Field label="Lên lịch gửi (tùy chọn)" htmlFor="ntf-schedule-at">
              <input
                id="ntf-schedule-at"
                type="datetime-local"
                value={scheduledAt}
                onChange={(e) => {
                  markDirty();
                  setScheduledAt(e.target.value);
                }}
              />
            </Field>
          </div>

          {preview && (
            <div className="ntf-ticket">
              <div className="ntf-ticket-stub">
                <div>
                  <strong>
                    {preview.pushTitle || preview.emailSubject || 'Xem trước nội dung'}
                  </strong>
                  <small>
                    {preview.pushContent || preview.emailBody || preview.smsContent || '—'}
                  </small>
                </div>
                <StatusBadge tone="info">Xem trước</StatusBadge>
              </div>
              <div className="ntf-ticket-body">
                {preview.emailBody ? (
                  <>
                    <StatusBadge tone="info">Email</StatusBadge> {preview.emailSubject}
                    <br />
                    <EmailHtmlPreviewButton html={preview.emailBody} title="Email: bản xem trước" />
                  </>
                ) : null}
                {preview.smsContent ? (
                  <>
                    {preview.emailBody ? <br /> : null}
                    <StatusBadge tone="success">SMS</StatusBadge> {preview.smsContent}
                  </>
                ) : null}
              </div>
            </div>
          )}
        </div>
      </Modal>

      {/* Chi tiết thông báo: thân đầy đủ, không bị cắt 2 dòng như trong bảng. */}
      <Modal
        open={detail !== null}
        onClose={closeDetail}
        title={detail?.title || '(không có tiêu đề)'}
        description={
          detail ? (
            <>
              {detailType?.label} ·{' '}
              <time dateTime={detail.createdAt}>
                {new Date(detail.createdAt).toLocaleString('vi-VN')}
              </time>
            </>
          ) : undefined
        }
        size="lg"
        footer={
          <button type="button" className="btn btn-secondary" onClick={closeDetail}>
            Đóng
          </button>
        }
      >
        {detail && detailType && detailStatus ? (
          <div className="grid gap-3">
            <div className="flex flex-wrap items-center gap-2">
              <StatusBadge tone={detail.isRead ? 'success' : 'neutral'}>
                {detail.isRead ? 'Đã đọc' : 'Chưa đọc'}
              </StatusBadge>
              <span className={`ntf-badge ntf-badge-${detailType.key.toLowerCase()}`}>
                {detailType.label}
              </span>
              <span className={`ntf-status ntf-status-${detailStatus.key.toLowerCase()}`}>
                {detailStatus.label}
              </span>
            </div>
            <p className="whitespace-pre-wrap text-ink">{detail.content || '—'}</p>
            {(detail.recipientName || detail.recipientEmail || detail.eventId) && (
              <div className="grid gap-1 text-sm text-ink-muted">
                {(detail.recipientName || detail.recipientEmail) && (
                  <div>
                    Người nhận: {detail.recipientName || detail.recipientEmail}
                    {detail.recipientName && detail.recipientEmail ? ` (${detail.recipientEmail})` : ''}
                  </div>
                )}
                {detail.eventId && <div>Event: {detail.eventId}</div>}
              </div>
            )}
          </div>
        ) : null}
      </Modal>
    </section>
  );
}
