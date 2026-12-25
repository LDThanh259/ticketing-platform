import { apiFetch } from '../shared/apiClient.v2';
import { ApiError } from '../shared/apiTypes';
import {
  catalogApi,
  isGaMode,
  isMappedMode,
  isUnconfiguredMode,
  TicketSalesMode,
  type EventEditorDto,
  type SaveShowConfigurationResult,
  type ShowEditorDto,
  type TicketAssignmentRequest,
  type TicketTypeDto,
} from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { requireOrganizationHeaders } from '../shared/organizationContext';
import { plannedSeatType } from './plannedSeatType';

export type CopySource = { show: ShowEditorDto; map: VenueMapDto };
export type CopyCandidate = {
  show: ShowEditorDto;
  capacity: number;
  status: string;
  reason?: string;
  assignments: TicketAssignmentRequest[];
};

export function activeTickets(show: ShowEditorDto) {
  return show.ticketTypes.filter((ticket) => ticket.status !== 3);
}

const nameKey = (ticket: TicketTypeDto) =>
  ticket.name.normalize('NFC').trim().replace(/\s+/g, ' ').toLocaleLowerCase('vi-VN');

export function hasShowMap(show: ShowEditorDto) {
  return Boolean(show.showMap || show.showMapRevision || show.mapVersionId);
}

// Do not replace another editor's in-progress work. A draft before the last
// configuration commit is stale, just as when reopening the map editor.
export function draftIds(event: EventEditorDto) {
  const ids = new Set<string>();
  if (event.serverDraft?.draftJson) {
    const draft = JSON.parse(event.serverDraft.draftJson);
    for (const show of event.shows) {
      const entry = draft?.shows?.[show.showId];
      if (
        entry &&
        (entry.showConfigRevision == null || entry.showConfigRevision >= show.configRevision)
      ) {
        ids.add(show.showId);
      }
    }
  }
  return ids;
}

export async function loadCopyContext(eventId: string, sourceShowId: string, signal: AbortSignal) {
  const event = await catalogApi.getEventEditor(eventId, signal);
  const show = event.shows.find((item) => item.showId === sourceShowId);
  if (event.eventId !== eventId || event.eventStatus !== 'Draft' || !show || show.status !== 0) {
    throw new CopyError('Chỉ sao chép được từ suất đã lên lịch của sự kiện nháp.');
  }
  const map =
    show.showMap ??
    (show.mapVersionId ? await mapApi.getMapVersion(show.mapVersionId, signal) : null);
  if (!map?.sections.length || map.venueId !== event.venueId) {
    throw new CopyError('Hãy lưu sơ đồ của suất gốc trước khi sao chép.');
  }
  const drafts = draftIds(event);
  if (drafts.has(sourceShowId))
    throw new CopyError('Suất gốc còn thay đổi chưa lưu. Hãy lưu sơ đồ trước.');
  return {
    source: { show, map },
    targets: event.shows.filter((item) => item.showId !== sourceShowId),
    drafts,
  };
}

