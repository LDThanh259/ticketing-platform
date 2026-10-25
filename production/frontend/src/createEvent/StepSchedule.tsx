import { useRef, useState } from 'react';
import { Calendar, Plus, Trash2, Edit3, X, GripVertical, ChevronDown, ChevronUp, MoreVertical, Ticket, Image as ImageIcon, Loader2, MapPin } from 'lucide-react';
import { useConfirm } from '../components/ui/ConfirmDialog';
import type { MapSectionDto } from '../shared/mapApi';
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

function activeSeatIds(section?: MapSectionDto): string[] {
  return section?.rows.flatMap((row) => row.seats?.filter((seat) => seat.isActive).map((seat) => seat.id) ?? []) ?? [];
}

export interface ShowData {
  id: string; // client-side temp id
  backendId?: string;
  /** ShowStatus: 0 Scheduled, 1 Ongoing, 2 Completed, 3 Cancelled. */
  status?: number;
  /** Snapshot map bất biến đã được gán cho show. */
  mapVersionId?: string;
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
  /**
   * Danh sách khu vực sơ đồ ghế của venue (GET /api/map/venues/{venueId}).
   * Có dữ liệu → form vé hiện dropdown "Khu vực sơ đồ ghế" để gán
   * hạng vé với khu vực (Reserved Seating); rỗng → hiện gợi ý tạo sơ đồ trước.
   */
  mapSections?: MapSectionDto[];
  canEditEvent?: boolean;
  canEditTicketLinks?: boolean;
  /** Tiền tệ của sự kiện — quyết định bước nhảy của ô giá và nhãn hiển thị. */
  currency?: SupportedCurrency;
}

