import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Ban, Copy, Monitor, Plus, Smartphone } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { InputField } from '../../components/fields/InputField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { formatDateTime } from '../../admin/catalogLabels';
import { DEVICE_TYPES, type DeviceTokenDto } from './types';
import { Modal, PageHeader, StatusBadge } from '../ui';
import './notifications.css';

/** Nhãn loại thiết bị: chữ thuần, icon là SVG bên cạnh. */
function deviceName(value: number | string | undefined | null): string {
  return Number(value) === 1 ? 'Trình duyệt' : Number(value) === 0 ? 'Ứng dụng' : 'Chưa nhận diện';
}

export function DeviceTokensPage() {
  const confirm = useConfirm();
  const [tokens, setTokens] = useState<DeviceTokenDto[]>([]);
  const [loading, setLoading] = useState(true);
  // Trước đây lỗi tải và lỗi thao tác đi qua alert(): chặn cả tab, không copy
  // được, không có nút thử lại.
  const [error, setError] = useState<string | null>(null);

  const [registerOpen, setRegisterOpen] = useState(false);
  const [token, setToken] = useState('');
  const [deviceType, setDeviceType] = useState(0);
  const [platform, setPlatform] = useState('android');
  const [appVersion, setAppVersion] = useState('1.0.0');
  const [busy, setBusy] = useState(false);
  // Lỗi của form nằm trong hộp thoại: banner trang bị backdrop (z-index 1000)
  // che mất.
  const [registerError, setRegisterError] = useState<string | null>(null);

  // Một hàng đang xóa, không phải cả trang: trước đây bấm hai lần là hai
  // request DELETE. `busyRef` giữ cờ đóng hộp thoại ổn định qua ref vì Modal
  // chạy lại effect bẫy focus mỗi khi `onClose` đổi phiên bản.
  const [pending, setPending] = useState<Set<string>>(() => new Set());
  const busyRef = useRef(false);
  const [copiedId, setCopiedId] = useState<string | null>(null);

  const markPending = useCallback((id: string, on: boolean) => {
    setPending((prev) => {
      const next = new Set(prev);
      if (on) next.add(id);
      else next.delete(id);
      return next;
    });
  }, []);

  const closeRegister = useCallback(() => {
    if (busyRef.current) return;
    setRegisterOpen(false);
  }, []);

  const loadTokens = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<DeviceTokenDto[]>('/api/device-tokens');
      setTokens(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tải được danh sách thiết bị');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadTokens();
  }, [loadTokens]);

  const openRegister = () => {
    setToken('');
    setDeviceType(0);
    setPlatform('android');
    setAppVersion('1.0.0');
    setRegisterError(null);
    setRegisterOpen(true);
  };

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    if (busyRef.current || !token.trim()) return;
    setBusy(true);
    busyRef.current = true;
    try {
      await apiFetch('/api/device-tokens', {
        method: 'POST',
        body: JSON.stringify({ token: token.trim(), deviceType, platform, appVersion }),
      });
      setRegisterOpen(false);
      loadTokens();
    } catch (err) {
      setRegisterError(
        'Đăng ký token thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  };

  const handleDeactivate = async (t: DeviceTokenDto) => {
    if (pending.has(t.id)) return;
    // Đánh dấu trước khi await hộp xác nhận: nếu chờ xong mới bật cờ thì hai
    // cú bấm trong lúc hộp thoại đang mở vẫn lọt qua và gửi hai DELETE.
    markPending(t.id, true);
    try {
      if (
        !(await confirm({
          title: 'Vô hiệu hóa thiết bị?',
          description: 'Thiết bị này sẽ không còn nhận thông báo đẩy.',
          confirmLabel: 'Vô hiệu hóa',
          tone: 'danger',
        }))
      )
        return;
      setError(null);
      await apiFetch(`/api/device-tokens/${encodeURIComponent(t.id)}`, { method: 'DELETE' });
      loadTokens();
    } catch (err) {
      setError(
        'Vô hiệu hóa thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
    } finally {
      markPending(t.id, false);
    }
  };

  const copyToken = async (t: DeviceTokenDto) => {
    try {
      await navigator.clipboard.writeText(t.tokenHint);
      setCopiedId(t.id);
      window.setTimeout(() => {
        setCopiedId((current) => (current === t.id ? null : current));
      }, 2000);
    } catch {
      setError('Không chép được token — hãy chọn nội dung và sao chép thủ công.');
    }
  };

  const mobileCount = tokens.filter((t) => Number(t.deviceType) === 0).length;
  const webCount = tokens.filter((t) => Number(t.deviceType) === 1).length;

  const columns: DataTableColumn<DeviceTokenDto>[] = [
    {
      key: 'device',
      header: 'Thiết bị',
      render: (t) => (
        <div className="flex items-center gap-2">
          {Number(t.deviceType) === 0 ? (
            <Smartphone className="t-ic" aria-hidden="true" />
          ) : (
            <Monitor className="t-ic" aria-hidden="true" />
          )}
          <div>
            <div className="t-cell-main">
              {deviceName(t.deviceType)} · {t.platform || '—'}
            </div>
            <div className="t-cell-sub">App v{t.appVersion || '—'}</div>
          </div>
        </div>
      ),
    },
    {
      key: 'token',
      header: 'Token thiết bị (đã che)',
      render: (t) => (
        // API chỉ cung cấp tokenHint đã che; chỉ sao chép chính gợi ý đó.
        <div className="flex flex-wrap items-center gap-2">
          <span className="ntf-token" title={t.tokenHint}>
            {t.tokenHint}
          </span>
          {copiedId === t.id ? (
            <StatusBadge tone="success">Đã chép</StatusBadge>
          ) : (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => void copyToken(t)}
              aria-label={`Chép gợi ý token của thiết bị ${deviceName(t.deviceType)}`}
            >
              <Copy className="t-ic t-ic-s" aria-hidden="true" /> Chép
            </button>
          )}
        </div>
      ),
    },
    {
      key: 'lastUsed',
      header: 'Sử dụng gần nhất',
      render: (t) =>
        t.lastUsedAt ? (
          <time className="t-cell-sub" dateTime={t.lastUsedAt}>
            {formatDateTime(t.lastUsedAt)}
          </time>
        ) : (
          // API trả null cho thiết bị chưa từng nhận thông báo: đừng in 01/01/1970.
          <span className="t-cell-sub">Chưa dùng</span>
        ),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (t) => (
        <button
          type="button"
          className="btn btn-danger btn-sm"
          onClick={() => void handleDeactivate(t)}
          disabled={pending.has(t.id)}
        >
          <Ban className="t-ic t-ic-s" aria-hidden="true" />
          {pending.has(t.id) ? 'Đang vô hiệu hóa…' : 'Vô hiệu hóa'}
        </button>
      ),
    },
  ];

  return (
    <section className="t-stack ntf-page">
      <PageHeader
        eyebrow="Thông báo"
        title="Thiết bị nhận tin"
        description="Thiết bị đang nhận thông báo đẩy, token và thời điểm dùng gần nhất — vô hiệu hóa khi không còn dùng."
        actions={
          <button className="btn btn-accent" onClick={openRegister}>
            <Plus className="t-ic t-ic-s" aria-hidden="true" /> Đăng ký thiết bị
          </button>
        }
      />

      <div className="t-kpis" aria-label="Thống kê thiết bị">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng thiết bị</span>
          <strong className="t-kpi-v">
            {loading || error ? '—' : tokens.length.toLocaleString('vi-VN')}
          </strong>
          <span className="t-kpi-d">Đang hoạt động</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Di động</span>
          <strong className="t-kpi-v">
            {loading || error ? '—' : mobileCount.toLocaleString('vi-VN')}
          </strong>
          <span className="t-kpi-d">Thiết bị Mobile</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Web</span>
          <strong className="t-kpi-v">
            {loading || error ? '—' : webCount.toLocaleString('vi-VN')}
          </strong>
          <span className="t-kpi-d">Thiết bị trình duyệt</span>
        </div>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <DataTable
        title="Danh sách thiết bị đang hoạt động"
        subtitle="Token đã vô hiệu hóa sẽ không hiển thị ở đây"
        actions={
          <button className="btn btn-secondary" onClick={loadTokens}>
            Làm mới
          </button>
        }
        columns={columns}
        rows={tokens}
        rowKey={(t) => t.id}
        loading={loading}
        loadingText="Đang tải thiết bị..."
        emptyMessage="Chưa có thiết bị nhận tin"
      />

      <div className="ntf-token-notice">
        <strong>Bảo vệ token thiết bị</strong>
        <p>
          Danh sách chỉ hiển thị thiết bị đang hoạt động. Token được che trên giao diện; nút Chép
          chỉ sao chép gợi ý token.
        </p>
      </div>

      <Modal
        open={registerOpen}
        onClose={closeRegister}
        title="Đăng ký thiết bị mới"
        description="Thêm token FCM để thiết bị nhận được thông báo đẩy."
        size="form"
        footer={
          <>
            <button type="button" className="btn btn-secondary" onClick={closeRegister}>
              Hủy
            </button>
            <button
              type="submit"
              form="device-token-form"
              className="btn ntf-btn-primary"
              disabled={busy}
            >
              {busy ? 'Đang lưu...' : 'Đăng ký'}
            </button>
          </>
        }
      >
        {registerError && (
          <div className="ui-error-banner" role="alert">
            {registerError}
          </div>
        )}
        <form id="device-token-form" onSubmit={handleRegister}>
          <div className="form-group">
            <label className="form-label" htmlFor="tok-type">
              Loại thiết bị
            </label>
            <select
              id="tok-type"
              className="form-select"
              value={deviceType}
              onChange={(e) => setDeviceType(Number(e.target.value))}
            >
              {DEVICE_TYPES.map((d) => (
                <option key={d.value} value={d.value}>
                  {d.label}
                </option>
              ))}
            </select>
          </div>
          <InputField
            label="FCM Token"
            value={token}
            onChange={(e) => setToken(e.target.value)}
            required
            placeholder="Nhập mã token thiết bị..."
          />
          <div className="ntf-grid-2">
            <InputField
              label="Nền tảng"
              value={platform}
              onChange={(e) => setPlatform(e.target.value)}
              required
              placeholder="android / ios / web"
            />
            <InputField
              label="Phiên bản ứng dụng"
              value={appVersion}
              onChange={(e) => setAppVersion(e.target.value)}
              required
              placeholder="1.0.0"
            />
          </div>
        </form>
      </Modal>
    </section>
  );
}