export function assessTarget(
  source: CopySource,
  show: ShowEditorDto,
  linkTickets: boolean,
  hasDraft = false
): CopyCandidate {
  const tickets = activeTickets(show);
  const capacity = tickets.reduce((sum, ticket) => sum + ticket.capacity, 0);
  const blocked = (status: string, reason: string): CopyCandidate => ({
    show,
    capacity,
    status,
    reason,
    assignments: [],
  });
  const assigned =
    hasShowMap(show) ||
    tickets.some(
      (t) => t.seatMapSectionId || isMappedMode(t.salesMode) || t.seatDefinitionIds?.length
    );
  if (show.showId === source.show.showId || show.status !== 0) {
    return blocked('Không thể chọn', 'Chỉ áp dụng cho suất khác đã lên lịch.');
  }
  if (hasDraft) return blocked('Có thay đổi', 'Suất nhận đang có bản nháp sơ đồ cần kiểm tra.');
  const taken = () => blocked('Đã có sơ đồ', 'Giữ nguyên sơ đồ và liên kết vé hiện tại.');
  if (!linkTickets) {
    return assigned ? taken() : { show, capacity, status: 'Chỉ bố cục', assignments: [] };
  }

  const originals = activeTickets(source.show);
  if (!originals.length || originals.length !== tickets.length) {
    return blocked('Khác số hạng', 'Cần cùng số hạng vé đang hoạt động với suất gốc.');
  }
  const byName = new Map(tickets.map((ticket) => [nameKey(ticket), ticket]));
  if (byName.size !== tickets.length || new Set(originals.map(nameKey)).size !== originals.length) {
    return blocked('Trùng tên hạng', 'Đặt tên riêng cho mỗi hạng để tránh gắn nhầm vé.');
  }

  const assignments: TicketAssignmentRequest[] = [];
  const used = new Set<string>();
  for (const original of originals) {
    const ticket = byName.get(nameKey(original));
    if (!ticket || !nameKey(original))
      return blocked('Khác tên hạng', `Không tìm thấy hạng “${original.name}”.`);
    const section = source.map.sections.find((s) => s.id === original.seatMapSectionId);
    if (
      isMappedMode(original.salesMode)
        ? !section
        : !isGaMode(original.salesMode) || !!original.seatMapSectionId
    ) {
      return blocked('Thiếu liên kết', `Kiểm tra cách gắn “${original.name}” ở suất gốc.`);
    }
    const seated = section?.type === 1;
    const unit = seated ? 'ghế' : 'vé';
    const difference = ticket.capacity - original.capacity;
    if (difference !== 0) {
      return blocked(
        `Lệch ${Math.abs(difference)} ${unit}`,
        `${ticket.name} có ${ticket.capacity} ${unit}, ${difference < 0 ? 'ít' : 'nhiều'} hơn ${Math.abs(difference)} ${unit} so với suất gốc.`
      );
    }
    if (
      original.capacity <= 0 ||
      (ticket.plannedCapacity != null && ticket.plannedCapacity !== original.capacity)
    ) {
      return blocked('Khác dự kiến', `Kiểm tra số lượng dự kiến của “${ticket.name}”.`);
    }
    if (section) {
      const positions = section.rows
        .flatMap((row) => row.seats ?? [])
        .filter((seat) => seat.isActive);
      if (
        used.has(section.id) ||
        (seated
          ? positions.length !== original.capacity
          : (section.gaCapacity ?? 0) > 0 && original.capacity > (section.gaCapacity ?? 0))
      ) {
        return blocked('Sai sức chứa', `Kiểm tra sức chứa khu “${section.name}” ở suất gốc.`);
      }
      used.add(section.id);
    }
    // A declared GA ticket cannot silently become a reserved seat. Also honor
    // the organizer's choice in this tab before automatically linking a tier.
    const kind = plannedSeatType(ticket);
    if (
      !assigned &&
      ((kind && kind !== (seated ? 'seat' : 'ga')) ||
        !(isUnconfiguredMode(ticket.salesMode) || (isGaMode(ticket.salesMode) && !seated)))
    ) {
      return blocked('Khác loại chỗ', `“${ticket.name}” khác loại chỗ với suất gốc.`);
    }
    assignments.push({
      ticketTypeId: ticket.id,
      salesMode: section ? TicketSalesMode.Mapped : TicketSalesMode.GeneralAdmission,
      sectionId: section?.id ?? null,
      overrideCapacity: seated ? null : ticket.capacity,
    });
  }
  if (assigned) return taken();
  return {
    show,
    capacity,
    status: `Khớp ${assignments.length}/${originals.length} hạng`,
    assignments,
  };
}

export function copyPayload(source: CopySource, candidate: CopyCandidate) {
  if (candidate.reason) throw new CopyError(candidate.reason);
  const ids = new Map<string, string>();
  const snapshot: VenueMapDto = {
    venueId: source.map.venueId,
    mapImageUrl: source.map.mapImageUrl,
    mapImageRotation: source.map.mapImageRotation,
    sections: source.map.sections.map((section) => {
      const id = crypto.randomUUID();
      ids.set(section.id, id);
      return {
        ...section,
        id,
        points: section.points?.slice(),
        rows: section.rows.map((row) => ({
          ...row,
          id: crypto.randomUUID(),
          seats: row.seats?.map((seat) => ({ ...seat, id: crypto.randomUUID() })) ?? [],
        })),
      };
    }),
  };
  const ticketAssignments = candidate.assignments.map((ticket) => ({
    ...ticket,
    sectionId: ticket.sectionId ? ids.get(ticket.sectionId) : null,
  }));
  return { snapshot, ticketAssignments };
}

