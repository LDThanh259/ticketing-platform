import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { InputField } from '../../components/fields/InputField';
import { SwitchField } from '../../components/fields/SwitchField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { EmailHtmlEditor, EmailHtmlPreviewButton } from './EmailHtmlEditor';
import type { TemplateDto, TemplateVersionDto } from './types';
import './notifications.css';

export function TemplatesPage() {
  const [templates, setTemplates] = useState<TemplateDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [activeModal, setActiveModal] = useState<'create' | 'edit' | 'versions' | null>(null);
  const [selected, setSelected] = useState<TemplateDto | null>(null);

  // Create form
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [createPush, setCreatePush] = useState(true);
  const [createEmail, setCreateEmail] = useState(false);
  const [createSms, setCreateSms] = useState(false);

  // Edit (channel config) form
  const [editPush, setEditPush] = useState(false);
  const [editEmail, setEditEmail] = useState(false);
  const [editSms, setEditSms] = useState(false);

  // Versions
  const [versions, setVersions] = useState<TemplateVersionDto[]>([]);
  const [addVersionOpen, setAddVersionOpen] = useState(false);
  const [vPushTitle, setVPushTitle] = useState('');
  const [vPushContent, setVPushContent] = useState('');
  const [vPushImageUrl, setVPushImageUrl] = useState('');
  const [vEmailSubject, setVEmailSubject] = useState('');
  const [vEmailHtml, setVEmailHtml] = useState('');
  const [vEmailImage, setVEmailImage] = useState('');
  const [vSmsText, setVSmsText] = useState('');
  const [vVariables, setVVariables] = useState('');
  const [vLanguage, setVLanguage] = useState('vi');
  const [versionBusy, setVersionBusy] = useState(false);

  const loadTemplates = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<TemplateDto[]>('/api/notification-templates');
      setTemplates(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tải được danh sách template');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadTemplates();
  }, [loadTemplates]);

  const openCreate = () => {
    setCode('');
    setName('');
    setCreatePush(true);
    setCreateEmail(false);
    setCreateSms(false);
    setActiveModal('create');
  };

  const openEdit = (t: TemplateDto) => {
    setSelected(t);
    setEditPush(t.isPushEnabled);
    setEditEmail(t.isEmailEnabled);
    setEditSms(t.isSmsEnabled);
    setActiveModal('edit');
  };

  const openVersions = async (t: TemplateDto) => {
    setSelected(t);
    setAddVersionOpen(false);
    setActiveModal('versions');
    try {
      const data = await apiFetch<TemplateVersionDto[]>(
        `/api/notification-templates/${t.id}/versions`
      );
      setVersions(data);
    } catch (err) {
      alert(
        'Không tải được versions: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await apiFetch('/api/notification-templates', {
        method: 'POST',
        body: JSON.stringify({
          code: code.trim(),
          name: name.trim(),
          isPushEnabled: createPush,
          isEmailEnabled: createEmail,
          isSmsEnabled: createSms,
        }),
      });
      setActiveModal(null);
      loadTemplates();
    } catch (err) {
      alert(
        'Tạo template thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    }
  };

  const handleUpdate = async () => {
    if (!selected) return;
    try {
      await apiFetch(`/api/notification-templates/${selected.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          isPushEnabled: editPush,
          isEmailEnabled: editEmail,
          isSmsEnabled: editSms,
        }),
      });
      setActiveModal(null);
      loadTemplates();
    } catch (err) {
      alert('Cập nhật thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định'));
    }
  };

  const handleAddVersion = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selected) return;
    setVersionBusy(true);
    try {
      await apiFetch(`/api/notification-templates/${selected.id}/versions`, {
        method: 'POST',
        body: JSON.stringify({
          pushTitle: vPushTitle,
          pushContent: vPushContent,
          pushImageUrl: vPushImageUrl,
          emailSubject: vEmailSubject,
          emailHtmlContent: vEmailHtml,
          emailInlineImageUrl: vEmailImage,
          smsTextContent: vSmsText,
          variables: vVariables
            .split(',')
            .map((v) => v.trim())
            .filter(Boolean),
          language: vLanguage,
        }),
      });
      setAddVersionOpen(false);
      setVPushTitle('');
      setVPushContent('');
      setVPushImageUrl('');
      setVEmailSubject('');
      setVEmailHtml('');
      setVEmailImage('');
      setVSmsText('');
      setVVariables('');
      setVLanguage('vi');
      openVersions(selected);
    } catch (err) {
      alert(
        'Thêm version thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      setVersionBusy(false);
    }
  };

  const activeCount = templates.filter((t) => t.isActive).length;
  const pushCount = templates.filter((t) => t.isPushEnabled).length;
  const emailCount = templates.filter((t) => t.isEmailEnabled).length;

  const channelTags = (t: TemplateDto) => (
    <div className="ntf-channel-tags">
      <span className={`ntf-channel ${t.isPushEnabled ? 'ntf-channel-push' : 'ntf-channel-off'}`}>
        Push
      </span>
      <span className={`ntf-channel ${t.isEmailEnabled ? 'ntf-channel-email' : 'ntf-channel-off'}`}>
        Email
      </span>
      <span className={`ntf-channel ${t.isSmsEnabled ? 'ntf-channel-sms' : 'ntf-channel-off'}`}>
        SMS
      </span>
    </div>
  );

  const columns: DataTableColumn<TemplateDto>[] = [
    {
      key: 'code',
      header: 'Mã template',
      render: (t) => (
        <div>
          <div style={{ fontWeight: 600 }}>{t.code}</div>
          <div style={{ fontSize: '0.78rem', color: 'var(--text-muted)' }}>{t.name}</div>
        </div>
      ),
    },
    {
      key: 'version',
      header: 'Phiên bản',
      render: (t) => <span className="badge badge-active">v{t.currentVersion}</span>,
    },
    {
      key: 'active',
      header: 'Trạng thái',
      render: (t) =>
        t.isActive ? (
          <span className="badge badge-active">Hoạt động</span>
        ) : (
          <span className="badge badge-disabled">Tắt</span>
        ),
    },
    {
      key: 'channels',
      header: 'Kênh gửi',
      render: channelTags,
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (t) => (
        <div style={{ display: 'flex', gap: '0.4rem' }}>
          <button
            className="btn btn-secondary"
            style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
            onClick={() => openEdit(t)}
          >
            ⚙️ Kênh gửi
          </button>
          <button
            className="btn btn-secondary"
            style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
            onClick={() => openVersions(t)}
          >
            📑 Phiên bản
          </button>
        </div>
      ),
    },
  ];

  return (
    <section className="t-stack ntf-page" aria-labelledby="notification-templates-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="notification-templates-title">
            Mẫu hệ thống
          </h2>
          <p className="page-subtitle">
            Quản lý template và phiên bản cho thông báo tài khoản/nền tảng. Mẫu mặc định và riêng sự kiện nằm ở Cấu hình thông báo sự kiện.
          </p>
        </div>
        <button className="btn btn-accent" onClick={openCreate}>
          Tạo mẫu
        </button>
      </div>

      <div className="t-kpis" aria-label="Thống kê mẫu thông báo">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng mẫu</span>
          <strong className="t-kpi-v">{templates.length.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Trong danh mục</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang hoạt động</span>
          <strong className="t-kpi-v">{activeCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Có thể sử dụng</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Bật Push</span>
          <strong className="t-kpi-v">{pushCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Mẫu có kênh Push</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Bật Email</span>
          <strong className="t-kpi-v">{emailCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Mẫu có kênh Email</span>
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Danh sách template"
        subtitle="Tạo mới, cấu hình kênh gửi và quản lý phiên bản nội dung"
        actions={
          <button className="btn btn-secondary" onClick={loadTemplates}>
            Làm mới
          </button>
        }
        columns={columns}
        rows={templates}
        rowKey={(t) => t.id}
        loading={loading}
        loadingText="Đang tải template..."
        emptyMessage="Chưa có template nào"
      />

      {/* Create template modal */}
      {activeModal === 'create' && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>➕ Tạo template mới</h3>
            <form onSubmit={handleCreate}>
              <InputField
                label="Mã template (Code)"
                value={code}
                onChange={(e) => setCode(e.target.value)}
                required
                placeholder="e.g. ORDER_PAID"
                hint="Mã duy nhất, nên dùng chữ hoa + gạch dưới"
              />
              <InputField
                label="Tên template"
                value={name}
                onChange={(e) => setName(e.target.value)}
                required
                placeholder="e.g. Đơn hàng đã thanh toán"
              />
              <div className="form-group">
                <SwitchField
                  id="create-push"
                  label="Bật kênh Push"
                  checked={createPush}
                  onChange={setCreatePush}
                />
              </div>
              <div className="form-group">
                <SwitchField
                  id="create-email"
                  label="Bật kênh Email"
                  checked={createEmail}
                  onChange={setCreateEmail}
                />
              </div>
              <div className="form-group">
                <SwitchField
                  id="create-sms"
                  label="Bật kênh SMS"
                  checked={createSms}
                  onChange={setCreateSms}
                />
              </div>
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'flex-end',
                  gap: '0.5rem',
                  marginTop: '1.5rem',
                }}
              >
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setActiveModal(null)}
                >
                  Hủy
                </button>
                <button type="submit" className="btn ntf-btn-primary">
                  Tạo template
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Edit channel config modal */}
      {activeModal === 'edit' && selected && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>⚙️ Cấu hình kênh — {selected.code}</h3>
            <div className="form-group">
              <SwitchField
                id="edit-push"
                label="Bật kênh Push"
                checked={editPush}
                onChange={setEditPush}
              />
            </div>
            <div className="form-group">
              <SwitchField
                id="edit-email"
                label="Bật kênh Email"
                checked={editEmail}
                onChange={setEditEmail}
              />
            </div>
            <div className="form-group">
              <SwitchField
                id="edit-sms"
                label="Bật kênh SMS"
                checked={editSms}
                onChange={setEditSms}
              />
            </div>
            <div
              style={{
                display: 'flex',
                justifyContent: 'flex-end',
                gap: '0.5rem',
                marginTop: '1.5rem',
              }}
            >
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Hủy
              </button>
              <button className="btn ntf-btn-primary" onClick={handleUpdate}>
                Lưu cấu hình
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Versions modal */}
      {activeModal === 'versions' && selected && (
        <div className="modal-backdrop">
          <div className="modal ntf-modal-wide">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <h3>📑 Phiên bản — {selected.code}</h3>
              <button
                className="btn ntf-btn-primary"
                style={{ padding: '0.4rem 0.9rem', fontSize: '0.8rem' }}
                onClick={() => {
                  setVPushTitle('');
                  setVPushContent('');
                  setVPushImageUrl('');
                  setVEmailSubject('');
                  setVEmailHtml('');
                  setVEmailImage('');
                  setVSmsText('');
                  setVVariables('');
                  setVLanguage('vi');
                  setAddVersionOpen((open) => !open);
                }}
              >
                {addVersionOpen ? '− Đóng form' : '＋ Thêm phiên bản'}
              </button>
            </div>

            {addVersionOpen && (
              <form
                onSubmit={handleAddVersion}
                style={{
                  border: '1px dashed rgba(255,122,24,0.5)',
                  borderRadius: 12,
                  padding: '1rem',
                  margin: '0.75rem 0 1.25rem',
                }}
              >
                <h4 style={{ margin: '0 0 0.75rem', fontSize: '0.95rem' }}>
                  Nội dung phiên bản mới
                </h4>
                <div className="ntf-grid-2">
                  <InputField
                    label="Push Title"
                    value={vPushTitle}
                    onChange={(e) => setVPushTitle(e.target.value)}
                  />
                  <InputField
                    label="Push Image URL"
                    value={vPushImageUrl}
                    onChange={(e) => setVPushImageUrl(e.target.value)}
                  />
                </div>
                <div className="form-group">
                  <label className="form-label" htmlFor="v-push-content">
                    Push Content
                  </label>
                  <textarea
                    id="v-push-content"
                    className="form-input"
                    value={vPushContent}
                    onChange={(e) => setVPushContent(e.target.value)}
                  />
                </div>
                <div className="ntf-grid-2">
                  <InputField
                    label="Email Subject"
                    value={vEmailSubject}
                    onChange={(e) => setVEmailSubject(e.target.value)}
                  />
                  <InputField
                    label="Email Inline Image URL"
                    value={vEmailImage}
                    onChange={(e) => setVEmailImage(e.target.value)}
                  />
                </div>
                <EmailHtmlEditor
                  id="v-email-html"
                  label="Nội dung email (HTML)"
                  value={vEmailHtml}
                  onChange={setVEmailHtml}
                />
                <div className="form-group">
                  <label className="form-label" htmlFor="v-sms">
                    SMS Text Content
                  </label>
                  <textarea
                    id="v-sms"
                    className="form-input"
                    value={vSmsText}
                    onChange={(e) => setVSmsText(e.target.value)}
                  />
                </div>
                <div className="ntf-grid-2">
                  <InputField
                    label="Biến (phân cách bằng dấu phẩy)"
                    value={vVariables}
                    onChange={(e) => setVVariables(e.target.value)}
                    placeholder="Username, Otp"
                  />
                  <div className="form-group">
                    <label className="form-label" htmlFor="v-lang">
                      Ngôn ngữ
                    </label>
                    <select
                      id="v-lang"
                      className="form-select"
                      value={vLanguage}
                      onChange={(e) => setVLanguage(e.target.value)}
                    >
                      <option value="vi">🇻🇳 Tiếng Việt</option>
                      <option value="en">🇬🇧 English</option>
                    </select>
                  </div>
                </div>
                <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '0.75rem' }}>
                  <button type="submit" className="btn ntf-btn-primary" disabled={versionBusy}>
                    {versionBusy ? 'Đang lưu...' : '💾 Lưu phiên bản'}
                  </button>
                </div>
              </form>
            )}

            {versions.length === 0 ? (
              <div className="ui-data-table-empty">Template chưa có phiên bản nào</div>
            ) : (
              versions.map((v) => (
                <div className="ntf-version-row" key={v.id}>
                  <div className="ntf-version-head">
                    <strong>
                      <span className="badge badge-active">v{v.version}</span>{' '}
                      {v.pushTitle || v.emailSubject || '(không có tiêu đề)'}
                    </strong>
                    <span className="ntf-version-meta">
                      🌐 {v.language ?? 'vi'} ·{' '}
                      {v.variables?.length ? `biến: ${v.variables.join(', ')}` : 'không có biến'}
                    </span>
                  </div>
                  <div className="ntf-version-content">
                    <div>📲 Push: {v.pushContent || '—'}</div>
                    <div>
                      📧 Email: {v.emailSubject || '—'} · {v.emailHtmlContent ? '(có HTML)' : ''}
                    </div>
                    {v.emailHtmlContent ? (
                      <EmailHtmlPreviewButton
                        html={v.emailHtmlContent}
                        label="Xem trước email"
                        title={`Email phiên bản ${v.version}`}
                      />
                    ) : null}
                    <div>💬 SMS: {v.smsTextContent || '—'}</div>
                  </div>
                </div>
              ))
            )}

            <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '1.25rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Đóng
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
