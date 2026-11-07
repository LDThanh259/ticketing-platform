import { useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { AlertTriangle, Armchair, ArrowLeft, Loader2, MapPin, Save } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import { catalogApi, type CreateVenueRequest, type VenueDto } from '../shared/catalogApi';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { LoadingState } from '../components/ui/LoadingState';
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

        const current = myVenues.find((v) => v.id === venueId);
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
        <span className="text-sm font-bold text-white">
          {venue ? `Địa điểm: ${venue.name}` : 'Chi tiết địa điểm'}
        </span>
      }
      onNavigate={(item) => {
        if (item === 'events') navigate('/my-events');
        else if (item === 'venues') navigate('/my-events/venues');
      }}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="mx-auto max-w-4xl px-4 py-8 sm:px-6">
        <div className="mb-6 flex flex-wrap items-center justify-between gap-4">
          <button
            type="button"
            onClick={() => navigate('/my-events/venues')}
            className="inline-flex items-center gap-1.5 text-xs font-semibold text-[#9ca3af] transition hover:text-white"
          >
            <ArrowLeft className="h-4 w-4" /> Quay lại danh sách địa điểm
          </button>

          {venueId && !isForbidden && !loadError && (
            <button
              type="button"
              onClick={() => navigate(`/my-events/venues/${venueId}/map`)}
              className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] bg-[#14181f] px-3.5 py-2 text-xs font-bold text-white transition hover:border-[#22c55e] hover:text-[#22c55e]"
            >
              <Armchair className="h-4 w-4 text-[#22c55e]" /> Mở sơ đồ mẫu
            </button>
          )}
        </div>

        {loading ? (
          <div className="py-20">
            <LoadingState label="Đang tải thông tin địa điểm..." />
          </div>
        ) : loadError ? (
          <div className="rounded-xl border border-red-500/30 bg-red-500/10 p-8 text-center">
            <p className="text-base font-bold text-red-200">{loadError}</p>
            {isForbidden ? (
              <p className="mt-2 text-xs text-red-300">
                Địa điểm này không thuộc phạm vi quản lý của tổ chức hiện tại.
              </p>
            ) : null}
            <button
              type="button"
              onClick={() => navigate('/my-events/venues')}
              className="mt-6 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
            >
              Quay lại danh sách
            </button>
          </div>
        ) : (
          <div className="space-y-6">
            <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4 text-xs text-amber-200">
              <div className="flex items-start gap-2.5">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-amber-400" />
                <div>
                  <p className="font-bold">Lưu ý khi cập nhật địa điểm dùng chung</p>
                  <p className="mt-1 leading-relaxed text-amber-200/90">
                    Thay đổi thông tin địa chỉ tại đây sẽ áp dụng cho tất cả các sự kiện hiện tại và tương lai dùng chung địa điểm này.
                  </p>
                </div>
              </div>
            </div>

            {isLocked && (
              <div className="rounded-xl border border-red-500/30 bg-red-500/10 p-4 text-xs text-red-200">
                <p className="font-bold">Địa điểm bị khóa chỉnh sửa thông tin</p>
                <p className="mt-1">{lockReason || 'Không thể cập nhật thông tin địa điểm do quy định quản lý sự kiện.'}</p>
              </div>
            )}

            <form onSubmit={handleSave} className="rounded-xl border border-[#1f2937] bg-[#111419] p-6 shadow-sm">
              <h2 className="text-base font-bold text-white mb-5 flex items-center gap-2">
                <MapPin className="h-5 w-5 text-[#22c55e]" /> Thông tin địa điểm
              </h2>

              {saveError && !isLocked && (
                <div className="mb-5 rounded-lg border border-red-500/30 bg-red-500/10 p-3 text-xs text-red-200">
                  {saveError}
                </div>
              )}

              <div className="space-y-4">
                <div>
                  <label className="block text-xs font-semibold text-[#9ca3af]">
                    Tên địa điểm <span className="text-red-400">*</span>
                  </label>
                  <input
                    type="text"
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                    disabled={saving || isLocked || !canUpdate}
                    placeholder="Nhập tên địa điểm"
                    className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e] disabled:opacity-60"
                    required
                  />
                </div>

                <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <label className="block text-xs font-semibold text-[#9ca3af]">
                      Tỉnh / Thành phố
                    </label>
                    <input
                      type="text"
                      value={province}
                      onChange={(e) => setProvince(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Tỉnh hoặc thành phố"
                      className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e] disabled:opacity-60"
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-semibold text-[#9ca3af]">
                      Quận / Huyện
                    </label>
                    <input
                      type="text"
                      value={district}
                      onChange={(e) => setDistrict(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Quận hoặc huyện"
                      className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e] disabled:opacity-60"
                    />
                  </div>
                </div>

                <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <label className="block text-xs font-semibold text-[#9ca3af]">
                      Phường / Xã
                    </label>
                    <input
                      type="text"
                      value={ward}
                      onChange={(e) => setWard(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Phường hoặc xã"
                      className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e] disabled:opacity-60"
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-semibold text-[#9ca3af]">
                      Địa chỉ chi tiết
                    </label>
                    <input
                      type="text"
                      value={addressDetail}
                      onChange={(e) => setAddressDetail(e.target.value)}
                      disabled={saving || isLocked || !canUpdate}
                      placeholder="Số nhà, tên đường..."
                      className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e] disabled:opacity-60"
                    />
                  </div>
                </div>
              </div>

              {canUpdate && (
                <div className="mt-6 flex items-center justify-end gap-3 border-t border-[#1f2937] pt-5">
                  <button
                    type="submit"
                    disabled={saving || isLocked || !name.trim()}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110 disabled:opacity-50"
                  >
                    {saving ? (
                      <>
                        <Loader2 className="h-4 w-4 animate-spin" /> Đang lưu...
                      </>
                    ) : (
                      <>
                        <Save className="h-4 w-4" /> Lưu thay đổi
                      </>
                    )}
                  </button>
                </div>
              )}
            </form>
          </div>
        )}
      </div>
    </OrganizerLayout>
  );
}
