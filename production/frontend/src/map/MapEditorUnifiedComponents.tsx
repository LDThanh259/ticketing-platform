import { useState, useEffect } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  Calendar,
  CheckCircle2,
  Clock,
  Edit2,
  Eye,
  MapPin,
  PenTool,
  Plus,
  Ticket,
  Trash2,
  Unlink,
  X,
} from 'lucide-react';
import {
  type ShowEditorDto,
  type TicketTypeDto,
  type ShowPreviewDto,
  TicketSalesMode,
  isMappedMode,
  isGaMode,
  isUnconfiguredMode,
} from '../shared/catalogApi';
import type { MapSectionDto } from '../shared/mapApi';
import { zoneSeatCapacity, type EditorZone } from './mapModel';

// ============================================================
// Helpers
// ============================================================

export function formatDateTime(iso: string | undefined): string {
  if (!iso) return '';
  try {
    const d = new Date(iso);
    return d.toLocaleString('vi-VN', {
      hour: '2-digit',
      minute: '2-digit',
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
    });
  } catch {
    return iso;
  }
}

export function formatCurrency(amount: number | undefined, currency = 'VND'): string {
  if (amount == null) return '0 ₫';
  if (currency === 'VND') {
    return `${amount.toLocaleString('vi-VN')} ₫`;
  }
  return `${amount.toLocaleString('en-US')} ${currency}`;
}

export function toInputDateTime(iso: string | undefined): string {
  if (!iso) return '';
  try {
    const d = new Date(iso);
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  } catch {
    return '';
  }
}

// ============================================================
// ShowSelectorBar
// ============================================================

interface ShowSelectorBarProps {
  shows: ShowEditorDto[];
  selectedShowId: string | null;
  onSelectShow: (showId: string) => void;
  onCreateShow: () => void;
  onEditShow: () => void;
  onDeleteShow?: () => void;
  editorMode: 'design' | 'tickets' | 'preview';
  onChangeMode: (mode: 'design' | 'tickets' | 'preview') => void;
  disabled?: boolean;
  hasUnsavedChanges?: boolean;
}

