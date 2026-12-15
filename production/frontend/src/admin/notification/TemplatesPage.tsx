import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  FileText,
  Globe,
  Mail,
  MessageSquare,
  Plus,
  Save,
  Settings,
  Smartphone,
} from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { DataState, Modal, StatusBadge } from '../ui';
import { AdminButton, AdminSelect, AdminSwitch, AdminTextArea, AdminTextField } from '../ui/arc';
import { EmailHtmlEditor, EmailHtmlPreviewButton } from './EmailHtmlEditor';
import type { TemplateDto, TemplateVersionDto } from './types';
import './notifications.css';

function errorMessage(err: unknown, fallback: string): string {
  return err instanceof Error ? err.message : fallback;
}

export function TemplatesPage() {
  const [templates, setTemplates] = useState<TemplateDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  /** Lỗi thao tác (tạo/sửa/thêm phiên bản/tải phiên bản) — hiện trong modal đang mở. */
  const [formError, setFormError] = useState<string | null>(null);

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
  const [versionsLoading, setVersionsLoading] = useState(false);
  /**
   * Số thứ tự của lần tải versions gần nhất. Đóng modal rồi mở template khác trong
   * lúc request còn bay thì phản hồi cũ không được ghi vào danh sách đang hiện.
   */
  const versionsSeqRef = useRef(0);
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
      setError(err instanceof Error ? err.message : 'Không tải được danh sách mẫu thông báo');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadTemplates();
  }, [loadTemplates]);

  /**
   * Đóng modal. `useCallback` là bắt buộc: `Modal` dùng `onClose` làm dependency của
   * effect bẫy focus, một hàm inline mới mỗi lần render sẽ hoàn/trả focus sau MỖI
   * ký tự người dùng gõ.
   */
  const closeModal = useCallback(() => {
    setActiveModal(null);
    setFormError(null);
  }, []);

  const openCreate = () => {
    setCode('');
    setName('');
    setCreatePush(true);
    setCreateEmail(false);
    setCreateSms(false);
    setFormError(null);
    setActiveModal('create');
  };

  const openEdit = (t: TemplateDto) => {
    setSelected(t);
    setEditPush(t.isPushEnabled);
    setEditEmail(t.isEmailEnabled);
    setEditSms(t.isSmsEnabled);
    setFormError(null);
    setActiveModal('edit');
  };

  const openVersions = useCallback(async (t: TemplateDto) => {
    const seq = ++versionsSeqRef.current;
    setSelected(t);
    // Xoá danh sách cũ TRƯỚC khi mở: giữ lại thì versions của template vừa chọn
    // nhấp nháy dưới tiêu đề của template mới.
    setVersions([]);
    setVersionsLoading(true);
    setFormError(null);
    setAddVersionOpen(false);
    setActiveModal('versions');
    try {
      const data = await apiFetch<TemplateVersionDto[]>(
        `/api/notification-templates/${t.id}/versions`
      );
      if (seq === versionsSeqRef.current) setVersions(data);
    } catch (err) {
      if (seq === versionsSeqRef.current) {
        setFormError('Không tải được phiên bản: ' + errorMessage(err, 'lỗi không xác định'));
      }
    } finally {
      if (seq === versionsSeqRef.current) setVersionsLoading(false);
    }
  }, []);

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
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
      closeModal();
      loadTemplates();
    } catch (err) {
      setFormError('Tạo mẫu thông báo thất bại: ' + errorMessage(err, 'lỗi không xác định'));
    }
  };

  const handleUpdate = async () => {
    if (!selected) return;
    setFormError(null);
    try {
      await apiFetch(`/api/notification-templates/${selected.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          isPushEnabled: editPush,
          isEmailEnabled: editEmail,
          isSmsEnabled: editSms,
        }),
      });
      closeModal();
      loadTemplates();
    } catch (err) {
      setFormError('Cập nhật thất bại: ' + errorMessage(err, 'lỗi không xác định'));
    }
  };

  const resetVersionForm = () => {
    setVPushTitle('');
    setVPushContent('');
    setVPushImageUrl('');
    setVEmailSubject('');
    setVEmailHtml('');
    setVEmailImage('');
    setVSmsText('');
    setVVariables('');
    setVLanguage('vi');
  };

  const toggleAddVersion = () => {
    setFormError(null);
    resetVersionForm();
    setAddVersionOpen((open) => !open);
  };

  const handleAddVersion = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selected) return;
    setVersionBusy(true);
    setFormError(null);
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
      resetVersionForm();
      openVersions(selected);
    } catch (err) {
      setFormError('Thêm version thất bại: ' + errorMessage(err, 'lỗi không xác định'));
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
      header: 'Mã mẫu',
      render: (t) => (
        <div>
          <div className="t-cell-main">{t.code}</div>
          <div className="t-cell-sub">{t.name}</div>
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
        <div className="ntf-row-actions">
          <AdminButton
            variant="secondary"
            size="sm"
            type="button"
            onClick={() => openEdit(t)}
          >
            <Settings size={14} aria-hidden="true" />
            Kênh gửi
          </AdminButton>
          <AdminButton
            variant="secondary"
            size="sm"
            type="button"
            onClick={() => void openVersions(t)}
          >
            <FileText size={14} aria-hidden="true" />
            Phiên bản
          </AdminButton>
        </div>
      ),
    },
  ];

  const modalError = formError ? (
    <div className="ui-error-banner" role="alert">
      {formError}
    </div>
  ) : null;

  return (
    <section className="t-stack ntf-page" aria-labelledby="notification-templates-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="notification-templates-title">
            Mẫu hệ thống
          </h2>
          <p className="page-subtitle">
            Quản lý mẫu và phiên bản cho thông báo tài khoản/nền tảng. Mẫu mặc định và riêng sự kiện
            nằm ở Cấu hình thông báo sự kiện.
          </p>
        </div>
        <AdminButton variant="primary" type="button" onClick={openCreate}>
          <Plus size={16} aria-hidden="true" />
          Tạo mẫu
        </AdminButton>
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

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      {/* Lỗi thao tác chỉ thuộc về modal đang mở; ở mức trang là lưới an toàn. */}
      {!activeModal && modalError}

      <DataTable
        title="Danh sách mẫu thông báo"
        subtitle="Tạo mẫu, cấu hình kênh gửi và quản lý phiên bản nội dung"
        actions={
          <AdminButton variant="secondary" type="button" onClick={loadTemplates}>
            Làm mới
          </AdminButton>
        }
        columns={columns}
        rows={templates}
        rowKey={(t) => t.id}
        loading={loading}
        loadingText="Đang tải mẫu thông báo…"
        emptyMessage="Chưa có mẫu thông báo nào"
      />

      {/* Create template modal */}
      <Modal
        open={activeModal === 'create'}
        onClose={closeModal}
        title="Tạo mẫu thông báo"
        description="Mã mẫu là khóa cố định để gửi thông báo."
        size="form"
        footer={
          <>
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="submit" form="ntf-create-form">
              Tạo mẫu
            </AdminButton>
          </>
        }
      >
        <form id="ntf-create-form" onSubmit={handleCreate}>
          {modalError}
          <AdminTextField
            label="Mã mẫu"
            value={code}
            onChange={(e) => setCode(e.target.value)}
            required
            placeholder="Ví dụ: ORDER_PAID"
            description="Mã duy nhất, nên dùng chữ hoa + gạch dưới"
          />
          <AdminTextField
            label="Tên mẫu"
            value={name}
            onChange={(e) => setName(e.target.value)}
            required
            placeholder="Ví dụ: Đơn hàng đã thanh toán"
          />
          <AdminSwitch
            id="create-push"
            label="Bật kênh Push"
            checked={createPush}
            onCheckedChange={setCreatePush}
          />
          <AdminSwitch
            id="create-email"
            label="Bật kênh Email"
            checked={createEmail}
            onCheckedChange={setCreateEmail}
          />
          <AdminSwitch
            id="create-sms"
            label="Bật kênh SMS"
            checked={createSms}
            onCheckedChange={setCreateSms}
          />
        </form>
      </Modal>

      {/* Edit channel config modal */}
      <Modal
        open={activeModal === 'edit'}
        onClose={closeModal}
        title={`Cấu hình kênh — ${selected?.code ?? ''}`}
        description="Bật hoặc tắt kênh gửi cho mẫu này."
        size="form"
        footer={
          <>
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="button" onClick={handleUpdate}>
              Lưu cấu hình
            </AdminButton>
          </>
        }
      >
        {modalError}
        <AdminSwitch
          id="edit-push"
          label="Bật kênh Push"
          checked={editPush}
          onCheckedChange={setEditPush}
        />
        <AdminSwitch
          id="edit-email"
          label="Bật kênh Email"
          checked={editEmail}
          onCheckedChange={setEditEmail}
        />
        <AdminSwitch
          id="edit-sms"
          label="Bật kênh SMS"
          checked={editSms}
          onCheckedChange={setEditSms}
        />
      </Modal>

      {/* Versions modal */}
      <Modal
        open={activeModal === 'versions'}
        onClose={closeModal}
        title={`Phiên bản — ${selected?.code ?? ''}`}
        description="Mỗi lần gửi dùng phiên bản mới nhất; phiên bản cũ giữ lại để đối chiếu."
        size="lg"
        footer={
          <>
            <AdminButton
              variant="secondary"
              type="button"
              aria-expanded={addVersionOpen}
              aria-controls={addVersionOpen ? 'ntf-add-version-form' : undefined}
              onClick={toggleAddVersion}
            >
              {addVersionOpen ? (
                'Đóng form'
              ) : (
                <>
                  <Plus size={14} aria-hidden="true" />
                  Thêm phiên bản
                </>
              )}
            </AdminButton>
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Đóng
            </AdminButton>
          </>
        }
      >
        {modalError}

        {addVersionOpen && (
          <form id="ntf-add-version-form" onSubmit={handleAddVersion} className="ntf-version-form">
            <h4 className="ntf-version-form-t">Nội dung phiên bản mới</h4>
            <div className="ntf-grid-2">
              <AdminTextField
                label="Tiêu đề push"
                value={vPushTitle}
                onChange={(e) => setVPushTitle(e.target.value)}
              />
              <AdminTextField
                label="Ảnh push (URL)"
                value={vPushImageUrl}
                onChange={(e) => setVPushImageUrl(e.target.value)}
              />
            </div>
            <AdminTextArea
              id="v-push-content"
              label="Nội dung push"
              value={vPushContent}
              onChange={(e) => setVPushContent(e.target.value)}
            />
            <div className="ntf-grid-2">
              <AdminTextField
                label="Tiêu đề email"
                value={vEmailSubject}
                onChange={(e) => setVEmailSubject(e.target.value)}
              />
              <AdminTextField
                label="Ảnh nhúng trong email (URL)"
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
            <AdminTextArea
              id="v-sms"
              label="Nội dung SMS"
              value={vSmsText}
              onChange={(e) => setVSmsText(e.target.value)}
            />
            <div className="ntf-grid-2">
              <AdminTextField
                label="Biến (phân cách bằng dấu phẩy)"
                value={vVariables}
                onChange={(e) => setVVariables(e.target.value)}
                placeholder="Username, Otp"
              />
              <AdminSelect
                id="v-lang"
                label="Ngôn ngữ"
                value={vLanguage}
                onValueChange={setVLanguage}
                options={[
                  { value: 'vi', label: 'Tiếng Việt' },
                  { value: 'en', label: 'English' },
                ]}
              />
            </div>
            <div className="ntf-version-form-actions">
              <AdminButton variant="primary" type="submit" loading={versionBusy}>
                {versionBusy ? (
                  'Đang lưu...'
                ) : (
                  <>
                    <Save size={14} aria-hidden="true" />
                    Lưu phiên bản
                  </>
                )}
              </AdminButton>
            </div>
          </form>
        )}

        {versionsLoading ? (
          <DataState tone="loading" title="Đang tải phiên bản…" />
        ) : versions.length === 0 ? (
          <DataState
            tone="empty"
            icon={<FileText size={20} aria-hidden="true" />}
            title="Mẫu thông báo chưa có phiên bản nào"
            description="Thêm phiên bản đầu tiên để soạn nội dung gửi."
          />
        ) : (
          <ul className="ntf-version-list">
            {versions.map((v) => (
              <li className="ntf-version-row" key={v.id}>
                <div className="ntf-version-head">
                  <strong>
                    <span className="badge badge-active">v{v.version}</span>{' '}
                    {v.pushTitle || v.emailSubject || '(không có tiêu đề)'}
                    {/* API không có cờ published/draft cho version; bản đang có hiệu lực
                        là version mà template đang trỏ tới (`currentVersion`). */}
                    {v.version === selected?.currentVersion ? (
                      <StatusBadge tone="success">Đang dùng</StatusBadge>
                    ) : null}
                  </strong>
                  <span className="ntf-version-meta">
                    <Globe size={13} aria-hidden="true" />
                    {v.language ?? 'vi'} ·{' '}
                    {v.variables?.length ? `biến: ${v.variables.join(', ')}` : 'không có biến'}
                  </span>
                </div>
                <div className="ntf-version-content">
                  <div className="ntf-version-line">
                    <Smartphone size={13} aria-hidden="true" />
                    <span className="ntf-version-text">Push: {v.pushContent || '—'}</span>
                  </div>
                  <div className="ntf-version-line">
                    <Mail size={13} aria-hidden="true" />
                    <span className="ntf-version-text">
                      Email: {v.emailSubject || '—'} · {v.emailHtmlContent ? '(có HTML)' : ''}
                    </span>
                  </div>
                  {v.emailHtmlContent ? (
                    <EmailHtmlPreviewButton
                      html={v.emailHtmlContent}
                      label="Xem trước email"
                      title={`Email phiên bản ${v.version}`}
                    />
                  ) : null}
                  <div className="ntf-version-line">
                    <MessageSquare size={13} aria-hidden="true" />
                    <span className="ntf-version-text">SMS: {v.smsTextContent || '—'}</span>
                  </div>
                </div>
              </li>
            ))}
          </ul>
        )}
      </Modal>
    </section>
  );
}
