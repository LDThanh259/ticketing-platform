import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { Card } from '../../components/card/Card';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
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
      setError(
        'Cập nhật thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
      );
      loadPreferences();
    } finally {
      setBusy(false);
    }
  };

  const enabledCount = prefs.filter((p) => p.enableApp || p.enableWeb || p.enableEmail).length;
  const emailCount = prefs.filter((p) => p.enableEmail).length;

  return (
    <div className="ntf-page">
      <div className="ntf-hero">
        <div>
          <h2 className="ntf-hero-title">🔔 Tùy chọn nhận thông báo</h2>
          <div className="ntf-hero-sub">
            Bật / tắt kênh App, Web và Email theo từng loại thông báo
          </div>
        </div>
        <div className="ntf-hero-badge">💾 Thay đổi lưu ngay</div>
      </div>

      <div className="stat-grid">
        <div className="ntf-stat">
          <MiniStatistics
            name="Loại thông báo"
            value={prefs.length.toLocaleString('vi-VN')}
            startContent={<IconBox>🧩</IconBox>}
          />
        </div>
        <div className="ntf-stat">
          <MiniStatistics
            name="Đang bật (≥1 kênh)"
            value={enabledCount.toLocaleString('vi-VN')}
            startContent={<IconBox>✅</IconBox>}
          />
        </div>
        <div className="ntf-stat">
          <MiniStatistics
            name="Bật Email"
            value={emailCount.toLocaleString('vi-VN')}
            startContent={<IconBox>📧</IconBox>}
          />
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <Card>
        <h3 className="card-heading">Cấu hình theo loại thông báo</h3>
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
                      <span style={{ color: 'var(--text-dim)', fontWeight: 500, fontSize: '0.8rem' }}>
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
      </Card>
    </div>
  );
}