export function ShowSelectorBar({
  shows,
  selectedShowId,
  onSelectShow,
  onCreateShow,
  onEditShow,
  onDeleteShow,
  editorMode,
  onChangeMode,
  disabled = false,
  hasUnsavedChanges = false,
}: ShowSelectorBarProps) {
  const currentShow = shows.find((s) => s.showId === selectedShowId);

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] bg-[#14181f] px-5 py-2.5">
      {/* Mode Switcher */}
      <div className="flex items-center gap-1.5 rounded-lg border border-[#1f2937] bg-[#0c0f12] p-1">
        <button
          type="button"
          onClick={() => onChangeMode('design')}
          disabled={disabled}
          className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold transition ${
            editorMode === 'design'
              ? 'bg-[#22c55e] text-black shadow-sm'
              : 'text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
          }`}
        >
          <PenTool className="h-3.5 w-3.5" /> Thiết kế map
        </button>
        <button
          type="button"
          onClick={() => onChangeMode('tickets')}
          disabled={disabled}
          className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold transition ${
            editorMode === 'tickets'
              ? 'bg-[#38bdf8] text-black shadow-sm'
              : 'text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
          }`}
        >
          <Ticket className="h-3.5 w-3.5" /> Gắn vé
        </button>
        <button
          type="button"
          onClick={() => onChangeMode('preview')}
          disabled={disabled}
          className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold transition ${
            editorMode === 'preview'
              ? 'bg-amber-400 text-black shadow-sm'
              : 'text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
          }`}
        >
          <Eye className="h-3.5 w-3.5" /> Xem trước
        </button>
      </div>

      {/* Show Selector & Actions */}
      <div className="flex flex-wrap items-center gap-2">
        <div className="flex items-center gap-1.5">
          <Calendar className="h-4 w-4 text-[#6b7280]" />
          <span className="text-xs font-bold text-[#9ca3af]">Suất diễn:</span>
        </div>

        {shows.length === 0 ? (
          <span className="text-xs text-amber-400">Chưa có suất diễn nào</span>
        ) : (
          <div className="relative">
            <select
              aria-label="Chọn suất diễn"
              value={selectedShowId ?? ''}
              onChange={(e) => onSelectShow(e.target.value)}
              disabled={disabled}
              className="rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-1.5 text-xs font-semibold text-white outline-none transition focus:border-[#22c55e] [color-scheme:dark]"
            >
              {shows.map((show, index) => {
                const startStr = formatDateTime(show.startAt);
                const hasMap = Boolean(show.showMap ?? show.mapVersionId);
                const countTickets = show.ticketTypes?.length ?? 0;
                return (
                  <option key={show.showId} value={show.showId}>
                    Suất {index + 1}: {startStr} · {countTickets} vé {hasMap ? '· [Đã có sơ đồ]' : '· [Chưa có sơ đồ]'}
                  </option>
                );
              })}
            </select>
            {hasUnsavedChanges && (
              <span
                title="Suất đang chọn có thay đổi chưa lưu"
                className="absolute -right-1 -top-1 h-2.5 w-2.5 rounded-full bg-amber-400 ring-2 ring-[#14181f]"
              />
            )}
          </div>
        )}

        <button
          type="button"
          onClick={onCreateShow}
          disabled={disabled}
          title="Tạo thêm suất diễn cho sự kiện"
          className="inline-flex items-center gap-1 rounded-lg border border-[#1f2937] bg-[#1c212b] px-2.5 py-1.5 text-xs font-semibold text-[#9ca3af] transition hover:border-[#22c55e]/50 hover:text-white"
        >
          <Plus className="h-3.5 w-3.5 text-[#22c55e]" /> Tạo suất
        </button>

        {currentShow && (
          <button
            type="button"
            onClick={onEditShow}
            disabled={disabled}
            title="Sửa thời gian suất diễn đang chọn"
            className="inline-flex items-center gap-1 rounded-lg border border-[#1f2937] bg-[#1c212b] px-2.5 py-1.5 text-xs font-semibold text-[#9ca3af] transition hover:border-[#38bdf8]/50 hover:text-white"
          >
            <Clock className="h-3.5 w-3.5 text-[#38bdf8]" /> Sửa suất
          </button>
        )}

        {currentShow && onDeleteShow && (
          <button
            type="button"
            onClick={onDeleteShow}
            disabled={disabled}
            title="Xóa suất diễn chưa phát sinh bán"
            className="inline-flex items-center gap-1 rounded-lg border border-red-500/30 bg-red-500/10 px-2 py-1.5 text-xs font-semibold text-red-400 transition hover:bg-red-500/20"
          >
            <Trash2 className="h-3.5 w-3.5" />
          </button>
        )}
      </div>
    </div>
  );
}

// ============================================================
// ShowTicketsPanel (Danh sách vé theo đúng suất)
// ============================================================

interface ShowTicketsPanelProps {
  tickets: TicketTypeDto[];
  zones: EditorZone[];
  selectedZone: EditorZone | null;
  onCreateTicket: () => void;
  onEditTicket: (ticket: TicketTypeDto) => void;
  onDeleteTicket: (ticketId: string) => void;
  onToggleSalesMode: (ticketId: string, currentMode: TicketSalesMode | undefined) => void;
  onAssignToSelectedZone?: (ticketId: string) => void;
  disabled?: boolean;
  isEmbedded?: boolean;
}

export function ShowTicketsPanel({
  tickets,
  zones,
  selectedZone,
  onCreateTicket,
  onEditTicket,
  onDeleteTicket,
  onToggleSalesMode,
  onAssignToSelectedZone,
  disabled = false,
  isEmbedded = false,
}: ShowTicketsPanelProps) {
  const getZoneForTicket = (ticket: TicketTypeDto): EditorZone | undefined => {
    if (!ticket.seatMapSectionId) return undefined;
    return zones.find(
      (z) => z.id === ticket.seatMapSectionId || z.clientId === ticket.seatMapSectionId,
    );
  };

  const ContainerTag = isEmbedded ? 'div' : 'aside';
  const containerClass = isEmbedded
    ? 'flex w-full min-w-0 flex-1 flex-col'
    : 'flex w-full min-w-0 shrink-0 flex-col border-r border-[#1f2937] bg-[#111419] p-4 lg:w-[280px]';

  return (
    <ContainerTag className={containerClass}>
      <div className="mb-3 flex items-center justify-between">
        <div className="flex items-center gap-2">
          <Ticket className="h-4 w-4 text-[#38bdf8]" />
          <h2 className="text-xs font-bold uppercase tracking-wider text-white">
            Loại vé của suất
          </h2>
          <span className="rounded-full bg-[#1f2937] px-2 py-0.5 text-[10px] font-bold text-[#9ca3af]">
            {tickets.length}
          </span>
        </div>
        <button
          type="button"
          onClick={onCreateTicket}
          disabled={disabled}
          title="Tạo thêm loại vé cho suất này"
          className="inline-flex items-center gap-1 rounded-md bg-[#22c55e]/10 px-2 py-1 text-[11px] font-bold text-[#22c55e] transition hover:bg-[#22c55e]/20"
        >
          <Plus className="h-3.5 w-3.5" /> Tạo vé
        </button>
      </div>

      <div className="flex-1 space-y-2.5 overflow-y-auto pr-1">
        {tickets.length === 0 ? (
          <div className="rounded-xl border border-dashed border-[#1f2937] p-4 text-center">
            <p className="text-xs text-[#6b7280]">
              Suất diễn này chưa có loại vé nào.
            </p>
            <button
              type="button"
              onClick={onCreateTicket}
              disabled={disabled}
              className="mt-2 inline-flex items-center gap-1 rounded-lg border border-[#22c55e]/40 px-3 py-1.5 text-xs font-bold text-[#22c55e] hover:bg-[#22c55e]/10"
            >
              <Plus className="h-3.5 w-3.5" /> Tạo loại vé đầu tiên
            </button>
          </div>
        ) : (
          tickets.map((ticket) => {
            const mappedZone = getZoneForTicket(ticket);
            const isClosed = ticket.status === 3;
            const isMapped = isMappedMode(ticket.salesMode) && Boolean(mappedZone);
            const isGA = isGaMode(ticket.salesMode);
            const isUnconfigured = !isClosed && (isUnconfiguredMode(ticket.salesMode) || (!isMapped && !isGA));

            // Compute official vs planned capacity
            let officialCapacity = ticket.capacity;
            if (isMapped && mappedZone) {
              if (mappedZone.type === 1) {
                officialCapacity = zoneSeatCapacity(mappedZone);
              }
            }
            const hasPlannedMismatch =
              ticket.plannedCapacity != null &&
              ticket.plannedCapacity !== officialCapacity &&
              isMapped &&
              mappedZone?.type === 1;

            return (
              <div
                key={ticket.id}
                className={`rounded-xl border p-3 transition ${
                  isMapped
                    ? 'border-[#38bdf8]/40 bg-[#16202c]'
                    : isGA
                    ? 'border-purple-500/30 bg-[#1e162a]'
                    : 'border-amber-500/30 bg-[#231d17]'
                }`}
              >
                <div className="flex items-start justify-between gap-1">
                  <div>
                    <h3 className="text-xs font-bold text-white">{ticket.name}</h3>
                    <p className="text-[11px] font-semibold text-[#22c55e]">
                      {formatCurrency(ticket.price, ticket.currency)}
                    </p>
                  </div>
                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      onClick={() => onEditTicket(ticket)}
                      disabled={disabled}
                      aria-label={`Sửa vé ${ticket.name}`}
                      className="rounded p-1 text-[#6b7280] transition hover:bg-[#2d323f] hover:text-white"
                    >
                      <Edit2 className="h-3.5 w-3.5" />
                    </button>
                    <button
                      type="button"
                      onClick={() => onDeleteTicket(ticket.id)}
                      disabled={disabled}
                      aria-label={`Xóa vé ${ticket.name}`}
                      className="rounded p-1 text-[#6b7280] transition hover:bg-red-500/10 hover:text-red-400"
                    >
                      <Trash2 className="h-3.5 w-3.5" />
                    </button>
                  </div>
                </div>

                <div className="mt-2 flex items-center justify-between text-[11px]">
                  <span className="text-[#9ca3af]">Số lượng:</span>
                  <span className="font-bold text-white">
                    {officialCapacity.toLocaleString('vi-VN')} vé
                    {hasPlannedMismatch && (
                      <span
                        title={`Dự kiến ban đầu: ${ticket.plannedCapacity} vé`}
                        className="ml-1 text-[10px] text-amber-400"
                      >
                        (DK: {ticket.plannedCapacity})
                      </span>
                    )}
                  </span>
                </div>

                {/* Status Badge */}
                <div className="mt-2.5 flex flex-wrap items-center justify-between gap-1 border-t border-[#1f2937]/60 pt-2">
                  {isClosed ? (
                    <span className="inline-flex items-center gap-1 rounded-full bg-zinc-800 px-2 py-0.5 text-[10px] font-bold text-zinc-400">
                      Đã đóng
                    </span>
                  ) : isMapped && mappedZone ? (
                    <span
                      className="inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10px] font-bold text-[#38bdf8]"
                      style={{ backgroundColor: `${mappedZone.color}25` }}
                    >
                      <span
                        className="h-2 w-2 rounded-full"
                        style={{ backgroundColor: mappedZone.color }}
                      />
                      Đã gắn: {mappedZone.name}
                    </span>
                  ) : isGA ? (
                    <span className="inline-flex items-center gap-1 rounded-full bg-purple-500/20 px-2 py-0.5 text-[10px] font-bold text-purple-300">
                      Không dùng map (GA)
                    </span>
                  ) : (
                    <span className="inline-flex items-center gap-1 rounded-full bg-amber-500/20 px-2 py-0.5 text-[10px] font-bold text-amber-300">
                      <AlertTriangle className="h-3 w-3" /> Chưa cấu hình
                    </span>
                  )}

                  {/* Mode Toggle Button */}
                  {!isClosed && (
                    <button
                      type="button"
                      onClick={() => onToggleSalesMode(ticket.id, ticket.salesMode)}
                      disabled={disabled}
                      className="text-[10px] font-semibold text-[#9ca3af] hover:text-white"
                    >
                      {isGA ? 'Đổi sang gắn map' : 'Không dùng map'}
                    </button>
                  )}
                </div>

                {/* Quick assign to selected zone */}
                {selectedZone && isUnconfigured && onAssignToSelectedZone && (
                  <button
                    type="button"
                    onClick={() => onAssignToSelectedZone(ticket.id)}
                    disabled={disabled}
                    className="mt-2 w-full rounded-md border border-[#38bdf8]/50 bg-[#38bdf8]/10 py-1 text-[11px] font-bold text-[#38bdf8] hover:bg-[#38bdf8]/20"
                  >
                    Gắn vào khu &quot;{selectedZone.name}&quot;
                  </button>
                )}
              </div>
            );
          })
        )}
      </div>
    </ContainerTag>
  );
}

// ============================================================
// ZoneTicketPanel (Chi tiết khu đang chọn - Chế độ Gắn vé)
// ============================================================

interface ZoneTicketPanelProps {
  zone: EditorZone | null;
  tickets: TicketTypeDto[];
  allZones: EditorZone[];
  venueTemplateSection?: MapSectionDto | null;
  onAssignTicket: (ticketId: string) => void;
  onUnassignTicket: (ticketId: string) => void;
  onSwitchModeToDesign: () => void;
  disabled?: boolean;
}

export function ZoneTicketPanel({
  zone,
  tickets,
  allZones,
  venueTemplateSection,
  onAssignTicket,
  onUnassignTicket,
  onSwitchModeToDesign,
  disabled = false,
}: ZoneTicketPanelProps) {
  const [selectTicketId, setSelectTicketId] = useState('');

  if (!zone) {
    return (
      <section className="mb-4 rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] p-5 text-center">
        <MapPin className="mx-auto mb-2 h-6 w-6 text-[#6b7280]" />
        <h3 className="text-xs font-bold text-white">Chưa chọn khu vực</h3>
        <p className="mt-1 text-xs text-[#6b7280]">
          Click vào một khu vực trên sơ đồ để gắn hoặc kiểm tra loại vé.
        </p>
      </section>
    );
  }

  const zoneKey = zone.id || zone.clientId;

  // Find ticket currently linked to this zone
  const linkedTicket = tickets.find(
    (t) => isMappedMode(t.salesMode) && t.seatMapSectionId === zoneKey,
  );

  // Tickets available to link: Active (not closed), belong to this show, and not mapped to ANY OTHER section
  const availableTickets = tickets.filter(
    (t) =>
      t.status !== 3 &&
      (t.id === linkedTicket?.id ||
        !isMappedMode(t.salesMode) ||
        !t.seatMapSectionId ||
        t.seatMapSectionId === zoneKey),
  );

  const activeSeats = zone.type === 1 ? zoneSeatCapacity(zone) : 0;
  const officialCapacity = zone.type === 1 ? activeSeats : (linkedTicket?.capacity ?? 0);
  const plannedMismatch =
    linkedTicket?.plannedCapacity != null &&
    linkedTicket.plannedCapacity !== officialCapacity &&
    zone.type === 1;

  // Venue Physical safety limit check (GA)
  const venueGaLimit = venueTemplateSection?.gaCapacity ?? null;
  const safetyLimitExceeded =
    zone.type === 0 &&
    venueGaLimit != null &&
    venueGaLimit > 0 &&
    (linkedTicket?.capacity ?? 0) > venueGaLimit;

  return (
    <section className="mb-4 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      <div className="mb-3 flex items-center justify-between border-b border-[#1f2937] pb-2">
        <div className="flex items-center gap-2">
          <span
            className="h-3 w-3 rounded-full"
            style={{ backgroundColor: zone.color }}
          />
          <h2 className="text-xs font-bold text-white">{zone.name}</h2>
        </div>
        <span className="rounded bg-[#14181f] px-2 py-0.5 text-[10px] font-bold text-[#9ca3af]">
          {zone.type === 0 ? 'Khu đứng GA' : 'Ghế cố định'}
        </span>
      </div>

      {/* Linked Ticket Info */}
      {linkedTicket ? (
        <div className="rounded-lg border border-[#38bdf8]/40 bg-[#16202c] p-3">
          <div className="flex items-center justify-between">
            <span className="text-[10px] font-bold uppercase tracking-wider text-[#38bdf8]">
              Loại vé đang gắn
            </span>
            <span className="text-[10px] font-bold text-[#22c55e]">
              {formatCurrency(linkedTicket.price, linkedTicket.currency)}
            </span>
          </div>

          <h3 className="mt-1 text-sm font-bold text-white">{linkedTicket.name}</h3>

          <div className="mt-2 space-y-1 text-xs">
            <div className="flex justify-between">
              <span className="text-[#9ca3af]">
                {zone.type === 1 ? 'Số ghế hoạt động:' : 'Số vé GA:'}
              </span>
              <span className="font-bold text-white">
                {officialCapacity.toLocaleString('vi-VN')} chỗ
              </span>
            </div>

            {linkedTicket.plannedCapacity != null && (
              <div className="flex justify-between text-[11px] text-[#6b7280]">
                <span>Dự kiến ban đầu:</span>
                <span>{linkedTicket.plannedCapacity.toLocaleString('vi-VN')} vé</span>
              </div>
            )}
          </div>

          {/* Planned capacity difference warning */}
          {plannedMismatch && (
            <div
              role="status"
              className="mt-2.5 flex items-start gap-1.5 rounded-md border border-amber-500/30 bg-amber-500/10 p-2 text-[11px] text-amber-200"
            >
              <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-amber-400" />
              <span>
                Số lượng vé thực tế ({officialCapacity}) được chốt theo số ghế hoạt động của khu vực trên sơ đồ (dự kiến ban đầu: {linkedTicket.plannedCapacity}).
              </span>
            </div>
          )}

          {/* Physical Safety Limit Warning */}
          {safetyLimitExceeded && (
            <div
              role="alert"
              className="mt-2.5 flex items-start gap-1.5 rounded-md border border-red-500/40 bg-red-500/15 p-2 text-[11px] text-red-200"
            >
              <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-red-400" />
              <span>
                Số lượng vé GA ({linkedTicket.capacity}) vượt quá giới hạn an toàn vật lý của địa điểm ({venueGaLimit} chỗ)!
              </span>
            </div>
          )}

          {/* Actions */}
          <div className="mt-3 flex items-center gap-2 pt-2">
            <button
              type="button"
              onClick={() => onUnassignTicket(linkedTicket.id)}
              disabled={disabled}
              className="inline-flex flex-1 items-center justify-center gap-1 rounded-md border border-red-500/30 py-1.5 text-xs font-semibold text-red-300 transition hover:bg-red-500/15"
            >
              <Unlink className="h-3.5 w-3.5" /> Bỏ liên kết
            </button>
            <button
              type="button"
              onClick={onSwitchModeToDesign}
              disabled={disabled}
              className="inline-flex items-center gap-1 rounded-md border border-[#1f2937] px-2.5 py-1.5 text-xs font-semibold text-[#9ca3af] hover:text-white"
            >
              <PenTool className="h-3.5 w-3.5" /> Chỉnh khu
            </button>
          </div>
        </div>
      ) : (
        <div className="rounded-lg border border-dashed border-[#1f2937] p-3">
          <p className="text-xs text-[#9ca3af]">
            Khu vực này <strong className="text-amber-400">chưa gắn loại vé</strong> trong suất diễn này (chưa mở bán).
          </p>

          {zone.type === 1 && (
            <p className="mt-1 text-[11px] text-[#6b7280]">
              Hiện có <strong className="text-white">{activeSeats}</strong> ghế hoạt động. Khi gắn vé, toàn bộ {activeSeats} ghế sẽ thuộc về loại vé đó.
            </p>
          )}

          <div className="mt-3">
            <label className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]">
              Chọn loại vé để gắn:
            </label>
            <div className="flex gap-2">
              <select
                aria-label="Chọn vé để gắn vào khu"
                value={selectTicketId}
                onChange={(e) => setSelectTicketId(e.target.value)}
                disabled={disabled}
                className="flex-1 rounded-lg border border-[#1f2937] bg-[#14181f] px-2.5 py-1.5 text-xs font-semibold text-white outline-none focus:border-[#38bdf8] [color-scheme:dark]"
              >
                <option value="">-- Chọn loại vé --</option>
                {availableTickets.map((t) => {
                  const otherZone = t.seatMapSectionId
                    ? allZones.find(
                        (z) =>
                          (z.id === t.seatMapSectionId || z.clientId === t.seatMapSectionId) &&
                          z.clientId !== zone.clientId,
                      )
                    : null;
                  const isBlockedByOther = Boolean(otherZone);
                  return (
                    <option
                      key={t.id}
                      value={t.id}
                      disabled={isBlockedByOther}
                    >
                      {t.name} · {t.capacity} vé {isBlockedByOther ? `(Đã gắn: ${otherZone?.name})` : ''}
                    </option>
                  );
                })}
              </select>
              <button
                type="button"
                onClick={() => {
                  if (selectTicketId) {
                    onAssignTicket(selectTicketId);
                    setSelectTicketId('');
                  }
                }}
                disabled={disabled || !selectTicketId}
                className="rounded-lg bg-[#38bdf8] px-3 py-1.5 text-xs font-bold text-black transition hover:bg-[#38bdf8]/90 disabled:opacity-40"
              >
                Gắn vé
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}

// ============================================================
// Modals
// ============================================================

export function CreateShowModal({
  isOpen,
  onClose,
  onSubmit,
  loading = false,
}: {
  isOpen: boolean;
  onClose: () => void;
  onSubmit: (startAt: string, endAt: string) => Promise<void>;
  loading?: boolean;
}) {
  const [startAt, setStartAt] = useState('');
  const [endAt, setEndAt] = useState('');
  const [error, setError] = useState<string | null>(null);

  if (!isOpen) return null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!startAt || !endAt) {
      setError('Vui lòng nhập cả thời gian bắt đầu và kết thúc.');
      return;
    }
    if (new Date(startAt) >= new Date(endAt)) {
      setError('Thời gian bắt đầu phải trước thời gian kết thúc.');
      return;
    }
    setError(null);
    try {
      await onSubmit(new Date(startAt).toISOString(), new Date(endAt).toISOString());
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể tạo suất diễn.');
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4">
      <div className="w-full max-w-md rounded-2xl border border-[#1f2937] bg-[#111419] p-6 shadow-2xl">
        <div className="mb-4 flex items-center justify-between">
          <h3 className="text-sm font-bold text-white">Thêm suất diễn mới</h3>
          <button
            type="button"
            onClick={onClose}
            className="text-[#6b7280] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {error && (
          <p role="alert" className="mb-3 rounded-lg border border-red-500/30 bg-red-500/10 p-2.5 text-xs text-red-200">
            {error}
          </p>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Thời gian bắt đầu
            </label>
            <input
              type="datetime-local"
              value={startAt}
              onChange={(e) => setStartAt(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#22c55e] [color-scheme:dark]"
              required
            />
          </div>

          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Thời gian kết thúc
            </label>
            <input
              type="datetime-local"
              value={endAt}
              onChange={(e) => setEndAt(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#22c55e] [color-scheme:dark]"
              required
            />
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-[#1f2937] px-4 py-2 text-xs font-semibold text-[#9ca3af] hover:text-white"
            >
              Hủy
            </button>
            <button
              type="submit"
              disabled={loading}
              className="rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black hover:bg-[#22c55e]/90 disabled:opacity-50"
            >
              {loading ? 'Đang tạo...' : 'Tạo suất diễn'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

export function EditShowModal({
  isOpen,
  show,
  onClose,
  onSubmit,
  loading = false,
}: {
  isOpen: boolean;
  show: ShowEditorDto | null;
  onClose: () => void;
  onSubmit: (startAt: string, endAt: string) => Promise<void>;
  loading?: boolean;
}) {
  const [startAt, setStartAt] = useState(() => toInputDateTime(show?.startAt));
  const [endAt, setEndAt] = useState(() => toInputDateTime(show?.endAt));
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (show) {
      setStartAt(toInputDateTime(show.startAt));
      setEndAt(toInputDateTime(show.endAt));
      setError(null);
    }
  }, [show]);

  if (!isOpen || !show) return null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!startAt || !endAt) {
      setError('Vui lòng nhập cả thời gian bắt đầu và kết thúc.');
      return;
    }
    if (new Date(startAt) >= new Date(endAt)) {
      setError('Thời gian bắt đầu phải trước thời gian kết thúc.');
      return;
    }
    setError(null);
    try {
      await onSubmit(new Date(startAt).toISOString(), new Date(endAt).toISOString());
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể cập nhật suất diễn.');
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4">
      <div className="w-full max-w-md rounded-2xl border border-[#1f2937] bg-[#111419] p-6 shadow-2xl">
        <div className="mb-4 flex items-center justify-between">
          <h3 className="text-sm font-bold text-white">Chỉnh sửa lịch suất diễn</h3>
          <button
            type="button"
            onClick={onClose}
            className="text-[#6b7280] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {error && (
          <p role="alert" className="mb-3 rounded-lg border border-red-500/30 bg-red-500/10 p-2.5 text-xs text-red-200">
            {error}
          </p>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Thời gian bắt đầu
            </label>
            <input
              type="datetime-local"
              value={startAt}
              onChange={(e) => setStartAt(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#38bdf8] [color-scheme:dark]"
              required
            />
          </div>

          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Thời gian kết thúc
            </label>
            <input
              type="datetime-local"
              value={endAt}
              onChange={(e) => setEndAt(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#38bdf8] [color-scheme:dark]"
              required
            />
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-[#1f2937] px-4 py-2 text-xs font-semibold text-[#9ca3af] hover:text-white"
            >
              Hủy
            </button>
            <button
              type="submit"
              disabled={loading}
              className="rounded-lg bg-[#38bdf8] px-4 py-2 text-xs font-bold text-black hover:bg-[#38bdf8]/90 disabled:opacity-50"
            >
              {loading ? 'Đang lưu...' : 'Lưu thời gian'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

export function CreateTicketModal({
  isOpen,
  onClose,
  onSubmit,
  loading = false,
}: {
  isOpen: boolean;
  onClose: () => void;
  onSubmit: (ticketData: {
    name: string;
    price: number;
    capacity: number;
    salesMode: TicketSalesMode;
  }) => Promise<void>;
  loading?: boolean;
}) {
  const [name, setName] = useState('');
  const [price, setPrice] = useState(100000);
  const [capacity, setCapacity] = useState(50);
  const [salesMode, setSalesMode] = useState<TicketSalesMode>(TicketSalesMode.Unconfigured);
  const [error, setError] = useState<string | null>(null);

  if (!isOpen) return null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) {
      setError('Vui lòng nhập tên loại vé.');
      return;
    }
    if (price < 0) {
      setError('Giá vé không được âm.');
      return;
    }
    if (capacity <= 0) {
      setError('Số lượng vé phải lớn hơn 0.');
      return;
    }
    setError(null);
    try {
      await onSubmit({ name: name.trim(), price, capacity, salesMode });
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể tạo loại vé.');
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4">
      <div className="w-full max-w-md rounded-2xl border border-[#1f2937] bg-[#111419] p-6 shadow-2xl">
        <div className="mb-4 flex items-center justify-between">
          <h3 className="text-sm font-bold text-white">Thêm loại vé mới cho suất</h3>
          <button
            type="button"
            onClick={onClose}
            className="text-[#6b7280] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {error && (
          <p role="alert" className="mb-3 rounded-lg border border-red-500/30 bg-red-500/10 p-2.5 text-xs text-red-200">
            {error}
          </p>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Tên loại vé
            </label>
            <input
              type="text"
              placeholder="VD: VIP 1, Tiêu chuẩn, Khán đài A"
              value={name}
              onChange={(e) => setName(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#22c55e]"
              required
            />
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
                Giá vé (VND)
              </label>
              <input
                type="number"
                min={0}
                step={1000}
                value={price}
                onChange={(e) => setPrice(Number(e.target.value) || 0)}
                className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#22c55e]"
                required
              />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
                Số lượng (dự kiến)
              </label>
              <input
                type="number"
                min={1}
                value={capacity}
                onChange={(e) => setCapacity(Number(e.target.value) || 1)}
                className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#22c55e]"
                required
              />
            </div>
          </div>

          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Chế độ ban đầu
            </label>
            <div className="grid grid-cols-2 gap-2 text-xs">
              <button
                type="button"
                onClick={() => setSalesMode(TicketSalesMode.Unconfigured)}
                className={`rounded-lg border p-2 text-left font-semibold transition ${
                  isUnconfiguredMode(salesMode)
                    ? 'border-[#22c55e] bg-[#22c55e]/10 text-white'
                    : 'border-[#1f2937] text-[#9ca3af]'
                }`}
              >
                Cần gắn khu vực
                <span className="block text-[10px] font-normal text-[#6b7280]">
                  Gắn vào 1 khu trên map
                </span>
              </button>
              <button
                type="button"
                onClick={() => setSalesMode(TicketSalesMode.GeneralAdmission)}
                className={`rounded-lg border p-2 text-left font-semibold transition ${
                  isGaMode(salesMode)
                    ? 'border-purple-500 bg-purple-500/10 text-white'
                    : 'border-[#1f2937] text-[#9ca3af]'
                }`}
              >
                Không dùng map (GA)
                <span className="block text-[10px] font-normal text-[#6b7280]">
                  Bán tự do không theo khu
                </span>
              </button>
            </div>
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-[#1f2937] px-4 py-2 text-xs font-semibold text-[#9ca3af] hover:text-white"
            >
              Hủy
            </button>
            <button
              type="submit"
              disabled={loading}
              className="rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black hover:bg-[#22c55e]/90 disabled:opacity-50"
            >
              {loading ? 'Đang tạo...' : 'Tạo loại vé'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

export function EditTicketModal({
  isOpen,
  ticket,
  onClose,
  onSubmit,
  loading = false,
}: {
  isOpen: boolean;
  ticket: TicketTypeDto | null;
  onClose: () => void;
  onSubmit: (ticketData: {
    name: string;
    price: number;
    capacity: number;
  }) => Promise<void>;
  loading?: boolean;
}) {
  const [name, setName] = useState(() => ticket?.name ?? '');
  const [price, setPrice] = useState(() => ticket?.price ?? 0);
  const [capacity, setCapacity] = useState(() => ticket?.capacity ?? 1);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (ticket) {
      setName(ticket.name);
      setPrice(ticket.price);
      setCapacity(ticket.capacity);
      setError(null);
    }
  }, [ticket]);

  if (!isOpen || !ticket) return null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) {
      setError('Vui lòng nhập tên loại vé.');
      return;
    }
    if (price < 0) {
      setError('Giá vé không được âm.');
      return;
    }
    if (capacity <= 0) {
      setError('Số lượng vé phải lớn hơn 0.');
      return;
    }
    setError(null);
    try {
      await onSubmit({ name: name.trim(), price, capacity });
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể cập nhật loại vé.');
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4">
      <div className="w-full max-w-md rounded-2xl border border-[#1f2937] bg-[#111419] p-6 shadow-2xl">
        <div className="mb-4 flex items-center justify-between">
          <h3 className="text-sm font-bold text-white">Chỉnh sửa thông tin vé</h3>
          <button
            type="button"
            onClick={onClose}
            className="text-[#6b7280] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {error && (
          <p role="alert" className="mb-3 rounded-lg border border-red-500/30 bg-red-500/10 p-2.5 text-xs text-red-200">
            {error}
          </p>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
              Tên loại vé
            </label>
            <input
              type="text"
              value={name}
              onChange={(e) => setName(e.target.value)}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#38bdf8]"
              required
            />
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
                Giá vé (VND)
              </label>
              <input
                type="number"
                min={0}
                step={1000}
                value={price}
                onChange={(e) => setPrice(Number(e.target.value) || 0)}
                className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#38bdf8]"
                required
              />
            </div>
            <div>
              <label className="mb-1 block text-xs font-semibold text-[#9ca3af]">
                Số lượng
              </label>
              <input
                type="number"
                min={1}
                value={capacity}
                onChange={(e) => setCapacity(Number(e.target.value) || 1)}
                className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none focus:border-[#38bdf8]"
                required
              />
            </div>
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="rounded-lg border border-[#1f2937] px-4 py-2 text-xs font-semibold text-[#9ca3af] hover:text-white"
            >
              Hủy
            </button>
            <button
              type="submit"
              disabled={loading}
              className="rounded-lg bg-[#38bdf8] px-4 py-2 text-xs font-bold text-black hover:bg-[#38bdf8]/90 disabled:opacity-50"
            >
              {loading ? 'Đang lưu...' : 'Lưu thay đổi'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

export function ShowSwitchConfirmModal({
  isOpen,
  onSaveDraftAndSwitch,
  onDiscardAndSwitch,
  onStay,
}: {
  isOpen: boolean;
  onSaveDraftAndSwitch: () => void;
  onDiscardAndSwitch: () => void;
  onStay: () => void;
}) {
  if (!isOpen) return null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4">
      <div className="w-full max-w-md rounded-2xl border border-amber-500/40 bg-[#161a23] p-6 shadow-2xl">
        <div className="flex items-center gap-3 text-amber-400">
          <AlertTriangle className="h-6 w-6 shrink-0" />
          <h3 className="text-base font-bold text-white">Thay đổi chưa lưu</h3>
        </div>

        <p className="mt-3 text-xs leading-relaxed text-[#9ca3af]">
          Suất diễn hiện tại có thay đổi về sơ đồ hoặc liên kết vé chưa được lưu.
          Bạn muốn thực hiện thao tác nào trước khi chuyển sang suất khác?
        </p>

        <div className="mt-6 flex flex-col gap-2">
          <button
            type="button"
            onClick={onSaveDraftAndSwitch}
            className="flex items-center justify-center gap-2 rounded-xl bg-[#22c55e] py-2.5 text-xs font-bold text-black transition hover:bg-[#22c55e]/90"
          >
            <CheckCircle2 className="h-4 w-4" /> Lưu nháp rồi chuyển
          </button>
          <button
            type="button"
            onClick={onDiscardAndSwitch}
            className="flex items-center justify-center gap-2 rounded-xl border border-red-500/30 bg-red-500/10 py-2.5 text-xs font-semibold text-red-300 transition hover:bg-red-500/20"
          >
            Hủy thay đổi chưa lưu & chuyển
          </button>
          <button
            type="button"
            onClick={onStay}
            className="rounded-xl border border-[#1f2937] py-2 text-xs font-semibold text-[#9ca3af] transition hover:text-white"
          >
            Ở lại tiếp tục chỉnh
          </button>
        </div>
      </div>
    </div>
  );
}


import VenueSeatingMapView from './VenueSeatingMapView';
import type { VenueMapDto } from '../shared/mapApi';

export function ShowPreviewView({
  preview,
  map,
  onExit,
  loading = false,
  isDraftPreview = false,
}: {
  preview: ShowPreviewDto | null;
  map: VenueMapDto | null;
  onExit: () => void;
  loading?: boolean;
  isDraftPreview?: boolean;
}) {
  if (loading) {
    return (
      <div className="flex h-64 items-center justify-center text-xs text-[#9ca3af]">
        Đang tải thông tin xem trước...
      </div>
    );
  }
  return (
    <div className="mx-auto max-w-5xl space-y-4 p-5">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] pb-3">
        <div>
          <div className="flex items-center gap-2">
            <h2 className="text-sm font-bold text-white">Xem trước cấu hình suất diễn</h2>
            {preview && (
              <span
                className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-xs font-bold ${
                  preview.isReadyForSale
                    ? 'bg-[#22c55e]/20 text-[#22c55e]'
                    : 'bg-amber-500/20 text-amber-300'
                }`}
              >
                {preview.isReadyForSale ? (
                  <>
                    <CheckCircle2 className="h-3.5 w-3.5" /> Sẵn sàng mở bán
                  </>
                ) : (
                  <>
                    <AlertTriangle className="h-3.5 w-3.5" /> Chưa sẵn sàng mở bán
                  </>
                )}
              </span>
            )}
          </div>
          {preview && (
            <p className="mt-1 text-xs text-[#9ca3af]">
              {formatDateTime(preview.startAt)} — {formatDateTime(preview.endAt)} · Revision cấu hình: #{preview.configRevision}
            </p>
          )}
        </div>

        <button
          type="button"
          onClick={onExit}
          className="rounded-lg border border-[#1f2937] px-4 py-1.5 text-xs font-bold text-[#9ca3af] hover:text-white"
        >
          Thoát xem trước
        </button>
      </div>

      {isDraftPreview && (
        <div role="status" className="rounded-xl border border-sky-500/30 bg-sky-500/10 p-4 text-xs text-sky-200">
          <p className="font-bold text-sky-300">Xem trước bản nháp cục bộ (Chưa lưu cấu hình)</p>
          <p className="mt-1 text-sky-200/90">
            Dữ liệu sơ đồ ghế và danh sách hạng vé đang phản ánh các thay đổi trong phiên chỉnh sửa hiện tại. Nhấn &quot;Lưu cấu hình&quot; trên thanh công cụ để cam kết cấu hình chính thức lên máy chủ.
          </p>
        </div>
      )}

      {preview && preview.validationIssues && preview.validationIssues.length > 0 && (
        <div role="alert" className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-4">
          <h3 className="flex items-center gap-2 text-xs font-bold text-amber-300">
            <AlertTriangle className="h-4 w-4" /> Các vấn đề cần hoàn tất trước khi mở bán:
          </h3>
          <ul className="mt-2 list-inside list-disc space-y-1 text-xs text-amber-200/90">
            {preview.validationIssues.map((issue, idx) => (
              <li key={idx}>{issue}</li>
            ))}
          </ul>
        </div>
      )}

      {/* Ticket summary table */}
      {preview && preview.tickets && preview.tickets.length > 0 && (
        <div className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#111419]">
          <table className="w-full text-left text-xs">
            <thead className="border-b border-[#1f2937] bg-[#14181f] text-[11px] font-bold uppercase text-[#6b7280]">
              <tr>
                <th className="px-4 py-2.5">Hạng vé</th>
                <th className="px-4 py-2.5">Giá bán</th>
                <th className="px-4 py-2.5">Số lượng chính thức</th>
                <th className="px-4 py-2.5">Dự kiến</th>
                <th className="px-4 py-2.5">Chế độ bán</th>
                <th className="px-4 py-2.5">Khu vực gán</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[#1f2937]">
              {preview.tickets.map((t) => (
                <tr key={t.id} className="hover:bg-[#161a23]">
                  <td className="px-4 py-2.5 font-bold text-white">{t.name}</td>
                  <td className="px-4 py-2.5 font-semibold text-[#22c55e]">
                    {formatCurrency(t.price, t.currency)}
                  </td>
                  <td className="px-4 py-2.5 font-bold text-white">
                    {t.capacity.toLocaleString('vi-VN')}
                  </td>
                  <td className="px-4 py-2.5 text-[#9ca3af]">
                    {t.plannedCapacity != null ? t.plannedCapacity.toLocaleString('vi-VN') : '—'}
                  </td>
                  <td className="px-4 py-2.5">
                    {isMappedMode(t.salesMode) ? (
                      <span className="rounded bg-sky-500/15 px-2 py-0.5 text-[10px] font-bold text-sky-300">
                        Gắn khu vực
                      </span>
                    ) : isGaMode(t.salesMode) ? (
                      <span className="rounded bg-purple-500/15 px-2 py-0.5 text-[10px] font-bold text-purple-300">
                        Không dùng map
                      </span>
                    ) : (
                      <span className="rounded bg-amber-500/15 px-2 py-0.5 text-[10px] font-bold text-amber-300">
                        Chưa cấu hình
                      </span>
                    )}
                  </td>
                  <td className="px-4 py-2.5 text-white">
                    {t.sectionName || '—'}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Map visualizer */}
      {map && (
        <div className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#111419] p-3">
          <VenueSeatingMapView
            map={map}
            ticketsBySection={{}}
            height={480}
            variant="booking"
          />
        </div>
      )}
    </div>
  );
}
