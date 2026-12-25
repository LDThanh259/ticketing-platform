import {
  isGaMode,
  isMappedMode,
  type TicketTypeDto,
  type ShowEditorDto,
  type SaveShowConfigurationResult,
} from '../shared/catalogApi';
import { defaultRowLabel, zoneSeatCapacity, type EditorZone } from './mapModel';
import { plannedSeatType } from './plannedSeatType';

export const zoneColors = ['#50d6ae', '#fac15b', '#80b6fc', '#bd9af8', '#ed8793', '#6adef6'];
export function showDate(iso?: string, year = false) {
  return iso
    ? new Date(iso).toLocaleDateString('vi-VN', {
        day: '2-digit',
        month: '2-digit',
        year: year ? 'numeric' : undefined,
      })
    : '';
}
export function showTime(iso?: string) {
  return iso
    ? new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' })
    : '';
}

export function ticketCount(tickets: TicketTypeDto[]) {
  return tickets.filter((t) => t.status !== 3).reduce((n, t) => n + t.capacity, 0);
}

export function committedShow(
  show: ShowEditorDto,
  result: SaveShowConfigurationResult
): ShowEditorDto {
  if (show.showId !== result.showId) return show;
  return {
    ...show,
    showMapRevision: result.showMapRevision,
    configRevision: result.configRevision,
    mapVersionId: result.mapVersionId,
    ticketTypes: show.ticketTypes.map((ticket) => {
      const saved = result.tickets.find((t) => t.ticketTypeId === ticket.id);
      return !saved
        ? ticket
        : {
            ...ticket,
            salesMode: saved.salesMode,
            seatMapSectionId: saved.seatMapSectionId ?? undefined,
            capacity: saved.capacity,
            revision: saved.revision,
          };
    }),
  };
}

export function ticketForZone(zone: EditorZone, tickets: TicketTypeDto[]) {
  return tickets.find(
    (t) =>
      t.status !== 3 &&
      isMappedMode(t.salesMode) &&
      t.seatMapSectionId &&
      (t.seatMapSectionId === zone.id || t.seatMapSectionId === zone.clientId)
  );
}

export function zoneCaption(zone: EditorZone, ticket?: TicketTypeDto) {
  if (zone.type === 0) {
    const count = ticket?.capacity ?? zone.gaCapacity;
    return count ? 'GA  ·  ' + count.toLocaleString('vi-VN') + ' vé' : 'GA  ·  Chưa gắn vé';
  }
  const labels = zone.rows.map((row) => row.label);
  const range =
    labels.length > 3 ? labels[0] + ' – ' + labels[labels.length - 1] : labels.join(', ');
  return (range ? range + '  ·  ' : '') + zoneSeatCapacity(zone).toLocaleString('vi-VN') + ' ghế';
}

export function zoneDraft(zones: EditorZone[], tickets: TicketTypeDto[]): EditorZone {
  const next = tickets.find(
    (t) =>
      t.status !== 3 &&
      !isGaMode(t.salesMode) &&
      !ticketMapped(t, zones) &&
      !zones.some((z) => z.name === t.name)
  );
  const seated = zones.reduce((n, z) => n + z.rows.length, 0);
  const capacity = next?.capacity ?? 20;
  const rows = capacity > 10 && capacity % 10 === 0 && capacity <= 200 ? capacity / 10 : 1;
  const kind = next && plannedSeatType(next);
  const ga = kind ? kind === 'ga' : !!next && /\bGA\b|đứng|tự do/i.test(next.name);
  return {
    clientId: '',
    name: next?.name || 'Khu vực ' + (zones.length + 1),
    type: ga ? 0 : 1,
    color: zoneColors[zones.length % zoneColors.length],
    points: [],
    gaCapacity: ga ? capacity : 0,
    rows: ga
      ? []
      : Array.from({ length: rows }, (_, i) => ({
          label: defaultRowLabel(seated + i),
          seatCount: Math.min(200, capacity / rows),
        })),
  };
}

export function ticketMapped(ticket: TicketTypeDto, zones: EditorZone[]) {
  return (
    isMappedMode(ticket.salesMode) &&
    !!ticket.seatMapSectionId &&
    zones.some((z) => z.id === ticket.seatMapSectionId || z.clientId === ticket.seatMapSectionId)
  );
}

export function summarizeMap(zones: EditorZone[], tickets: TicketTypeDto[]) {
  const active = tickets.filter((t) => t.status !== 3);
  const items = zones.map((zone) => ({ zone, ticket: ticketForZone(zone, active) }));
  const free = active.filter((t) => isGaMode(t.salesMode));
  const assigned = items.filter((item) => item.ticket);
  const ga = items.reduce((n, i) => n + (i.zone.type === 0 ? (i.ticket?.capacity ?? 0) : 0), 0);
  const seats = items.reduce((n, i) => n + (i.ticket ? zoneSeatCapacity(i.zone) : 0), 0);
  const count = ga + seats + ticketCount(free);
  const issues: string[] = [];
  if (!active.length) issues.push('Thêm hạng vé cho suất này trước khi lưu cấu hình.');
  for (const t of active) {
    if (!isGaMode(t.salesMode) && !assigned.some((i) => i.ticket?.id === t.id))
      issues.push('Chọn khu cho “' + t.name + '” hoặc bán tự do không dùng sơ đồ.');
  }
  for (const { zone, ticket } of items) {
    if (!zone.name.trim()) issues.push('Nhập đầy đủ tên khu vực.');
    else if (!ticket) continue;
    else if (zone.type === 1 && zoneSeatCapacity(zone) === 0)
      issues.push('Khu “' + zone.name + '” chưa có ghế hoạt động.');
    else if (zone.type === 0 && zone.gaCapacity > 0 && zone.gaCapacity < ticket.capacity)
      issues.push(
        'Khu “' +
          zone.name +
          '” chỉ chứa ' +
          zone.gaCapacity +
          ' người, hạng vé có ' +
          ticket.capacity +
          ' vé.'
      );
  }
  const mismatches = assigned.filter(
    ({ zone, ticket }) =>
      zone.type === 1 &&
      ticket &&
      zoneSeatCapacity(zone) !== (ticket.plannedCapacity ?? ticket.capacity)
  );
  return { items, free, active, assigned, ga, seats, count, issues, mismatches };
}
export type ShowMapSummary = ReturnType<typeof summarizeMap>;
