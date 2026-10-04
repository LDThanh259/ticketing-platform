import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { SwitchField } from '../../components/fields/SwitchField';
import { NOTIFICATION_TYPES, type NotificationPreference } from './types';
import './notifications.css';

const CHANNEL_DESCRIPTIONS: Record<string, string> = {
  Order: 'Cập nhật trạng thái đơn hàng, vé đã mua',
  Payment: 'Xác nhận / thất bại thanh toán',
  System: 'Thông báo kỹ thuật, bảo trì hệ thống',
  Promotion: 'Khuyến mãi, sự kiện đặc biệt',
  Security: 'Cảnh báo bảo mật, đăng nhập lạ',
};

export function PreferencesPage() {
  const [prefs, setPrefs] = useState<NotificationPreference[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const loadPreferences = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<NotificationPreference[]>('/api/preferences');
      setPrefs(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tải được preferences');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadPreferences();
  }, [loadPreferences]);

  const updatePreference = async (
    notificationType: number | string,
    field: 'enableApp' | 'enableWeb' | 'enableEmail',
    value: boolean
  ) => {
    setBusy(true);
    setError(null);
    try {
      await apiFetch('/api/preferences', {
        method: 'PUT',
        body: JSON.stringify({
          notificationType: Number(notificationType),
          [field]: value,
        }),
      });
      // update local state optimistically
      setPrefs((prev) =>
        prev.map((p) =>
          Number(p.notificationType) === Number(notificationType) ? { ...p, [field]: value } : p
        )
      );
    } catch (err) {
      setError('Cập nhật thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định'));
      loadPreferences();
    } finally {
      setBusy(false);
    }
  };

  const enabledCount = prefs.filter((p) => p.enableApp || p.enableWeb || p.enableEmail).length;
  const emailCount = prefs.filter((p) => p.enableEmail).length;

  return (
    <section className="t-stack ntf-page" aria-labelledby="notification-preferences-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="notification-preferences-title">
            Tùy chọn thông báo
          </h2>
          <p className="page-subtitle">Bật / tắt kênh App, Web và Email theo từng loại thông báo</p>
        </div>
        <span className="t-bd" data-st="1">
          Thay đổi được lưu ngay
        </span>
      </div>

      <div className="t-kpis" aria-label="Thống kê tùy chọn thông báo">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Loại thông báo</span>
          <strong className="t-kpi-v">{prefs.length.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Có cấu hình</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang bật (ít nhất 1 kênh)</span>
          <strong className="t-kpi-v">{enabledCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Đang nhận thông báo</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Bật Email</span>
          <strong className="t-kpi-v">{emailCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Đang nhận qua Email</span>
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Cấu hình theo loại thông báo</div>
            <div className="t-panel-x">Bật hoặc tắt từng kênh nhận.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          {loading ? (
            <div className="ui-data-table-empty">Đang tải preferences...</div>
          ) : prefs.length === 0 ? (
            <div className="ui-data-table-empty">Chưa có cấu hình nào</div>
          ) : (
            prefs.map((pref) => {
              const typeInfo =
                NOTIFICATION_TYPES.find((t) => t.value === Number(pref.notificationType)) ??
                NOTIFICATION_TYPES[2];
              return (
                <div className="ntf-pref-card" key={pref.notificationType}>
                  <div className="ntf-pref-info">
                    <div className="ntf-pref-icon">{typeInfo.icon}</div>
                    <div>
                      <div className="ntf-pref-name">
                        {typeInfo.label}{' '}
                        <span
                          style={{ color: 'var(--text-dim)', fontWeight: 500, fontSize: '0.8rem' }}
                        >
                          ({typeInfo.key})
                        </span>
                      </div>
                      <div className="ntf-pref-desc">
                        {CHANNEL_DESCRIPTIONS[typeInfo.key] ?? ''}
                      </div>
                    </div>
                  </div>
                  <div className="ntf-pref-switches">
                    <div className="ntf-pref-switch">
                      <SwitchField
                        id={`app-${typeInfo.key}`}
                        label="📱 App"
                        checked={pref.enableApp}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableApp', v)}
                        disabled={busy}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <SwitchField
                        id={`web-${typeInfo.key}`}
                        label="🖥️ Web"
                        checked={pref.enableWeb}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableWeb', v)}
                        disabled={busy}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <SwitchField
                        id={`email-${typeInfo.key}`}
                        label="📧 Email"
                        checked={pref.enableEmail}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableEmail', v)}
                        disabled={busy}
                      />
                    </div>
                  </div>
                </div>
              );
            })
          )}
        </div>
      </div>
    </section>
  );
}
