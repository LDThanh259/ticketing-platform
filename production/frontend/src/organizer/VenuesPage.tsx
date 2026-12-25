import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Armchair, Pencil, Plus } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import CreateVenueModal from './CreateVenueModal';
import { catalogApi, type VenueDto } from '../shared/catalogApi';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { OcButton, PageHeader, SearchField, StateBlock } from './ui';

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
      // Trang quản lý chỉ hiện địa điểm sửa được; địa điểm khác của tổ chức chỉ dùng để sao chép sơ đồ.
      setVenues(data.filter((venue) => venue.canEdit !== false));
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
      title={<span className="font-medium text-[var(--tbx-ink)]">Địa điểm</span>}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="mx-auto max-w-[1200px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader
          title="Địa điểm"
          description="Địa điểm dùng lại khi tạo sự kiện, kèm sơ đồ ghế mẫu"
          actions={canCreateVenue && (
            <OcButton variant="primary" onClick={() => setCreateModalOpen(true)}>
              <Plus className="h-4 w-4" aria-hidden="true" />Tạo địa điểm
            </OcButton>
          )}
        />

        <section className="oc-panel overflow-hidden" aria-label="Danh sách địa điểm">
          <div className="flex flex-wrap items-center justify-between gap-3 p-4">
            <SearchField
              label="Tìm địa điểm"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Tìm theo tên hoặc địa chỉ..."
              className="w-full sm:w-96"
            />
            {!loading && !loadError && <span className="oc-mono text-xs text-[var(--tbx-muted)]">{filteredVenues.length.toLocaleString('vi-VN')} địa điểm</span>}
          </div>

          {loading ? (
            <StateBlock kind="loading" title="Đang tải danh sách địa điểm..." />
          ) : loadError ? (
            <StateBlock kind="error" title={loadError} action={<OcButton size="sm" onClick={() => void fetchVenues()}>Thử lại</OcButton>} />
          ) : filteredVenues.length === 0 ? (
            <StateBlock
              kind="empty"
              title={searchQuery ? 'Không tìm thấy địa điểm phù hợp' : 'Chưa có địa điểm nào'}
              hint={searchQuery ? 'Thử tìm kiếm với từ khóa khác.' : 'Tạo địa điểm để dùng lại và quản lý sơ đồ chỗ ngồi cho các sự kiện.'}
              action={!searchQuery && canCreateVenue
                ? <OcButton size="sm" onClick={() => setCreateModalOpen(true)}><Plus className="h-3.5 w-3.5" aria-hidden="true" />Tạo địa điểm đầu tiên</OcButton>
                : undefined}
            />
          ) : (
            <div className="overflow-x-auto">
              <table className="oc-table min-w-[720px]">
                <caption className="sr-only">Địa điểm của tổ chức</caption>
                <thead><tr>
                  <th scope="col">Địa điểm</th>
                  <th scope="col">Tỉnh / thành</th>
                  <th scope="col"><span className="sr-only">Thao tác</span></th>
                </tr></thead>
                <tbody>
                  {filteredVenues.map((venue) => (
                    <tr key={venue.id}>
                      <th scope="row" className="font-normal">
                        <span className="block font-medium text-[var(--tbx-ink)]">{venue.name}</span>
                        <span className="mt-0.5 block text-[13px] text-[var(--tbx-muted)]">{formatAddress(venue)}</span>
                      </th>
                      <td className="text-[var(--tbx-text-secondary)]">{venue.province || '—'}</td>
                      <td>
                        <div className="flex items-center justify-end gap-1.5">
                          <OcButton size="sm" onClick={() => navigate(`/my-events/venues/${venue.id}/map`)} title="Mở sơ đồ mẫu của địa điểm">
                            <Armchair className="h-3.5 w-3.5" aria-hidden="true" />Sơ đồ mẫu
                          </OcButton>
                          <OcButton size="sm" aria-label={`Chi tiết ${venue.name}`} title="Xem và chỉnh sửa thông tin địa điểm" onClick={() => navigate(`/my-events/venues/${venue.id}`)}>
                            <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
                          </OcButton>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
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
