import { useCallback, useEffect, useRef, useState } from 'react';
import {
  ArrowLeft,
  ArrowRight,
  Check,
  ChevronRight,
  CloudCheck,
  LockKeyhole,
  Save,
  X,
  CheckCircle,
  Loader2,
  ShieldAlert,
} from 'lucide-react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import { catalogApi, uploadMediaFile, TicketSalesMode, type VenueDto } from '../shared/catalogApi';
import { mapApi, type MapSectionDto } from '../shared/mapApi';
import { getCurrentOrganizationId } from '../shared/organizationContext';
import { DEFAULT_CURRENCY, EVENT_CURRENCY_CHANGE_LOCKED, resolveCurrency } from '../shared/money';
import OrganizerLayout from '../organizer/OrganizerLayout';
import CreateVenueModal from '../organizer/CreateVenueModal';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { LoadingState } from '../components/ui/LoadingState';
import StepBasicInfo, { type BasicInfoData } from './StepBasicInfo';
import StepSchedule, {
  ticketDetailsSignature,
  type ShowData,
  type TicketTypeData,
} from './StepSchedule';
import StepSettings, { type SettingsData, type BankInfoData } from './StepVenue';
import StepReview from './StepReview';
import { CopyShowMapDialog } from '../map/CopyShowMapDialog';
import { dateText } from './schedule';
import { draftIds } from '../map/showMapCopy';
import { plannedSeatType, rememberSeatType } from '../map/plannedSeatType';
import { isGaMode, isMappedMode } from '../shared/catalogApi';
import { summarize, basicIssue } from './review';
import './eventWizard.css';

const STEPS = ['Thông tin sự kiện', 'Suất diễn & vé', 'Cài đặt & nhận tiền', 'Kiểm tra'];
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
const EMPTY_BANK: BankInfoData = { bankName: '', accountNumber: '', accountHolder: '', bankBranch: '' };

/** So tài khoản nhận tiền đã lưu với giá trị trên form (đã trim); chưa biết giá trị lưu = rỗng. */
function sameBank(saved: BankInfoData | null, current: BankInfoData): boolean {
  const base = saved ?? EMPTY_BANK;
  return (
    base.bankName.trim() === current.bankName &&
    base.accountNumber.trim() === current.accountNumber &&
    base.accountHolder.trim() === current.accountHolder &&
    base.bankBranch.trim() === current.bankBranch
  );
}

type PayoutAccess = 'allowed' | 'denied' | 'unknown';

function bankPayload(source: BankInfoData) {
  return {
    bankName: source.bankName.trim() || undefined,
    bankAccountNumber: source.accountNumber.trim() || undefined,
    bankAccountHolder: source.accountHolder.trim() || undefined,
    bankBranch: source.bankBranch.trim() || undefined,
  };
}

/**
 * Có event.payout.update không. /access tính cả quyền người tạo nên dùng được dù flag bật hay tắt.
 * Gọi lỗi (mạng, 5xx) thì không đoán: khóa tài khoản nhận tiền thay vì để lưu rồi gặp 403.
 */
async function loadPayoutPermission(eventId: string): Promise<PayoutAccess> {
  try {
    const access = await catalogApi.getEventAccess(eventId);
    return access.permissions.includes('event.payout.update') ? 'allowed' : 'denied';
  } catch {
    return 'unknown';
  }
}

