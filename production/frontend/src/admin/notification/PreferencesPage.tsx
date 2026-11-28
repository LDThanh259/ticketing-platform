import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { SwitchField } from '../../components/fields/SwitchField';
import { NOTIFICATION_TYPES, type NotificationPreference } from './types';
import { PageHeader, DataState } from '../ui';
import './notifications.css';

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

  return (
    <section className="t-stack ntf-page">
      <PageHeader
        eyebrow="Thông báo"
        title="Tùy chọn nhận tin"
        description="Bật hoặc tắt kênh nhận theo loại thông báo."
      />

      {error ? (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      ) : null}

      <div className="t-panel">
        <div className="t-panel-bd ntf-pref-table">
          {loading ? (
            <DataState tone="loading" title="Đang tải tùy chọn…" />
          ) : prefs.length === 0 ? (
            <DataState tone="empty" title="Chưa có cấu hình nào" />
          ) : (
            <>
              <div className="ntf-pref-head" aria-hidden="true">
                <span>Kênh nhận theo loại thông báo</span>
                <span>Ứng dụng</span>
                <span>Trình duyệt</span>
                <span>Email</span>
              </div>
              <div className="ntf-pref-rows">
                {prefs.map((pref) => {
                  const typeInfo =
                    NOTIFICATION_TYPES.find((t) => t.value === Number(pref.notificationType)) ??
                    NOTIFICATION_TYPES[2];
                  return (
                    <div className="ntf-pref-row" key={pref.notificationType}>
                      <div className="ntf-pref-info">
                        <strong className="ntf-pref-name">{typeInfo.label}</strong>
                        <span className="ntf-pref-desc">
                          {CHANNEL_DESCRIPTIONS[typeInfo.key] ?? ''}
                        </span>
                      </div>
                      <div className="ntf-pref-options">
                        <div className="ntf-pref-option" data-channel="Ứng dụng">
                          <SwitchField
                            id={`app-${typeInfo.key}`}
                            label="Ứng dụng"
                            checked={pref.enableApp}
                            onChange={(value) =>
                              updatePreference(pref.notificationType, 'enableApp', value)
                            }
                            disabled={saving.has(savingKey(pref.notificationType, 'enableApp'))}
                          />
                        </div>
                        <div className="ntf-pref-option" data-channel="Trình duyệt">
                          <SwitchField
                            id={`web-${typeInfo.key}`}
                            label="Trình duyệt"
                            checked={pref.enableWeb}
                            onChange={(value) =>
                              updatePreference(pref.notificationType, 'enableWeb', value)
                            }
                            disabled={saving.has(savingKey(pref.notificationType, 'enableWeb'))}
                          />
                        </div>
                        <div className="ntf-pref-option" data-channel="Email">
                          <SwitchField
                            id={`email-${typeInfo.key}`}
                            label="Email"
                            checked={pref.enableEmail}
                            onChange={(value) =>
                              updatePreference(pref.notificationType, 'enableEmail', value)
                            }
                            disabled={saving.has(savingKey(pref.notificationType, 'enableEmail'))}
                          />
                        </div>
                      </div>
                    </div>
                  );
                })}
              </div>
            </>
          )}
        </div>
      </div>
    </section>
  );
}
