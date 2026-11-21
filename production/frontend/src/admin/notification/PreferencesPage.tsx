import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { SwitchField } from '../../components/fields/SwitchField';
import { NOTIFICATION_TYPES, type NotificationPreference } from './types';
import { PageHeader, DataState } from '../ui';
import { CreditCard, Gift, LockKeyhole, Receipt, Settings } from 'lucide-react';
import './notifications.css';

const TYPE_ICONS = [Receipt, CreditCard, Settings, Gift, LockKeyhole];
const CHANNEL_DESCRIPTIONS: Record<string, string> = {
  Order: 'Cập nhật trạng thái đơn hàng, vé đã mua',
  Payment: 'Xác nhận / thất bại thanh toán',
  System: 'Thông báo kỹ thuật, bảo trì hệ thống',
  Promotion: 'Khuyến mãi, sự kiện đặc biệt',
  Security: 'Cảnh báo bảo mật, đăng nhập lạ',
};

type PrefField = 'enableApp' | 'enableWeb' | 'enableEmail';

/** Một công tắc đang lưu, không phải cả trang. */
function savingKey(notificationType: number | string, field: PrefField): string {
  return `${notificationType}:${field}`;
}

export function PreferencesPage() {
  const [prefs, setPrefs] = useState<NotificationPreference[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  // Trước đây là một cờ `busy` toàn cục: bật một công tắc là cả 15 công tắc
  // khác bị vô hiệu, người dùng không đổi được kênh thứ hai trong lúc chờ.
  const [saving, setSaving] = useState<Set<string>>(() => new Set());

  const markSaving = useCallback((key: string, on: boolean) => {
    setSaving((prev) => {
      const next = new Set(prev);
      if (on) next.add(key);
      else next.delete(key);
      return next;
    });
  }, []);

  const loadPreferences = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<NotificationPreference[]>('/api/preferences');
      setPrefs(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tải được tùy chọn thông báo');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadPreferences();
  }, [loadPreferences]);

  const updatePreference = async (
    notificationType: number | string,
    field: PrefField,
    value: boolean
  ) => {
    const key = savingKey(notificationType, field);
    markSaving(key, true);
    setError(null);
    try {
      await apiFetch('/api/preferences', {
        method: 'PUT',
        body: JSON.stringify({
          notificationType: Number(notificationType),
          [field]: value,
        }),
      });
      // Cập nhật tại chỗ; chỉ đúng hàng vừa đổi bị coi là đang lưu.
      setPrefs((prev) =>
        prev.map((p) =>
          Number(p.notificationType) === Number(notificationType) ? { ...p, [field]: value } : p
        )
      );
    } catch (err) {
      setError('Cập nhật thất bại: ' + (err instanceof Error ? err.message : 'lỗi không xác định'));
      loadPreferences();
    } finally {
      markSaving(key, false);
    }
  };

  const enabledCount = prefs.filter((p) => p.enableApp || p.enableWeb || p.enableEmail).length;
  const emailCount = prefs.filter((p) => p.enableEmail).length;

  return (
    <section className="t-stack ntf-page">
      <PageHeader
        eyebrow="Thông báo"
        title="Tùy chọn thông báo"
        description="Bật / tắt kênh App, Web và Email theo từng loại thông báo."
        actions={
          <span className="t-badge" data-tone="info">
            Thay đổi được lưu ngay
          </span>
        }
      />

      <div className="t-kpis" aria-label="Thống kê tùy chọn thông báo">
        <div className="t-kpi">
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

      {error ? (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      ) : null}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Cấu hình theo loại thông báo</h2>
            <div className="t-panel-x">Bật hoặc tắt từng kênh nhận.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          {loading ? (
            <DataState tone="loading" title="Đang tải tùy chọn…" />
          ) : prefs.length === 0 ? (
            <DataState tone="empty" title="Chưa có cấu hình nào" />
          ) : (
            prefs.map((pref) => {
              const typeInfo =
                NOTIFICATION_TYPES.find((t) => t.value === Number(pref.notificationType)) ??
                NOTIFICATION_TYPES[2];
              return (
                <div className="ntf-pref-card" key={pref.notificationType}>
                  <div className="ntf-pref-info">
                    <div className="ntf-pref-icon" aria-hidden="true">
                      {(() => {
                        const TypeIcon = TYPE_ICONS[typeInfo.value] ?? Settings;
                        return <TypeIcon size={18} aria-hidden="true" />;
                      })()}
                    </div>
                    <div>
                      <div className="ntf-pref-name">
                        {typeInfo.label}{' '}
                        <span
                          style={{
                            color: 'var(--t-dim)',
                            fontWeight: 500,
                            fontSize: 'var(--t-fs-m1)',
                          }}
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
                        label="App"
                        checked={pref.enableApp}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableApp', v)}
                        disabled={saving.has(savingKey(pref.notificationType, 'enableApp'))}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <SwitchField
                        id={`web-${typeInfo.key}`}
                        label="Web"
                        checked={pref.enableWeb}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableWeb', v)}
                        disabled={saving.has(savingKey(pref.notificationType, 'enableWeb'))}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <SwitchField
                        id={`email-${typeInfo.key}`}
                        label="Email"
                        checked={pref.enableEmail}
                        onChange={(v) => updatePreference(pref.notificationType, 'enableEmail', v)}
                        disabled={saving.has(savingKey(pref.notificationType, 'enableEmail'))}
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
