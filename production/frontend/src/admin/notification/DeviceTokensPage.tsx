import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
import { InputField } from '../../components/fields/InputField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { DEVICE_TYPES, deviceTypeLabel, type DeviceTokenDto } from './types';
import './notifications.css';

export function DeviceTokensPage() {
  const [tokens, setTokens] = useState<DeviceTokenDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [registerOpen, setRegisterOpen] = useState(false);
  const [token, setToken] = useState('');
  const [deviceType, setDeviceType] = useState(0);
  const [platform, setPlatform] = useState('android');
  const [appVersion, setAppVersion] = useState('1.0.0');
  const [busy, setBusy] = useState(false);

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
    setRegisterOpen(true);
  };

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      await apiFetch('/api/device-tokens', {
        method: 'POST',
        body: JSON.stringify({ token: token.trim(), deviceType, platform, appVersion }),
      });
      setRegisterOpen(false);
      loadTokens();
    } catch (err) {
      alert('Đăng ký token thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định'));
    } finally {
      setBusy(false);
    }
  };

  const handleDeactivate = async (t: DeviceTokenDto) => {
    if (!confirm('Vô hiệu hóa thiết bị này? Không còn nhận push notification trên thiết bị này.')) {
      return;
    }
    try {
      await apiFetch(`/api/device-tokens/${encodeURIComponent(t.token)}`, { method: 'DELETE' });
      loadTokens();
    } catch (err) {
      alert('Vô hiệu hóa thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định'));
    }
  };

  const mobileCount = tokens.filter((t) => Number(t.deviceType) === 0).length;
  const webCount = tokens.filter((t) => Number(t.deviceType) === 1).length;

  const columns: DataTableColumn<DeviceTokenDto>[] = [
    {
      key: 'device',
      header: 'Thiết bị',
      render: (t) => (
        <div style={{ display: 'flex', alignItems: 'center', gap: '0.6rem' }}>
          <span className="ntf-device-icon">
            {Number(t.deviceType) === 0 ? '📱' : '🖥️'}
          </span>
          <div>
            <div style={{ fontWeight: 600 }}>
              {deviceTypeLabel(t.deviceType)} · {t.platform || '—'}
            </div>
            <div className="ntf-muted">App v{t.appVersion || '—'}</div>
          </div>
        </div>
      ),
    },
    {
      key: 'token',
      header: 'FCM Token',
      render: (t) => <span className="ntf-token" title={t.token}>{t.token}</span>,
    },
    {
      key: 'lastUsed',
      header: 'Sử dụng gần nhất',
      render: (t) => (
        <span style={{ fontSize: '0.82rem' }}>
          {new Date(t.lastUsedAt).toLocaleString('vi-VN')}
        </span>
      ),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (t) => (
        <button
          className="btn btn-danger"
          style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
          onClick={() => handleDeactivate(t)}
        >
          ⛔ Vô hiệu hóa
        </button>
      ),
    },
  ];

  return (
    <div className="ntf-page">
      <div className="ntf-hero">
        <div>
          <h2 className="ntf-hero-title">📲 Thiết bị & FCM Token</h2>
          <div className="ntf-hero-sub">
            Quản lý thiết bị nhận push notification của tài khoản admin
          </div>
        </div>
        <button className="btn ntf-btn-primary" onClick={openRegister}>
          ➕ Đăng ký thiết bị
        </button>
      </div>

      <div className="stat-grid">
        <div className="ntf-stat">
          <MiniStatistics
            name="Tổng thiết bị"
            value={tokens.length.toLocaleString('vi-VN')}
            startContent={<IconBox>📲</IconBox>}
          />
        </div>
        <div className="ntf-stat">
          <MiniStatistics
            name="Mobile"
            value={mobileCount.toLocaleString('vi-VN')}
            startContent={<IconBox>📱</IconBox>}
          />
        </div>
        <div className="ntf-stat">
          <MiniStatistics
            name="Web"
            value={webCount.toLocaleString('vi-VN')}
            startContent={<IconBox>🖥️</IconBox>}
          />
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Danh sách thiết bị đang hoạt động"
        subtitle="Token đã vô hiệu hóa sẽ không hiển thị ở đây"
        actions={
          <button className="btn btn-secondary" onClick={loadTokens}>
            🔄 Làm mới
          </button>
        }
        columns={columns}
        rows={tokens}
        rowKey={(t) => t.id}
        loading={loading}
        loadingText="Đang tải thiết bị..."
        emptyMessage="Chưa có thiết bị nào"
      />

      {registerOpen && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>➕ Đăng ký thiết bị mới</h3>
            <form onSubmit={handleRegister}>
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
                placeholder="dGVzdC10b2tlbi0xMjM0NTY..."
              />
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '1rem' }}>
                <InputField
                  label="Platform"
                  value={platform}
                  onChange={(e) => setPlatform(e.target.value)}
                  required
                  placeholder="android / ios / web"
                />
                <InputField
                  label="App Version"
                  value={appVersion}
                  onChange={(e) => setAppVersion(e.target.value)}
                  required
                  placeholder="1.0.0"
                />
              </div>
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setRegisterOpen(false)}
                >
                  Hủy
                </button>
                <button type="submit" className="btn ntf-btn-primary" disabled={busy}>
                  {busy ? 'Đang lưu...' : 'Đăng ký'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
