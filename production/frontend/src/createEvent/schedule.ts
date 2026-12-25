import { TicketSalesMode, isGaMode } from '../shared/catalogApi';
import type { MapSectionDto } from '../shared/mapApi';
import type { SupportedCurrency } from '../shared/money';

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
  /** A tab-local hint until the ticket has an actual section. */
  plannedSeatType?: 'ga' | 'seat';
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

export function ticketDetailsSignature(
  ticket: Pick<
    TicketTypeData,
    | 'name'
    | 'price'
    | 'minPerOrder'
    | 'maxPerOrder'
    | 'saleStartAt'
    | 'saleEndAt'
    | 'description'
    | 'image'
  >
): string {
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

export function localTime(date: Date): string {
  const localDate = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return localDate.toISOString().slice(0, 16);
}

export interface ShowData {
  hasShowMap?: boolean;
  hasMapDraft?: boolean;
  showMapRevision?: number;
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

export interface StepScheduleProps {
  offline?: boolean;
  initialShowId?: string;
  onSelectShow?: (showId?: string) => void;
  eventId?: string;
  shows: ShowData[];
  onChange: (shows: ShowData[]) => void;
  /** Upload hình ảnh vé qua Media API — trả về mediaId để lưu vào ticketForm.image */
  onUploadTicketImage?: (file: File) => Promise<string>;
  uploadingTicket?: boolean;
  /** Chỉ gắn vé với khu vực thuộc sơ đồ riêng của suất. */
  mapSectionsByShow?: Record<string, MapSectionDto[]>;
  canEditEvent?: boolean;
  canEditTicketLinks?: boolean;
  /** Tiền tệ của sự kiện — quyết định bước nhảy của ô giá và nhãn hiển thị. */
  currency?: SupportedCurrency;
  /** Mở Map Editor (lưu nháp và chuyển sang trang sơ đồ ghế) */
  onOpenMapEditor?: (showId?: string) => void;
}

export function sectionsFor(show: ShowData, { mapSectionsByShow }: StepScheduleProps) {
  // The venue template is a starting layout. Its IDs cannot be used to sell tickets.
  if (!(show.hasShowMap ?? show.mapVersionId)) return [];
  return (
    (show.backendId ? mapSectionsByShow?.[show.backendId] : undefined) ??
    mapSectionsByShow?.[show.id] ??
    []
  );
}

export function ticketKind(ticket: TicketTypeData, sections: MapSectionDto[]) {
  if (ticket.seatMapSectionId) {
    const section = sections.find((s) => s.id === ticket.seatMapSectionId);
    if (section) return section.type === 1 ? 'seat' : 'ga';
    return ticket.seatDefinitionIds?.length ? 'seat' : undefined;
  }
  return isGaMode(ticket.salesMode) ? 'free-standing' : ticket.plannedSeatType;
}

export const kindLabels = {
  'free-standing': 'Tự do, không gắn khu',
  ga: 'Khu đứng GA',
  seat: 'Ghế đánh số',
} as const;

export function ticketCount(show: ShowData) {
  return show.ticketTypes.reduce((count, ticket) => count + ticket.capacity, 0);
}

export function dateText(value: string, short = false) {
  if (!value) return 'Chưa chọn ngày';
  const [year, month, day] = value.slice(0, 10).split('-');
  return [day, month, ...(short ? [] : [year])].join('/');
}

export function timeText(value: string, short = false) {
  return value ? value.slice(11, 16) + ' ngày ' + dateText(value, short) : '—';
}

export function showTime({ startAt, endAt }: ShowData) {
  if (!startAt || !endAt) return 'Chưa đủ giờ diễn';
  return (
    startAt.slice(11, 16) +
    ' – ' +
    (startAt.slice(0, 10) === endAt.slice(0, 10) ? endAt.slice(11, 16) : timeText(endAt, true))
  );
}

export const timeZoneLabel = ['Asia/Saigon', 'Asia/Ho_Chi_Minh'].includes(
  Intl.DateTimeFormat().resolvedOptions().timeZone
)
  ? 'Giờ Việt Nam (GMT+7)'
  : 'Giờ địa phương · ' + Intl.DateTimeFormat().resolvedOptions().timeZone;

export function addDays(day: string, days: number) {
  // Calendar-day arithmetic must not depend on the browser's UTC offset.
  const date = new Date(day + 'T00:00:00Z');
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

export type CopySlot = { id: string; date: string; start: string; end: string };

export function slotFor(show: ShowData, after: string): CopySlot {
  return {
    id: crypto.randomUUID(),
    date: addDays(after, 7),
    start: show.startAt.slice(11, 16),
    end: show.endAt.slice(11, 16),
  };
}

export function copyTimes(source: ShowData, slot: CopySlot) {
  const days =
    (Date.parse(source.endAt.slice(0, 10)) - Date.parse(source.startAt.slice(0, 10))) / 86400000;
  const startAt = slot.date && slot.start ? slot.date + 'T' + slot.start : '';
  const endAt = slot.date && slot.end ? addDays(slot.date, days) + 'T' + slot.end : '';
  return { startAt, endAt };
}

export function saleClosing(startAt: string) {
  return startAt ? localTime(new Date(Date.parse(startAt) - 30 * 60_000)) : '';
}

export function copyError(
  source: ShowData,
  shows: ShowData[],
  slots: CopySlot[],
  closeEarly: boolean,
  index: number
) {
  const { startAt, endAt } = copyTimes(source, slots[index]);
  if (!startAt || !endAt)
    return {
      field: !slots[index].date ? 'date' : !slots[index].start ? 'start' : 'end',
      message: 'Nhập đủ ngày, giờ bắt đầu và giờ kết thúc.',
    };
  if (Date.parse(endAt) <= Date.parse(startAt))
    return { field: 'end', message: 'Giờ kết thúc phải sau giờ bắt đầu.' };
  if (
    shows.some((s) => s.startAt === startAt) ||
    slots.slice(0, index).some((s) => copyTimes(source, s).startAt === startAt)
  )
    return { field: 'date', message: 'Đã có suất vào giờ này. Hãy chọn ngày hoặc giờ khác.' };
  const late = source.ticketTypes.find(
    (ticket) =>
      Date.parse(closeEarly ? saleClosing(startAt) : ticket.saleEndAt) <=
      Date.parse(ticket.saleStartAt)
  );
  if (late)
    return { field: 'date', message: 'Giờ đóng bán của ' + late.name + ' phải sau giờ mở bán.' };
}

export function duplicateShow(
  source: ShowData,
  slot: CopySlot,
  closeEarly: boolean,
  sections: MapSectionDto[]
): ShowData {
  const { startAt, endAt } = copyTimes(source, slot);
  return {
    id: slot.id,
    startAt,
    endAt,
    // Never carry over IDs, allocated seats, status or revision from another show.
    ticketTypes: source.ticketTypes.map((ticket) => {
      const kind = ticketKind(ticket, sections);
      return {
        id: crypto.randomUUID(),
        name: ticket.name,
        price: ticket.price,
        capacity: ticket.capacity,
        plannedCapacity: ticket.capacity,
        minPerOrder: ticket.minPerOrder,
        maxPerOrder: ticket.maxPerOrder,
        saleStartAt: ticket.saleStartAt,
        saleEndAt: closeEarly ? saleClosing(startAt) : ticket.saleEndAt,
        image: ticket.image,
        description: ticket.description,
        salesMode:
          kind === 'free-standing'
            ? TicketSalesMode.GeneralAdmission
            : TicketSalesMode.Unconfigured,
        plannedSeatType: kind === 'free-standing' ? undefined : kind,
      };
    }),
  };
}
