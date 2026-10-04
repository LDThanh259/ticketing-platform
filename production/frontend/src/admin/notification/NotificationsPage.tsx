import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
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

export function NotificationsPage() {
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
    try {
      const data = await apiFetch<NotificationStats>('/api/notifications/stats');
      setStats(data);
    } catch {
      // stats are best-effort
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
            <div style={{ fontWeight: 600, color: n.isRead ? 'var(--text-muted)' : '#fff' }}>
              {n.title || '(không có tiêu đề)'}
            </div>
            <div style={{ fontSize: '0.78rem', color: 'var(--text-muted)', marginTop: '0.15rem' }}>
              {n.content || '—'}
            </div>
            <div style={{ marginTop: '0.3rem' }}>
              <span className={`ntf-badge ntf-badge-${type.key.toLowerCase()}`}>
                {type.icon} {type.label}
              </span>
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
              {status.key === 'Sent' ? '✓' : status.key === 'Failed' ? '✕' : '•'} {status.label}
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
      key: 'actionCode',
      header: 'Action Code',
      render: (n) => (
        <span style={{ fontSize: '0.8rem', color: 'var(--text-muted)' }}>
          {n.actionCode || '—'}
        </span>
      ),
    },
    {
      key: 'createdAt',
      header: 'Thời gian',
      render: (n) => (
        <span style={{ fontSize: '0.82rem' }}>{new Date(n.createdAt).toLocaleString('vi-VN')}</span>
      ),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (n) => (
        <button
          className="btn btn-secondary"
          style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
          disabled={n.isRead}
          onClick={() => markAsRead(n)}
        >
          {n.isRead ? '✓ Đã đọc' : '📖 Đánh dấu đã đọc'}
        </button>
      ),
    },
  ];

  const unread = stats?.unreadCount ?? 0;

  return (
    <section className="t-stack ntf-page" aria-labelledby="notifications-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="notifications-title">
            Thông báo
          </h2>
          <p className="page-subtitle">Quản lý nội dung gửi, xem trước và lên lịch thông báo.</p>
        </div>
        <div className="t-bd" data-st="1">
          {unread.toLocaleString('vi-VN')} chưa đọc
        </div>
      </div>

      <div className="t-kpis" aria-label="Thống kê thông báo">
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng thông báo</span>
          <strong className="t-kpi-v">
            {(stats?.totalNotifications ?? 0).toLocaleString('vi-VN')}
          </strong>
          <span className="t-kpi-d">Trong hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Chưa đọc</span>
          <strong className="t-kpi-v">{unread.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Cần theo dõi</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đã gửi thành công</span>
          <strong className="t-kpi-v">{(stats?.sentCount ?? 0).toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Gửi thành công</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Gửi thất bại</span>
          <strong className="t-kpi-v">{(stats?.failedCount ?? 0).toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Cần kiểm tra</span>
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Danh sách thông báo"
        subtitle="Bộ lọc & phân trang theo thông báo của tài khoản admin"
        actions={
          <>
            <button className="btn btn-secondary" onClick={loadNotifications}>
              Làm mới
            </button>
            <button className="btn btn-accent" onClick={openCompose}>
              Soạn & gửi
            </button>
          </>
        }
        columns={columns}
        rows={items}
        rowKey={(n) => n.id}
        loading={loading}
        loadingText="Đang tải thông báo..."
        emptyMessage="Không có thông báo nào"
      />

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Bộ lọc</div>
            <div className="t-panel-x">Thu hẹp danh sách theo nội dung và trạng thái.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          <div className="filter-row">
            <div className="form-group" style={{ flex: '2 1 260px' }}>
              <label className="form-label" htmlFor="ntf-search">
                Tìm kiếm
              </label>
              <input
                id="ntf-search"
                className="form-input"
                value={searchDraft}
                placeholder="Tìm theo tiêu đề hoặc nội dung..."
                onChange={(e) => setSearchDraft(e.target.value)}
              />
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
                    {t.icon} {t.label}
                  </option>
                ))}
              </select>
            </div>
            <button className="btn btn-primary" onClick={applyFilters}>
              🔍 Lọc
            </button>
            <button className="btn btn-secondary" onClick={resetFilters}>
              Xóa bộ lọc
            </button>
          </div>

          <div className="pagination-footer">
            <span>
              Trang {page} / {totalPages} — tổng {totalCount.toLocaleString('vi-VN')} thông báo
            </span>
            <div className="pagination-actions">
              <button
                className="btn btn-secondary"
                style={{ padding: '0.35rem 0.8rem' }}
                disabled={page <= 1}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
              >
                ← Trước
              </button>
              <button
                className="btn btn-secondary"
                style={{ padding: '0.35rem 0.8rem' }}
                disabled={page >= totalPages}
                onClick={() => setPage((p) => p + 1)}
              >
                Sau →
              </button>
            </div>
          </div>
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
            <h3>✉️ Soạn & Gửi thông báo</h3>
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
                        {t.icon} {t.label}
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
                  👁️ Xem trước nội dung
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
                      <strong style={{ color: 'var(--tbx-accent)' }}>📧 Email:</strong>{' '}
                      {preview.emailSubject}
                      <br />
                      {preview.emailBody}
                    </>
                  ) : null}
                  {preview.smsContent ? (
                    <>
                      {preview.emailBody ? <br /> : null}
                      <strong style={{ color: 'var(--ntf-green)' }}>💬 SMS:</strong>{' '}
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
                🕐 Lên lịch
              </button>
              <button className="btn ntf-btn-primary" onClick={handleSend} disabled={sending}>
                {sending ? 'Đang gửi...' : '🚀 Gửi ngay'}
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