class CopyError extends Error {}

export function copyErrorText(error: unknown) {
  if (error instanceof CopyError) return error.message;
  if (error instanceof ApiError) {
    if (error.status === 409) return 'Dữ liệu đã thay đổi. Đóng và mở lại để kiểm tra.';
    if (error.status === 403) return 'Bạn không có quyền sao chép vào suất này.';
  }
  return 'Chưa xác nhận được sơ đồ. Kiểm tra lại suất diễn trước khi thử lại.';
}

// Configuration commits are atomic per show. The map-only endpoint has its
// own create-only precondition and does not configure or alter ticket sales.
export async function saveCopy(
  source: CopySource,
  candidate: CopyCandidate,
  signal: AbortSignal
): Promise<SaveShowConfigurationResult> {
  const { show } = candidate;
  const { showId, configRevision } = show;
  const { snapshot, ticketAssignments } = copyPayload(source, candidate);
  const withTickets = ticketAssignments.length > 0;
  const current = await catalogApi.getShowPreview(showId, signal);
  if (
    current.showId !== showId ||
    current.status !== 0 ||
    current.configRevision !== configRevision ||
    current.map ||
    current.mapVersionId ||
    current.showMapRevision
  ) {
    throw new CopyError('Suất nhận đã thay đổi. Giữ nguyên dữ liệu hiện tại.');
  }
  let result: SaveShowConfigurationResult | undefined;
  if (withTickets) {
    result = await catalogApi.saveShowConfiguration(
      showId,
      {
        expectedShowRevision: configRevision,
        idempotencyKey: crypto.randomUUID(),
        mapSnapshot: snapshot,
        ticketAssignments,
      },
      { signal }
    );
  } else {
    await apiFetch(`/api/catalog/shows/${encodeURIComponent(showId)}/map`, {
      method: 'PUT',
      headers: { ...requireOrganizationHeaders(), 'Content-Type': 'application/json' },
      body: JSON.stringify({ expectedRevision: 0, snapshot }),
      signal,
    });
  }
  const saved = await catalogApi.getShowPreview(showId, signal);
  const map = saved.map;
  if (
    !map ||
    saved.showId !== showId ||
    saved.configRevision !== configRevision + 1 ||
    map.venueId !== snapshot.venueId ||
    map.sections.length !== snapshot.sections.length ||
    !snapshot.sections.every((section) =>
      map.sections.some((item) => item.id === section.id && item.type === section.type)
    ) ||
    (result &&
      (result.showId !== showId ||
        result.configRevision !== saved.configRevision ||
        !saved.isReadyForSale ||
        !ticketAssignments.every((a) =>
          saved.tickets.some(
            (t) =>
              t.id === a.ticketTypeId &&
              t.salesMode === a.salesMode &&
              (t.seatMapSectionId ?? null) === a.sectionId &&
              t.capacity === show.ticketTypes.find((item) => item.id === t.id)?.capacity
          )
        )))
  ) {
    throw new CopyError('Chưa xác nhận được bản sao. Mở lại suất diễn để kiểm tra.');
  }
  if (result) {
    return {
      ...result,
      mapVersionId: saved.mapVersionId ?? result.mapVersionId,
      showMapRevision: saved.showMapRevision ?? result.showMapRevision,
    };
  }
  // PUT returns the map only. Report the unchanged ticket revisions and the
  // new server state to callers using the same shape as a configuration save.
  return {
    showId,
    configRevision: saved.configRevision,
    mapVersionId: saved.mapVersionId,
    showMapRevision: saved.showMapRevision,
    updatedAt: map.updatedAt ?? '',
    tickets: show.ticketTypes.map((t) => ({
      ticketTypeId: t.id,
      revision: t.revision ?? 0,
      capacity: t.capacity,
      allocatedSeatsCount: t.seatDefinitionIds?.length ?? 0,
      salesMode: t.salesMode ?? TicketSalesMode.Unconfigured,
      seatMapSectionId: t.seatMapSectionId ?? null,
    })),
  };
}
