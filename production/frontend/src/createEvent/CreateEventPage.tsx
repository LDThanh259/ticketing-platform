import { useCallback, useEffect, useRef, useState } from 'react';
import {
  CheckCircle,
  Loader2,
  ShieldAlert,
} from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import { catalogApi, uploadMediaFile, type VenueDto } from '../shared/catalogApi';
import { mapApi, type MapSectionDto } from '../shared/mapApi';
import { getCurrentOrganizationId } from '../shared/organizationContext';
import { DEFAULT_CURRENCY, EVENT_CURRENCY_CHANGE_LOCKED, resolveCurrency } from '../shared/money';
import OrganizerLayout from '../organizer/OrganizerLayout';
import type { OrganizerNavItem } from '../organizer/OrganizerLayout';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { LoadingState } from '../components/ui/LoadingState';
import StepBasicInfo, { type BasicInfoData } from './StepBasicInfo';
import StepSchedule, { ticketDetailsSignature, type ShowData, type TicketTypeData } from './StepSchedule';
import StepSettings, { type SettingsData } from './StepVenue';
import StepReview, { type BankInfoData } from './StepReview';

const STEPS = [
  { label: 'Thông tin sự kiện', short: '1' },
  { label: 'Thời gian & Loại vé', short: '2' },
  { label: 'Cài đặt', short: '3' },
  { label: 'Thông tin thanh toán', short: '4' },
];
const CREATE_POLICY_ACK = 'ticketing.create-event-policy-acknowledged';
const CREATE_EVENT_CLIENT_ID_KEY = 'ticketing.create-event-client-id';
const DIRECT_IMAGE_UPLOAD_MAX_BYTES = 10 * 1024 * 1024;

/** Convert ISO string → yyyy-MM-ddTHH:mm (local datetime-local value) */
function toDatetimeLocal(iso: string): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/**
 * CreateEventPage — supports both /create and /edit/:id routes.
 * Uses react-router: navigate, useParams for editingEventId.
 */
