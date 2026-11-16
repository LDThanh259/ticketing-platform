import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Armchair, MapPin, Pencil, Plus, Search } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import CreateVenueModal from './CreateVenueModal';
import { catalogApi, type VenueDto } from '../shared/catalogApi';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { LoadingState } from '../components/ui/LoadingState';

export default function VenuesPage() {
  const navigate = useNavigate();
  const toast = useToast();
  const { hasPermission } = useAuth();

  const [venues, setVenues] = useState<VenueDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [createModalOpen, setCreateModalOpen] = useState(false);
  const fetchRequestIdRef = useRef(0);
  const fetchAbortRef = useRef<AbortController | null>(null);

  const canCreateVenue = hasPermission('catalog.events.create');

  const fetchVenues = useCallback(async () => {
    const requestId = ++fetchRequestIdRef.current;
    fetchAbortRef.current?.abort();
    const controller = new AbortController();
    fetchAbortRef.current = controller;

    setLoading(true);
    setLoadError(null);
    try {
      const data = await catalogApi.getMyVenues(controller.signal);
      if (fetchRequestIdRef.current !== requestId || controller.signal.aborted) return;
      setVenues(data);
    } catch (err) {
      if (fetchRequestIdRef.current !== requestId || controller.signal.aborted) return;
      setVenues([]);
      setLoadError(err instanceof Error ? err.message : 'Không thể tải danh sách địa điểm.');
    } finally {
      if (fetchRequestIdRef.current === requestId && !controller.signal.aborted) {
        setLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    void fetchVenues();
    const handleOrgChange = () => {
      setCreateModalOpen(false);
      void fetchVenues();
    };
    window.addEventListener('ticketing:organization-changed', handleOrgChange);
    return () => {
      fetchRequestIdRef.current += 1;
      fetchAbortRef.current?.abort();
      window.removeEventListener('ticketing:organization-changed', handleOrgChange);
    };
  }, [fetchVenues]);

  const filteredVenues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    if (!q) return venues;
    return venues.filter((v) => {
      const nameMatch = v.name?.toLowerCase().includes(q);
      const addressMatch = [v.addressDetail, v.ward, v.district, v.province]
        .filter(Boolean)
        .join(' ')
        .toLowerCase()
        .includes(q);
      return nameMatch || addressMatch;
    });
  }, [venues, searchQuery]);

  const formatAddress = (v: VenueDto) => {
    const parts = [v.addressDetail, v.ward, v.district, v.province].filter(Boolean);
    return parts.length > 0 ? parts.join(', ') : 'Chưa có thông tin địa chỉ';
  };

  return (
    <OrganizerLayout
      activeItem="venues"
      title={<span className="text-sm font-bold text-white">Quản lý địa điểm</span>}
      headerActions={
        canCreateVenue ? (
          <button
            type="button"
            onClick={() => setCreateModalOpen(true)}
            className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
          >
            <Plus className="h-4 w-4" /> Tạo địa điểm
          </button>
        ) : undefined
      }
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="mx-auto max-w-6xl px-4 py-8 sm:px-6">
        <div className="mb-6 flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
          <div>
            <h1 className="text-xl font-bold text-white">Danh sách địa điểm</h1>
            <p className="mt-1 text-xs text-[#9ca3af]">
              Quản lý các địa điểm tổ chức sự kiện và sơ đồ mẫu dùng chung của tổ chức.
            </p>
          </div>
          <div className="relative w-full sm:w-72">
            <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-[#6b7280]" />
            <input
              type="text"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Tìm theo tên hoặc địa chỉ..."
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] py-2 pl-9 pr-3 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
            />
          </div>
        </div>

        {loading ? (
          <div className="py-20">
            <LoadingState label="Đang tải danh sách địa điểm..." />
          </div>
        ) : loadError ? (
          <div className="rounded-xl border border-red-500/30 bg-red-500/10 p-6 text-center">
            <p className="text-sm font-semibold text-red-200">{loadError}</p>
            <button
              type="button"
              onClick={fetchVenues}
              className="mt-4 rounded-lg bg-red-600 px-4 py-2 text-xs font-bold text-white transition hover:bg-red-500"
            >
              Thử lại
            </button>
          </div>
        ) : filteredVenues.length === 0 ? (
          <div className="rounded-xl border border-[#1f2937] bg-[#111419] px-6 py-16 text-center">
            <MapPin className="mx-auto h-12 w-12 text-[#4b5563]" />
            <p className="mt-3 text-base font-bold text-white">
              {searchQuery ? 'Không tìm thấy địa điểm phù hợp' : 'Chưa có địa điểm nào'}
            </p>
            <p className="mt-1 text-xs text-[#9ca3af]">
              {searchQuery
                ? 'Thử tìm kiếm với từ khóa khác.'
                : 'Tạo địa điểm để tái sử dụng và quản lý sơ đồ chỗ ngồi cho các sự kiện.'}
            </p>
            {!searchQuery && canCreateVenue && (
              <button
                type="button"
                onClick={() => setCreateModalOpen(true)}
                className="mt-6 inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
              >
                <Plus className="h-4 w-4" /> Tạo địa điểm đầu tiên
              </button>
            )}
          </div>
        ) : (
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {filteredVenues.map((venue) => (
              <div
                key={venue.id}
                className="flex flex-col justify-between rounded-xl border border-[#1f2937] bg-[#111419] p-5 transition hover:border-[#374151]"
              >
                <div>
                  <div className="flex items-start justify-between gap-2">
                    <h2 className="text-sm font-bold text-white leading-snug">{venue.name}</h2>
                    <MapPin className="h-4 w-4 shrink-0 text-[#22c55e]" />
                  </div>
                  <p className="mt-2 text-xs leading-relaxed text-[#9ca3af]">
                    {formatAddress(venue)}
                  </p>
                </div>

                <div className="mt-5 flex items-center justify-end gap-2 border-t border-[#1f2937] pt-4">
                  <button
                    type="button"
                    onClick={() => navigate(`/my-events/venues/${venue.id}/map`)}
                    className="inline-flex items-center gap-1 rounded-md border border-[#1f2937] bg-[#14181f] px-2.5 py-1.5 text-xs font-semibold text-white transition hover:border-[#22c55e] hover:text-[#22c55e]"
                    title="Mở sơ đồ mẫu của địa điểm"
                  >
                    <Armchair className="h-3.5 w-3.5" /> Sơ đồ mẫu
                  </button>
                  <button
                    type="button"
                    onClick={() => navigate(`/my-events/venues/${venue.id}`)}
                    className="inline-flex items-center gap-1 rounded-md border border-[#1f2937] bg-[#14181f] px-2.5 py-1.5 text-xs font-semibold text-white transition hover:border-[#22c55e] hover:text-[#22c55e]"
                    title="Xem và chỉnh sửa thông tin địa điểm"
                  >
                    <Pencil className="h-3.5 w-3.5" /> Chi tiết
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}
      </div>

      {createModalOpen && (
        <CreateVenueModal
          onClose={() => setCreateModalOpen(false)}
          onSuccess={(created) => {
            setCreateModalOpen(false);
            toast.success(`Đã tạo địa điểm "${created.name}".`);
            void fetchVenues();
          }}
        />
      )}
    </OrganizerLayout>
  );
}
