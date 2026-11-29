import { useRef, useState } from 'react';
import { Calendar, Plus, Trash2, Edit3, X, ChevronDown, ChevronUp, MoreVertical, Ticket, Image as ImageIcon, Loader2, MapPin } from 'lucide-react';
import { useConfirm } from '../components/ui/ConfirmDialog';
import type { MapSectionDto } from '../shared/mapApi';
import { TicketSalesMode, isGaMode, isUnconfiguredMode } from '../shared/catalogApi';
import { DEFAULT_CURRENCY, formatAmount, minorUnitDigits, type SupportedCurrency } from '../shared/money';

export interface TicketTypeData {
  id: string; // client-side temp id
  backendId?: string;
  name: string;
  price: number;
  capacity: number;
  minPerOrder: number;
  maxPerOrder: number;
  saleStartAt: string;
  saleEndAt: string;
  description?: string;
  image?: string;
  /**
   * Khu vực trên sơ đồ ghế (map_sections.id) — Reserved Seating.
   * Bỏ trống = vé GA thuần (không hiển thị trên sơ đồ).
   */
  seatMapSectionId?: string;
  /** Ghế cụ thể được mở bán trong suất này; rỗng ở vé GA hoặc map legacy. */
  seatDefinitionIds?: string[];
  /** TicketTypeStatus: 3 = Closed. */
  status?: number;
  /** Optimistic token from the last API response; required for ticket PUTs. */
  revision?: number;
  /** Snapshot from the last API response; used to avoid no-op PUTs. */
  persistedCapacity?: number;
  persistedSeatMapSectionId?: string;
  persistedSeatDefinitionIds?: string[];
  persistedDetails?: string;
  salesMode?: TicketSalesMode;
  plannedCapacity?: number | null;
  persistedSalesMode?: TicketSalesMode;
  persistedPlannedCapacity?: number | null;
}

export function ticketDetailsSignature(ticket: Pick<TicketTypeData,
  'name' | 'price' | 'minPerOrder' | 'maxPerOrder' | 'saleStartAt' | 'saleEndAt' | 'description' | 'image'>): string {
  return JSON.stringify([
    ticket.name,
    ticket.price,
    ticket.minPerOrder,
    ticket.maxPerOrder,
    ticket.saleStartAt,
    ticket.saleEndAt,
    ticket.description ?? '',
    ticket.image ?? '',
  ]);
}

function toDatetimeLocalValue(date: Date): string {
  const localDate = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return localDate.toISOString().slice(0, 16);
}

type TicketFormErrorField = 'name' | 'capacity' | 'minPerOrder' | 'maxPerOrder' | 'saleStartAt' | 'saleEndAt';
const TICKET_FORM_ERROR_LABELS: Record<TicketFormErrorField, string> = {
  name: 'Tên vé',
  capacity: 'Sức chứa',
  minPerOrder: 'Số vé tối thiểu',
  maxPerOrder: 'Số vé tối đa',
  saleStartAt: 'Bắt đầu bán vé',
  saleEndAt: 'Kết thúc bán vé',
};
const TICKET_FORM_ERROR_TARGETS: Record<TicketFormErrorField, string> = {
  name: 'ticket-name',
  capacity: 'ticket-capacity',
  minPerOrder: 'ticket-min-per-order',
  maxPerOrder: 'ticket-max-per-order',
  saleStartAt: 'ticket-sale-start',
  saleEndAt: 'ticket-sale-end',
};

export interface ShowData {
  id: string; // client-side temp id
  backendId?: string;
  /** ShowStatus: 0 Scheduled, 1 Ongoing, 2 Completed, 3 Cancelled. */
  status?: number;
  /** Snapshot map bất biến đã được gán cho show. */
  showMapRevision?: number;
  startAt: string; // yyyy-MM-ddTHH:mm
  endAt: string;
  ticketTypes: TicketTypeData[];
}

interface StepScheduleProps {
  shows: ShowData[];
  onChange: (shows: ShowData[]) => void;
  /** Upload hình ảnh vé qua Media API — trả về mediaId để lưu vào ticketForm.image */
  onUploadTicketImage?: (file: File) => Promise<string>;
  uploadingTicket?: boolean;
  /** Khu vực sơ đồ ghế mặc định của venue. */
  mapSections?: MapSectionDto[];
  /** Khu vực sơ đồ ghế theo từng suất diễn (ưu tiên hơn mapSections khi sửa vé của suất đó). */
  mapSectionsByShow?: Record<string, MapSectionDto[]>;
  canEditEvent?: boolean;
  canEditTicketLinks?: boolean;
  /** Tiền tệ của sự kiện — quyết định bước nhảy của ô giá và nhãn hiển thị. */
  currency?: SupportedCurrency;
  /** Mở Map Editor (lưu nháp và chuyển sang trang sơ đồ ghế) */
  onOpenMapEditor?: (showId?: string) => void;
}