export default function StepSchedule({ shows, onChange, onUploadTicketImage, uploadingTicket, mapSections = [], canEditEvent = true, canEditTicketLinks = true, currency = DEFAULT_CURRENCY }: StepScheduleProps) {
  const confirm = useConfirm();
  // VND không có phần lẻ nên `step=1`; loại 2 chữ số cần nhập được 12.50.
  const priceStep = minorUnitDigits(currency) === 0 ? 1 : 0.01;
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
    seatDefinitionIds: [],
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

  const removeShow = (showId: string) => {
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

    const show = shows.find(s => s.id === showId);
    const defaultStart = new Date().toISOString().slice(0, 16);
    const defaultEnd = show?.startAt || new Date().toISOString().slice(0, 16);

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
      seatDefinitionIds: [],
    });
    setIsTicketModalOpen(true);
  };

  const openEditTicketModal = (showId: string, ticket: TicketTypeData) => {
    setTargetShowIdForTicket(showId);
    setEditingTicketId(ticket.id);
    setIsFree(ticket.price === 0);
    setTicketImagePreview(ticket.image || undefined);

    const section = mapSections.find((candidate) => candidate.id === ticket.seatMapSectionId);
    const sectionSeats = activeSeatIds(section);
    const hasPersistedSeatAllocation = (ticket.persistedSeatDefinitionIds?.length ?? 0) > 0;
    const allocation = ticket.seatDefinitionIds?.length
      ? ticket.seatDefinitionIds
      : hasPersistedSeatAllocation ? [] : sectionSeats.length > 0 ? sectionSeats : undefined;

    setTicketForm({
      name: ticket.name,
      price: ticket.price,
      capacity: allocation?.length ?? ticket.capacity,
      minPerOrder: ticket.minPerOrder,
      maxPerOrder: ticket.maxPerOrder,
      saleStartAt: ticket.saleStartAt,
      saleEndAt: ticket.saleEndAt,
      description: ticket.description || '',
      image: ticket.image || '',
      seatMapSectionId: ticket.seatMapSectionId ?? '',
      seatDefinitionIds: allocation,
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

  const editingTicket = targetShowIdForTicket && editingTicketId
    ? shows.find((s) => s.id === targetShowIdForTicket)?.ticketTypes.find((t) => t.id === editingTicketId)
    : undefined;
  const isExistingBackendTicket = !!editingTicket?.backendId;
  const targetShow = shows.find((show) => show.id === targetShowIdForTicket);
  const selectableSections = mapSections;
  const selectedMapSection = mapSections.find((section) => section.id === ticketForm.seatMapSectionId);
  const selectedSectionSeatIds = activeSeatIds(selectedMapSection);
  const siblingTicketsInSection = targetShow?.ticketTypes.filter((ticket) =>
    ticket.id !== editingTicketId && ticket.status !== 3 && ticket.seatMapSectionId === ticketForm.seatMapSectionId,
  ) ?? [];
  const seatsAllocatedToSiblingTickets = new Set(siblingTicketsInSection.flatMap((ticket) => {
    if (ticket.seatDefinitionIds?.length) return ticket.seatDefinitionIds;
    const siblingSection = mapSections.find((section) => section.id === ticket.seatMapSectionId);
    return siblingSection?.type === 1 ? activeSeatIds(siblingSection) : [];
  }));
  const availableSectionSeatIds = selectedSectionSeatIds.filter((id) => !seatsAllocatedToSiblingTickets.has(id));
  const isReservedSeatSection = selectedMapSection?.type === 1;
  const capacityDisabled = isReservedSeatSection || (isExistingBackendTicket ? !canEditTicketLinks : !canEditEvent);

  const saveTicket = () => {
    if (!targetShowIdForTicket) return;
    if (!ticketForm.name.trim()) {
      alert('Vui lòng nhập tên loại vé');
      return;
    }
    if (isReservedSeatSection && selectedSectionSeatIds.length > 0 && !ticketForm.seatDefinitionIds?.length) {
      alert('Hãy chọn ít nhất một ghế để mở bán.');
      return;
    }

    const priceValue = isFree ? 0 : ticketForm.price;

    onChange(
      shows.map((s) => {
        if (s.id === targetShowIdForTicket) {
          let updatedTickets: TicketTypeData[];
          const finalTicket = {
            ...ticketForm,
            price: priceValue,
            // Chuẩn hoá: chuỗi rỗng = không gắn khu vực
            seatMapSectionId: ticketForm.seatMapSectionId || undefined,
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
          <button
            type="button"
            onClick={addShow}
            disabled={!canEditEvent}
            className="flex items-center gap-1.5 rounded-lg border border-[#00b156] px-3.5 py-1.5 text-xs font-bold text-[#00b156] hover:bg-[#00b156]/5 transition"
          >
            Tạo suất diễn
            <Plus className="h-4 w-4" />
          </button>
          
          <select
            defaultValue="all"
            className="rounded-lg border border-[#1f2937] bg-[#14181f] text-xs text-white px-3 py-1.5 focus:border-[#00b156] outline-none [color-scheme:dark]"
          >
            <option value="all">Tất cả</option>
          </select>
        </div>
      </div>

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
                        if (!show.backendId) removeShow(show.id);
                      }}
                      disabled={!!show.backendId}
                      title={show.backendId ? 'Suất diễn đã lưu trên hệ thống không thể xóa' : 'Xóa suất diễn'}
                      className="p-1 rounded-full text-red-500 hover:bg-red-500/10 transition disabled:cursor-not-allowed disabled:opacity-40"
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
                                <GripVertical className="h-4 w-4 text-dim cursor-grab" />
                                <Ticket className="h-4 w-4 text-[#00b156]" />
                                <span className="text-xs font-bold text-white truncate">{ticket.name}</span>
                                <span className="text-[10px] text-muted font-semibold bg-[#14181f] px-2 py-0.5 rounded border border-[#1f2937]">
                                  {ticket.price === 0 ? 'Miễn phí' : formatAmount(ticket.price, currency)} • {ticket.capacity} vé
                                </span>
                                {ticket.seatMapSectionId && (
                                  <span className="inline-flex items-center gap-1 text-[10px] font-bold text-[#38bdf8] bg-[#38bdf8]/10 px-2 py-0.5 rounded border border-[#38bdf8]/30">
                                    <MapPin className="h-3 w-3" />
                                    {sectionNameById.get(ticket.seatMapSectionId) ?? 'Khu vực'}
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
                      <div className="flex justify-center pt-2">
                        <button
                          type="button"
                          onClick={() => openAddTicketModal(show.id)}
                          disabled={!canEditEvent}
                          className="inline-flex items-center gap-1 px-4 py-2 rounded-xl text-xs font-bold text-[#00b156] bg-[#00b156]/5 hover:bg-[#00b156]/10 transition disabled:cursor-not-allowed disabled:opacity-40"
                        >
                          <Plus className="h-4 w-4" />
                          Tạo loại vé mới
                        </button>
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
          <div className="w-full max-w-4xl rounded-2xl bg-[#14181f] border border-[#1f2937] text-white overflow-hidden shadow-2xl">
            {/* Modal header */}
            <div className="flex items-center justify-between border-b border-[#1f2937] px-6 py-4">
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
            <div className="p-6 space-y-5">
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
              {/* Row 1: Tên vé */}
              <div>
                <label className="mb-2 block text-xs font-bold text-white">
                  <span className="text-red-500">*</span> Tên vé
                </label>
                <input
                  type="text"
                  maxLength={50}
                  value={ticketForm.name}
                  disabled={!canEditEvent}
                  onChange={(e) => setTicketForm({ ...ticketForm, name: e.target.value })}
                  placeholder="Nhập tên loại vé..."
                  className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                />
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
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Tổng số lượng vé
                  </label>
                  <input
                    type="number"
                    value={ticketForm.capacity}
                    disabled={capacityDisabled}
                    onChange={(e) => setTicketForm({ ...ticketForm, capacity: Number(e.target.value) })}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                  {isReservedSeatSection && <p className="mt-1 text-[10px] text-muted">Số lượng được tính theo số ghế đã chọn bên dưới.</p>}
                </div>

                <div>
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Số vé tối thiểu trong một đơn hàng
                  </label>
                  <input
                    type="number"
                    value={ticketForm.minPerOrder}
                    disabled={!canEditEvent}
                    onChange={(e) => setTicketForm({ ...ticketForm, minPerOrder: Number(e.target.value) })}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                </div>

                <div>
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Số vé tối đa trong một đơn hàng
                  </label>
                  <input
                    type="number"
                    value={ticketForm.maxPerOrder}
                    disabled={!canEditEvent}
                    onChange={(e) => setTicketForm({ ...ticketForm, maxPerOrder: Number(e.target.value) })}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50"
                  />
                </div>
              </div>

              {/* Row 2.5: Gắn khu vực sơ đồ ghế (Reserved Seating) */}
              <div>
                <label className="mb-2 block text-xs font-bold text-white">
                  <span className="inline-flex items-center gap-1">
                    <MapPin className="h-3.5 w-3.5 text-[#38bdf8]" /> Khu vực sơ đồ ghế
                  </span>
                  <span className="ml-2 text-[10px] font-normal text-muted">(tuỳ chọn — để trống nếu là vé tự do)</span>
                </label>
                {mapSections.length > 0 ? (
                  <>
                    <select
                      value={ticketForm.seatMapSectionId ?? ''}
                      disabled={!canEditTicketLinks}
                      onChange={(e) => {
                        const section = mapSections.find((candidate) => candidate.id === e.target.value);
                        const seats = activeSeatIds(section);
                        const siblingSeatIds = new Set((targetShow?.ticketTypes ?? [])
                          .filter((ticket) => ticket.id !== editingTicketId && ticket.status !== 3 && ticket.seatMapSectionId === e.target.value)
                          .flatMap((ticket) => {
                            if (ticket.seatDefinitionIds?.length) return ticket.seatDefinitionIds;
                            const siblingSection = mapSections.find((candidate) => candidate.id === ticket.seatMapSectionId);
                            return siblingSection?.type === 1 ? activeSeatIds(siblingSection) : [];
                          }));
                        const availableSeats = seats.filter((id) => !siblingSeatIds.has(id));
                        const selectedSeats = e.target.value === ticketForm.seatMapSectionId
                          ? ticketForm.seatDefinitionIds
                          : availableSeats;
                        setTicketForm({
                          ...ticketForm,
                          seatMapSectionId: e.target.value,
                          seatDefinitionIds: seats.length > 0 ? selectedSeats : undefined,
                          capacity: section?.type === 1
                            ? (seats.length > 0 ? (selectedSeats?.length ?? seats.length) : section.seatCount)
                            : ticketForm.capacity,
                        });
                      }}
                      className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                    >
                      <option value="">— Không gắn (vé tự do / GA) —</option>
                      {selectableSections.map((section) => {
                        const cap = section.type === 0 ? section.gaCapacity : section.seatCount;
                        return (
                          <option key={section.id} value={section.id}>
                            {section.name} · {section.type === 0 ? 'Tự do' : 'Ghế cố định'}{cap != null ? ` · ${cap.toLocaleString('vi-VN')} chỗ` : ''}
                          </option>
                        );
                      })}
                    </select>
                    <p className="mt-1.5 text-[10px] leading-relaxed text-muted">
                      Có thể tạo nhiều hạng vé trong cùng khu vực: mỗi ghế chỉ thuộc một hạng; tổng sức chứa các hạng GA không vượt sức chứa khu vực.
                    </p>
                  </>
                ) : (
                  <p className="rounded-lg border border-dashed border-[#1f2937] bg-[#0c0f12]/40 px-4 py-3 text-[10px] leading-relaxed text-muted">
                    Sự kiện chưa có sơ đồ ghế. Hãy bấm <strong className="text-white">Lưu nháp</strong>, mở
                    trang <strong className="text-white">Sự kiện của tôi → Sơ đồ ghế</strong> để vẽ sơ đồ, rồi quay lại đây —
                    các khu vực sẽ hiện ra để gắn với hạng vé.
                  </p>
                )}
              </div>

              {isReservedSeatSection && selectedMapSection && (
                <fieldset className="rounded-lg border border-[#1f2937] bg-[#0c0f12]/50 p-3">
                  <legend className="px-1 text-xs font-bold text-white">Ghế được mở bán</legend>
                  {selectedSectionSeatIds.length === 0 ? (
                    <p className="text-xs leading-relaxed text-muted">
                      Map này chưa trả về mã từng ghế; hệ thống sẽ phân bổ toàn bộ {selectedMapSection.seatCount} ghế của khu vực.
                    </p>
                  ) : (
                    <>
                      <p className="mb-3 text-xs text-muted">
                        Chọn ghế riêng cho hạng vé này trong suất diễn. Ghế đã gán cho hạng vé khác sẽ không xuất hiện để tránh bán trùng.
                      </p>
                      <div className="max-h-56 space-y-3 overflow-y-auto pr-1">
                        {selectedMapSection.rows.map((row) => {
                          const seats = row.seats?.filter((seat) => seat.isActive) ?? [];
                          if (seats.length === 0) return null;
                          return (
                            <div key={row.id} className="flex flex-wrap items-center gap-2">
                              <span className="w-10 text-xs font-semibold text-muted">{row.rowLabel}</span>
                              {seats.map((seat) => {
                                const checked = ticketForm.seatDefinitionIds?.includes(seat.id) ?? false;
                                const assignedToAnotherType = seatsAllocatedToSiblingTickets.has(seat.id);
                                const inputId = `seat-${targetShowIdForTicket}-${seat.id}`;
                                if (assignedToAnotherType) return null;
                                return (
                                  <label key={seat.id} htmlFor={inputId} className="inline-flex min-h-11 min-w-11 cursor-pointer items-center justify-center gap-1 rounded-md border border-[#1f2937] px-2 text-xs text-white hover:border-[#38bdf8]">
                                    <input
                                      id={inputId}
                                      type="checkbox"
                                      checked={checked}
                                      disabled={isExistingBackendTicket ? !canEditTicketLinks : !canEditEvent}
                                      onChange={(event) => {
                                        const current = ticketForm.seatDefinitionIds ?? [];
                                        const next = event.target.checked
                                          ? [...current, seat.id]
                                          : current.filter((id) => id !== seat.id);
                                        setTicketForm({ ...ticketForm, seatDefinitionIds: next, capacity: next.length });
                                      }}
                                      className="h-3.5 w-3.5 accent-[#00b156]"
                                    />
                                    {seat.seatNumber}
                                  </label>
                                );
                              })}
                            </div>
                          );
                        })}
                      </div>
                      <p aria-live="polite" className="mt-3 text-xs font-semibold text-[#38bdf8]">
                        Đã chọn {ticketForm.seatDefinitionIds?.length ?? 0} / {availableSectionSeatIds.length} ghế còn trống trong khu vực
                      </p>
                    </>
                  )}
                </fieldset>
              )}

              {/* Row 3: Thời gian bắt đầu và kết thúc bán vé */}
              <div className="grid gap-4 sm:grid-cols-2">
                <div>
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Thời gian bắt đầu bán vé
                  </label>
                  <input
                    type="datetime-local"
                    value={ticketForm.saleStartAt}
                    disabled={!canEditEvent}
                    onChange={(e) => setTicketForm({ ...ticketForm, saleStartAt: e.target.value })}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                  />
                </div>
                <div>
                  <label className="mb-2 block text-xs font-bold text-white">
                    <span className="text-red-500">*</span> Thời gian kết thúc bán vé
                  </label>
                  <input
                    type="datetime-local"
                    value={ticketForm.saleEndAt}
                    disabled={!canEditEvent}
                    onChange={(e) => setTicketForm({ ...ticketForm, saleEndAt: e.target.value })}
                    className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-xs text-white outline-none focus:border-[#00b156] disabled:opacity-50 [color-scheme:dark]"
                  />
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
            <div className="px-6 py-4 border-t border-[#1f2937] bg-[#14181f] flex justify-end">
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