export default function CreateEventPage() {
  const { id } = useParams<{ id: string }>();
  const routeEventId = id ?? undefined;
  const [editingEventId, setEditingEventId] = useState<string | undefined>(routeEventId);
  const eventCheckpointRef = useRef<string | undefined>(routeEventId);
  const mapVersionResourceIdsByShowRef = useRef<Map<string, string>>(new Map());
  const createEventClientIdRef = useRef<string | undefined>(undefined);
  const venueMapLoadRef = useRef(0);
  const saveInFlightRef = useRef(false);
  const navigate = useNavigate();
  const { isAuthenticated, login, logout: authLogout } = useAuth();
  const toast = useToast();
  const confirm = useConfirm();

  const getCreateEventClientId = useCallback(() => {
    if (createEventClientIdRef.current) return createEventClientIdRef.current;
    const saved = sessionStorage.getItem(CREATE_EVENT_CLIENT_ID_KEY);
    if (saved) {
      createEventClientIdRef.current = saved;
      return saved;
    }
    const clientId = crypto.randomUUID();
    createEventClientIdRef.current = clientId;
    sessionStorage.setItem(CREATE_EVENT_CLIENT_ID_KEY, clientId);
    return clientId;
  }, []);

  // ── Navigation callbacks (stable refs) ──
  const onClose = useCallback(() => {
    sessionStorage.removeItem(CREATE_EVENT_CLIENT_ID_KEY);
    createEventClientIdRef.current = undefined;
    navigate('/my-events');
  }, [navigate]);
  // When submit succeeds we show the success screen (createdId state) and let
  // the user choose where to go next — so no navigate here.
  const onCreated = useCallback((_eventId: string) => {
    sessionStorage.removeItem(CREATE_EVENT_CLIENT_ID_KEY);
    createEventClientIdRef.current = undefined;
  }, []);
  const onNavigateAccount = () => navigate('/admin');
  const onLogout = () => { void authLogout().then(() => navigate('/')); };

  // Modals and UI States
  // Khi chỉnh sửa sự kiện đã có (routeEventId), không hiện popup lưu ý tạo mới
  const [showPolicyModal, setShowPolicyModal] = useState(() =>
    !routeEventId && sessionStorage.getItem(CREATE_POLICY_ACK) !== 'true'
  );
  const [step, setStep] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [loadingEvent, setLoadingEvent] = useState(!!routeEventId);
  const [uploadingType, setUploadingType] = useState<'pc' | 'mobile' | 'logo' | null>(null);
  const [uploadingTicket, setUploadingTicket] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [conflictError, setConflictError] = useState<string | null>(null);
  const [savingDraft, setSavingDraft] = useState(false);
  const [createdId, setCreatedId] = useState<string | null>(null);
  const [eventStatus, setEventStatus] = useState<number | undefined>(undefined);
  /**
   * VenueId hiện có của sự kiện đang sửa (hoặc venue vừa tạo trong phiên).
   * BẮT BUỘC tái dùng khi lưu: sơ đồ ghế (map_sections) gắn theo CatalogVenueId,
   * nếu tạo venue mới mỗi lần submit thì event sẽ trỏ sang venue trắng và
   * mất sơ đồ đã thiết lập ở trang Map Editor.
   */
  const [existingVenueId, setExistingVenueId] = useState<string | undefined>(undefined);
  const [loadedVenue, setLoadedVenue] = useState<VenueDto | undefined>(undefined);
  const [availableVenues, setAvailableVenues] = useState<VenueDto[]>([]);
  const [venuesLoadError, setVenuesLoadError] = useState(false);
  const [venueMapStatus, setVenueMapStatus] = useState<'idle' | 'loading' | 'empty' | 'forbidden' | 'error'>('idle');
  /** Khu vực sơ đồ ghế của venue — để gắn hạng vé với khu vực ở Step 2. */
  const [mapSections, setMapSections] = useState<MapSectionDto[]>([]);
  const [mapSectionsByShowId, setMapSectionsByShowId] = useState<Record<string, MapSectionDto[]>>({});
  const venuesRequestIdRef = useRef(0);
  const venuesAbortRef = useRef<AbortController | null>(null);
  const existingVenueIdRef = useRef<string | undefined>(undefined);
  existingVenueIdRef.current = existingVenueId;

  useEffect(() => {
    const fetchVenues = (revalidateSelected = false) => {
      const requestId = ++venuesRequestIdRef.current;
      venuesAbortRef.current?.abort();
      const controller = new AbortController();
      venuesAbortRef.current = controller;

      void catalogApi.getMyVenues(controller.signal)
        .then((venues) => {
          if (venuesRequestIdRef.current === requestId && !controller.signal.aborted) {
            setAvailableVenues(venues);
            setVenuesLoadError(false);
            if (revalidateSelected && !editingEventId && existingVenueIdRef.current) {
              const stillInScope = venues.some((v) => v.id === existingVenueIdRef.current);
              if (!stillInScope) {
                venueMapLoadRef.current += 1;
                setExistingVenueId(undefined);
                setLoadedVenue(undefined);
                setMapSections([]);
                setMapSectionsByShowId({});
                setVenueMapStatus('idle');
                setBasic((current) => ({
                  ...current,
                  venueName: '',
                  province: '',
                  district: '',
                  ward: '',
                  addressDetail: '',
                }));
                setShows((current) => current.map((show) => ({
                  ...show,
                  mapVersionId: undefined,
                  ticketTypes: show.ticketTypes.map((ticket) => ({
                    ...ticket,
                    seatMapSectionId: undefined,
                    seatDefinitionIds: undefined,
                  })),
                })));
              }
            }
          }
        })
        .catch(() => {
          if (venuesRequestIdRef.current === requestId && !controller.signal.aborted) {
            setAvailableVenues([]);
            setVenuesLoadError(true);
            if (revalidateSelected && !editingEventId && existingVenueIdRef.current) {
              venueMapLoadRef.current += 1;
              setExistingVenueId(undefined);
              setLoadedVenue(undefined);
              setMapSections([]);
              setMapSectionsByShowId({});
              setVenueMapStatus('idle');
              setBasic((current) => ({
                ...current,
                venueName: '',
                province: '',
                district: '',
                ward: '',
                addressDetail: '',
              }));
              setShows((current) => current.map((show) => ({
                ...show,
                mapVersionId: undefined,
                ticketTypes: show.ticketTypes.map((ticket) => ({
                  ...ticket,
                  seatMapSectionId: undefined,
                  seatDefinitionIds: undefined,
                })),
              })));
            }
          }
        });
    };

    fetchVenues(false);

    const handleOrgChange = () => {
      fetchVenues(true);
    };
    window.addEventListener('ticketing:organization-changed', handleOrgChange);

    return () => {
      venuesRequestIdRef.current += 1;
      venuesAbortRef.current?.abort();
      window.removeEventListener('ticketing:organization-changed', handleOrgChange);
    };
  }, [editingEventId]);

  const loadVenueMap = useCallback((vId: string) => {
    const requestId = ++venueMapLoadRef.current;
    setVenueMapStatus('loading');
    mapApi.getVenueMap(vId)
      .then((map) => {
        if (venueMapLoadRef.current === requestId) {
          const sections = map?.sections ?? [];
          setMapSections(sections);
          if (!map || sections.length === 0) {
            setVenueMapStatus('empty');
          } else {
            setVenueMapStatus('idle');
          }
        }
      })
      .catch((err) => {
        if (venueMapLoadRef.current === requestId) {
          setMapSections([]);
          const status = Number(err?.status || err?.problem?.status || err?.problem?.code);
          if (status === 401 || status === 403 || err?.message?.toLowerCase().includes('quyền') || err?.message?.toLowerCase().includes('forbidden')) {
            setVenueMapStatus('forbidden');
          } else {
            setVenueMapStatus('error');
          }
        }
      });
  }, []);

  const handleRetryLoadVenueMap = useCallback(() => {
    if (existingVenueId) {
      loadVenueMap(existingVenueId);
    }
  }, [existingVenueId, loadVenueMap]);

  // Step data
  const [basic, setBasic] = useState<BasicInfoData>({
    title: '',
    category: '',
    description: '',
    mode: 'Offline',
    venueName: '',
    province: '',
    district: '',
    ward: '',
    addressDetail: '',
    organizerName: '',
    organizerInfo: '',
    // Event mới mặc định USD; event cũ thiếu currency được resolve riêng về VND.
    currency: DEFAULT_CURRENCY,
  });
  const [shows, setShows] = useState<ShowData[]>([]);

  const handleVenueSelect = useCallback(async (venueId: string) => {
    const venue = venueId
      ? availableVenues.find((candidate) => candidate.id === venueId)
        ?? (loadedVenue?.id === venueId ? loadedVenue : undefined)
      : undefined;
    if (venueId && !venue) return;
    if (venue?.id === existingVenueId || (!venue && !existingVenueId)) return;

    const affectedShows = shows.filter((s) => !!s.mapVersionId).length;
    const affectedTickets = shows.reduce((count, show) => count + show.ticketTypes.filter((ticket) =>
      !!ticket.seatMapSectionId || !!ticket.seatDefinitionIds?.length,
    ).length, 0);

    if ((affectedShows > 0 || affectedTickets > 0) && !await confirm({
      title: 'Đổi địa điểm sự kiện?',
      description: `Thao tác này ảnh hưởng tới ${affectedShows} suất diễn (đã gán sơ đồ) và ${affectedTickets} hạng vé (đã gắn khu vực/ghế). Sau khi đổi, các liên kết sơ đồ ghế cũ sẽ bị xóa. Bạn có chắc chắn muốn tiếp tục?`,
      confirmLabel: 'Đổi địa điểm',
      cancelLabel: 'Giữ địa điểm',
      tone: 'danger',
    })) return;

    if (affectedShows > 0 || affectedTickets > 0) {
      setShows((current) => current.map((show) => ({
        ...show,
        mapVersionId: undefined,
        ticketTypes: show.ticketTypes.map((ticket) => ({
          ...ticket,
          seatMapSectionId: undefined,
          seatDefinitionIds: undefined,
        })),
      })));
    }

    setMapSections([]);
    setMapSectionsByShowId({});
    setExistingVenueId(venue?.id);
    setLoadedVenue(venue);
    if (!venue) {
      venueMapLoadRef.current += 1;
      setVenueMapStatus('idle');
      setBasic((current) => ({ ...current, venueName: '', province: '', district: '', ward: '', addressDetail: '' }));
      return;
    }
    setBasic((current) => ({
      ...current,
      venueName: venue.name,
      province: venue.province ?? '',
      district: venue.district ?? '',
      ward: venue.ward ?? '',
      addressDetail: venue.addressDetail ?? '',
    }));
    loadVenueMap(venue.id);
  }, [availableVenues, confirm, existingVenueId, loadVenueMap, loadedVenue, shows]);

  const handleModeChange = useCallback(async (newMode: 'Offline' | 'Online') => {
    if (newMode === basic.mode) return;
    if (newMode === 'Online') {
      const affectedShows = shows.filter((s) => !!s.mapVersionId).length;
      const affectedTickets = shows.reduce((count, show) => count + show.ticketTypes.filter((ticket) =>
        !!ticket.seatMapSectionId || !!ticket.seatDefinitionIds?.length,
      ).length, 0);

      if ((affectedShows > 0 || affectedTickets > 0) && !await confirm({
        title: 'Đổi sang sự kiện trực tuyến?',
        description: `Thao tác này ảnh hưởng tới ${affectedShows} suất diễn (đã gán sơ đồ) và ${affectedTickets} hạng vé (đã gắn khu vực/ghế). Sau khi đổi, các liên kết sơ đồ ghế cũ sẽ bị xóa. Bạn có chắc chắn muốn tiếp tục?`,
        confirmLabel: 'Đổi hình thức',
        cancelLabel: 'Giữ nguyên',
        tone: 'danger',
      })) return;

      if (affectedShows > 0 || affectedTickets > 0) {
        setShows((current) => current.map((show) => ({
          ...show,
          mapVersionId: undefined,
          ticketTypes: show.ticketTypes.map((ticket) => ({
            ...ticket,
            seatMapSectionId: undefined,
            seatDefinitionIds: undefined,
          })),
        })));
      }
      venueMapLoadRef.current += 1;
      setMapSections([]);
      setMapSectionsByShowId({});
      setExistingVenueId(undefined);
      setLoadedVenue(undefined);
      setVenueMapStatus('idle');
    }
    setBasic((current) => ({ ...current, mode: newMode }));
  }, [basic.mode, confirm, shows]);
  const [settings, setSettings] = useState<SettingsData>({
    deliveryMode: 'E-Ticket',
    refundPolicy: 'No-Refund',
    supportContactName: '',
    supportContactPhone: '',
    seoKeywords: '',
  });
  const [bank, setBank] = useState<BankInfoData>({
    bankName: '',
    accountNumber: '',
    accountHolder: '',
    bankBranch: '',
  });

  // ── Load existing event detail & pre-fill form ──
  const loadEvent = useCallback(async (eventId: string, silent = false) => {
    setLoadingEvent(true);
    setSubmitError(null);
    setConflictError(null);
    try {
      const dto = await catalogApi.getMyEvent(eventId);

      // Venue chi tiết (nếu có)
      let venue: Awaited<ReturnType<typeof catalogApi.getVenue>> | undefined;
      if (dto.venueId) {
        try {
          venue = await catalogApi.getVenue(dto.venueId.toString());
        } catch {
          venue = undefined;
        }
      }

      setEventStatus(dto.status);

      // Ghi nhớ venue hiện có để các lần Lưu/Gửi duyệt sau TÁI SỬ DỤNG
      // thay vì tạo venue mới (nguyên nhân làm mất sơ đồ ghế).
      setExistingVenueId(dto.venueId?.toString());
      setLoadedVenue(venue);

      // ── Step 1: Basic info ──
      setBasic({
        title: dto.title ?? '',
        category: dto.categorySlugs?.[0] ?? dto.categorySlug ?? '',
        description: dto.description ?? '',
        mode: dto.mode === 1 ? 'Online' : 'Offline',
        venueName: venue?.name ?? '',
        province: venue?.province ?? '',
        district: venue?.district ?? '',
        ward: venue?.ward ?? '',
        addressDetail: venue?.addressDetail ?? '',
        organizerName: dto.organizerName ?? '',
        organizerInfo: dto.organizerInfo ?? '',
        bannerPcMediaId: dto.bannerMediaId ?? undefined,
        bannerPcPreview: undefined,
        bannerMobileMediaId: dto.bannerMobileMediaId ?? undefined,
        bannerMobilePreview: undefined,
        organizerLogoMediaId: dto.organizerLogoMediaId ?? undefined,
        organizerLogoPreview: undefined,
        // Sự kiện cũ không có cột currency ⇒ VND, giống hệt cách server đọc.
        currency: resolveCurrency(dto.currency),
      });

      // ── Step 2: Shows & Ticket types ──
      const showsData: ShowData[] = (dto.shows ?? []).map((show, si) => ({
        id: `show-${si}-${show.id}`,
        backendId: show.id,
        status: show.status,
        mapVersionId: show.mapVersionId ?? undefined,
        startAt: toDatetimeLocal(show.startAt),
        endAt: toDatetimeLocal(show.endAt),
        ticketTypes: (show.ticketTypes ?? []).map((ticket, ti) => ({
          id: `ticket-${si}-${ti}-${ticket.id}`,
          backendId: ticket.id,
          name: ticket.name,
          price: Number(ticket.price) || 0,
          capacity: ticket.capacity,
          minPerOrder: ticket.minPerOrder,
          maxPerOrder: ticket.maxPerOrder,
          saleStartAt: toDatetimeLocal(ticket.saleStartAt),
          saleEndAt: toDatetimeLocal(ticket.saleEndAt),
          description: ticket.description ?? '',
          image: ticket.imageMediaId ?? '',
          seatMapSectionId: ticket.seatMapSectionId ?? undefined,
          seatDefinitionIds: ticket.seatDefinitionIds?.length ? ticket.seatDefinitionIds : undefined,
          status: ticket.status,
           revision: ticket.revision,
          persistedCapacity: ticket.capacity,
          persistedSeatMapSectionId: ticket.seatMapSectionId ?? undefined,
          persistedSeatDefinitionIds: ticket.seatDefinitionIds ?? [],
          persistedDetails: ticketDetailsSignature({
            name: ticket.name,
            price: Number(ticket.price) || 0,
            minPerOrder: ticket.minPerOrder,
            maxPerOrder: ticket.maxPerOrder,
            saleStartAt: toDatetimeLocal(ticket.saleStartAt),
            saleEndAt: toDatetimeLocal(ticket.saleEndAt),
            description: ticket.description ?? '',
            image: ticket.imageMediaId ?? '',
          }),
        })) as TicketTypeData[],
      }));
      setShows(showsData);

      // Mỗi show có thể dùng snapshot khác nhau; lưu danh sách khu vực riêng theo từng show
      // để dropdown chọn khu vực chỉ hiển thị các khu vực thuộc snapshot của suất đang sửa.
      try {
        const needsDefaultVenueMap = Boolean(dto.venueId) && (
          (dto.shows ?? []).length === 0 || (dto.shows ?? []).some((show) => !show.mapVersionId)
        );
        const defaultVenueMap = needsDefaultVenueMap
          ? await mapApi.getVenueMap(dto.venueId!.toString())
          : null;
        const showsWithMaps = await Promise.all((dto.shows ?? []).map(async (show, si) => {
          const map = show.mapVersionId
            ? await mapApi.getMapVersion(show.mapVersionId)
            : defaultVenueMap;
          if (show.mapVersionId && !map) {
            throw new Error(`Map snapshot của suất ${show.startAt} không tồn tại hoặc không hợp lệ.`);
          }
          return { showId: show.id, clientShowId: `show-${si}-${show.id}`, map };
        }));
        const nextSectionsByShow: Record<string, MapSectionDto[]> = {};
        for (const { showId, clientShowId, map } of showsWithMaps) {
          const sections = map?.sections ?? [];
          nextSectionsByShow[showId] = sections;
          nextSectionsByShow[clientShowId] = sections;
        }
        setMapSectionsByShowId(nextSectionsByShow);
        if (defaultVenueMap?.sections) {
          setMapSections(defaultVenueMap.sections);
        } else {
          const sectionsById = new Map(showsWithMaps.flatMap(({ map }) => map?.sections ?? [])
            .map((section) => [section.id, section] as const));
          setMapSections([...sectionsById.values()]);
        }
        const activeSeatsByShow = new Map<string, Map<string, Set<string>>>();
        for (const { showId, map } of showsWithMaps) {
          if (!map) continue;
          activeSeatsByShow.set(showId, new Map(map.sections.map((section) => [
            section.id,
            new Set(section.rows.flatMap((row) => row.seats?.filter((seat) => seat.isActive).map((seat) => seat.id) ?? [])),
          ] as const)));
        }
        setShows((current) => current.map((show) => {
          const activeSeatsBySection = show.backendId ? activeSeatsByShow.get(show.backendId) : undefined;
          if (!activeSeatsBySection) return show;
          return {
            ...show,
            ticketTypes: show.ticketTypes.map((ticket) => {
              if (!ticket.seatMapSectionId || !ticket.seatDefinitionIds?.length) return ticket;
              const activeSeats = activeSeatsBySection.get(ticket.seatMapSectionId);
              const seatDefinitionIds = activeSeats
                ? ticket.seatDefinitionIds.filter((seatId) => activeSeats.has(seatId))
                : [];
              return seatDefinitionIds.length === ticket.seatDefinitionIds.length
                ? ticket
                : { ...ticket, seatDefinitionIds, capacity: seatDefinitionIds.length || ticket.capacity };
            }),
          };
        }));
      } catch (error) {
        setMapSections([]);
        setMapSectionsByShowId({});
        if (!silent) setSubmitError(error instanceof Error ? error.message : 'Không thể tải sơ đồ ghế.');
      }

      // ── Step 3: Settings ──
      setSettings({
        deliveryMode: (dto.deliveryMode === 'Paper-Ticket' ? 'Paper-Ticket' : 'E-Ticket') as 'E-Ticket' | 'Paper-Ticket',
        refundPolicy: (dto.refundPolicy === 'Refundable' ? 'Refundable' : 'No-Refund') as 'No-Refund' | 'Refundable',
        supportContactName: dto.supportContactName ?? '',
        supportContactPhone: dto.supportContactPhone ?? '',
        seoKeywords: dto.seoKeywords ?? '',
      });

      // ── Step 4: Bank info ──
      setBank({
        bankName: dto.bankName ?? '',
        accountNumber: dto.bankAccountNumber ?? '',
        accountHolder: dto.bankAccountHolder ?? '',
        bankBranch: dto.bankBranch ?? '',
      });
      return true;
    } catch (err) {
      if (!silent) {
        setSubmitError(err instanceof Error ? err.message : 'Không thể tải thông tin sự kiện');
      }
      return false;
    } finally {
      setLoadingEvent(false);
    }
  }, []);

  useEffect(() => {
    setEditingEventId(routeEventId);
    eventCheckpointRef.current = routeEventId;
    if (routeEventId) {
      void loadEvent(routeEventId);
    }
  }, [routeEventId, loadEvent]);

  // A POST can succeed even when the browser loses the response. The client id
  // is also the persisted event id, so a refresh can recover the draft without
  // creating a second event.
  useEffect(() => {
    if (routeEventId) return;
    const checkpointId = sessionStorage.getItem(CREATE_EVENT_CLIENT_ID_KEY);
    if (!checkpointId) return;
    createEventClientIdRef.current = checkpointId;
    let cancelled = false;
    void loadEvent(checkpointId, true).then((restored) => {
      if (!cancelled && restored) {
        setEditingEventId(checkpointId);
        eventCheckpointRef.current = checkpointId;
      }
    });
    return () => { cancelled = true; };
  }, [routeEventId, loadEvent]);

  // Trạng thái cho phép chỉnh sửa:
  // 0=Draft: Sửa toàn bộ thông tin
  // 1=PendingReview: Chỉ cho phép sửa liên kết khu vực sơ đồ ghế và capacity của vé hiện có
  // 2=Published, 3=Completed, 4=Cancelled: Chế độ chỉ xem
  const canEditEvent = !editingEventId || eventStatus === 0;
  const canEditTicketLinks = !editingEventId || eventStatus === 0 || eventStatus === 1;

  const getStatusBanner = () => {
    if (eventStatus === undefined || !editingEventId) return null;
    switch (eventStatus) {
      case 0:
        return {
          title: 'Trạng thái: Bản nháp (Draft)',
          description: 'Sự kiện chưa gửi duyệt. Bạn có thể tự do chỉnh sửa thông tin hoặc thêm suất diễn / hạng vé mới.',
          badge: 'Bản nháp',
          badgeClass: 'bg-emerald-500/10 text-emerald-400 border-emerald-500/30',
        };
      case 1:
        return {
          title: 'Trạng thái: Chờ duyệt (Pending Review)',
          description: 'Sự kiện đang chờ phê duyệt. Thông tin sự kiện và lịch diễn đã khóa; bạn chỉ có thể điều chỉnh số lượng vé và khu vực sơ đồ ghế.',
          badge: 'Chờ duyệt',
          badgeClass: 'bg-amber-500/10 text-amber-300 border-amber-500/30',
        };
      case 2:
        return {
          title: 'Trạng thái: Đã xuất bản (Published)',
          description: 'Sự kiện đã được duyệt và công bố công khai. Toàn bộ thông tin sự kiện, suất diễn và hạng vé đã được khóa.',
          badge: 'Đã xuất bản',
          badgeClass: 'bg-blue-500/10 text-blue-300 border-blue-500/30',
        };
      case 3:
        return {
          title: 'Trạng thái: Đã kết thúc (Completed)',
          description: 'Sự kiện đã diễn ra hoàn tất. Chế độ chỉ xem.',
          badge: 'Đã kết thúc',
          badgeClass: 'bg-gray-500/10 text-gray-300 border-gray-500/30',
        };
      case 4:
        return {
          title: 'Trạng thái: Đã hủy (Cancelled)',
          description: 'Sự kiện đã bị hủy. Chế độ chỉ xem.',
          badge: 'Đã hủy',
          badgeClass: 'bg-red-500/10 text-red-300 border-red-500/30',
        };
      default:
        return null;
    }
  };
  const statusBanner = getStatusBanner();

  // "Lưu" chỉ yêu cầu dữ liệu tối thiểu để backend nhận draft; gửi duyệt áp dụng bộ kiểm tra đầy đủ.
  const canContinue = useCallback(() => {
    if (step === 0) {
      return basic.title.trim().length >= 3;
    }
    if (step === 1) {
      if (shows.length === 0) return false;
      return shows.every((s) => !!s.startAt && !!s.endAt && s.startAt < s.endAt);
    }
    return true;
  }, [step, basic, shows]);

  const nextStep = () => setStep((s) => Math.min(s + 1, STEPS.length - 1));
  const prevStep = () => setStep((s) => Math.max(s - 1, 0));

  // Upload handler
  const handleUpload = useCallback(
    async (file: File, type: 'pc' | 'mobile' | 'logo') => {
      if (!isAuthenticated) { login(); return; }
      const preview = URL.createObjectURL(file);
      if (type === 'pc') setBasic((s) => ({ ...s, bannerPcPreview: preview, bannerPcMediaId: undefined }));
      else if (type === 'mobile') setBasic((s) => ({ ...s, bannerMobilePreview: preview, bannerMobileMediaId: undefined }));
      else if (type === 'logo') setBasic((s) => ({ ...s, organizerLogoPreview: preview, organizerLogoMediaId: undefined }));

      if (file.size > DIRECT_IMAGE_UPLOAD_MAX_BYTES) {
        toast.error('Ảnh tối đa 10MB cho upload trực tiếp. Vui lòng nén ảnh rồi thử lại.');
        return;
      }

      if (!getCurrentOrganizationId()) {
        toast.error('Vui lòng chọn organization trước khi tải ảnh lên.');
        return;
      }

      setUploadingType(type);
      try {
        const asset = await uploadMediaFile(file, 'Catalog');
        if (type === 'pc') setBasic((s) => ({ ...s, bannerPcPreview: preview, bannerPcMediaId: asset.id }));
        else if (type === 'mobile') setBasic((s) => ({ ...s, bannerMobilePreview: preview, bannerMobileMediaId: asset.id }));
        else if (type === 'logo') setBasic((s) => ({ ...s, organizerLogoPreview: preview, organizerLogoMediaId: asset.id }));
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Tải ảnh thất bại');
      } finally {
        setUploadingType(null);
      }
    },
    [isAuthenticated, login, toast]
  );

  /** Upload hình ảnh vé — trả về mediaId để gắn vào ticket */
  const handleUploadTicketImage = useCallback(
    async (file: File): Promise<string> => {
      if (!isAuthenticated) { login(); throw new Error('Vui lòng đăng nhập'); }
      if (!getCurrentOrganizationId()) {
        throw new Error('Vui lòng chọn organization trước khi tải ảnh lên.');
      }
      setUploadingTicket(true);
      try {
        const asset = await uploadMediaFile(file, 'Catalog');
        return asset.id;
      } catch (err) {
        throw err instanceof Error ? err : new Error('Tải ảnh vé thất bại');
      } finally {
        setUploadingTicket(false);
      }
    },
    [isAuthenticated, login]
  );

  // Submit / Save (Lưu = save draft, Gửi duyệt = save + submit)
  const saveEvent = useCallback(
    async (submit: boolean): Promise<boolean> => {
      if (!isAuthenticated) { login(); return false; }
      // React state updates are asynchronous; this synchronous guard closes
      // the double-click/double-submit window before the first POST resolves.
      if (saveInFlightRef.current) return false;
      saveInFlightRef.current = true;
      if (submit) {
        setSubmitting(true);
      } else {
        setSavingDraft(true);
      }
      setSubmitError(null);
      setConflictError(null);
      let venueJustCreated = false;

      try {
        const draftClientId = editingEventId ? undefined : (eventCheckpointRef.current ?? getCreateEventClientId());
        if (!canEditEvent && !canEditTicketLinks) {
          throw new Error('Sự kiện không ở trạng thái cho phép chỉnh sửa.');
        }

        if (submit && !canEditEvent) {
          throw new Error('Chỉ có thể gửi duyệt sự kiện khi đang ở trạng thái Bản nháp (Draft).');
        }

        if (canEditEvent) {
          if (!basic.title.trim()) throw new Error('Vui lòng nhập tên sự kiện.');
          if (basic.mode === 'Offline' && !existingVenueId && !basic.venueName.trim()) {
            throw new Error('Sự kiện offline cần nhập thông tin địa điểm.');
          }
          for (const show of shows) {
            const start = new Date(show.startAt).getTime();
            const end = new Date(show.endAt).getTime();
            if (!show.startAt || !show.endAt || !Number.isFinite(start) || !Number.isFinite(end) || end <= start) {
              throw new Error('Mỗi suất diễn cần có thời gian bắt đầu và kết thúc hợp lệ.');
            }
            for (const ticket of show.ticketTypes) {
              const saleStart = new Date(ticket.saleStartAt).getTime();
              const saleEnd = new Date(ticket.saleEndAt).getTime();
              if (!ticket.name.trim() || !Number.isFinite(ticket.price) || ticket.price < 0 ||
                !Number.isInteger(ticket.capacity) || ticket.capacity <= 0 ||
                !Number.isInteger(ticket.minPerOrder) || ticket.minPerOrder < 1 ||
                !Number.isInteger(ticket.maxPerOrder) || ticket.maxPerOrder < ticket.minPerOrder ||
                !ticket.saleStartAt || !ticket.saleEndAt ||
                !Number.isFinite(saleStart) || !Number.isFinite(saleEnd) || saleEnd <= saleStart) {
                throw new Error('Vui lòng nhập đầy đủ thông tin và số lượng cho từng loại vé.');
              }
            }
          }
        }

        if (submit) {
          if (!basic.bannerPcMediaId) throw new Error('Vui lòng tải ảnh bìa sự kiện trước khi gửi duyệt.');
          if (!basic.category) throw new Error('Vui lòng chọn danh mục sự kiện.');
          if (shows.length === 0) throw new Error('Sự kiện cần ít nhất một suất diễn.');
          for (const show of shows) {
            if (show.ticketTypes.length === 0) throw new Error('Mỗi suất diễn cần ít nhất một loại vé.');
          }
        }

        let persistedUpdatesCount = 0;
        let venueId: string | undefined = existingVenueId;
        let preflightVenueMap: Awaited<ReturnType<typeof mapApi.getVenueMap>> | undefined;
        const persistedShows: Array<{ id: string; mapVersionId?: string }> = [];
        const persistedShowIdsByClientId = new Map<string, string>();
        let serverMapVersionIds: Map<string, string | undefined> | undefined;

        if (canEditEvent && basic.mode === 'Offline' && basic.venueName.trim()) {
          const venuePayload = {
            name: basic.venueName.trim(),
            province: basic.province || undefined,
            district: basic.district || undefined,
            ward: basic.ward || undefined,
            addressDetail: basic.addressDetail || undefined,
          };
          if (!existingVenueId) {
            // Kiểm tra điều kiện hợp lệ trước khi gửi request ghi
            if (!venuePayload.name) {
              throw new Error('Vui lòng nhập tên địa điểm trước khi lưu.');
            }
            try {
              const createdVenue = await catalogApi.createVenue({
                ...venuePayload,
                clientId: eventCheckpointRef.current ?? draftClientId,
              });
              venueId = createdVenue.id;
              setExistingVenueId(createdVenue.id);
              setLoadedVenue(createdVenue);
              setAvailableVenues((venues) => [...venues.filter((venue) => venue.id !== createdVenue.id), createdVenue]);
              venueJustCreated = true;
            } catch (err) {
              throw new Error(`Tạo địa điểm mới thất bại: ${err instanceof Error ? err.message : String(err)}`);
            }
          } else {
            // Venue đã chọn: KHÔNG tự động gọi PUT Venue để tránh ảnh hưởng các sự kiện khác
            venueId = existingVenueId;
          }
        } else if (canEditEvent && basic.mode !== 'Offline') {
          venueId = undefined;
          setExistingVenueId(undefined);
          setLoadedVenue(undefined);
          setMapSections([]);
        }

        if (submit && basic.mode === 'Offline' && venueId) {
          preflightVenueMap = await mapApi.getVenueMap(venueId);
          setMapSections(preflightVenueMap?.sections ?? []);
          if (!preflightVenueMap) {
            throw new Error('Sự kiện offline cần sơ đồ venue trước khi gửi duyệt. Hãy mở “Cấu hình sơ đồ ghế” để tạo sơ đồ.');
          }
        }

        const startTimes = shows.map((s) => new Date(s.startAt).getTime()).filter(Boolean);
        const endTimes = shows.map((s) => new Date(s.endAt).getTime()).filter(Boolean);
        const minStart = startTimes.length > 0 ? new Date(Math.min(...startTimes)).toISOString() : new Date().toISOString();
        const maxEnd = endTimes.length > 0 ? new Date(Math.max(...endTimes)).toISOString() : new Date(Date.now() + 86400000).toISOString();

        const payload = {
          title: basic.title.trim(),
          description: basic.description.trim() || undefined,
          categorySlugs: basic.category ? [basic.category] : [],
          // Backend serializes EventMode as number: 0 = Offline, 1 = Online
          mode: (basic.mode === 'Online' ? 1 : 0) as 0 | 1,
          venueId,
          bannerMediaId: basic.bannerPcMediaId,
          bannerMobileMediaId: basic.bannerMobileMediaId,
          deliveryMode: settings.deliveryMode,
          refundPolicy: settings.refundPolicy,
          supportContactName: settings.supportContactName.trim() || undefined,
          supportContactPhone: settings.supportContactPhone.trim() || undefined,
          seoKeywords: settings.seoKeywords.trim() || undefined,
          bankName: bank.bankName.trim() || undefined,
          bankAccountNumber: bank.accountNumber.trim() || undefined,
          bankAccountHolder: bank.accountHolder.trim() || undefined,
          bankBranch: bank.bankBranch.trim() || undefined,
          organizerName: basic.organizerName.trim() || undefined,
          organizerInfo: basic.organizerInfo.trim() || undefined,
          organizerLogoMediaId: basic.organizerLogoMediaId,
          startAt: minStart,
          endAt: maxEnd,
          currency: basic.currency,
          ...(draftClientId ? { clientId: draftClientId } : {}),
        };

        let eventId = eventCheckpointRef.current;
        if (canEditEvent) {
          const event = eventId
            ? await catalogApi.updateEvent(eventId, payload)
            : await catalogApi.createEvent(payload);
          eventId = event.id;
          eventCheckpointRef.current = eventId;
          if (event.shows) {
            serverMapVersionIds = new Map(event.shows.map(show => [show.id, show.mapVersionId ?? undefined]));
            const versionIds = serverMapVersionIds;
            setShows((current) => current.map((item) => {
              if (!item.backendId || !versionIds.has(item.backendId)) return item;
              return { ...item, mapVersionId: versionIds.get(item.backendId) };
            }));
          }
          setEventStatus(0);
          persistedUpdatesCount++;
        }

        if (!eventId) {
          throw new Error('Không xác định được eventId để lưu các bước tiếp theo.');
        }

        // Checkpoint the event before creating children. A retry now updates
        // this draft instead of creating a second event.
        if (!editingEventId) {
          setEditingEventId(eventId);
        }

        // Persist all shows before any reserved ticket write. A map version
        // assignment needs a durable show id, and ticket writes must see the
        // assigned snapshot rather than the mutable live map.
        for (const show of shows) {
          let showId = show.backendId;
          if (!showId) {
            if (!canEditEvent) continue;
            const createdShow = await catalogApi.createShow(eventId, {
              startAt: new Date(show.startAt).toISOString(),
              endAt: new Date(show.endAt).toISOString(),
              clientId: show.id,
            });
            showId = createdShow.id;
            persistedUpdatesCount++;
            setShows((current) => current.map((item) =>
              item.id === show.id ? { ...item, backendId: showId } : item
            ));
          }
          persistedShowIdsByClientId.set(show.id, showId);
          const mapVersionId = serverMapVersionIds?.has(showId)
            ? serverMapVersionIds.get(showId)
            : show.mapVersionId;
          persistedShows.push({ id: showId, mapVersionId });
        }

        // ShowStatus 2/3 are Completed/Cancelled: closed shows are read-only,
        // so they must not receive map assignments or ticket writes.
        const closedShowIds = new Set(
          shows
            .filter((show) => show.status === 2 || show.status === 3)
            .map((show) => show.backendId)
            .filter((id): id is string => Boolean(id)),
        );
        const hasReservedTicket = shows.some((show) =>
          !closedShowIds.has(show.backendId ?? '')
          && show.ticketTypes.some((ticket) => Boolean(ticket.seatMapSectionId)));
        const needsMapVersion = basic.mode === 'Offline' && Boolean(venueId)
          && (submit || persistedShows.some((show) => !closedShowIds.has(show.id)));

        if (needsMapVersion) {
          if (!venueId) {
            throw new Error(submit
              ? 'Sự kiện offline cần có venue trước khi gửi duyệt.'
              : 'Sự kiện offline cần có venue trước khi lưu hạng vé.');
          }
          if (persistedShows.length === 0) {
            throw new Error('Sự kiện cần ít nhất một suất diễn trước khi gán sơ đồ.');
          }

          let venueMap = preflightVenueMap;
          venueMap ??= await mapApi.getVenueMap(venueId);
          if (!venueMap) {
            if (submit || hasReservedTicket) {
              throw new Error(submit
                ? 'Sự kiện offline cần sơ đồ venue trước khi gửi duyệt. Hãy mở “Cấu hình sơ đồ ghế” để tạo sơ đồ.'
                : 'Sự kiện offline cần sơ đồ venue trước khi lưu hạng vé. Hãy mở “Cấu hình sơ đồ ghế” để tạo sơ đồ.');
            }
          } else {
            const liveToken = venueMap.version ?? venueMap.expectedVersion ?? venueMap.etag;
            let sharedCreatedVersionId: string | undefined = undefined;
            for (let index = 0; index < persistedShows.length; index++) {
              const show = persistedShows[index];
              if (closedShowIds.has(show.id)) continue;

              let mapVersionId = show.mapVersionId;
              if (mapVersionId) {
                const assignedMap = await mapApi.getMapVersion(mapVersionId);
                if (!assignedMap || assignedMap.venueId.toLowerCase() !== venueId.toLowerCase() || assignedMap.version !== liveToken) {
                  mapVersionId = undefined;
                }
              }
              if (!mapVersionId) {
                if (sharedCreatedVersionId) {
                  mapVersionId = sharedCreatedVersionId;
                } else {
                  let resourceId = mapVersionResourceIdsByShowRef.current.get(show.id);
                  if (!resourceId) {
                    resourceId = crypto.randomUUID();
                    mapVersionResourceIdsByShowRef.current.set(show.id, resourceId);
                  }
                  const version = await mapApi.createMapVersion(venueId, resourceId, liveToken);
                  sharedCreatedVersionId = version.versionId;
                  mapVersionId = version.versionId;
                }
              }
              if (show.mapVersionId !== mapVersionId) {
                // Unlink any persisted tickets on this show that reference sections outside the new map version
                const validSectionIds = new Set((venueMap.sections ?? []).map((s) => s.id.toLowerCase()));
                const clientShow = shows.find((s) => s.backendId === show.id || s.id === show.id);
                if (clientShow) {
                  for (let tIdx = 0; tIdx < clientShow.ticketTypes.length; tIdx++) {
                    const ticket = clientShow.ticketTypes[tIdx];
                    if (!ticket.backendId) continue;
                    const currentSectionId = ticket.persistedSeatMapSectionId;
                    if (currentSectionId && !validSectionIds.has(currentSectionId.toLowerCase())) {
                      const expectedRevision = ticket.revision;
                      if (expectedRevision !== undefined) {
                        const unlinked = await catalogApi.updateTicketType(ticket.backendId, {
                          seatMapSectionSpecified: true,
                          seatMapSectionId: undefined,
                          seatDefinitionIds: [],
                          seatDefinitionIdsSpecified: true,
                          expectedRevision,
                        });
                        ticket.revision = unlinked.revision ?? (expectedRevision + 1);
                        ticket.persistedSeatMapSectionId = undefined;
                        ticket.persistedSeatDefinitionIds = [];
                      }
                    }
                  }
                }

                const assigned = await catalogApi.assignMapVersion(show.id, mapVersionId);
                if (assigned.mapVersionId?.toLowerCase() !== mapVersionId.toLowerCase()) {
                  throw new Error(`Catalog chưa xác nhận snapshot map cho suất ${show.id}.`);
                }
                mapVersionId = assigned.mapVersionId;
              }

              persistedShows[index] = { ...show, mapVersionId };
              setShows((current) => current.map((item) =>
                item.backendId === show.id ? { ...item, mapVersionId } : item
              ));
              mapVersionResourceIdsByShowRef.current.delete(show.id);
            }
          }
        }

        // Ticket writes run only after every applicable show has its assigned
        // snapshot, so the backend can enforce snapshot authority for relinks.
        for (const show of shows) {
          const showId = persistedShowIdsByClientId.get(show.id);
          if (!showId) continue;
          if (closedShowIds.has(showId)) continue;

          for (const ticket of show.ticketTypes) {
            if (ticket.backendId) {
              const ticketChanged = ticket.capacity !== ticket.persistedCapacity
                || (ticket.seatMapSectionId ?? undefined) !== ticket.persistedSeatMapSectionId
                || JSON.stringify([...(ticket.seatDefinitionIds ?? [])].sort())
                  !== JSON.stringify([...(ticket.persistedSeatDefinitionIds ?? [])].sort())
                || ticketDetailsSignature(ticket) !== ticket.persistedDetails;
              if (canEditTicketLinks && ticketChanged) {
                const expectedRevision = ticket.revision;
                if (expectedRevision === undefined) {
                  throw new Error(`Thiếu revision của hạng vé "${ticket.name}"; hãy tải lại sự kiện.`);
                }
                const updatedTicket = await catalogApi.updateTicketType(ticket.backendId, {
                  seatMapSectionSpecified: true,
                  seatMapSectionId: ticket.seatMapSectionId,
                  capacity: ticket.capacity,
                  seatDefinitionIds: ticket.seatDefinitionIds?.length ? ticket.seatDefinitionIds : undefined,
                  seatDefinitionIdsSpecified: ticket.seatDefinitionIds !== undefined,
                  ...(canEditEvent ? {
                    name: ticket.name,
                    price: ticket.price,
                    minPerOrder: ticket.minPerOrder,
                    maxPerOrder: ticket.maxPerOrder,
                    description: ticket.description?.trim() || null,
                    descriptionSpecified: true,
                    imageMediaId: ticket.image || null,
                    imageMediaIdSpecified: true,
                    saleStartAt: new Date(ticket.saleStartAt).toISOString(),
                    saleEndAt: new Date(ticket.saleEndAt).toISOString(),
                  } : {}),
                  expectedRevision,
                });
                persistedUpdatesCount++;
                const persistedTicket: TicketTypeData = {
                  ...ticket,
                  name: updatedTicket.name,
                  price: updatedTicket.price,
                  capacity: updatedTicket.capacity,
                  minPerOrder: updatedTicket.minPerOrder,
                  maxPerOrder: updatedTicket.maxPerOrder,
                  saleStartAt: toDatetimeLocal(updatedTicket.saleStartAt),
                  saleEndAt: toDatetimeLocal(updatedTicket.saleEndAt),
                  description: updatedTicket.description ?? '',
                  image: updatedTicket.imageMediaId ?? '',
                  seatMapSectionId: updatedTicket.seatMapSectionId ?? undefined,
                  seatDefinitionIds: updatedTicket.seatDefinitionIds?.length ? updatedTicket.seatDefinitionIds : undefined,
                };
                setShows((current) => current.map((item) => item.id !== show.id ? item : {
                  ...item,
                  ticketTypes: item.ticketTypes.map((itemTicket) => itemTicket.id !== ticket.id ? itemTicket : {
                    ...persistedTicket,
                    status: updatedTicket.status,
                    revision: updatedTicket.revision ?? expectedRevision + 1,
                    persistedCapacity: updatedTicket.capacity,
                    persistedSeatMapSectionId: updatedTicket.seatMapSectionId ?? undefined,
                    persistedSeatDefinitionIds: updatedTicket.seatDefinitionIds ?? [],
                    persistedDetails: ticketDetailsSignature(persistedTicket),
                  }),
                }));
              }
              continue;
            }

            if (!canEditEvent) continue;

            const createdTicket = await catalogApi.createTicketType(showId, {
              seatMapSectionId: ticket.seatMapSectionId || undefined,
              name: ticket.name,
              price: ticket.price,
              capacity: ticket.capacity,
              minPerOrder: ticket.minPerOrder,
              maxPerOrder: ticket.maxPerOrder,
              description: ticket.description?.trim() || undefined,
              imageMediaId: ticket.image || undefined,
              saleStartAt: new Date(ticket.saleStartAt).toISOString(),
              saleEndAt: new Date(ticket.saleEndAt).toISOString(),
              clientId: ticket.id,
              seatDefinitionIds: ticket.seatDefinitionIds?.length ? ticket.seatDefinitionIds : undefined,
            });
            persistedUpdatesCount++;
            setShows((current) => current.map((item) => item.id !== show.id ? item : {
              ...item,
              ticketTypes: item.ticketTypes.map((itemTicket) =>
              itemTicket.id === ticket.id ? {
                ...itemTicket,
                backendId: createdTicket.id,
                name: createdTicket.name,
                price: createdTicket.price,
                seatDefinitionIds: createdTicket.seatDefinitionIds?.length
                  ? createdTicket.seatDefinitionIds
                  : ticket.seatDefinitionIds?.length ? ticket.seatDefinitionIds : undefined,
                minPerOrder: createdTicket.minPerOrder,
                maxPerOrder: createdTicket.maxPerOrder,
                saleStartAt: toDatetimeLocal(createdTicket.saleStartAt),
                saleEndAt: toDatetimeLocal(createdTicket.saleEndAt),
                description: createdTicket.description ?? '',
                image: createdTicket.imageMediaId ?? '',
                status: createdTicket.status,
                revision: createdTicket.revision,
                persistedCapacity: createdTicket.capacity,
                persistedSeatMapSectionId: createdTicket.seatMapSectionId ?? undefined,
                persistedSeatDefinitionIds: createdTicket.seatDefinitionIds ?? ticket.seatDefinitionIds,
                persistedDetails: ticketDetailsSignature({
                  ...ticket,
                  name: createdTicket.name,
                  price: createdTicket.price,
                  minPerOrder: createdTicket.minPerOrder,
                  maxPerOrder: createdTicket.maxPerOrder,
                  saleStartAt: toDatetimeLocal(createdTicket.saleStartAt),
                  saleEndAt: toDatetimeLocal(createdTicket.saleEndAt),
                  description: createdTicket.description ?? '',
                  image: createdTicket.imageMediaId ?? '',
                }),
              } : itemTicket
              ),
            }));
          }
        }

        if (submit) {
          await catalogApi.submitEvent(eventId);
          toast.success('Sự kiện đã được gửi đi duyệt');
          setCreatedId(eventId);
          onCreated(eventId);
        } else {
          // Không hiện “đã lưu” nếu thật ra chưa persist
          if (!canEditEvent && canEditTicketLinks) {
            if (persistedUpdatesCount > 0) {
              toast.success('Đã cập nhật liên kết vé và số lượng thành công');
            } else {
              toast.info('Không có thay đổi nào về hạng vé hoặc số lượng để lưu.');
            }
          } else {
            toast.success('Đã lưu nháp thành công');
          }
        }
        return true;
      } catch (err: unknown) {
        let isConflict = false;
        let msg = '';
        // 3020 = EVENT_CURRENCY_CHANGE_LOCKED. Không phải xung đột dữ liệu tạm thời:
        // tải lại cũng không giúp, và lần lưu sau vẫn bị từ chối. Báo riêng để không
        // dắt người tổ chức đi tải lại dữ liệu rồi mất lựa chọn vừa chọn.
        if (err instanceof ApiError && err.problem?.code === EVENT_CURRENCY_CHANGE_LOCKED) {
          setSubmitError(
            err.problem.message ??
              'Không thể đổi tiền tệ: sự kiện đã có đơn hàng hoặc thanh toán nên các giao dịch cũ vẫn ghi theo đơn vị cũ. Hãy giữ nguyên tiền tệ đã dùng.',
          );
          setConflictError(null);
          toast.error('Không thể đổi tiền tệ của sự kiện đã có giao dịch.');
          return false;
        }
        if (err instanceof ApiError) {
          isConflict = err.status === 409;
          msg = err.message || (isConflict ? 'Xung đột dữ liệu: sự kiện hoặc trạng thái đã bị thay đổi.' : 'Yêu cầu không thành công.');
        } else if (err instanceof Error) {
          isConflict = err.message.includes('409') || err.message.toLowerCase().includes('conflict');
          msg = err.message;
        } else {
          msg = editingEventId ? 'Cập nhật sự kiện thất bại. Vui lòng thử lại.' : 'Tạo sự kiện thất bại. Vui lòng thử lại.';
        }

        if (isConflict) {
          setConflictError(msg);
          toast.error('Không thể lưu do dữ liệu đã thay đổi.');
        } else {
          const detailMsg = venueJustCreated
            ? `Địa điểm đã được tạo thành công, nhưng lưu sự kiện gặp lỗi: ${msg}`
            : msg;
          setSubmitError(detailMsg);
          toast.error(detailMsg);
        }
        return false;
      } finally {
        saveInFlightRef.current = false;
        setSubmitting(false);
        setSavingDraft(false);
      }
    },
    [isAuthenticated, login, basic, shows, settings, bank, editingEventId, existingVenueId, loadedVenue, canEditEvent, canEditTicketLinks, onCreated, getCreateEventClientId, toast]
  );

  const handleSubmit = useCallback(() => saveEvent(true), [saveEvent]);
  const handleSaveDraft = useCallback(() => saveEvent(false), [saveEvent]);
  const handleOpenMapEditor = useCallback(async () => {
    if (editingEventId) {
      if (!await saveEvent(false)) return;
      navigate(`/my-events/${editingEventId}/map`);
      return;
    }

    // A brand-new draft has no event route yet. Checkpoint it first so the
    // Map Editor can load the same event/venue instead of losing the wizard.
    if (!basic.title.trim()) {
      const message = 'Vui lòng nhập tên sự kiện trước khi cấu hình sơ đồ ghế.';
      setSubmitError(message);
      toast.error(message);
      return;
    }
    if (!existingVenueId && !basic.venueName.trim()) {
      const message = 'Vui lòng nhập thông tin địa điểm trước khi cấu hình sơ đồ ghế.';
      setSubmitError(message);
      toast.error(message);
      return;
    }

    if (!await saveEvent(false)) return;
    const eventId = eventCheckpointRef.current;
    if (!eventId) {
      const message = 'Không xác định được sự kiện để mở trình chỉnh sơ đồ.';
      setSubmitError(message);
      toast.error(message);
      return;
    }
    navigate(`/my-events/${eventId}/map`);
  }, [basic, editingEventId, existingVenueId, navigate, saveEvent, toast]);

  // ── Loading (edit mode: đang fetch event) ────────────────────────────────
  if (loadingEvent) {
    return (
      <div className="flex h-screen items-center justify-center bg-[#111419] text-white">
        <LoadingState label="Đang tải thông tin sự kiện..." />
      </div>
    );
  }

  // ── Policy Modal ──────────────────────────────────────────────────────────
  if (showPolicyModal) {
    return (
      <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/80 px-4 backdrop-blur-sm">
        <div className="w-full max-w-xl overflow-hidden rounded-2xl bg-white shadow-2xl">
          <div className="bg-[#f8fafc] px-6 py-5 border-b border-[#e2e8f0]">
            <h2 className="text-sm font-black text-[#0f172a] uppercase tracking-widest">
              LƯU Ý KHI ĐĂNG TẢI SỰ KIỆN
            </h2>
          </div>
          <div className="p-6 space-y-4 text-xs leading-relaxed text-[#334155]">
            <p>
              1. Vui lòng <strong className="text-black">không hiển thị thông tin liên lạc của Ban Tổ Chức</strong> (ví dụ: Số điện thoại/ Email/ Website/ Facebook/ Instagram...) <strong className="text-black">trên banner và trong nội dung bài đăng</strong>. Chỉ sử dụng duy nhất Hotline Ticketbox – 1900.6408.
            </p>
            <p>
              2. Trong trường hợp Ban tổ chức tạo mới hoặc cập nhật sự kiện không đúng theo quy định nêu trên, Ticketbox <strong className="text-[#e11d48]">có quyền từ chối phê duyệt sự kiện</strong>.
            </p>
            <p>
              3. Ticketbox sẽ liên tục kiểm tra thông tin các sự kiện đang được hiển thị trên nền tảng, nếu phát hiện có sai phạm liên quan đến hình ảnh/ nội dung bài đăng, Ticketbox <strong className="text-[#e11d48]">có quyền gỡ bỏ hoặc từ chối cung cấp dịch vụ</strong> đối với các sự kiện này, dựa theo điều khoản 2.9 trong Hợp đồng dịch vụ.
            </p>
          </div>
          <div className="flex justify-center border-t border-[#e2e8f0] px-6 py-4 bg-[#f8fafc]">
            <button
              type="button"
              onClick={() => {
                sessionStorage.setItem(CREATE_POLICY_ACK, 'true');
                setShowPolicyModal(false);
              }}
              className="rounded-lg bg-[#00b156] hover:bg-[#009647] px-10 py-2 text-xs font-bold text-white transition"
            >
              OK
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Success Screen ────────────────────────────────────────────────────────
  if (createdId) {
    return (
      <div className="flex min-h-screen bg-[#0c0f12] items-center justify-center px-4 text-center">
        <div className="max-w-md w-full p-8 rounded-2xl bg-[#14181f] border border-[#1f2937] flex flex-col items-center">
          <div className="mb-6 grid h-20 w-20 place-items-center rounded-full bg-[#00b156]/20">
            <CheckCircle className="h-10 w-10 text-[#00b156]" />
          </div>
          <h2 className="text-xl font-black text-white">Sự kiện đã được tạo thành công!</h2>
          <p className="mt-2 text-xs text-[#9ca3af] leading-relaxed">
            Sự kiện của bạn đã được gửi đi duyệt. Lịch diễn và các loại vé sẽ sẵn sàng khi sự kiện được xuất bản.
          </p>
          <div className="mt-8 flex gap-3">
            <button type="button" onClick={() => navigate('/')}
              className="rounded-xl border border-[#1f2937] px-5 py-2.5 text-xs font-bold text-white hover:border-[#00b156] hover:text-[#00b156] transition">
              Quay về trang chủ
            </button>
            <button type="button" onClick={() => navigate('/my-events')}
              className="rounded-xl bg-[#00b156] px-5 py-2.5 text-xs font-bold text-white hover:bg-[#009647] transition">
              Xem sự kiện của tôi
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Main Layout ───────────────────────────────────────────────────────────
  const stepTabs = (
    <nav className="flex items-center justify-center gap-0">
      {STEPS.map(({ label }, idx) => {
        const isDone = idx < step;
        const isActive = idx === step;
        return (
          <button
            key={label}
            type="button"
            onClick={() => idx < step && setStep(idx)}
            disabled={idx > step}
            className={`relative flex items-center gap-1.5 px-4 h-14 text-[11px] font-bold whitespace-nowrap transition border-b-2 ${
              isActive
                ? 'text-[#22c55e] border-[#22c55e]'
                : isDone
                  ? 'text-[#9ca3af] border-transparent hover:text-white cursor-pointer'
                  : 'text-[#4b5563] border-transparent cursor-not-allowed'
            }`}
          >
            <span className={`flex h-5 w-5 items-center justify-center rounded-full text-[10px] font-black ${
              isDone ? 'bg-[#22c55e] text-black' : isActive ? 'bg-[#22c55e] text-black' : 'bg-[#1f2937] text-[#6b7280]'
            }`}>
              {isDone ? '✓' : idx + 1}
            </span>
            {label}
          </button>
        );
      })}
    </nav>
  );

  const stepActions = (
    <>
      <button
        type="button"
        onClick={handleSaveDraft}
        disabled={savingDraft || !canEditEvent && !canEditTicketLinks}
        className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] bg-transparent px-4 py-2 text-xs font-bold text-white hover:border-[#22c55e] hover:text-[#22c55e] transition disabled:opacity-50 disabled:pointer-events-none"
      >
        {savingDraft ? (
          <><Loader2 className="h-3.5 w-3.5 animate-spin" />Đang lưu...</>
        ) : (
          <>Lưu</>
        )}
      </button>
      {step < STEPS.length - 1 ? (
        <button
          type="button"
          onClick={nextStep}
          disabled={!canContinue()}
          className="rounded-lg bg-[#22c55e] hover:brightness-110 px-4 py-2 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
        >
          Tiếp tục
        </button>
      ) : (
        <button
          type="button"
          onClick={handleSubmit}
          disabled={submitting || !canEditEvent}
          className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] hover:brightness-110 px-4 py-2 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
        >
          {submitting ? (
            <><Loader2 className="h-3.5 w-3.5 animate-spin" />Đang gửi...</>
          ) : (
            <>Gửi duyệt</>
          )}
        </button>
      )}
    </>
  );

  const handleSidebarNav = (item: OrganizerNavItem) => {
    if (item === 'events') {
      navigate('/my-events');
      return;
    }
    if (item === 'venues') {
      navigate('/my-events/venues');
      return;
    }
    // reports / terms — chưa có màn hình, giữ nguyên
  };

  return (
    <OrganizerLayout
      activeItem="events"
      title={
        <span className="block truncate text-sm font-bold text-white">
          {basic.title.trim() || <span className="font-normal text-[#4b5563]">Sự kiện chưa đặt tên...</span>}
        </span>
      }
      headerCenter={stepTabs}
      headerActions={stepActions}
      onCreateEvent={() => undefined}
      onNavigate={handleSidebarNav}
      onNavigateAccount={onNavigateAccount}
      onLogout={onLogout}
    >
      <div className="bg-[#0c0f12] px-6 py-6">
        {/* Status banner for existing event */}
        {statusBanner && (
          <div className="mb-5 flex items-center justify-between rounded-xl border border-[#1f2937] bg-[#14181f] px-5 py-3.5 text-xs">
            <div className="flex items-center gap-3">
              <span className={`rounded-full px-2.5 py-0.5 text-[11px] font-bold border ${statusBanner.badgeClass}`}>
                {statusBanner.badge}
              </span>
              <div>
                <p className="font-bold text-white">{statusBanner.title}</p>
                <p className="text-[11px] text-[#9ca3af] mt-0.5">{statusBanner.description}</p>
              </div>
            </div>
            {routeEventId && (
              <button
                type="button"
                onClick={() => void loadEvent(routeEventId)}
                className="text-xs font-semibold text-[#22c55e] hover:underline shrink-0"
              >
                Làm mới
              </button>
            )}
          </div>
        )}

        {/* 409 Conflict error banner */}
        {conflictError && (
          <div className="mb-5 rounded-xl border border-amber-500/40 bg-amber-500/10 p-4 text-xs text-amber-200 shadow-lg">
            <div className="flex items-start justify-between gap-3">
              <div className="flex items-start gap-3">
                <ShieldAlert className="h-5 w-5 shrink-0 text-amber-400 mt-0.5" />
                <div>
                  <h4 className="font-bold text-amber-300 text-sm">Xung đột dữ liệu (409 Conflict)</h4>
                  <p className="mt-1 text-amber-200/90 leading-relaxed">{conflictError}</p>
                  <p className="mt-1 text-[11px] text-amber-300/70">
                    Dữ liệu trên máy chủ đã thay đổi hoặc trạng thái hiện tại không cho phép thao tác này. Vui lòng bấm nút bên dưới để tải lại dữ liệu mới nhất từ máy chủ.
                  </p>
                </div>
              </div>
              <button
                type="button"
                onClick={() => {
                  setConflictError(null);
                  if (routeEventId || editingEventId) {
                    void loadEvent(routeEventId || editingEventId!);
                  }
                }}
                className="shrink-0 rounded-lg bg-amber-500 hover:bg-amber-400 px-3 py-1.5 text-xs font-bold text-black transition cursor-pointer"
              >
                Tải lại dữ liệu
              </button>
            </div>
          </div>
        )}

        {submitError && (
          <div className="mb-5 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-xs text-red-400">
            {submitError}
          </div>
        )}

        {step === 0 && (
          <StepBasicInfo
            data={basic}
            onChange={(patch) => {
              if (patch.mode && patch.mode !== basic.mode) {
                void handleModeChange(patch.mode);
              } else {
                setBasic((s) => ({ ...s, ...patch }));
              }
            }}
            onUpload={handleUpload}
            uploadingType={uploadingType}
            venues={editingEventId && loadedVenue && !availableVenues.some((venue) => venue.id === loadedVenue.id)
              ? [loadedVenue, ...availableVenues]
              : availableVenues}
            venuesLoadError={venuesLoadError}
            selectedVenueId={existingVenueId}
            onVenueSelect={shows.some((show) => show.backendId) ? undefined : handleVenueSelect}
            venueMapStatus={venueMapStatus}
            onRetryVenueMap={handleRetryLoadVenueMap}
            readOnly={!canEditEvent}
          />
        )}
        {step === 1 && (
          <StepSchedule
            shows={shows}
            onChange={(newShows) => setShows(newShows)}
            onUploadTicketImage={handleUploadTicketImage}
            uploadingTicket={uploadingTicket}
            mapSections={mapSections}
            mapSectionsByShow={mapSectionsByShowId}
            canEditEvent={canEditEvent}
            canEditTicketLinks={canEditTicketLinks}
            currency={basic.currency}
          />
        )}
        {step === 2 && (
          <StepSettings
            data={settings}
            onChange={(patch) => setSettings((s) => ({ ...s, ...patch }))}
            readOnly={!canEditEvent}
          />
        )}
        {step === 3 && (
          <StepReview
            data={{ basic, shows, settings, bank }}
            onChangeBank={(patch) => setBank((s) => ({ ...s, ...patch }))}
             onOpenMapEditor={basic.mode === 'Offline' && canEditEvent ? handleOpenMapEditor : undefined}
            readOnly={!canEditEvent}
          />
        )}

        {/* Bottom nav: Prev / Continue */}
        <div className="mt-8 flex items-center justify-between">
          <button
            type="button"
            onClick={step > 0 ? prevStep : onClose}
            className="text-xs text-[#6b7280] hover:text-white transition flex items-center gap-1"
          >
            ← {step > 0 ? 'Quay lại bước trước' : 'Đóng'}
          </button>

          {step < STEPS.length - 1 ? (
            <button
              type="button"
              onClick={nextStep}
              disabled={!canContinue()}
              className="rounded-xl bg-[#22c55e] hover:brightness-110 px-6 py-2.5 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
            >
              Tiếp theo →
            </button>
          ) : (
            <button
              type="button"
              onClick={handleSubmit}
              disabled={submitting || !canEditEvent}
              className="inline-flex items-center gap-2 rounded-xl bg-[#22c55e] hover:brightness-110 px-6 py-2.5 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
            >
              {submitting ? (
                <><Loader2 className="h-4 w-4 animate-spin" />Đang gửi...</>
              ) : (
                <>Gửi duyệt sự kiện</>
              )}
            </button>
          )}
        </div>
      </div>
    </OrganizerLayout>
  );
}