export default function CreateEventPage() {
  const { id } = useParams<{ id: string }>();
  const routeEventId = id ?? undefined;
  const [editingEventId, setEditingEventId] = useState<string | undefined>(routeEventId);
  const eventCheckpointRef = useRef<string | undefined>(routeEventId);
  // Tài khoản nhận tiền như server đang lưu (hoặc đang ẩn). Chỉ gọi PUT .../payout khi khác giá
  // trị này, để người không có quyền sửa tài khoản vẫn lưu được phần còn lại của sự kiện.
  const savedBankRef = useRef<BankInfoData | null>(null);
  // event.payout.update trên sự kiện đang sửa. Sự kiện mới hoặc flag tắt: người tạo sửa được.
  const [payoutAccess, setPayoutAccess] = useState<PayoutAccess>('allowed');
  const canEditPayout = payoutAccess === 'allowed';
  const createEventClientIdRef = useRef<string | undefined>(undefined);
  const persistedShowIdsByClientIdRef = useRef<Map<string, string>>(new Map());
  const persistedTicketIds = useRef(new Map<string, string>());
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
  const onLogout = () => {
    void authLogout().then(() => navigate('/'));
  };

  // Modals and UI States
  // Khi chỉnh sửa sự kiện đã có (routeEventId), không hiện popup lưu ý tạo mới
  const [showPolicyModal, setShowPolicyModal] = useState(
    () => !routeEventId && sessionStorage.getItem(CREATE_POLICY_ACK) !== 'true'
  );
  const [params, setParams] = useSearchParams();
  const startStep =
    routeEventId && ['2', '3', '4'].includes(params.get('step') ?? '')
      ? Number(params.get('step')) - 1
      : 0;
  const [step, setStep] = useState(startStep);
  const [visited, setVisited] = useState(startStep);
  const [selectedShow, setSelectedShow] = useState(params.get('showId') ?? undefined);
  const [focusField, setFocusField] = useState<string | undefined>(() =>
    startStep === 3 && params.get('showId') ? 'review-' + params.get('showId') : undefined
  );
  const [issue, setIssue] = useState<ReturnType<typeof basicIssue>>();
  const [dirty, setDirty] = useState(!routeEventId);
  const [checking, setChecking] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [copySource, setCopySource] = useState<string>();
  const content = useRef<HTMLDivElement>(null);
  function rememberStep(next: number, selection?: string) {
    if (!routeEventId) return;
    const showId = shows.find((s) => s.id === selection || s.backendId === selection)?.backendId;
    const search = new URLSearchParams(params);
    search.set('step', String(next + 1));
    if (selection && showId) search.set('showId', showId);
    else search.delete('showId');
    setParams(search, { replace: true, preventScrollReset: true });
  }
  const jump = (next: number, field?: string, showId?: string) => {
    if (showId) setSelectedShow(showId);
    rememberStep(next, showId ?? selectedShow);
    setStep(next);
    setVisited((v) => Math.max(v, next));
    setFocusField(field);
    if (content.current) content.current.scrollTop = 0;
  };
  const [submitting, setSubmitting] = useState(false);
  const [loadingEvent, setLoadingEvent] = useState(!!routeEventId);
  const [uploadingType, setUploadingType] = useState<'pc' | 'mobile' | 'logo' | null>(null);
  const [uploadingTicket, setUploadingTicket] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [conflictError, setConflictError] = useState<string | null>(null);
  const [savingDraft, setSavingDraft] = useState(false);
  const [createdId, setCreatedId] = useState<string | null>(null);
  const [eventStatus, setEventStatus] = useState<number | undefined>(undefined);
  // Trạng thái cho phép chỉnh sửa:
  // 0=Draft: Sửa toàn bộ thông tin
  // 1=PendingReview: Chỉ cho phép sửa liên kết khu vực sơ đồ ghế và capacity của vé hiện có
  // 2=Published, 3=Completed, 4=Cancelled: Chế độ chỉ xem
  const canEditEvent = !editingEventId || eventStatus === 0;
  const canEditTicketLinks = !editingEventId || eventStatus === 0 || eventStatus === 1;
  /**
   * VenueId hiện có của sự kiện đang sửa (hoặc venue vừa tạo trong phiên).
   * BẮT BUỘC tái dùng khi lưu: sơ đồ ghế (map_sections) gắn theo CatalogVenueId,
   * nếu tạo venue mới mỗi lần submit thì event sẽ trỏ sang venue trắng và
   * mất sơ đồ đã thiết lập ở trang Map Editor.
   */
  const [organizationReady, setOrganizationReady] = useState(() => !!getCurrentOrganizationId());
  const [existingVenueId, setExistingVenueId] = useState<string | undefined>(undefined);
  const [loadedVenue, setLoadedVenue] = useState<VenueDto | undefined>(undefined);
  const [createVenueOpen, setCreateVenueOpen] = useState(false);
  const [availableVenues, setAvailableVenues] = useState<VenueDto[]>([]);
  const [venuesLoadError, setVenuesLoadError] = useState(false);
  const [venueMapStatus, setVenueMapStatus] = useState<
    'idle' | 'loading' | 'empty' | 'forbidden' | 'error'
  >('idle');
  /** Khu vực sơ đồ ghế của venue — để gắn hạng vé với khu vực ở Step 2. */
  const [mapSectionsByShowId, setMapSectionsByShowId] = useState<Record<string, MapSectionDto[]>>(
    {}
  );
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

      if (!getCurrentOrganizationId()) {
        setAvailableVenues([]);
        setVenuesLoadError(true);
        return;
      }
      void catalogApi
        .getMyVenues(controller.signal)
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
                setShows((current) =>
                  current.map((show) => ({
                    ...show,
                    mapVersionId: undefined,
                    hasShowMap: false,
                    hasMapDraft: false,
                    showMapRevision: undefined,
                    ticketTypes: show.ticketTypes.map((ticket) => ({
                      ...ticket,
                      salesMode: ticket.seatMapSectionId
                        ? TicketSalesMode.Unconfigured
                        : ticket.salesMode,
                      seatMapSectionId: undefined,
                      seatDefinitionIds: undefined,
                    })),
                  }))
                );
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
              setShows((current) =>
                current.map((show) => ({
                  ...show,
                  mapVersionId: undefined,
                  hasShowMap: false,
                  hasMapDraft: false,
                  showMapRevision: undefined,
                  ticketTypes: show.ticketTypes.map((ticket) => ({
                    ...ticket,
                    salesMode: ticket.seatMapSectionId
                      ? TicketSalesMode.Unconfigured
                      : ticket.salesMode,
                    seatMapSectionId: undefined,
                    seatDefinitionIds: undefined,
                  })),
                }))
              );
            }
          }
        });
    };

    setOrganizationReady(!!getCurrentOrganizationId());
    fetchVenues(false);

    const handleOrgChange = () => {
      setCreateVenueOpen(false);
      setOrganizationReady(!!getCurrentOrganizationId());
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
    mapApi
      .getVenueMap(vId)
      .then((map) => {
        if (venueMapLoadRef.current === requestId) {
          const sections = map?.sections ?? [];
          if (!map || sections.length === 0) {
            setVenueMapStatus('empty');
          } else {
            setVenueMapStatus('idle');
          }
        }
      })
      .catch((err) => {
        if (venueMapLoadRef.current === requestId) {
          const status = Number(err?.status || err?.problem?.status || err?.problem?.code);
          if (
            status === 401 ||
            status === 403 ||
            err?.message?.toLowerCase().includes('quyền') ||
            err?.message?.toLowerCase().includes('forbidden')
          ) {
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

  const confirmMapReset = useCallback(
    (modeChange: boolean) => {
      const affectedShows = shows.filter(
        (s) => s.mapVersionId || s.hasShowMap || s.hasMapDraft
      ).length;
      const affectedTickets = shows.reduce(
        (count, show) =>
          count +
          show.ticketTypes.filter(
            (ticket) => !!ticket.seatMapSectionId || !!ticket.seatDefinitionIds?.length
          ).length,
        0
      );
      if (!affectedShows && !affectedTickets) return;
      return confirm({
        title: modeChange ? 'Đổi sang sự kiện trực tuyến?' : 'Đổi địa điểm sự kiện?',
        description: `Thay đổi này ảnh hưởng tới sơ đồ của ${affectedShows} suất diễn và liên kết của ${affectedTickets} hạng vé. Các liên kết khu vực và ghế cũ sẽ bị xóa. Bản nháp sơ đồ có thể bị mất.`,
        confirmLabel: modeChange ? 'Đổi hình thức' : 'Đổi địa điểm',
        cancelLabel: modeChange ? 'Giữ nguyên' : 'Giữ địa điểm',
        tone: 'danger',
      });
    },
    [shows, confirm]
  );
  const handleVenueSelect = useCallback(
    async (venueId: string, createdVenue?: VenueDto) => {
      if (!canEditEvent) return;
      const venue =
        createdVenue ??
        (venueId
          ? (availableVenues.find((candidate) => candidate.id === venueId) ??
            (loadedVenue?.id === venueId ? loadedVenue : undefined))
          : undefined);
      if (venueId && !venue) return;
      if (venue?.id === existingVenueId) return;

      const reset = confirmMapReset(false);
      if (reset && !(await reset)) return;

      if (shows.length > 0) {
        setShows((current) =>
          current.map((show) => ({
            ...show,
            mapVersionId: undefined,
            hasShowMap: false,
            hasMapDraft: false,
            showMapRevision: undefined,
            ticketTypes: show.ticketTypes.map((ticket) => ({
              ...ticket,
              salesMode: ticket.seatMapSectionId ? TicketSalesMode.Unconfigured : ticket.salesMode,
              seatMapSectionId: undefined,
              seatDefinitionIds: undefined,
            })),
          }))
        );
      }

      setMapSectionsByShowId({});
      setDirty(true);
      setExistingVenueId(venue?.id);
      setLoadedVenue(venue);
      if (!venue) {
        venueMapLoadRef.current += 1;
        setVenueMapStatus('idle');
        setBasic((current) => ({
          ...current,
          venueName: '',
          province: '',
          district: '',
          ward: '',
          addressDetail: '',
        }));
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
    },
    [
      availableVenues,
      canEditEvent,
      confirmMapReset,
      existingVenueId,
      loadVenueMap,
      loadedVenue,
      shows,
    ]
  );

  const handleModeChange = useCallback(
    async (newMode: 'Offline' | 'Online') => {
      if (!canEditEvent) return;
      if (newMode === basic.mode) return;
      if (newMode === 'Online') {
        const reset = confirmMapReset(true);
        if (reset && !(await reset)) return;

        setShows((current) =>
          current.map((show) => ({
            ...show,
            mapVersionId: undefined,
            hasShowMap: false,
            hasMapDraft: false,
            showMapRevision: undefined,
            ticketTypes: show.ticketTypes.map((ticket) =>
              ticket.status === 3
                ? ticket
                : {
                    ...ticket,
                    seatMapSectionId: undefined,
                    seatDefinitionIds: undefined,
                    plannedSeatType: undefined,
                    salesMode: TicketSalesMode.GeneralAdmission,
                  }
            ),
          }))
        );
        venueMapLoadRef.current += 1;
        setMapSectionsByShowId({});
        setExistingVenueId(undefined);
        setLoadedVenue(undefined);
        setVenueMapStatus('idle');
      }
      setDirty(true);
      setBasic((current) => ({ ...current, mode: newMode }));
    },
    [basic.mode, canEditEvent, confirmMapReset]
  );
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
    setIssue(undefined);
    setLoadingEvent(true);
    setSubmitError(null);
    setConflictError(null);
    try {
      const dto = await catalogApi.getMyEvent(eventId);
      setPayoutAccess(await loadPayoutPermission(eventId));

      // Venue chi tiết (nếu có)
      let venue: Awaited<ReturnType<typeof catalogApi.getVenue>> | undefined;
      if (dto.venueId) {
        try {
          venue = dto.venueSnapshot ?? (await catalogApi.getVenue(dto.venueId.toString()));
        } catch {
          venue = undefined;
        }
      }

      setDirty(false);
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
        ticketTypes: (show.ticketTypes ?? []).map((ticket, ti) => {
          const salesMode =
            ticket.salesMode !== undefined
              ? ticket.salesMode
              : ticket.seatMapSectionId
                ? TicketSalesMode.Mapped
                : TicketSalesMode.Unconfigured;
          const plannedCapacity = ticket.plannedCapacity ?? ticket.capacity;
          const ticketData: TicketTypeData = {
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
            seatDefinitionIds: ticket.seatDefinitionIds?.length
              ? ticket.seatDefinitionIds
              : undefined,
            status: ticket.status,
            revision: ticket.revision,
            salesMode,
            plannedSeatType: plannedSeatType(ticket),
            plannedCapacity,
            persistedCapacity: ticket.capacity,
            persistedSeatMapSectionId: ticket.seatMapSectionId ?? undefined,
            persistedSeatDefinitionIds: ticket.seatDefinitionIds ?? [],
            persistedSalesMode: salesMode,
            persistedPlannedCapacity: plannedCapacity,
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
          };
          return ticketData;
        }),
      }));
      setShows(showsData);

      // Mỗi show có thể dùng snapshot khác nhau; lưu danh sách khu vực riêng theo từng show
      // để dropdown chọn khu vực chỉ hiển thị các khu vực thuộc snapshot của suất đang sửa.
      try {
        // The venue template is only a drawing aid. It never proves a show has its own map.
        const editor =
          dto.venueId && dto.shows?.length
            ? await catalogApi.getEventEditor(eventId).catch((err: unknown) => {
                if (err instanceof ApiError && err.status === 404) return null;
                throw err;
              })
            : null;
        const byId = new Map(editor?.shows?.map((s) => [s.showId, s]));
        const drafts = editor ? draftIds(editor) : new Set<string>();
        const showsWithMaps = await Promise.all(
          (dto.shows ?? []).map(async (show, si) => {
            const ownMap = byId.get(show.id)?.showMap;
            const snapshot =
              ownMap ??
              (!editor && show.mapVersionId ? await mapApi.getMapVersion(show.mapVersionId) : null);
            const valid = Boolean(
              snapshot && (!snapshot.venueId || snapshot.venueId === dto.venueId)
            );
            return {
              showId: show.id,
              clientShowId: `show-${si}-${show.id}`,
              hasShowMap: valid,
              map: valid ? snapshot : null,
            };
          })
        );
        const mappedIds = new Set(showsWithMaps.filter((s) => s.hasShowMap).map((s) => s.showId));

        const nextSectionsByShow: Record<string, MapSectionDto[]> = {};
        for (const { showId, clientShowId, map } of showsWithMaps) {
          const sections = map?.sections ?? [];
          nextSectionsByShow[showId] = sections;
          nextSectionsByShow[clientShowId] = sections;
        }
        setMapSectionsByShowId(nextSectionsByShow);
        setShows((current) =>
          current.map((show) => {
            const snapshot = show.backendId ? byId.get(show.backendId) : undefined;
            // The organizer snapshot includes the actual seat allocations. Never
            // silently rewrite an invalid capacity or drop IDs on a draft save.
            return {
              ...show,
              hasShowMap: !!show.backendId && mappedIds.has(show.backendId),
              hasMapDraft: !!show.backendId && drafts.has(show.backendId),
              showMapRevision: snapshot?.showMapRevision ?? undefined,
              ticketTypes: show.ticketTypes.map((ticket) => {
                const saved = snapshot?.ticketTypes.find((t) => t.id === ticket.backendId);
                if (
                  !saved ||
                  saved.revision !== ticket.revision ||
                  !saved.seatDefinitionIds?.length
                )
                  return ticket;
                return {
                  ...ticket,
                  seatDefinitionIds: saved.seatDefinitionIds,
                  persistedSeatDefinitionIds: saved.seatDefinitionIds,
                };
              }),
            };
          })
        );
      } catch (error) {
        setMapSectionsByShowId({});
        if (!silent)
          setSubmitError(error instanceof Error ? error.message : 'Không thể tải sơ đồ ghế.');
      }

      // ── Step 3: Settings ──
      setSettings({
        deliveryMode: (dto.deliveryMode === 'Paper-Ticket' ? 'Paper-Ticket' : 'E-Ticket') as
          'E-Ticket' | 'Paper-Ticket',
        refundPolicy: (dto.refundPolicy === 'Refundable' ? 'Refundable' : 'No-Refund') as
          'No-Refund' | 'Refundable',
        supportContactName: dto.supportContactName ?? '',
        supportContactPhone: dto.supportContactPhone ?? '',
        seoKeywords: dto.seoKeywords ?? '',
      });

      // ── Step 4: Bank info ──
      const loadedBank: BankInfoData = {
        bankName: dto.bankName ?? '',
        accountNumber: dto.bankAccountNumber ?? '',
        accountHolder: dto.bankAccountHolder ?? '',
        bankBranch: dto.bankBranch ?? '',
      };
      savedBankRef.current = loadedBank;
      setBank(loadedBank);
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
    if (routeEventId && organizationReady) {
      void loadEvent(routeEventId);
    }
  }, [routeEventId, loadEvent, organizationReady]);

  // A POST can succeed even when the browser loses the response. The client id
  // is also the persisted event id, so a refresh can recover the draft without
  // creating a second event.
  useEffect(() => {
    if (routeEventId || !organizationReady) return;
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
    return () => {
      cancelled = true;
    };
  }, [routeEventId, loadEvent, organizationReady]);

  const getStatusBanner = () => {
    if (eventStatus === undefined || !editingEventId) return null;
    switch (eventStatus) {
      case 0:
        return {
          title: 'Trạng thái: Bản nháp (Draft)',
          description:
            'Sự kiện chưa gửi duyệt. Bạn có thể tự do chỉnh sửa thông tin hoặc thêm suất diễn / hạng vé mới.',
          badge: 'Bản nháp',
          badgeClass: 'bg-emerald-500/10 text-emerald-400 border-emerald-500/30',
        };
      case 1:
        return {
          title: 'Trạng thái: Chờ duyệt (Pending Review)',
          description:
            'Sự kiện đang chờ phê duyệt. Thông tin sự kiện và lịch diễn đã khóa; bạn chỉ có thể điều chỉnh số lượng vé và khu vực sơ đồ ghế.',
          badge: 'Chờ duyệt',
          badgeClass: 'bg-amber-500/10 text-amber-300 border-amber-500/30',
        };
      case 2:
        return {
          title: 'Trạng thái: Đã xuất bản (Published)',
          description:
            'Sự kiện đã được duyệt và công bố công khai. Toàn bộ thông tin sự kiện, suất diễn và hạng vé đã được khóa.',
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

  // Upload handler
  const handleUpload = useCallback(
    async (file: File, type: 'pc' | 'mobile' | 'logo') => {
      if (!isAuthenticated) {
        login();
        return;
      }
      const preview = URL.createObjectURL(file);
      if (type === 'pc')
        setBasic((s) => ({ ...s, bannerPcPreview: preview, bannerPcMediaId: undefined }));
      else if (type === 'mobile')
        setBasic((s) => ({ ...s, bannerMobilePreview: preview, bannerMobileMediaId: undefined }));
      else if (type === 'logo')
        setBasic((s) => ({ ...s, organizerLogoPreview: preview, organizerLogoMediaId: undefined }));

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
        // Gửi kèm sự kiện đang sửa: nhân sự sự kiện chỉ được tải ảnh cho đúng sự kiện được giao.
        const asset = await uploadMediaFile(file, 'Catalog', eventCheckpointRef.current);
        if (type === 'pc')
          setBasic((s) => ({ ...s, bannerPcPreview: preview, bannerPcMediaId: asset.id }));
        else if (type === 'mobile')
          setBasic((s) => ({ ...s, bannerMobilePreview: preview, bannerMobileMediaId: asset.id }));
        else if (type === 'logo')
          setBasic((s) => ({
            ...s,
            organizerLogoPreview: preview,
            organizerLogoMediaId: asset.id,
          }));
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
      if (!isAuthenticated) {
        login();
        throw new Error('Vui lòng đăng nhập');
      }
      if (!getCurrentOrganizationId()) {
        throw new Error('Vui lòng chọn organization trước khi tải ảnh lên.');
      }
      setUploadingTicket(true);
      try {
        const asset = await uploadMediaFile(file, 'Catalog', eventCheckpointRef.current);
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
      if (!isAuthenticated) {
        login();
        return false;
      }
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

      try {
        const draftClientId = editingEventId
          ? undefined
          : (eventCheckpointRef.current ?? getCreateEventClientId());
        if (!canEditEvent && !canEditTicketLinks) {
          throw new Error('Sự kiện không ở trạng thái cho phép chỉnh sửa.');
        }

        if (submit) {
          if (!canEditEvent || !editingEventId || !confirmOpen || dirty)
            throw new Error('Hãy lưu và kiểm tra lại bản nháp trước khi gửi.');
          const submitted = await catalogApi.submitEvent(editingEventId);
          setEventStatus(submitted.status);
          toast.success(
            submitted.status === 2 ? 'Sự kiện đã được xuất bản' : 'Sự kiện đã được gửi đi duyệt'
          );
          setCreatedId(editingEventId);
          onCreated(editingEventId);
          return true;
        }

        if (canEditEvent) {
          if (!basic.title.trim()) throw new Error('Vui lòng nhập tên sự kiện.');
          if (basic.mode === 'Offline' && !existingVenueId) {
            throw new Error('Vui lòng chọn địa điểm đã lưu hoặc bấm “Tạo mới”.');
          }
          if (basic.mode === 'Offline' && !basic.venueName.trim()) {
            throw new Error('Sự kiện offline cần nhập thông tin địa điểm.');
          }
          for (const show of shows) {
            const start = new Date(show.startAt).getTime();
            const end = new Date(show.endAt).getTime();
            if (
              !show.startAt ||
              !show.endAt ||
              !Number.isFinite(start) ||
              !Number.isFinite(end) ||
              end <= start
            ) {
              throw new Error('Mỗi suất diễn cần có thời gian bắt đầu và kết thúc hợp lệ.');
            }
            for (const ticket of show.ticketTypes) {
              const saleStart = new Date(ticket.saleStartAt).getTime();
              const saleEnd = new Date(ticket.saleEndAt).getTime();
              if (
                !ticket.name.trim() ||
                !Number.isFinite(ticket.price) ||
                ticket.price < 0 ||
                !Number.isInteger(ticket.capacity) ||
                ticket.capacity <= 0 ||
                !Number.isInteger(ticket.minPerOrder) ||
                ticket.minPerOrder < 1 ||
                !Number.isInteger(ticket.maxPerOrder) ||
                ticket.maxPerOrder < ticket.minPerOrder ||
                !ticket.saleStartAt ||
                !ticket.saleEndAt ||
                !Number.isFinite(saleStart) ||
                !Number.isFinite(saleEnd) ||
                saleEnd <= saleStart
              ) {
                throw new Error('Vui lòng nhập đầy đủ thông tin và số lượng cho từng loại vé.');
              }
            }
          }
        }

        let persistedUpdatesCount = 0;
        let venueId: string | undefined = existingVenueId;
        const persistedShowIdsByClientId = new Map<string, string>();

        if (canEditEvent && basic.mode !== 'Offline') {
          venueId = undefined;
          setExistingVenueId(undefined);
          setLoadedVenue(undefined);
        }

        const startTimes = shows.map((s) => new Date(s.startAt).getTime()).filter(Boolean);
        const endTimes = shows.map((s) => new Date(s.endAt).getTime()).filter(Boolean);
        const minStart =
          startTimes.length > 0
            ? new Date(Math.min(...startTimes)).toISOString()
            : new Date().toISOString();
        const maxEnd =
          endTimes.length > 0
            ? new Date(Math.max(...endTimes)).toISOString()
            : new Date(Date.now() + 86400000).toISOString();

        const payload = {
          title: basic.title.trim(),
          description: basic.description.trim() || undefined,
          categorySlugs: basic.category ? [basic.category] : [],
          // Backend serializes EventMode as number: 0 = Offline, 1 = Online
          mode: (basic.mode === 'Online' ? 1 : 0) as 0 | 1,
          venueId,
          ...(basic.mode === 'Offline' && venueId
            ? {
                venueSnapshot: {
                  id: venueId,
                  name: basic.venueName.trim(),
                  province: basic.province || undefined,
                  district: basic.district || undefined,
                  ward: basic.ward || undefined,
                  addressDetail: basic.addressDetail || undefined,
                },
              }
            : {}),
          bannerMediaId: basic.bannerPcMediaId,
          bannerMobileMediaId: basic.bannerMobileMediaId,
          deliveryMode: settings.deliveryMode,
          refundPolicy: settings.refundPolicy,
          supportContactName: settings.supportContactName.trim() || undefined,
          supportContactPhone: settings.supportContactPhone.trim() || undefined,
          seoKeywords: settings.seoKeywords.trim() || undefined,
          // Không sửa được tài khoản (thiếu quyền hoặc chưa xác định được quyền): gửi lại đúng giá
          // trị đã tải, không bỏ trống. Flag bật thì PUT bỏ qua các trường này; flag tắt thì PUT vẫn
          // ghi chúng, nên bỏ trống sẽ xóa mất tài khoản nhận tiền khi chỉ sửa tiêu đề.
          ...bankPayload(canEditPayout ? bank : (savedBankRef.current ?? EMPTY_BANK)),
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
          const isUpdate = Boolean(eventId);
          const event = eventId
            ? await catalogApi.updateEvent(eventId, payload)
            : await catalogApi.createEvent(payload);
          eventId = event.id;
          const currentBank: BankInfoData = {
            bankName: bank.bankName.trim(),
            accountNumber: bank.accountNumber.trim(),
            accountHolder: bank.accountHolder.trim(),
            bankBranch: bank.bankBranch.trim(),
          };
          if (isUpdate && canEditPayout && !sameBank(savedBankRef.current, currentBank)) {
            await catalogApi.updateEventPayout(eventId, {
              bankName: currentBank.bankName || undefined,
              bankAccountNumber: currentBank.accountNumber || undefined,
              bankAccountHolder: currentBank.accountHolder || undefined,
              bankBranch: currentBank.bankBranch || undefined,
            });
          }
          savedBankRef.current = currentBank;
          eventCheckpointRef.current = eventId;
          if (event.shows) {
            const versionIds = new Map(
              event.shows.map((show) => [show.id, show.mapVersionId ?? undefined])
            );
            setShows((current) =>
              current.map((item) => {
                if (!item.backendId || !versionIds.has(item.backendId)) return item;
                return { ...item, mapVersionId: versionIds.get(item.backendId) };
              })
            );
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
            setShows((current) =>
              current.map((item) => (item.id === show.id ? { ...item, backendId: showId } : item))
            );
          }
          persistedShowIdsByClientId.set(show.id, showId);
          persistedShowIdsByClientId.set(showId, showId);
          persistedShowIdsByClientIdRef.current.set(show.id, showId);
          persistedShowIdsByClientIdRef.current.set(showId, showId);
        }

        // ShowStatus 2/3 are Completed/Cancelled: closed shows are read-only,
        // so they must not receive ticket writes.
        const closedShowIds = new Set(
          shows
            .filter((show) => show.status === 2 || show.status === 3)
            .map((show) => show.backendId)
            .filter((id): id is string => Boolean(id))
        );

        // Ticket writes run only after every applicable show has its assigned
        // snapshot, so the backend can enforce snapshot authority for relinks.
        for (const show of shows) {
          const showId = persistedShowIdsByClientId.get(show.id);
          if (!showId) continue;
          if (closedShowIds.has(showId)) continue;

          for (const ticket of show.ticketTypes) {
            if (ticket.backendId) {
              const currentSalesMode =
                ticket.salesMode ??
                (ticket.seatMapSectionId ? TicketSalesMode.Mapped : TicketSalesMode.Unconfigured);
              const persistedSalesMode =
                ticket.persistedSalesMode ??
                (ticket.persistedSeatMapSectionId
                  ? TicketSalesMode.Mapped
                  : TicketSalesMode.Unconfigured);
              const currentPlannedCapacity = ticket.plannedCapacity ?? ticket.capacity;
              const persistedPlannedCapacity =
                ticket.persistedPlannedCapacity ?? ticket.persistedCapacity;

              const ticketChanged =
                ticket.capacity !== ticket.persistedCapacity ||
                (ticket.seatMapSectionId ?? undefined) !== ticket.persistedSeatMapSectionId ||
                JSON.stringify([...(ticket.seatDefinitionIds ?? [])].sort()) !==
                  JSON.stringify([...(ticket.persistedSeatDefinitionIds ?? [])].sort()) ||
                ticketDetailsSignature(ticket) !== ticket.persistedDetails ||
                currentSalesMode !== persistedSalesMode ||
                currentPlannedCapacity !== persistedPlannedCapacity;
              if (canEditTicketLinks && ticketChanged) {
                const expectedRevision = ticket.revision;
                if (expectedRevision === undefined) {
                  throw new Error(
                    `Thiếu revision của hạng vé "${ticket.name}"; hãy tải lại sự kiện.`
                  );
                }
                const updatedTicket = await catalogApi.updateTicketType(ticket.backendId, {
                  seatMapSectionSpecified: true,
                  seatMapSectionId: ticket.seatMapSectionId,
                  capacity: ticket.capacity,
                  salesMode: ticket.seatMapSectionId
                    ? TicketSalesMode.Mapped
                    : (ticket.salesMode ?? TicketSalesMode.Unconfigured),
                  plannedCapacity: ticket.plannedCapacity ?? ticket.capacity,
                  seatDefinitionIds: ticket.seatDefinitionIds?.length
                    ? ticket.seatDefinitionIds
                    : undefined,
                  seatDefinitionIdsSpecified: ticket.seatDefinitionIds !== undefined,
                  ...(canEditEvent
                    ? {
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
                      }
                    : {}),
                  expectedRevision,
                });
                rememberSeatType(updatedTicket, ticket.plannedSeatType);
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
                  seatDefinitionIds: updatedTicket.seatDefinitionIds?.length
                    ? updatedTicket.seatDefinitionIds
                    : undefined,
                  salesMode: updatedTicket.salesMode,
                  plannedCapacity: updatedTicket.plannedCapacity ?? updatedTicket.capacity,
                  persistedSalesMode: updatedTicket.salesMode,
                  persistedPlannedCapacity: updatedTicket.plannedCapacity ?? updatedTicket.capacity,
                };
                setShows((current) =>
                  current.map((item) =>
                    item.id !== show.id
                      ? item
                      : {
                          ...item,
                          ticketTypes: item.ticketTypes.map((itemTicket) =>
                            itemTicket.id !== ticket.id
                              ? itemTicket
                              : {
                                  ...persistedTicket,
                                  status: updatedTicket.status,
                                  revision: updatedTicket.revision ?? expectedRevision + 1,
                                  persistedCapacity: updatedTicket.capacity,
                                  persistedSeatMapSectionId:
                                    updatedTicket.seatMapSectionId ?? undefined,
                                  persistedSeatDefinitionIds: updatedTicket.seatDefinitionIds ?? [],
                                  persistedSalesMode: updatedTicket.salesMode,
                                  persistedPlannedCapacity:
                                    updatedTicket.plannedCapacity ?? updatedTicket.capacity,
                                  persistedDetails: ticketDetailsSignature(persistedTicket),
                                }
                          ),
                        }
                  )
                );
              } else if (canEditTicketLinks && !ticketChanged) {
                // Changing only the intended seat type needs no ticket PUT.
                rememberSeatType({ ...ticket, id: ticket.backendId }, ticket.plannedSeatType);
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
              salesMode: ticket.seatMapSectionId
                ? TicketSalesMode.Mapped
                : (ticket.salesMode ?? TicketSalesMode.Unconfigured),
              plannedCapacity: ticket.plannedCapacity ?? ticket.capacity,
              seatDefinitionIds: ticket.seatDefinitionIds?.length
                ? ticket.seatDefinitionIds
                : undefined,
            });
            persistedTicketIds.current.set(ticket.id, createdTicket.id);
            rememberSeatType(createdTicket, ticket.plannedSeatType);
            persistedUpdatesCount++;
            setShows((current) =>
              current.map((item) =>
                item.id !== show.id
                  ? item
                  : {
                      ...item,
                      ticketTypes: item.ticketTypes.map((itemTicket) =>
                        itemTicket.id === ticket.id
                          ? {
                              ...itemTicket,
                              backendId: createdTicket.id,
                              name: createdTicket.name,
                              price: createdTicket.price,
                              seatDefinitionIds: createdTicket.seatDefinitionIds?.length
                                ? createdTicket.seatDefinitionIds
                                : ticket.seatDefinitionIds?.length
                                  ? ticket.seatDefinitionIds
                                  : undefined,
                              minPerOrder: createdTicket.minPerOrder,
                              maxPerOrder: createdTicket.maxPerOrder,
                              saleStartAt: toDatetimeLocal(createdTicket.saleStartAt),
                              saleEndAt: toDatetimeLocal(createdTicket.saleEndAt),
                              description: createdTicket.description ?? '',
                              image: createdTicket.imageMediaId ?? '',
                              status: createdTicket.status,
                              revision: createdTicket.revision,
                              salesMode: createdTicket.salesMode,
                              plannedCapacity:
                                createdTicket.plannedCapacity ?? createdTicket.capacity,
                              persistedCapacity: createdTicket.capacity,
                              persistedSeatMapSectionId:
                                createdTicket.seatMapSectionId ?? undefined,
                              persistedSeatDefinitionIds:
                                createdTicket.seatDefinitionIds ?? ticket.seatDefinitionIds,
                              persistedSalesMode: createdTicket.salesMode,
                              persistedPlannedCapacity:
                                createdTicket.plannedCapacity ?? createdTicket.capacity,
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
                            }
                          : itemTicket
                      ),
                    }
              )
            );
          }
        }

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
        setDirty(false);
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
              'Không thể đổi tiền tệ: sự kiện đã có đơn hàng hoặc thanh toán nên các giao dịch cũ vẫn ghi theo đơn vị cũ. Hãy giữ nguyên tiền tệ đã dùng.'
          );
          setConflictError(null);
          toast.error('Không thể đổi tiền tệ của sự kiện đã có giao dịch.');
          return false;
        }
        if (err instanceof ApiError) {
          isConflict = err.status === 409;
          msg =
            err.message ||
            (isConflict
              ? 'Xung đột dữ liệu: sự kiện hoặc trạng thái đã bị thay đổi.'
              : 'Yêu cầu không thành công.');
        } else if (err instanceof Error) {
          isConflict =
            err.message.includes('409') || err.message.toLowerCase().includes('conflict');
          msg = err.message;
        } else {
          msg = editingEventId
            ? 'Cập nhật sự kiện thất bại. Vui lòng thử lại.'
            : 'Tạo sự kiện thất bại. Vui lòng thử lại.';
        }

        if (isConflict) {
          setConflictError(msg);
          toast.error('Không thể lưu do dữ liệu đã thay đổi.');
        } else {
          setSubmitError(msg);
          toast.error(msg);
        }
        return false;
      } finally {
        saveInFlightRef.current = false;
        setSubmitting(false);
        setSavingDraft(false);
      }
    },
    [
      isAuthenticated,
      login,
      basic,
      shows,
      settings,
      bank,
      confirmOpen,
      dirty,
      editingEventId,
      existingVenueId,
      canEditEvent,
      canEditTicketLinks,
      canEditPayout,
      onCreated,
      getCreateEventClientId,
      toast,
    ]
  );

  const data = { basic, shows, settings, bank, canEditPayout };
  const summary = summarize(data, mapSectionsByShowId);
  const busy = savingDraft || submitting || checking || !!uploadingType || uploadingTicket;
  const draftIssue = canEditEvent ? basicIssue(basic, existingVenueId) : undefined;
  const validSchedule =
    shows.length > 0 && shows.every((s) => Date.parse(s.startAt) < Date.parse(s.endAt));
  useEffect(() => {
    if (!focusField || loadingEvent) return;
    const field = document.getElementById(focusField);
    if (!field) return;
    const detail = field.closest('details');
    if (detail) detail.open = true;
    field.focus({ preventScroll: true });
    field.scrollIntoView?.({ block: 'nearest' });
    setFocusField(undefined);
  }, [focusField, loadingEvent, step, issue]);
  useEffect(() => {
    if ((submitError || conflictError) && content.current) content.current.scrollTop = 0;
  }, [submitError, conflictError]);
  function validateBasic() {
    if (!draftIssue) return true;
    setIssue(draftIssue);
    jump(0, draftIssue.id);
    return false;
  }
  function goTo(next: number) {
    if (next > step && step === 0 && !validateBasic()) return;
    if (next > step && step <= 1 && next > 1 && !validSchedule) {
      jump(1);
      setSubmitError('Thêm suất diễn và chọn giờ kết thúc sau giờ bắt đầu.');
      return;
    }
    setSubmitError(null);
    jump(next);
  }
  async function saveDraft() {
    return validateBasic() && (await saveEvent(false));
  }
  async function ensureSaved() {
    return !dirty && editingEventId ? true : saveDraft();
  }
  async function openMap(target?: string) {
    const chosen = shows.find((s) => s.id === target || s.backendId === target);
    if (!chosen || busy || !(await ensureSaved())) return;
    const eventId = eventCheckpointRef.current;
    const showId = chosen.backendId ?? persistedShowIdsByClientIdRef.current.get(chosen.id);
    if (!eventId || !showId) {
      setSubmitError('Không xác định được suất diễn đã lưu. Hãy tải lại bản nháp.');
      return;
    }
    sessionStorage.removeItem(CREATE_EVENT_CLIENT_ID_KEY);
    const search = new URLSearchParams({ showId, returnStep: String(step + 1) });
    navigate(`/my-events/${eventId}/map?${search}`);
  }
  async function checkForReview() {
    if (busy || !validateBasic()) return;
    if (!(await ensureSaved())) return;
    setChecking(true);
    setSubmitError(null);
    try {
      const eventId = eventCheckpointRef.current;
      if (!eventId) throw new Error('Chưa lưu được sự kiện.');
      const current = await catalogApi.getEventEditor(eventId);
      const draftShows = draftIds(current);
      const currentShows = current.shows.filter((s) => s.status !== 2 && s.status !== 3);
      if (
        current.eventId !== eventId ||
        current.eventStatus !== 'Draft' ||
        currentShows.length !== summary.rows.length ||
        summary.rows.some(({ show }) => {
          const id = show.backendId ?? persistedShowIdsByClientIdRef.current.get(show.id);
          return (
            !id ||
            !currentShows.some((s) => s.showId === id) ||
            (summary.offline && draftShows.has(id))
          );
        })
      ) {
        setConflictError(
          'Danh sách suất diễn hoặc bản nháp sơ đồ đã thay đổi. Hãy tải lại để kiểm tra.'
        );
        return;
      }
      for (const { show, tickets } of summary.rows) {
        const id = show.backendId ?? persistedShowIdsByClientIdRef.current.get(show.id);
        if (!id) throw new Error('Chưa lưu được suất diễn. Hãy thử lưu nháp lại.');
        const preview = await catalogApi.getShowPreview(id);
        if (
          !preview.isReadyForSale ||
          preview.showId !== id ||
          (summary.offline && (!preview.map || preview.map.venueId !== existingVenueId))
        ) {
          setSubmitError(
            'Suất ' +
              dateText(show.startAt) +
              '. ' +
              (preview.validationIssues?.[0] || 'Vui lòng kiểm tra lại sơ đồ và phân bổ vé.')
          );
          return;
        }
        const active = preview.tickets.filter((ticket) => ticket.status !== 3);
        if (
          preview.status !== (show.status ?? 0) ||
          toDatetimeLocal(preview.startAt) !== show.startAt ||
          toDatetimeLocal(preview.endAt) !== show.endAt ||
          (summary.offline &&
            show.showMapRevision != null &&
            preview.showMapRevision !== show.showMapRevision) ||
          active.length !== tickets.length ||
          tickets.some(
            (ticket) =>
              !active.some(
                (saved) =>
                  (ticket.backendId ?? persistedTicketIds.current.get(ticket.id)) === saved.id &&
                  (ticket.status == null || ticket.status === saved.status) &&
                  saved.currency === basic.currency &&
                  (isMappedMode(ticket.salesMode)
                    ? isMappedMode(saved.salesMode)
                    : isGaMode(saved.salesMode)) &&
                  saved.name === ticket.name &&
                  saved.capacity === ticket.capacity &&
                  saved.price === ticket.price &&
                  (saved.seatMapSectionId ?? undefined) === ticket.seatMapSectionId
              )
          )
        ) {
          setConflictError(
            'Thông tin của suất ' + dateText(show.startAt) + ' đã thay đổi. Vui lòng kiểm tra lại.'
          );
          return;
        }
      }
      setConfirmOpen(true);
    } catch {
      setSubmitError('Chưa kiểm tra được các suất diễn. Vui lòng thử lại trước khi gửi duyệt.');
    } finally {
      setChecking(false);
    }
  }
  const firstMissing = summary.missing[0];
  const source = summary.source?.show;
  const canCopy = summary.offline && !!source?.backendId && summary.copyTargets.length > 0;
  const reviewAction = () => {
    if (!summary.rows.length || (firstMissing && !firstMissing.tickets.length))
      return {
        label: 'Bổ sung suất diễn và vé',
        run: () => jump(1, undefined, firstMissing?.show.id),
      };
    if (firstMissing?.show.hasMapDraft && summary.offline)
      return {
        label: 'Tiếp tục sơ đồ suất ' + dateText(firstMissing.show.startAt, true),
        run: () => openMap(firstMissing.show.id),
      };
    if (canCopy && source)
      return {
        label: 'Sao chép từ suất ' + dateText(source.startAt, true),
        run: async () => {
          if (await ensureSaved()) setCopySource(source.backendId);
        },
      };
    if (firstMissing) {
      const { show, hasMap } = firstMissing;
      if (!summary.offline)
        return { label: 'Cấu hình hạng vé', run: () => jump(1, undefined, show.id) };
      return {
        label: (hasMap ? 'Gắn vé suất ' : 'Tạo sơ đồ suất ') + dateText(show.startAt, true),
        run: () => openMap(show.id),
      };
    }
    return { label: checking ? 'Đang kiểm tra…' : 'Kiểm tra điều kiện gửi', run: checkForReview };
  };
  const next =
    step === 3
      ? reviewAction()
      : {
          label: ['Tiếp tục đến suất diễn', 'Tiếp tục đến cài đặt', 'Kiểm tra bản nháp'][step],
          run: () => goTo(step + 1),
        };
  // ── Loading (edit mode: đang fetch event) ────────────────────────────────
  if (!organizationReady) {
    return (
      <OrganizerLayout
        activeItem="events"
        title="Tạo sự kiện"
        onLogout={onLogout}
        onNavigateAccount={onNavigateAccount}
      >
        <p className="p-6" role="status">
          Chọn ban tổ chức trong menu để tiếp tục.
        </p>
      </OrganizerLayout>
    );
  }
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
              1. Vui lòng{' '}
              <strong className="text-black">
                không hiển thị thông tin liên lạc của Ban Tổ Chức
              </strong>{' '}
              (ví dụ: Số điện thoại/ Email/ Website/ Facebook/ Instagram...){' '}
              <strong className="text-black">trên banner và trong nội dung bài đăng</strong>. Chỉ sử
              dụng duy nhất Hotline Ticketbox – 1900.6408.
            </p>
            <p>
              2. Trong trường hợp Ban tổ chức tạo mới hoặc cập nhật sự kiện không đúng theo quy định
              nêu trên, Ticketbox{' '}
              <strong className="text-[#e11d48]">có quyền từ chối phê duyệt sự kiện</strong>.
            </p>
            <p>
              3. Ticketbox sẽ liên tục kiểm tra thông tin các sự kiện đang được hiển thị trên nền
              tảng, nếu phát hiện có sai phạm liên quan đến hình ảnh/ nội dung bài đăng, Ticketbox{' '}
              <strong className="text-[#e11d48]">
                có quyền gỡ bỏ hoặc từ chối cung cấp dịch vụ
              </strong>{' '}
              đối với các sự kiện này, dựa theo điều khoản 2.9 trong Hợp đồng dịch vụ.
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
          <h2 className="text-xl font-black text-white">
            {eventStatus === 2 ? 'Sự kiện đã được xuất bản' : 'Đã gửi sự kiện để duyệt'}
          </h2>
          <p className="mt-2 text-xs text-[#9ca3af] leading-relaxed">
            {eventStatus === 2
              ? 'Trang sự kiện đã được công khai.'
              : 'Bạn có thể theo dõi trạng thái xét duyệt trong danh sách sự kiện.'}
          </p>
          <div className="mt-8 flex gap-3">
            <button
              type="button"
              onClick={() => navigate('/')}
              className="rounded-xl border border-[#1f2937] px-5 py-2.5 text-xs font-bold text-white hover:border-[#00b156] hover:text-[#00b156] transition"
            >
              Quay về trang chủ
            </button>
            <button
              type="button"
              onClick={() => navigate('/my-events')}
              className="rounded-xl bg-[#00b156] px-5 py-2.5 text-xs font-bold text-white hover:bg-[#009647] transition"
            >
              Xem sự kiện của tôi
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Main Layout ───────────────────────────────────────────────────────────
  const saveLabel = eventStatus === 1 ? 'Lưu liên kết vé' : 'Lưu nháp';
  const savedLabel = dirty ? 'Chưa lưu' : eventStatus === 0 ? 'Đã lưu nháp' : 'Đã lưu';
  const header = (
    <div className="ew-header">
      <button type="button" onClick={onClose}>
        <ArrowLeft size={17} /> Sự kiện
      </button>
      <ChevronRight size={14} />
      <strong>{routeEventId ? 'Chỉnh sửa sự kiện' : 'Tạo sự kiện'}</strong>
      <div>
        <strong>{step === 3 ? 'Kiểm tra bản nháp' : STEPS[step]}</strong>
        <small>
          Bước {step + 1}/4 · {savedLabel}
        </small>
      </div>
    </div>
  );
  const save = (
    <div className="ew-save">
      <span role="status">
        <CloudCheck size={16} />
        {savedLabel}
      </span>
      <button
        type="button"
        disabled={!canEditTicketLinks || busy}
        onClick={saveDraft}
        className="ew-btn"
      >
        {savingDraft ? <Loader2 size={17} className="animate-spin" /> : <Save size={16} />}
        {savingDraft ? 'Đang lưu…' : saveLabel}
      </button>
    </div>
  );
  return (
    <OrganizerLayout
      activeItem="events"
      title={header}
      headerActions={save}
      onNavigateAccount={onNavigateAccount}
      onLogout={onLogout}
    >
      <div className="event-wizard">
        <nav className="ew-steps" aria-label="Các bước tạo sự kiện">
          {STEPS.map((label, index) => (
            <button
              key={label}
              type="button"
              aria-current={index === step ? 'step' : undefined}
              data-past={index < step}
              disabled={busy || index > visited}
              onClick={() => goTo(index)}
            >
              <span aria-hidden="true">{index < step ? <Check size={17} /> : index + 1}</span>
              <span>{label}</span>
            </button>
          ))}
        </nav>
        <div className="ew-scroll" ref={content}>
          <div className="ew-body">
            {statusBanner && eventStatus !== 0 && (
              <div className="ew-alert">
                <ShieldAlert size={18} />
                <div>
                  <strong>{statusBanner.title}</strong>
                  <p>{statusBanner.description}</p>
                </div>
                {routeEventId && (
                  <button
                    type="button"
                    className="ew-link"
                    disabled={busy}
                    onClick={() => void loadEvent(routeEventId)}
                  >
                    Làm mới
                  </button>
                )}
              </div>
            )}
            {conflictError && (
              <div className="ew-alert" role="alert">
                <ShieldAlert size={19} />
                <div>
                  <strong>Xung đột dữ liệu (409 Conflict)</strong>
                  <p>{conflictError}</p>
                </div>
                <button
                  type="button"
                  className="ew-btn"
                  disabled={busy}
                  onClick={() => {
                    setConflictError(null);
                    if (editingEventId) void loadEvent(editingEventId);
                  }}
                >
                  Tải lại dữ liệu
                </button>
              </div>
            )}
            {submitError && (
              <div className="ew-error" role="alert">
                {submitError}
              </div>
            )}
            {step === 0 && (
              <StepBasicInfo
                data={basic}
                issue={issue}
                onChange={(patch) => {
                  setIssue(undefined);
                  if (patch.mode && patch.mode !== basic.mode) void handleModeChange(patch.mode);
                  else {
                    setDirty(true);
                    setBasic((s) => ({ ...s, ...patch }));
                  }
                }}
                onUpload={(file, kind) => {
                  setIssue(undefined);
                  setDirty(true);
                  return handleUpload(file, kind);
                }}
                uploadingType={uploadingType}
                venues={
                  existingVenueId &&
                  loadedVenue &&
                  !availableVenues.some((v) => v.id === loadedVenue.id)
                    ? [loadedVenue, ...availableVenues]
                    : availableVenues
                }
                venuesLoadError={venuesLoadError}
                selectedVenueId={existingVenueId}
                onCreateVenue={() => setCreateVenueOpen(true)}
                onVenueSelect={(id) => {
                  setIssue(undefined);
                  void handleVenueSelect(id);
                }}
                venueMapStatus={venueMapStatus}
                onRetryVenueMap={handleRetryLoadVenueMap}
                readOnly={!canEditEvent || savingDraft}
              />
            )}
            {step === 1 && (
              <StepSchedule
                shows={shows}
                initialShowId={selectedShow}
                onSelectShow={(selection) => {
                  setSelectedShow(selection);
                  rememberStep(step, selection);
                }}
                eventId={editingEventId}
                offline={summary.offline}
                onChange={(nextShows) => {
                  setDirty(true);
                  setSubmitError(null);
                  setShows(nextShows);
                }}
                onUploadTicketImage={handleUploadTicketImage}
                uploadingTicket={uploadingTicket}
                mapSectionsByShow={mapSectionsByShowId}
                canEditEvent={canEditEvent && !savingDraft}
                canEditTicketLinks={canEditTicketLinks && !savingDraft}
                currency={basic.currency}
                onOpenMapEditor={summary.offline && canEditEvent ? openMap : undefined}
              />
            )}
            {step === 2 && (
              <StepSettings
                data={settings}
                onChange={(patch) => {
                  setDirty(true);
                  setSettings((s) => ({ ...s, ...patch }));
                }}
                bank={bank}
                onChangeBank={(patch) => {
                  setDirty(true);
                  setBank((s) => ({ ...s, ...patch }));
                }}
                readOnly={!canEditEvent || savingDraft}
                bankReadOnly={!canEditPayout}
                bankNotice={
                  payoutAccess === 'unknown'
                    ? 'Không kiểm tra được quyền sửa tài khoản nhận tiền. Tải lại trang để thử lại.'
                    : undefined
                }
              />
            )}
            {step === 3 && (
              <StepReview
                data={data}
                summary={summary}
                onJump={jump}
                readOnly={!canEditEvent}
                onOpenMapEditor={summary.offline && canEditEvent ? openMap : undefined}
                confirmOpen={confirmOpen}
                onCancel={() => setConfirmOpen(false)}
                onSubmit={async () => {
                  if (!(await saveEvent(true))) setConfirmOpen(false);
                }}
                busy={busy}
              />
            )}
          </div>
        </div>
        <footer className="ew-footer">
          <button
            type="button"
            className="ew-link"
            disabled={busy}
            onClick={() => (step ? goTo(step - 1) : onClose())}
          >
            {step ? <ArrowLeft size={17} /> : <X size={17} />}
            <span>{step ? STEPS[step - 1] : 'Đóng'}</span>
          </button>
          {step === 3 && canEditEvent && (
            <span className="ew-privacy">
              <LockKeyhole size={16} />
              Bản nháp chưa công khai
            </span>
          )}
          {(step !== 3 || canEditEvent) && (
            <button
              type="button"
              id="ew-next"
              className="ew-primary"
              onClick={next.run}
              disabled={busy}
            >
              {next.label}
              <ArrowRight size={17} />
            </button>
          )}
        </footer>
        {copySource && editingEventId && (
          <CopyShowMapDialog
            eventId={editingEventId}
            sourceShowId={copySource}
            onClose={() => setCopySource(undefined)}
            onSaved={() => void loadEvent(editingEventId)}
          />
        )}
      </div>
      {createVenueOpen && (
        <CreateVenueModal
          onClose={() => setCreateVenueOpen(false)}
          onSuccess={(created) => {
            setAvailableVenues((venues) => [
              ...venues.filter((venue) => venue.id !== created.id),
              created,
            ]);
            setVenuesLoadError(false);
            setCreateVenueOpen(false);
            void handleVenueSelect(created.id, created);
            toast.success('Đã tạo địa điểm mới.');
            const requestId = ++venuesRequestIdRef.current;
            venuesAbortRef.current?.abort();
            const controller = new AbortController();
            venuesAbortRef.current = controller;
            void catalogApi
              .getMyVenues(controller.signal)
              .then((venues) => {
                if (venuesRequestIdRef.current === requestId && !controller.signal.aborted) {
                  setAvailableVenues([
                    ...venues.filter((venue) => venue.id !== created.id),
                    created,
                  ]);
                }
              })
              .catch(() => {
                if (venuesRequestIdRef.current === requestId && !controller.signal.aborted)
                  setVenuesLoadError(true);
              });
          }}
        />
      )}
    </OrganizerLayout>
  );
}
