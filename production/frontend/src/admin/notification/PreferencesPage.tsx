import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { NOTIFICATION_TYPES, type NotificationPreference } from './types';
import { PageHeader, DataState } from '../ui';
import { AdminBadge, AdminButton, AdminSwitch } from '../ui/arc';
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
        actions={<AdminBadge tone="info">Thay đổi được lưu ngay</AdminBadge>}
      />

      {error ? (
        <div className="ui-error-banner" role="alert">
          {error}
          <AdminButton
            variant="secondary"
            type="button"
            onClick={() => void loadPreferences()}
          >
            Thử lại
          </AdminButton>
        </div>
      ) : null}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Kênh nhận theo loại thông báo</h2>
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
              const typeInfo = NOTIFICATION_TYPES.find(
                (t) => t.value === Number(pref.notificationType)
              ) ?? {
                value: -1,
                key: String(pref.notificationType),
                label: `Loại chưa nhận diện (${pref.notificationType})`,
              };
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
                      <h3 className="ntf-pref-name">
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
                      </h3>
                      <div className="ntf-pref-desc">
                        {CHANNEL_DESCRIPTIONS[typeInfo.key] ?? ''}
                      </div>
                    </div>
                  </div>
                  <div
                    className="ntf-pref-switches"
                    role="group"
                    aria-label={`Kênh nhận ${typeInfo.label}`}
                  >
                    <div className="ntf-pref-switch">
                      <AdminSwitch
                        id={`app-${pref.notificationType}`}
                        label="Ứng dụng"
                        checked={pref.enableApp}
                        onCheckedChange={(v) =>
                          updatePreference(pref.notificationType, 'enableApp', v)
                        }
                        disabled={saving.has(savingKey(pref.notificationType, 'enableApp'))}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <AdminSwitch
                        id={`web-${pref.notificationType}`}
                        label="Trình duyệt"
                        checked={pref.enableWeb}
                        onCheckedChange={(v) =>
                          updatePreference(pref.notificationType, 'enableWeb', v)
                        }
                        disabled={saving.has(savingKey(pref.notificationType, 'enableWeb'))}
                      />
                    </div>
                    <div className="ntf-pref-switch">
                      <AdminSwitch
                        id={`email-${pref.notificationType}`}
                        label="Email"
                        checked={pref.enableEmail}
                        onCheckedChange={(v) =>
                          updatePreference(pref.notificationType, 'enableEmail', v)
                        }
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