export default function StepSchedule({ shows, onChange, onUploadTicketImage, uploadingTicket, mapSections = [], mapSectionsByShow, canEditEvent = true, canEditTicketLinks = true, currency = DEFAULT_CURRENCY, onOpenMapEditor }: StepScheduleProps) {
  const confirm = useConfirm();
  // VND không có phần lẻ nên `step=1`; loại 2 chữ số cần nhập được 12.50.
  const priceStep = minorUnitDigits(currency) === 0 ? 1 : 0.01;
  const resolveShowSections = (show?: ShowData): MapSectionDto[] => {
    if (!show || !mapSectionsByShow) return mapSections;
    const byBackendId = show.backendId ? mapSectionsByShow[show.backendId] : undefined;
    if (byBackendId !== undefined) return byBackendId;
    const byClientId = mapSectionsByShow[show.id];
    if (byClientId !== undefined) return byClientId;
    return mapSections;
  };
  const sectionNameById = new Map(mapSections.map((s) => [s.id, s.name] as const));
  // Collapsible state for each show card
  const [expandedShows, setExpandedShows] = useState<Record<string, boolean>>(() => {
    const initial: Record<string, boolean> = {};
    if (shows.length > 0) {
      initial[shows[0].id] = true;
    }
    return initial;
  });

  // Local state for ticket modal
  const [isTicketModalOpen, setIsTicketModalOpen] = useState(false);
  const [targetShowIdForTicket, setTargetShowIdForTicket] = useState<string | null>(null);
  const [editingTicketId, setEditingTicketId] = useState<string | null>(null);
  const [ticketImagePreview, setTicketImagePreview] = useState<string | undefined>(undefined);
  const [ticketFormErrors, setTicketFormErrors] = useState<Partial<Record<TicketFormErrorField, string>>>({});
  const ticketErrorSummaryRef = useRef<HTMLDivElement>(null);
  const ticketImageRef = useRef<HTMLInputElement>(null);
  
  const [ticketForm, setTicketForm] = useState<Omit<TicketTypeData, 'id'>>({
    name: '',
    price: 0,
    capacity: 10,
    minPerOrder: 1,
    maxPerOrder: 10,
    saleStartAt: '',
    saleEndAt: '',
    description: '',
    image: '',
    seatMapSectionId: '',
    seatDefinitionIds: undefined,
    salesMode: TicketSalesMode.Unconfigured,
    plannedCapacity: 10,
  });
  const [isFree, setIsFree] = useState(false);

  // Toggle expand/collapse
  const toggleExpand = (showId: string) => {
    setExpandedShows((prev) => ({ ...prev, [showId]: !prev[showId] }));
  };

  // --- Show handlers ---
  const addShow = () => {
    const newId = crypto.randomUUID();
    const newShow: ShowData = {
      id: newId,
      startAt: '',
      endAt: '',
      ticketTypes: [],
    };
    onChange([...shows, newShow]);
    setExpandedShows((prev) => ({ ...prev, [newId]: true }));
  };

  const removeShow = async (showId: string) => {
    const show = shows.find((candidate) => candidate.id === showId);
    if (!show || show.backendId) return;
    if (show.ticketTypes.length > 0 && !await confirm({
      title: 'Xóa suất diễn này?',
      description: `Thao tác này cũng xóa ${show.ticketTypes.length} loại vé chưa lưu trong suất diễn.`,
      confirmLabel: 'Xóa suất diễn',
      cancelLabel: 'Giữ lại',
      tone: 'danger',
    })) return;
    onChange(shows.filter((s) => s.id !== showId));
  };

  const updateShowTime = (showId: string, patch: Partial<Pick<ShowData, 'startAt' | 'endAt'>>) => {
    onChange(
      shows.map((s) => {
        if (s.id === showId) {
          return { ...s, ...patch };
        }
        return s;
      })
    );
  };

  // --- Ticket handlers ---
  const openAddTicketModal = (showId: string) => {
    setTargetShowIdForTicket(showId);
    setEditingTicketId(null);
    setIsFree(false);
    setTicketImagePreview(undefined);
    setTicketFormErrors({});

    const show = shows.find(s => s.id === showId);
    const now = new Date();
    const defaultStart = toDatetimeLocalValue(now);
    const showStart = show?.startAt ? new Date(show.startAt) : undefined;
    const defaultEnd = show?.startAt && showStart && showStart.getTime() > now.getTime()
      ? show.startAt
      : toDatetimeLocalValue(new Date(now.getTime() + 60 * 60 * 1000));

    setTicketForm({
      name: '',
      price: 0,
      capacity: 10,
      minPerOrder: 1,
      maxPerOrder: 10,
      saleStartAt: defaultStart,
      saleEndAt: defaultEnd,
      description: '',
      image: '',
      seatMapSectionId: '',
      seatDefinitionIds: undefined,
      salesMode: TicketSalesMode.Unconfigured,
      plannedCapacity: 10,
    });
    setIsTicketModalOpen(true);
  };

  const openEditTicketModal = (showId: string, ticket: TicketTypeData) => {
    setTargetShowIdForTicket(showId);
    setEditingTicketId(ticket.id);
    setIsFree(ticket.price === 0);
    setTicketImagePreview(ticket.image || undefined);
    setTicketFormErrors({});

    setTicketForm({
      name: ticket.name,
      price: ticket.price,
      capacity: ticket.capacity,
      minPerOrder: ticket.minPerOrder,
      maxPerOrder: ticket.maxPerOrder,
      saleStartAt: ticket.saleStartAt,
      saleEndAt: ticket.saleEndAt,
      description: ticket.description || '',
      image: ticket.image || '',
      seatMapSectionId: ticket.seatMapSectionId || '',
      seatDefinitionIds: ticket.seatDefinitionIds,
      salesMode: ticket.salesMode ?? (ticket.seatMapSectionId ? TicketSalesMode.Mapped : TicketSalesMode.Unconfigured),
      plannedCapacity: ticket.plannedCapacity ?? ticket.capacity,
    });
    setIsTicketModalOpen(true);
  };

  /** Upload hình ảnh vé qua Media API rồi lưu mediaId vào ticketForm.image */
  const handleTicketImagePick = async (file: File | undefined) => {
    if (!file) return;
    if (file.size > 10 * 1024 * 1024) {
      alert('Ảnh tối đa 10MB');
      return;
    }
    if (!onUploadTicketImage) {
      // Fallback: no API wired — still show local preview
      setTicketImagePreview(URL.createObjectURL(file));
      setTicketForm((f) => ({ ...f, image: URL.createObjectURL(file) }));
      return;
    }
    try {
      const mediaId = await onUploadTicketImage(file);
      const preview = URL.createObjectURL(file);
      setTicketImagePreview(preview);
      setTicketForm((f) => ({ ...f, image: mediaId }));
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Tải ảnh vé thất bại');
    }
  };

  const targetShow = targetShowIdForTicket ? shows.find((s) => s.id === targetShowIdForTicket) : undefined;
  const editingTicket = targetShow && editingTicketId
    ? targetShow.ticketTypes.find((t) => t.id === editingTicketId)
    : undefined;
  const isExistingBackendTicket = !!editingTicket?.backendId;
  const selectableSections = resolveShowSections(targetShow);
  const targetSectionNameById = new Map(selectableSections.map((s) => [s.id, s.name] as const));
  const cleanSectionId = (ticketForm.seatMapSectionId && ticketForm.seatMapSectionId !== '__ga__')
    ? ticketForm.seatMapSectionId
    : undefined;
  const selectedMapSection = cleanSectionId
    ? selectableSections.find((section) => section.id === cleanSectionId)
    : undefined;
  const activeSeatIds = (section: MapSectionDto | undefined): string[] =>
    section?.type === 1
      ? section.rows.flatMap((row) => row.seats?.filter((seat) => seat.isActive).map((seat) => seat.id) ?? [])
      : [];
  const seatsAllocatedToSiblingTickets = new Set(
    (targetShow?.ticketTypes ?? [])
      .filter((ticket) => ticket.id !== editingTicketId
        && ticket.status !== 3
        && cleanSectionId
        && ticket.seatMapSectionId === cleanSectionId)
      .flatMap((ticket) => ticket.seatDefinitionIds?.length
        ? ticket.seatDefinitionIds
        : activeSeatIds(selectedMapSection)),
  );
  const selectedSectionSeatIds = activeSeatIds(selectedMapSection);
  const availableSectionSeatIds = selectedSectionSeatIds.filter((seatId) => !seatsAllocatedToSiblingTickets.has(seatId));
  const isReservedSeatSection = selectedMapSection?.type === 1;
  const capacityDisabled = isReservedSeatSection || (!!cleanSectionId && !selectedMapSection)
    || (isExistingBackendTicket ? !canEditTicketLinks : !canEditEvent);

  const saveTicket = () => {
    if (!targetShowIdForTicket) return;
    const errors: Partial<Record<TicketFormErrorField, string>> = {};
    if (!ticketForm.name.trim()) {
      errors.name = 'Vui lòng nhập tên loại vé.';
    }
    if (!Number.isInteger(ticketForm.capacity) || ticketForm.capacity < 1) {
      errors.capacity = 'Sức chứa phải là số nguyên lớn hơn 0.';
    }
    if (!Number.isInteger(ticketForm.minPerOrder) || ticketForm.minPerOrder < 1) {
      errors.minPerOrder = 'Số vé tối thiểu phải là số nguyên lớn hơn 0.';
    }
    if (!Number.isInteger(ticketForm.maxPerOrder) || ticketForm.maxPerOrder < 1) {
      errors.maxPerOrder = 'Số vé tối đa phải là số nguyên lớn hơn 0.';
    } else if (ticketForm.maxPerOrder > ticketForm.capacity) {
      errors.maxPerOrder = 'Số vé tối đa không được vượt sức chứa.';
    }
    if (ticketForm.minPerOrder > ticketForm.maxPerOrder) {
      errors.minPerOrder = 'Số vé tối thiểu không được vượt số vé tối đa.';
    }
    const saleStart = Date.parse(ticketForm.saleStartAt);
    const saleEnd = Date.parse(ticketForm.saleEndAt);
    if (!ticketForm.saleStartAt || !Number.isFinite(saleStart)) {
      errors.saleStartAt = 'Vui lòng chọn thời điểm bắt đầu bán vé hợp lệ.';
    }
    if (!ticketForm.saleEndAt || !Number.isFinite(saleEnd)) {
      errors.saleEndAt = 'Vui lòng chọn thời điểm kết thúc bán vé hợp lệ.';
    } else if (Number.isFinite(saleStart) && saleEnd <= saleStart) {
      errors.saleEndAt = 'Thời điểm kết thúc phải sau thời điểm bắt đầu.';
    }
    if (Object.keys(errors).length > 0) {
      setTicketFormErrors(errors);
      requestAnimationFrame(() => ticketErrorSummaryRef.current?.focus());
      return;
    }

    const priceValue = isFree ? 0 : ticketForm.price;
    const actualSectionId = cleanSectionId;
    const actualSalesMode = actualSectionId
      ? TicketSalesMode.Mapped
      : (isGaMode(ticketForm.salesMode) || ticketForm.seatMapSectionId === '__ga__'
          ? TicketSalesMode.GeneralAdmission
          : (ticketForm.salesMode ?? TicketSalesMode.Unconfigured));

    onChange(
      shows.map((s) => {
        if (s.id === targetShowIdForTicket) {
          let updatedTickets: TicketTypeData[];
          const finalTicket = {
            ...ticketForm,
            price: priceValue,
            seatMapSectionId: actualSectionId,
            salesMode: actualSalesMode,
            plannedCapacity: ticketForm.capacity,
          };
          if (editingTicketId) {
            updatedTickets = s.ticketTypes.map((t) => {
              if (t.id === editingTicketId) {
                if (t.backendId) {
                  // Draft ticket details and map allocation are persisted together on save.
                  return {
                    ...t,
                    ...finalTicket,
                  };
                }
                return { ...t, ...finalTicket };
              }
              return t;
            });
          } else {
            updatedTickets = [
              ...s.ticketTypes,
              { id: crypto.randomUUID(), ...finalTicket },
            ];
          }
          return { ...s, ticketTypes: updatedTickets };
        }
        return s;
      })
    );

    setIsTicketModalOpen(false);
    setTargetShowIdForTicket(null);
    setEditingTicketId(null);
  };

  const deleteTicket = async (showId: string, ticketId: string) => {
    const show = shows.find((s) => s.id === showId);
    const ticket = show?.ticketTypes.find((t) => t.id === ticketId);
    if (ticket?.backendId) {
      alert('Hạng vé đã lưu trên hệ thống không thể xóa trực tiếp.');
      return;
    }
    if (await confirm({
      title: 'Xóa loại vé này?',
      description: 'Loại vé chưa lưu sẽ bị xóa khỏi suất diễn.',
      confirmLabel: 'Xóa loại vé',
      cancelLabel: 'Giữ lại',
      tone: 'danger',
    })) {
      onChange(
        shows.map((s) => {
          if (s.id === showId) {
            return { ...s, ticketTypes: s.ticketTypes.filter((t) => t.id !== ticketId) };
          }
          return s;
        })
      );
    }
  };

  const formatDateDisplay = (dateString: string) => {
    if (!dateString) return 'Chưa cấu hình thời gian';
    const date = new Date(dateString);
    if (Number.isNaN(date.getTime())) return dateString;
    const pad = (n: number) => n.toString().padStart(2, '0');
    return `${pad(date.getDate())}-${pad(date.getMonth() + 1)}-${date.getFullYear()} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
  };

  return (
    <div className="space-y-6">
      {/* Header and top buttons */}
      <div className="flex items-center justify-between">
        <h2 className="text-lg font-bold text-white">Thời gian và Loại vé</h2>
        <div className="flex items-center gap-3">
          {onOpenMapEditor && (
            <button
              type="button"
              onClick={() => void onOpenMapEditor()}
              className="flex items-center gap-1.5 rounded-lg border border-[#38bdf8]/40 bg-[#38bdf8]/10 px-3.5 py-1.5 text-xs font-bold text-[#38bdf8] hover:bg-[#38bdf8]/20 transition"
              title="Lưu bản nháp hiện tại và mở trình thiết kế sơ đồ ghế"
            >
              <MapPin className="h-4 w-4" />
              Lưu nháp và mở map
            </button>
          )}
          <button
            type="button"
            onClick={addShow}
            disabled={!canEditEvent}
            className="flex items-center gap-1.5 rounded-lg border border-[#00b156] px-3.5 py-1.5 text-xs font-bold text-[#00b156] hover:bg-[#00b156]/5 transition"
          >
            Tạo suất diễn
            <Plus className="h-4 w-4" />
          </button>
        </div>
      </div>

      {/* Configuration progress banner */
      shows.length > 0 && shows.some((s) => s.ticketTypes.length > 0) && (() => {
        const totalTickets = shows.reduce((sum, s) => sum + s.ticketTypes.length, 0);
        const unconfiguredTickets = shows.reduce((sum, s) => sum + s.ticketTypes.filter((t) => isUnconfiguredMode(t.salesMode) && !t.seatMapSectionId).length, 0);
        const configuredTickets = totalTickets - unconfiguredTickets;
        return (
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-[#1f2937] bg-[#14181f] p-4 text-xs">
            <div className="flex items-center gap-3">
              <div className="rounded-lg bg-[#38bdf8]/10 p-2 text-[#38bdf8]">
                <MapPin className="h-5 w-5" />
              </div>
              <div>
                <p className="font-bold text-white">
                  Tiến độ cấu hình sơ đồ ghế: {configuredTickets}/{totalTickets} loại vé
                </p>
                <p className="text-[11px] text-muted">
                  {unconfiguredTickets > 0
                    ? `${unconfiguredTickets} loại vé đang ở chế độ Chưa cấu hình. Vui lòng mở Map Editor để gán khu vực hoặc chọn mở bán tự do trước khi xuất bản.`
                    : 'Tất cả loại vé đã được gắn khu vực hoặc cấu hình mở bán tự do.'}
                </p>
              </div>
            </div>
            {onOpenMapEditor && (
              <button
                type="button"
                onClick={() => void onOpenMapEditor()}
                className="rounded-lg bg-[#38bdf8] hover:bg-[#38bdf8]/90 px-3.5 py-1.5 text-xs font-bold text-black transition shrink-0"
              >
                Mở Map Editor
              </button>
            )}
          </div>
        );
      })()}

      {shows.length === 0 ? (
        <div className="flex flex-col items-center justify-center border-2 border-dashed border-[#1f2937] rounded-xl py-16 px-4 text-center">
          <Calendar className="h-12 w-12 text-[#00b156]/40 mb-3" />
          <span className="text-sm font-bold text-white">Chưa có ngày sự kiện nào</span>
          <span className="text-xs text-muted max-w-xs mt-1 leading-relaxed">Vui lòng bấm nút &quot;Tạo suất diễn&quot; ở góc trên để cấu hình lịch diễn đầu tiên của bạn.</span>
        </div>
      ) : (
        <div className="space-y-4">
          {shows.map((show, idx) => {
            const isExpanded = expandedShows[show.id];
            
            return (
              <div key={show.id} className="border border-[#1f2937] bg-[#14181f] rounded-xl overflow-hidden">
                {/* Header of card */}
                <div 
                  onClick={() => toggleExpand(show.id)}
                  className="flex items-center justify-between px-5 py-4 cursor-pointer hover:bg-[#1a2029]/30 transition select-none"
                >
                  <div className="flex items-center gap-3">
                    {isExpanded ? <ChevronUp className="h-4 w-4 text-muted" /> : <ChevronDown className="h-4 w-4 text-muted" />}
                    <span className="text-xs font-bold text-white">
                      {show.startAt ? `${formatDateDisplay(show.startAt)} - ${show.ticketTypes.length} loại vé` : `Ngày sự kiện #${idx + 1}`}
                    </span>
                  </div>
                  
                  {isExpanded ? (
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        if (!show.backendId) void removeShow(show.id);
                      }}
                      disabled={!!show.backendId}
                      title={show.backendId ? 'Suất diễn đã lưu trên hệ thống không thể xóa' : 'Xóa suất diễn'}
                      aria-label={show.backendId ? 'Suất diễn đã lưu trên hệ thống không thể xóa' : 'Xóa suất diễn'}
                      className="grid min-h-11 min-w-11 place-items-center rounded-full text-red-500 transition hover:bg-red-500/10 disabled:cursor-not-allowed disabled:opacity-40"
                    >
                      <X className="h-4 w-4" />
                    </button>
                  ) : (
                    <MoreVertical className="h-4 w-4 text-muted" />
                  )}
                </div>

                {/* Content body */}
                {isExpanded && (
                  <div className="px-5 pb-5 border-t border-[#1f2937]/50 pt-5 space-y-5">
                    {/* Input times */}
                    <div className="grid gap-5 md:grid-cols-2">
                      <div>
                        <div className="mb-2 flex items-center justify-between">
                          <label className="text-xs font-bold text-muted uppercase tracking-wider">Thời gian bắt đầu</label>
                          {show.backendId && (
                            <span className="text-[10px] text-amber-400 font-medium">Đã lưu — không thể sửa</span>
                          )}
                        </div>
                        <input
                          type="datetime-local"
                          value={show.startAt}
                          disabled={!!show.backendId || !canEditEvent}
                          onChange={(e) => updateShowTime(show.id, { startAt: e.target.value })}
                          className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] transition [color-scheme:dark] disabled:opacity-50"
                        />
                      </div>
                      <div>
                        <div className="mb-2 flex items-center justify-between">
                          <label className="text-xs font-bold text-muted uppercase tracking-wider">Thời gian kết thúc</label>
                          {show.backendId && (
                            <span className="text-[10px] text-amber-400 font-medium">Đã lưu — không thể sửa</span>
                          )}
                        </div>
                        <input
                          type="datetime-local"
                          value={show.endAt}
                          disabled={!!show.backendId || !canEditEvent}
                          onChange={(e) => updateShowTime(show.id, { endAt: e.target.value })}
                          className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] transition [color-scheme:dark] disabled:opacity-50"
                        />
                      </div>
                    </div>

                    {/* Ticket list inside card */}
                    <div className="space-y-3">
                      <label className="text-xs font-bold text-white flex items-center gap-1">
                        <span className="text-red-500">*</span> Loại vé
                      </label>

                      {show.ticketTypes.length === 0 ? (
                        <div className="text-center py-6 border border-dashed border-[#1f2937] rounded-xl text-xs text-muted bg-[#0c0f12]/30">
                          Chưa có loại vé nào. Vui lòng bấm vào nút bên dưới để tạo loại vé mới.
                        </div>
                      ) : (
                        <div className="space-y-2">
                          {show.ticketTypes.map((ticket) => (
                            <div 
                              key={ticket.id} 
                              className="flex items-center justify-between rounded-xl bg-[#0c0f12] border border-[#1f2937] px-4 py-3"
                            >
                              <div className="flex items-center gap-3 min-w-0">
                                <Ticket className="h-4 w-4 text-[#00b156]" />
                                <span className="text-xs font-bold text-white truncate">{ticket.name}</span>
                                <span className="text-[10px] text-muted font-semibold bg-[#14181f] px-2 py-0.5 rounded border border-[#1f2937]">
                                  {ticket.price === 0 ? 'Miễn phí' : formatAmount(ticket.price, currency)} • {ticket.capacity} vé
                                </span>
                                {ticket.seatMapSectionId ? (
                                  <span className="inline-flex items-center gap-1 text-[10px] font-bold text-[#38bdf8] bg-[#38bdf8]/10 px-2 py-0.5 rounded border border-[#38bdf8]/30">
                                    <MapPin className="h-3 w-3" />
                                    {resolveShowSections(show).find((s) => s.id === ticket.seatMapSectionId)?.name ?? sectionNameById.get(ticket.seatMapSectionId) ?? 'Khu vực'}
                                  </span>
                                ) : isGaMode(ticket.salesMode) ? (
                                  <span className="inline-flex items-center gap-1 text-[10px] font-bold text-emerald-400 bg-emerald-500/10 px-2 py-0.5 rounded border border-emerald-500/30">
                                    GA tự do
                                  </span>
                                ) : (
                                  <span className="inline-flex items-center gap-1 text-[10px] font-bold text-amber-400 bg-amber-500/10 px-2 py-0.5 rounded border border-amber-500/30">
                                    Chưa cấu hình chế độ bán
                                  </span>
                                )}
                              </div>
                              <div className="flex items-center gap-2">
                                <button
                                  type="button"
                                  onClick={() => openEditTicketModal(show.id, ticket)}
                                  className="p-1.5 rounded-lg border border-[#1f2937] bg-[#14181f] text-white hover:bg-white hover:text-black transition"
                                  title="Chỉnh sửa vé"
                                >
                                  <Edit3 className="h-3.5 w-3.5" />
                                </button>
                                <button
                                  type="button"
                                  onClick={() => deleteTicket(show.id, ticket.id)}
                                  disabled={!!ticket.backendId || !canEditEvent}
                                  title={ticket.backendId ? 'Hạng vé đã lưu trên hệ thống không thể xóa' : 'Xóa loại vé'}
                                  className="p-1.5 rounded-lg bg-red-500 text-white hover:bg-red-600 transition disabled:cursor-not-allowed disabled:opacity-40"
                                >
                                  <Trash2 className="h-3.5 w-3.5" />
                                </button>
                              </div>
                            </div>
                          ))}
                        </div>
                      )}

                      {/* Add ticket type button */}
                      <div className="flex flex-wrap items-center justify-center gap-3 pt-2">
                        <button
                          type="button"
                          onClick={() => openAddTicketModal(show.id)}
                          disabled={!canEditEvent}
                          className="inline-flex items-center gap-1 px-4 py-2 rounded-xl text-xs font-bold text-[#00b156] bg-[#00b156]/5 hover:bg-[#00b156]/10 transition disabled:cursor-not-allowed disabled:opacity-40"
                        >
                          <Plus className="h-4 w-4" />
                          Tạo loại vé mới
                        </button>
                        {onOpenMapEditor && (
                          <button
                            type="button"
                            onClick={() => void onOpenMapEditor(show.backendId || show.id)}
                            className="inline-flex items-center gap-1 px-3.5 py-2 rounded-xl text-xs font-bold text-[#38bdf8] bg-[#38bdf8]/10 hover:bg-[#38bdf8]/20 transition"
                          >
                            <MapPin className="h-3.5 w-3.5" />
                            Cấu hình map cho suất này
                          </button>
                        )}
                      </div>
                    </div>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}

      {/* TICKET FORM MODAL (replicates Ticketbox modal layout) */}
      {isTicketModalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/80 px-4 backdrop-blur-xs">
          <div className="flex max-h-[90vh] w-full max-w-4xl flex-col overflow-hidden rounded-2xl border border-[#1f2937] bg-[#14181f] text-white shadow-2xl">
            {/* Modal header */}
            <div className="flex shrink-0 items-center justify-between border-b border-[#1f2937] px-6 py-4">
              <h3 className="text-sm font-bold text-center w-full uppercase tracking-wider text-white">
                {editingTicketId ? (isExistingBackendTicket ? 'Cập nhật loại vé (Đã lưu trên hệ thống)' : 'Chỉnh sửa loại vé') : 'Tạo loại vé mới'}
              </h3>
              <button
                type="button"
                onClick={() => setIsTicketModalOpen(false)}
                className="p-1.5 rounded-lg text-muted hover:text-white transition"
              >
                <X className="h-5 w-5" />
              </button>
            </div>

            {/* Modal body */}
            <div className="min-h-0 flex-1 overflow-y-auto p-6 space-y-5">
              {editingTicketId && isExistingBackendTicket && (
                <div className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3.5 py-2.5 text-xs text-amber-200">
                  <p className="font-bold">Lưu ý về hạng vé đã lưu:</p>
                  <span className="mt-0.5 text-[11px] text-amber-300/90 leading-relaxed">Hạng vé đã được tạo trên hệ thống. </span><span>Tên, giá và lịch bán chỉ được chỉnh sửa khi sự kiện còn nháp. Sau khi phát hành, một số thay đổi về số lượng vé hoặc khu vực ghế có thể vẫn được phép theo trạng thái bán và tồn kho.</span>
                </div>
              )}
              {editingTicketId && !canEditTicketLinks && (
                <p className="rounded-lg border border-red-500/30 bg-red-500/10 px-3.5 py-2.5 text-xs text-red-200">
                  Sự kiện đã phát hành hoặc kết thúc; hạng vé này không còn được phép chỉnh sửa.
                </p>
              )}
              {Object.keys(ticketFormErrors).length > 0 && (
                <div ref={ticketErrorSummaryRef} role="alert" tabIndex={-1} aria-labelledby="ticket-error-summary-title" className="rounded-lg border border-red-500/30 bg-red-500/10 px-3.5 py-2.5 text-xs text-red-200 focus:outline-none focus:ring-2 focus:ring-red-400">
                  <p id="ticket-error-summary-title" className="font-bold">Kiểm tra lại các trường sau:</p>
                  <ul className="mt-1 list-inside list-disc">
                    {(Object.keys(ticketFormErrors) as TicketFormErrorField[]).map((field) => ticketFormErrors[field] ? (
                      <li key={field}><a href={`#${TICKET_FORM_ERROR_TARGETS[field]}`} className="underline underline-offset-2">{TICKET_FORM_ERROR_LABELS[field]}: {ticketFormErrors[field]}</a></li>
                    ) : null)}
                  </ul>
                </div>
              )}
              {/* Row 1: Tên vé */}
              <div>
                <label htmlFor="ticket-name" className="mb-2 block text-xs font-bold text-white">
                  <span className="text-red-500">*</span> Tên vé
                </label>
                <input
                  id="ticket-name"
                  type="text"
                  maxLength={50}
                  value={ticketForm.name}
                  disabled={!canEditEvent}
                  aria-invalid={!!ticketFormErrors.name}
                  aria-describedby={ticketFormErrors.name ? 'ticket-name-error' : undefined}
                  onChange={(e) => {
                    setTicketForm({ ...ticketForm, name: e.target.value });
                    setTicketFormErrors((current) => ({ ...current, name: undefined }));
                  }}
                  placeholder="Nhập tên loại vé..."
                  className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                />
                {ticketFormErrors.name && <p id="ticket-name-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.name}</p>}
                <div className="mt-1 flex justify-end text-[10px] text-muted">{ticketForm.name.length} / 50</div>
              </div>

              {/* Row 2: Giá vé, Số lượng, Min, Max */}
              <div className="grid gap-4 sm:grid-cols-4">
                <div>
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Giá vé
                  </label>
                  <div className="flex items-center gap-3">
                    <input
                      type="number"
                      step={priceStep}
                      min={0}
                      disabled={isFree || !canEditEvent}
                      value={isFree ? '' : ticketForm.price}
                      onChange={(e) => setTicketForm({ ...ticketForm, price: Number(e.target.value) })}
                      placeholder="0"
                      className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                    />
                    <label className="flex items-center gap-1.5 text-xs text-white cursor-pointer select-none">
                      <input
                        type="checkbox"
                        checked={isFree}
                        disabled={!canEditEvent}
                        onChange={(e) => {
                          setIsFree(e.target.checked);
                          if (e.target.checked) setTicketForm({ ...ticketForm, price: 0 });
                        }}
                        className="h-4 w-4 rounded border-[#1f2937] bg-[#0c0f12] text-[#00b156] focus:ring-0 focus:ring-offset-0 disabled:opacity-50"
                      />
                      <span>Miễn phí</span>
                    </label>
                  </div>
                </div>

                <div>
                  <label htmlFor="ticket-capacity" className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Tổng số lượng vé
                  </label>
                  <input
                    id="ticket-capacity"
                    type="number"
                    min={1}
                    step={1}
                    value={ticketForm.capacity}
                    disabled={capacityDisabled}
                    aria-invalid={!!ticketFormErrors.capacity}
                    aria-describedby={ticketFormErrors.capacity ? 'ticket-capacity-error' : undefined}
                    onChange={(e) => {
                      setTicketForm({ ...ticketForm, capacity: Number(e.target.value) });
                      setTicketFormErrors((current) => ({ ...current, capacity: undefined, minPerOrder: undefined, maxPerOrder: undefined }));
                    }}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                  {ticketFormErrors.capacity && <p id="ticket-capacity-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.capacity}</p>}
                  {isReservedSeatSection && <p className="mt-1 text-[10px] text-muted">Số lượng được tính theo số ghế đã chọn bên dưới.</p>}
                </div>

                <div>
                  <label htmlFor="ticket-min-per-order" className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Số vé tối thiểu trong một đơn hàng
                  </label>
                  <input
                    id="ticket-min-per-order"
                    type="number"
                    min={1}
                    step={1}
                    value={ticketForm.minPerOrder}
                    disabled={!canEditEvent}
                    aria-invalid={!!ticketFormErrors.minPerOrder}
                    aria-describedby={ticketFormErrors.minPerOrder ? 'ticket-min-error' : undefined}
                    onChange={(e) => {
                      setTicketForm({ ...ticketForm, minPerOrder: Number(e.target.value) });
                      setTicketFormErrors((current) => ({ ...current, minPerOrder: undefined }));
                    }}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                  {ticketFormErrors.minPerOrder && <p id="ticket-min-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.minPerOrder}</p>}
                </div>

                <div>
                  <label htmlFor="ticket-max-per-order" className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Số vé tối đa trong một đơn hàng
                  </label>
                  <input
                    id="ticket-max-per-order"
                    type="number"
                    min={1}
                    step={1}
                    value={ticketForm.maxPerOrder}
                    disabled={!canEditEvent}
                    aria-invalid={!!ticketFormErrors.maxPerOrder}
                    aria-describedby={ticketFormErrors.maxPerOrder ? 'ticket-max-error' : undefined}
                    onChange={(e) => {
                      setTicketForm({ ...ticketForm, maxPerOrder: Number(e.target.value) });
                      setTicketFormErrors((current) => ({ ...current, minPerOrder: undefined, maxPerOrder: undefined }));
                    }}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                  {ticketFormErrors.maxPerOrder && <p id="ticket-max-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.maxPerOrder}</p>}
                </div>
              </div>

              {/* Khu vực sơ đồ ghế */}
              <div>
                <label htmlFor="ticket-map-section" className="mb-2 block text-xs font-bold text-white">
                  <span className="inline-flex items-center gap-1">
                    <MapPin className="h-3.5 w-3.5 text-[#38bdf8]" /> Khu vực sơ đồ ghế (tùy chọn)
                  </span>
                </label>
                {selectableSections.length > 0 ? (
                  <>
                    <select
                      id="ticket-map-section"
                      value={cleanSectionId || (isGaMode(ticketForm.salesMode) ? '__ga__' : '')}
                      disabled={isExistingBackendTicket ? !canEditTicketLinks : !canEditEvent}
                      onChange={(e) => {
                        const val = e.target.value;
                        if (val === '__ga__') {
                          setTicketForm({
                            ...ticketForm,
                            seatMapSectionId: '',
                            seatDefinitionIds: undefined,
                            salesMode: TicketSalesMode.GeneralAdmission,
                          });
                          return;
                        }
                        const secId = val || undefined;
                        const sec = selectableSections.find((s) => s.id === secId);
                        if (sec?.type === 1) {
                          const allSeats = activeSeatIds(sec);
                          const takenSeats = new Set(
                            (targetShow?.ticketTypes ?? [])
                              .filter((ticket) => ticket.id !== editingTicketId
                                && ticket.status !== 3
                                && ticket.seatMapSectionId === secId)
                              .flatMap((ticket) => ticket.seatDefinitionIds?.length ? ticket.seatDefinitionIds : allSeats),
                          );
                          const defaultSeatIds = allSeats.filter((seatId) => !takenSeats.has(seatId));
                          const nextCap = allSeats.length > 0 ? defaultSeatIds.length : (sec.seatCount ? Number(sec.seatCount) : ticketForm.capacity);
                          setTicketForm({
                            ...ticketForm,
                            seatMapSectionId: secId,
                            seatDefinitionIds: allSeats.length > 0 ? defaultSeatIds : undefined,
                            salesMode: TicketSalesMode.Mapped,
                            capacity: nextCap,
                            maxPerOrder: Math.max(1, Math.min(ticketForm.maxPerOrder, nextCap || 1)),
                            minPerOrder: Math.max(1, Math.min(ticketForm.minPerOrder, nextCap || 1)),
                          });
                        } else if (sec) {
                          const nextCap = sec?.gaCapacity ? Number(sec.gaCapacity) : ticketForm.capacity;
                          setTicketForm({
                            ...ticketForm,
                            seatMapSectionId: secId,
                            seatDefinitionIds: undefined,
                            salesMode: TicketSalesMode.Mapped,
                            capacity: nextCap,
                            maxPerOrder: Math.max(1, Math.min(ticketForm.maxPerOrder, nextCap || 1)),
                            minPerOrder: Math.max(1, Math.min(ticketForm.minPerOrder, nextCap || 1)),
                          });
                        } else {
                          setTicketForm({
                            ...ticketForm,
                            seatMapSectionId: '',
                            seatDefinitionIds: undefined,
                            salesMode: TicketSalesMode.Unconfigured,
                          });
                        }
                      }}
                      className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                    >
                      <option value="">-- Chưa cấu hình sơ đồ (cấu hình trong Map Editor) --</option>
                      <option value="__ga__">-- Mở bán vé tự do (General Admission) --</option>
                      {selectableSections.map((sec) => (
                        <option key={sec.id} value={sec.id}>
                          {sec.name} · {sec.type === 0 ? 'Tự do' : 'Ghế cố định'} · {sec.type === 0 ? `${sec.gaCapacity ?? 0} chỗ` : `${sec.seatCount ?? 0} ghế`}
                        </option>
                      ))}
                    </select>
                    {cleanSectionId && (
                      <p className="mt-2 text-[11px] leading-relaxed text-[#94a3b8]">
                        Đã gắn với <strong className="text-white">{targetSectionNameById.get(cleanSectionId) ?? sectionNameById.get(cleanSectionId) ?? 'khu vực'}</strong>.
                        {isReservedSeatSection && ' Chọn ghế bên dưới hoặc chọn trực tiếp trên sơ đồ trong Map Editor.'}
                      </p>
                    )}
                    {isReservedSeatSection && selectedSectionSeatIds.length > 0 && (
                      <fieldset
                        disabled={isExistingBackendTicket ? !canEditTicketLinks : !canEditEvent}
                        className="mt-3 rounded-lg border border-[#1f2937] bg-[#0c0f12] p-3"
                      >
                        <legend className="px-1 text-[11px] font-bold text-white">
                          Ghế được mở bán ({ticketForm.seatDefinitionIds?.length ?? 0}/{availableSectionSeatIds.length} ghế khả dụng)
                        </legend>
                        <div className="mb-2 flex flex-wrap gap-2">
                          <button
                            type="button"
                            onClick={() => setTicketForm({
                              ...ticketForm,
                              seatDefinitionIds: availableSectionSeatIds,
                              capacity: availableSectionSeatIds.length,
                            })}
                            className="rounded border border-[#1f2937] px-2 py-1 text-[10px] font-semibold text-[#9ca3af] hover:border-[#00b156] hover:text-white"
                          >
                            Chọn tất cả ghế trống
                          </button>
                          <button
                            type="button"
                            onClick={() => setTicketForm({ ...ticketForm, seatDefinitionIds: [], capacity: 0 })}
                            className="rounded border border-[#1f2937] px-2 py-1 text-[10px] font-semibold text-[#9ca3af] hover:border-red-400 hover:text-red-300"
                          >
                            Bỏ chọn
                          </button>
                        </div>
                        <div className="max-h-36 space-y-2 overflow-y-auto pr-1">
                          {selectedMapSection?.rows.map((row) => (
                            <div key={row.id || row.rowLabel} className="flex flex-wrap items-center gap-1.5">
                              <span className="mr-1 min-w-8 text-[10px] font-bold text-[#9ca3af]">Hàng {row.rowLabel}</span>
                              {(row.seats ?? []).filter((seat) => seat.isActive).map((seat) => {
                                const taken = seatsAllocatedToSiblingTickets.has(seat.id);
                                const selected = (ticketForm.seatDefinitionIds ?? []).includes(seat.id);
                                return (
                                  <label
                                    key={seat.id}
                                    className={`inline-flex items-center gap-1 rounded border px-2 py-0.5 text-[10px] font-semibold ${
                                      taken
                                        ? 'cursor-not-allowed border-[#1f2937] text-[#4b5563] line-through'
                                        : selected
                                          ? 'cursor-pointer border-[#00b156] bg-[#00b156]/15 text-[#22c55e]'
                                          : 'cursor-pointer border-[#1f2937] text-[#d1d5db] hover:border-[#00b156]/50'
                                    }`}
                                  >
                                    <input
                                      type="checkbox"
                                      checked={selected}
                                      disabled={taken}
                                      onChange={(e) => {
                                        const current = new Set(ticketForm.seatDefinitionIds ?? []);
                                        if (e.target.checked) current.add(seat.id);
                                        else current.delete(seat.id);
                                        const next = selectedSectionSeatIds.filter((seatId) => current.has(seatId));
                                        const nextCap = next.length;
                                        setTicketForm({
                                          ...ticketForm,
                                          seatDefinitionIds: next,
                                          capacity: nextCap,
                                          maxPerOrder: nextCap > 0 ? Math.min(ticketForm.maxPerOrder, nextCap) : ticketForm.maxPerOrder,
                                          minPerOrder: nextCap > 0 ? Math.min(ticketForm.minPerOrder, nextCap) : ticketForm.minPerOrder,
                                        });
                                      }}
                                      className="sr-only"
                                    />
                                    <span>{row.rowLabel}-{seat.seatNumber}</span>
                                  </label>
                                );
                              })}
                            </div>
                          ))}
                        </div>
                      </fieldset>
                    )}
                  </>
                ) : (
                  <div className="rounded-lg border border-dashed border-[#1f2937] bg-[#0c0f12]/40 px-3.5 py-3 text-xs leading-relaxed text-muted space-y-2">
                    <p>
                      Chưa có sơ đồ khu vực. Vé sẽ được lưu ở chế độ <strong className="text-amber-400">Chưa cấu hình</strong>.
                    </p>
                    <p>
                      Bạn có thể chọn mở bán tự do ngay bây giờ hoặc lưu nháp và mở <strong className="text-white">Map Editor</strong> để vẽ sơ đồ ghế.
                    </p>
                    <label className="flex items-center gap-2 pt-1 text-xs text-white cursor-pointer select-none">
                      <input
                        type="checkbox"
                        checked={isGaMode(ticketForm.salesMode)}
                        onChange={(e) => {
                          setTicketForm({
                            ...ticketForm,
                            seatMapSectionId: '',
                            seatDefinitionIds: undefined,
                            salesMode: e.target.checked ? TicketSalesMode.GeneralAdmission : TicketSalesMode.Unconfigured,
                          });
                        }}
                        className="rounded border-[#1f2937] bg-[#0c0f12] text-[#00b156] focus:ring-0"
                      />
                      <span>Mở bán vé tự do (General Admission - không cần sơ đồ ghế)</span>
                    </label>
                  </div>
                )}
              </div>

              {/* Row 3: Thời gian bắt đầu và kết thúc bán vé */}
              <div className="grid gap-4 sm:grid-cols-2">
                <div>
                  <label htmlFor="ticket-sale-start" className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Thời gian bắt đầu bán vé
                  </label>
                  <input
                    id="ticket-sale-start"
                    type="datetime-local"
                    value={ticketForm.saleStartAt}
                    disabled={!canEditEvent}
                    aria-invalid={!!ticketFormErrors.saleStartAt}
                    aria-describedby={ticketFormErrors.saleStartAt ? 'ticket-sale-start-error' : undefined}
                    onChange={(e) => {
                      setTicketForm({ ...ticketForm, saleStartAt: e.target.value });
                      setTicketFormErrors((current) => ({ ...current, saleStartAt: undefined, saleEndAt: undefined }));
                    }}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                  />
                  {ticketFormErrors.saleStartAt && <p id="ticket-sale-start-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.saleStartAt}</p>}
                </div>
                <div>
                  <label htmlFor="ticket-sale-end" className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Thời gian kết thúc bán vé
                  </label>
                  <input
                    id="ticket-sale-end"
                    type="datetime-local"
                    value={ticketForm.saleEndAt}
                    disabled={!canEditEvent}
                    aria-invalid={!!ticketFormErrors.saleEndAt}
                    aria-describedby={ticketFormErrors.saleEndAt ? 'ticket-sale-end-error' : undefined}
                    onChange={(e) => {
                      setTicketForm({ ...ticketForm, saleEndAt: e.target.value });
                      setTicketFormErrors((current) => ({ ...current, saleEndAt: undefined }));
                    }}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                  />
                  {ticketFormErrors.saleEndAt && <p id="ticket-sale-end-error" className="mt-1 text-xs text-red-400">{ticketFormErrors.saleEndAt}</p>}
                </div>
              </div>

              {/* Row 4: Thông tin vé & Hình ảnh vé */}
              <div className="grid gap-5 sm:grid-cols-3">
                <div className="sm:col-span-2">
                  <label className="mb-2 block text-xs font-bold text-white">Thông tin vé</label>
                  <textarea
                    rows={4}
                    maxLength={1000}
                    value={ticketForm.description}
                    disabled={!canEditEvent}
                    onChange={(e) => setTicketForm({ ...ticketForm, description: e.target.value })}
                    placeholder="Mô tả chi tiết về đặc quyền hoặc thông tin cần lưu ý của loại vé..."
                    className="w-full resize-none rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                  <div className="mt-1 flex justify-end text-[10px] text-muted">{ticketForm.description?.length || 0} / 1000</div>
                </div>

                <div>
                  <label className="mb-2 block text-xs font-bold text-white">Hình ảnh vé</label>
                  {ticketImagePreview ? (
                    <div className="relative overflow-hidden rounded-xl border border-[#1f2937] bg-[#0c0f12]">
                      <img src={ticketImagePreview} alt="Ảnh vé" className="h-32 w-full object-cover" />
                      <button
                        type="button"
                        onClick={() => {
                          setTicketImagePreview(undefined);
                          setTicketForm((f) => ({ ...f, image: '' }));
                        }}
                        className="absolute top-2 right-2 p-1 rounded-full bg-black/70 text-white hover:bg-black transition disabled:opacity-50"
                        disabled={!canEditEvent}
                        aria-label="Xoá ảnh vé"
                      >
                        <X className="h-3.5 w-3.5" />
                      </button>
                    </div>
                  ) : (
                    <button
                      type="button"
                      onClick={() => ticketImageRef.current?.click()}
                      disabled={uploadingTicket || !canEditEvent}
                      className="flex flex-col items-center justify-center w-full border-2 border-dashed border-[#1f2937] rounded-xl py-6 bg-[#0c0f12] text-center cursor-pointer hover:border-[#00b156]/50 transition disabled:opacity-60 disabled:cursor-not-allowed"
                    >
                      {uploadingTicket ? (
                        <Loader2 className="h-6 w-6 animate-spin text-[#00b156] mb-1" />
                      ) : (
                        <div className="h-10 w-10 rounded-full bg-[#00b156]/10 flex items-center justify-center text-[#00b156] mb-1">
                          <ImageIcon className="h-5 w-5" />
                        </div>
                      )}
                      <span className="text-[10px] font-bold text-white">{uploadingTicket ? 'Đang tải...' : 'Thêm'}</span>
                      <span className="text-[9px] text-muted">≤ 10MB</span>
                    </button>
                  )}
                  <input
                    ref={ticketImageRef}
                    type="file"
                    accept="image/jpeg,image/png,image/webp"
                    className="hidden"
                    onChange={(e) => {
                      handleTicketImagePick(e.target.files?.[0]);
                      e.target.value = '';
                    }}
                  />
                </div>
              </div>
            </div>

            {/* Modal actions */}
            <div className="flex shrink-0 justify-end border-t border-[#1f2937] bg-[#14181f] px-6 py-4">
              <button
                type="button"
                onClick={saveTicket}
                className="w-full rounded-xl bg-[#00b156] hover:bg-[#009647] py-3 text-xs font-bold text-white transition tracking-wide text-center"
              >
                Lưu
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
