import { useEffect, useState, useCallback } from 'react';
import { Check, Eye, RefreshCw, Search, Send, SlidersHorizontal } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { EmailHtmlPreviewButton } from './EmailHtmlEditor';
import {
  NOTIFICATION_TYPES,
  NOTIFICATION_PRIORITIES,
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
  const canCompose = hasPermission('notification.templates.system.manage');

  const [items, setItems] = useState<NotificationQueryItem[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(1);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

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

  const loadStats = useCallback(async () => {
    setStatsLoading(true);
    try {
      const data = await apiFetch<NotificationStats>('/api/notifications/stats');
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
        `/api/notifications/query?${params.toString()}`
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
      await apiFetch(`/api/notifications/${item.id}/read`, { method: 'PUT' });
      loadNotifications();
      loadStats();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Đánh dấu đã đọc thất bại');
    }
  };

  /* ------------------------- Compose / Send / Schedule ------------------------- */

  const openCompose = async () => {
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
        'Không tải được danh sách template: ' +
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
    const template = templates.find((t) => t.id === value);
    if (template) {
      selectTemplate(template);
    }
  };

  const handlePreview = async () => {
    setComposeError(null);
    if (!templateCode) {
      setComposeError('Vui lòng chọn template');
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
          ' — kiểm tra lại cú pháp JSON của Data.'
      );
    }
  };

  const handleSend = async () => {
    setComposeError(null);
    setSending(true);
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
      setComposeOpen(false);
      loadNotifications();
      loadStats();
    } catch (err) {
      setComposeError(
        'Gửi thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      setSending(false);
    }
  };

  const handleSchedule = async () => {
    setComposeError(null);
    if (!scheduledAt) {
      setComposeError('Vui lòng chọn thời gian lên lịch gửi');
      return;
    }
    setSending(true);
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
      setComposeOpen(false);
      loadStats();
      alert('Đã lên lịch gửi thông báo.');
    } catch (err) {
      setComposeError(
        'Lên lịch thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      setSending(false);
    }
  };

  /* ---------------------------------- Render ---------------------------------- */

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
      key: 'read',
      header: 'Đã đọc',
      render: (n) =>
        n.isRead ? (
          <span className="badge badge-active">Đã đọc</span>
        ) : (
          <span className="badge badge-locked">Chưa đọc</span>
        ),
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
        <button
          className="btn btn-secondary ntf-read-action"
          disabled={n.isRead}
          onClick={() => markAsRead(n)}
        >
          {n.isRead ? (
            'Đã đọc'
          ) : (
            <>
              <Check aria-hidden="true" /> Đánh dấu đã đọc
            </>
          )}
        </button>
      ),
    },
  ];

  const hasActiveFilters = Boolean(search || isReadFilter || typeFilter);

  return (
    <section className="t-stack ntf-page" aria-labelledby="notifications-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="notifications-title">
            Trung tâm thông báo
          </h2>
          <p className="page-subtitle">
            Theo dõi trạng thái gửi và quản lý nội dung đến tài khoản.
          </p>
        </div>
        <div className="ntf-page-actions">
          <button
            className="btn btn-secondary"
            onClick={() => {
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
        </div>
      </div>

      <div className="t-kpis" aria-label="Thống kê thông báo">
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng thông báo</span>
          <strong className="t-kpi-v">{formatStat(stats?.totalNotifications, statsLoading)}</strong>
          <span className="t-kpi-d">Tài khoản hiện tại</span>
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

      {error && <div className="ui-error-banner">{error}</div>}

      <form
        className="t-panel ntf-filter-panel"
        onSubmit={(event) => {
          event.preventDefault();
          applyFilters();
        }}
      >
        <div className="t-panel-hd">
          <div>
            <h3 className="t-panel-t">
              <SlidersHorizontal aria-hidden="true" /> Tìm và lọc thông báo
            </h3>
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
            <button className="btn btn-secondary" type="button" onClick={resetFilters}>
              Xóa bộ lọc
            </button>
          </div>
        </div>
      </form>

      <DataTable
        title="Danh sách thông báo"
        subtitle={`${totalCount.toLocaleString('vi-VN')} thông báo · trang ${page} / ${totalPages}`}
        columns={columns}
        rows={items}
        rowKey={(n) => n.id}
        loading={loading}
        loadingText="Đang tải thông báo…"
        emptyMessage={
          hasActiveFilters
            ? 'Không có thông báo phù hợp. Hãy điều chỉnh bộ lọc.'
            : 'Chưa có thông báo nào.'
        }
      />

      <div className="pagination-footer ntf-pagination">
        <span>
          Trang {page} / {totalPages} · {totalCount.toLocaleString('vi-VN')} kết quả
        </span>
        <div className="pagination-actions">
          <button
            className="btn btn-secondary"
            disabled={page <= 1 || loading}
            onClick={() => setPage((p) => Math.max(1, p - 1))}
          >
            Trước
          </button>
          <button
            className="btn btn-secondary"
            disabled={page >= totalPages || loading}
            onClick={() => setPage((p) => p + 1)}
          >
            Tiếp
          </button>
        </div>
      </div>

      {/* Compose / Send / Schedule modal */}
      {composeOpen && (
        <div className="modal-backdrop" onClick={() => !sending && setComposeOpen(false)}>
          <div
            className="modal ntf-modal-wide"
            onClick={(e) => e.stopPropagation()}
            style={{ maxWidth: '760px' }}
          >
            <h3>Soạn và gửi thông báo</h3>
            <p className="ntf-muted" style={{ marginTop: '-0.4rem' }}>
              Gửi ngay hoặc lên lịch. Nội dung được render từ template theo các biến trong Data.
            </p>

            {composeError && <div className="ui-error-banner">{composeError}</div>}

            <div className="ntf-grid-2" style={{ marginBottom: '1rem' }}>
              <div className="form-group">
                <label className="form-label" htmlFor="ntf-template">
                  Template <span style={{ color: 'var(--ntf-red)' }}>*</span>
                </label>
                <select
                  id="ntf-template"
                  className="form-select"
                  value={templateId}
                  onChange={(e) => handleTemplateChange(e.target.value)}
                >
                  {templates.length === 0 && <option value="">Chưa có template...</option>}
                  {templates.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.code} — {t.name} (v{t.currentVersion})
                    </option>
                  ))}
                </select>
                <span className="ntf-form-hint">
                  Template code: <code>{templateCode || '—'}</code>
                </span>
              </div>
              <div className="ntf-grid-2">
                <div className="form-group">
                  <label className="form-label" htmlFor="ntf-compose-type">
                    Loại
                  </label>
                  <select
                    id="ntf-compose-type"
                    className="form-select"
                    value={typeValue}
                    onChange={(e) => setTypeValue(Number(e.target.value))}
                  >
                    {NOTIFICATION_TYPES.map((t) => (
                      <option key={t.value} value={t.value}>
                        {t.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label className="form-label" htmlFor="ntf-compose-priority">
                    Ưu tiên
                  </label>
                  <select
                    id="ntf-compose-priority"
                    className="form-select"
                    value={priorityValue}
                    onChange={(e) => setPriorityValue(Number(e.target.value))}
                  >
                    {NOTIFICATION_PRIORITIES.map((p) => (
                      <option key={p.value} value={p.value}>
                        {p.label}
                      </option>
                    ))}
                  </select>
                </div>
              </div>
            </div>

            <div className="form-group">
              <label className="form-label" htmlFor="ntf-data-json">
                Data (JSON) <span style={{ color: 'var(--ntf-red)' }}>*</span>
              </label>
              <textarea
                id="ntf-data-json"
                className="form-input"
                value={dataJson}
                onChange={(e) => setDataJson(e.target.value)}
                spellCheck={false}
                placeholder='{"Username": "ngocanh", "Otp": "123456"}'
              />
              <span className="ntf-form-hint">
                {'Các biến của template ({{}} trong nội dung) sẽ được thay bằng giá trị ở đây.'}
              </span>
            </div>

            <div className="ntf-grid-2">
              <div className="form-group">
                <label className="form-label" htmlFor="ntf-action-code">
                  Action Code (tùy chọn)
                </label>
                <input
                  id="ntf-action-code"
                  className="form-input"
                  value={actionCode}
                  placeholder="booking.detail / ticket.view..."
                  onChange={(e) => setActionCode(e.target.value)}
                />
              </div>
              <div className="form-group">
                <label className="form-label" htmlFor="ntf-payload-json">
                  Payload (JSON, tùy chọn)
                </label>
                <input
                  id="ntf-payload-json"
                  className="form-input"
                  value={payloadJson}
                  placeholder='{"orderId": "..."}'
                  onChange={(e) => setPayloadJson(e.target.value)}
                  spellCheck={false}
                />
              </div>
            </div>

            <div className="ntf-grid-2" style={{ margin: '0.5rem 0 1rem' }}>
              <div className="form-group" style={{ marginBottom: 0 }}>
                <button className="btn btn-secondary" onClick={handlePreview} disabled={sending}>
                  <Eye aria-hidden="true" /> Xem trước nội dung
                </button>
              </div>
              <div className="form-group" style={{ marginBottom: 0 }}>
                <label className="form-label" htmlFor="ntf-schedule-at">
                  Lên lịch gửi (tùy chọn)
                </label>
                <input
                  id="ntf-schedule-at"
                  type="datetime-local"
                  className="form-input"
                  value={scheduledAt}
                  onChange={(e) => setScheduledAt(e.target.value)}
                />
              </div>
            </div>

            {preview && (
              <div className="ntf-ticket" style={{ marginBottom: '1rem' }}>
                <div className="ntf-ticket-stub">
                  <div>
                    <strong>
                      {preview.pushTitle || preview.emailSubject || 'Xem trước nội dung'}
                    </strong>
                    <small>
                      {preview.pushContent || preview.emailBody || preview.smsContent || '—'}
                    </small>
                  </div>
                  <span className="ntf-badge ntf-badge-system">XEM TRƯỚC</span>
                </div>
                <div className="ntf-ticket-body">
                  {preview.emailBody ? (
                    <>
                      <strong style={{ color: 'var(--tbx-accent)' }}>Email:</strong>{' '}
                      {preview.emailSubject}
                      <br />
                      <EmailHtmlPreviewButton
                        html={preview.emailBody}
                        title="Email: bản xem trước"
                      />
                    </>
                  ) : null}
                  {preview.smsContent ? (
                    <>
                      {preview.emailBody ? <br /> : null}
                      <strong style={{ color: 'var(--ntf-green)' }}>SMS:</strong>{' '}
                      {preview.smsContent}
                    </>
                  ) : null}
                </div>
              </div>
            )}

            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem' }}>
              <button
                className="btn btn-secondary"
                onClick={() => setComposeOpen(false)}
                disabled={sending}
              >
                Hủy
              </button>
              <button className="btn btn-secondary" onClick={handleSchedule} disabled={sending}>
                Lên lịch
              </button>
              <button className="btn ntf-btn-primary" onClick={handleSend} disabled={sending}>
                <Send aria-hidden="true" /> {sending ? 'Đang gửi…' : 'Gửi ngay'}
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
