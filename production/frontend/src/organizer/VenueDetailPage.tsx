import { useEffect, useRef, useState } from 'react';
import { DEFAULT_EVENT_TIME_ZONE, EVENT_TIME_ZONE_OPTIONS } from '../shared/eventTime';
import { useNavigate, useParams } from 'react-router-dom';
import { Armchair, ArrowLeft, Lock, TriangleAlert } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import { catalogApi, type CreateVenueRequest, type VenueDto } from '../shared/catalogApi';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { OcButton, PageHeader, StateBlock } from './ui';
import { ApiError } from '../shared/apiTypes';

export default function VenueDetailPage() {
  const { venueId } = useParams<{ venueId: string }>();
  const navigate = useNavigate();
  const toast = useToast();
  const { hasPermission } = useAuth();

  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [isForbidden, setIsForbidden] = useState(false);

  // Form state
  const [name, setName] = useState('');
  const [province, setProvince] = useState('');
  const [district, setDistrict] = useState('');
  const [ward, setWard] = useState('');
  const [addressDetail, setAddressDetail] = useState('');
  const [timeZone, setTimeZone] = useState(DEFAULT_EVENT_TIME_ZONE);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [isLocked, setIsLocked] = useState(false);
  const [lockReason, setLockReason] = useState<string | null>(null);
  const loadRequestIdRef = useRef(0);
  const loadAbortRef = useRef<AbortController | null>(null);

  const canUpdate = hasPermission('catalog.events.update');

  useEffect(() => {
    let cancelled = false;

    const loadVenue = async () => {
      const requestId = ++loadRequestIdRef.current;
      loadAbortRef.current?.abort();
      const controller = new AbortController();
      loadAbortRef.current = controller;

      if (!venueId) {
        setLoadError('Thiếu mã địa điểm.');
        setLoading(false);
        return;
      }

      setLoading(true);
      setLoadError(null);
      setIsForbidden(false);

      try {
        // Scope verification: GET /api/catalog/venues/{id} is public and does not confer
        // organizer management permission. Verify ID exists in getMyVenues().
        const myVenues = await catalogApi.getMyVenues(controller.signal);
        if (cancelled || loadRequestIdRef.current !== requestId || controller.signal.aborted) return;

        const current = myVenues.find((v) => v.id === venueId && v.canEdit !== false);
        if (!current) {
          setVenue(null);
          setIsForbidden(true);
          setLoadError('Bạn không có quyền quản lý địa điểm này.');
          return;
        }

        setVenue(current);
        setName(current.name || '');
        setProvince(current.province || '');
        setDistrict(current.district || '');
        setWard(current.ward || '');
        setAddressDetail(current.addressDetail || '');
        setTimeZone(current.timeZone || DEFAULT_EVENT_TIME_ZONE);
      } catch (err) {
        if (!cancelled && loadRequestIdRef.current === requestId && !controller.signal.aborted) {
          setVenue(null);
          setLoadError(err instanceof Error ? err.message : 'Không thể tải thông tin địa điểm.');
        }
      } finally {
        if (!cancelled && loadRequestIdRef.current === requestId && !controller.signal.aborted) {
          setLoading(false);
        }
      }
    };

    void loadVenue();

    const handleOrgChange = () => {
      void loadVenue();
    };
    window.addEventListener('ticketing:organization-changed', handleOrgChange);

    return () => {
      cancelled = true;
      loadRequestIdRef.current += 1;
      loadAbortRef.current?.abort();
      window.removeEventListener('ticketing:organization-changed', handleOrgChange);
    };
  }, [venueId]);

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!venueId || saving || isLocked) return;

    const trimmedName = name.trim();
    if (!trimmedName) {
      setSaveError('Tên địa điểm không được để trống.');
      return;
    }

    setSaving(true);
    setSaveError(null);

    try {
      const payload: CreateVenueRequest = {
        name: trimmedName,
        province: province.trim() || undefined,
        district: district.trim() || undefined,
        ward: ward.trim() || undefined,
        addressDetail: addressDetail.trim() || undefined,
        timeZone,
      };

      const updated = await catalogApi.updateVenue(venueId, payload);
      setVenue(updated);
      toast.success('Đã cập nhật thông tin địa điểm.');
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        setIsLocked(true);
        const reason = err.problem?.detail || err.message || 'Địa điểm đang được sử dụng bởi các sự kiện đang mở bán và bị khóa chỉnh sửa.';
        setLockReason(reason);
        setSaveError(reason);
      } else {
        setSaveError(err instanceof Error ? err.message : 'Cập nhật địa điểm thất bại.');
      }
    } finally {
      setSaving(false);
    }
  };

  return (
    <OrganizerLayout
      activeItem="venues"
      title={
        <span className="flex min-w-0 items-center gap-2 text-sm">
          <button type="button" onClick={() => navigate('/my-events/venues')} className="text-[var(--tbx-muted)] hover:text-[var(--tbx-ink)]">Địa điểm</button>
          <span aria-hidden="true" className="text-[var(--tbx-muted)]">/</span>
          <span className="truncate font-medium text-[var(--tbx-ink)]">{venue?.name ?? 'Chi tiết địa điểm'}</span>
        </span>
      }
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="mx-auto max-w-[1200px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <button
          type="button"
          onClick={() => navigate('/my-events/venues')}
          className="inline-flex items-center gap-1.5 text-[13px] text-[var(--tbx-muted)] transition hover:text-[var(--tbx-ink)]"
        >
          <ArrowLeft className="h-4 w-4" aria-hidden="true" /> Quay lại danh sách địa điểm
        </button>
        <PageHeader
          title={venue?.name ?? 'Chi tiết địa điểm'}
          description={venue ? [venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean).join(', ') || 'Chưa có địa chỉ' : undefined}
          actions={venueId && !isForbidden && !loadError && (
            <OcButton onClick={() => navigate(`/my-events/venues/${venueId}/map`)}>
              <Armchair className="h-4 w-4" aria-hidden="true" /> Mở sơ đồ mẫu
            </OcButton>
          )}
        />

        {loading ? (
          <StateBlock kind="loading" title="Đang tải thông tin địa điểm..." />
        ) : loadError ? (
          <StateBlock
            kind="error"
            title={loadError}
            hint={isForbidden ? 'Địa điểm này không thuộc phạm vi quản lý của tổ chức hiện tại.' : undefined}
            action={<OcButton size="sm" onClick={() => navigate('/my-events/venues')}>Quay lại danh sách</OcButton>}
          />
        ) : (
          <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1fr)_380px]">
            <aside className="order-last space-y-4">
              <div className="oc-panel flex gap-2.5 p-4">
                <TriangleAlert className="mt-0.5 h-4 w-4 shrink-0 text-[var(--tbx-warning)]" aria-hidden="true" />
                <div className="text-[13px]">
                  <p className="font-medium text-[var(--tbx-ink)]">Lưu ý khi cập nhật địa điểm dùng chung</p>
                  <p className="mt-1 leading-relaxed text-[var(--tbx-text-secondary)]">
                    Thông tin mới sẽ được lưu khi sự kiện mới chọn địa điểm này. Các sự kiện đã gắn địa điểm giữ nguyên tên và địa chỉ đã lưu.
                  </p>
                </div>
              </div>
              {isLocked && (
                <div role="status" className="oc-panel flex gap-2.5 p-4">
                  <Lock className="mt-0.5 h-4 w-4 shrink-0 text-[var(--tbx-danger)]" aria-hidden="true" />
                  <div className="text-[13px]">
                    <p className="font-medium text-[var(--tbx-ink)]">Địa điểm bị khóa chỉnh sửa thông tin</p>
                    <p className="mt-1 leading-relaxed text-[var(--tbx-text-secondary)]">{lockReason || 'Không thể cập nhật thông tin địa điểm do quy định quản lý sự kiện.'}</p>
                  </div>
                </div>
              )}
            </aside>

            <form onSubmit={handleSave} className="oc-panel overflow-hidden">
              <h2 className="px-5 pb-1 pt-5 text-base font-medium text-[var(--tbx-ink)]">Thông tin địa điểm</h2>

              {saveError && !isLocked && (
                <div role="alert" className="mx-5 mt-3 rounded-lg border border-[var(--tbx-border)] p-3 text-[13px] text-[var(--tbx-danger)]">
                  {saveError}
                </div>
              )}

              <div className="space-y-3.5 px-5 pb-5 pt-3">
                <div>
                  <label htmlFor="venue-name" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                    Tên địa điểm <span aria-hidden="true">*</span>
                  </label>
                  <input
                    type="text"
                    id="venue-name"
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                    disabled={saving || isLocked || !canUpdate}
                    placeholder="Nhập tên địa điểm"
                    className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    required
                  />
                </div>

                <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <label htmlFor="venue-province" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                      Tỉnh / Thành phố
                    </label>
                    <input
                      type="text"
                      id="venue-province"
                    value={province}
                      onChange={(e) => setProvince(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Tỉnh hoặc thành phố"
                      className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    />
                  </div>
                  <div>
                    <label htmlFor="venue-district" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                      Quận / Huyện
                    </label>
                    <input
                      type="text"
                      id="venue-district"
                    value={district}
                      onChange={(e) => setDistrict(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Quận hoặc huyện"
                      className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    />
                  </div>
                </div>

                <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <label htmlFor="venue-ward" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                      Phường / Xã
                    </label>
                    <input
                      type="text"
                      id="venue-ward"
                    value={ward}
                      onChange={(e) => setWard(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Phường hoặc xã"
                      className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    />
                  </div>
                  <div>
                    <label htmlFor="venue-address" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                      Địa chỉ chi tiết
                    </label>
                    <input
                      type="text"
                      id="venue-address"
                    value={addressDetail}
                      onChange={(e) => setAddressDetail(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Số nhà, tên đường..."
                      className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    />
                  </div>
                  <div>
                    <label htmlFor="venue-timezone" className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
                      Múi giờ
                    </label>
                    <select
                      id="venue-timezone"
                      value={timeZone}
                      onChange={(e) => setTimeZone(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] outline-none transition focus:border-[var(--tbx-accent)] disabled:bg-[var(--tbx-surface-muted)] disabled:text-[var(--tbx-muted)]"
                    >
                      {[...EVENT_TIME_ZONE_OPTIONS, ...(EVENT_TIME_ZONE_OPTIONS.some((o) => o.value === timeZone) ? [] : [{ value: timeZone, label: timeZone }])]
                        .map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
                    </select>
                    <p className="mt-1 text-xs text-[var(--tbx-muted)]">Chỉ áp cho sự kiện tạo sau khi đổi; sự kiện đã có giữ múi giờ riêng.</p>
                  </div>
                </div>
              </div>

              {canUpdate && (
                <div className="flex items-center justify-between gap-3 border-t border-[var(--tbx-border)] px-5 py-3.5">
                  <p className="text-xs text-[var(--tbx-muted)]">Chỉ tên địa điểm là bắt buộc</p>
                  <OcButton type="submit" variant="primary" disabled={saving || isLocked || !name.trim()}>
                    {saving ? 'Đang lưu...' : 'Lưu thay đổi'}
                  </OcButton>
                </div>
              )}
            </form>
          </div>
        )}
      </div>
    </OrganizerLayout>
  );
}
