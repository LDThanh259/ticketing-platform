import { isGaMode, isMappedMode } from '../shared/catalogApi';
import type { MapSectionDto } from '../shared/mapApi';
import type { BasicInfoData } from './StepBasicInfo';
import { ticketKind, type ShowData } from './schedule';
import type { BankInfoData, SettingsData } from './StepVenue';

export interface ReviewData {
  basic: BasicInfoData;
  shows: ShowData[];
  settings: SettingsData;
  bank: BankInfoData;
  /** Thiếu event.payout.update thì không nhắc bổ sung tài khoản: người này không sửa được. */
  canEditPayout?: boolean;
}
export function basicIssue(basic: BasicInfoData, venueId?: string) {
  if (basic.title.trim().length < 3)
    return { id: 'event-title', message: 'Nhập tên sự kiện có ít nhất 3 ký tự.' };
  if (basic.mode === 'Offline' && !venueId)
    return { id: 'saved-venue', message: 'Vui lòng chọn địa điểm đã lưu hoặc bấm “Tạo mới”.' };
  if (basic.mode === 'Offline' && !basic.venueName.trim())
    return { id: 'venue-name', message: 'Nhập tên địa điểm tổ chức.' };
  if (!basic.bannerPcMediaId)
    return { id: 'event-cover', message: 'Tải ảnh bìa ngang để lưu bản nháp.' };
}

export function summarizeShow(show: ShowData, sections: MapSectionDto[], offline: boolean) {
  const hasMap = show.hasShowMap ?? Boolean(show.mapVersionId);
  const tickets = show.ticketTypes.filter((t) => t.status !== 3);
  let configured = 0,
    ga = 0,
    seat = 0,
    total = 0;
  const allocated = new Set<string>();
  const used = new Map<string, number>();
  for (const t of tickets) {
    const kind = ticketKind(t, sections);
    if (kind === 'seat') seat += t.capacity;
    if (kind === 'ga' || kind === 'free-standing') ga += t.capacity;
    total += t.capacity;
    if (t.capacity <= 0) continue;
    if (!t.seatMapSectionId && isGaMode(t.salesMode)) {
      configured++;
      continue;
    }
    const section = sections.find((s) => s.id === t.seatMapSectionId);
    if (!offline || !hasMap || !section || (t.salesMode != null && !isMappedMode(t.salesMode)))
      continue;
    const seats = t.seatDefinitionIds ?? [];
    const count = (used.get(section.id) ?? 0) + t.capacity;
    used.set(section.id, count);
    if (section.type === 1) {
      const active = new Set(
        (section.rows ?? []).flatMap(
          (row) => row.seats?.filter((s) => s.isActive).map((s) => s.id) ?? []
        )
      );
      if (
        seats.length !== t.capacity ||
        new Set(seats).size !== seats.length ||
        seats.some((id) => allocated.has(id) || !active.has(id))
      )
        continue;
      seats.forEach((id) => allocated.add(id));
    } else if (section.gaCapacity && count > section.gaCapacity) continue;
    configured++;
  }
  const ready =
    (!offline || (hasMap && !show.hasMapDraft)) &&
    tickets.length > 0 &&
    configured === tickets.length;
  return { show, ready, hasMap, tickets, configured, ga, seat, total };
}
export function summarize(
  { basic, bank, settings, shows, canEditPayout = true }: ReviewData,
  mapSectionsByShow: Record<string, MapSectionDto[]>
) {
  const offline = basic.mode === 'Offline';
  const rows = shows
    .filter((s) => s.status !== 2 && s.status !== 3)
    .sort((a, b) => a.startAt.localeCompare(b.startAt))
    .map((show) => {
      const sections =
        mapSectionsByShow[show.backendId ?? show.id] ?? mapSectionsByShow[show.id] ?? [];
      return summarizeShow(show, sections, offline);
    });
  const missing = rows.filter((row) => !row.ready);
  const source = rows.find((row) => row.ready && row.hasMap && row.show.backendId);
  const copyTargets = missing.filter(
    (row) => !row.hasMap && !row.show.hasMapDraft && row.tickets.length
  );
  const totals = rows.reduce(
    (v, row) => ({
      configured: v.configured + row.configured,
      tiers: v.tiers + row.tickets.length,
      total: v.total + row.total,
      ga: v.ga + row.ga,
      seat: v.seat + row.seat,
    }),
    { configured: 0, tiers: 0, total: 0, ga: 0, seat: 0 }
  );
  const notes = [];
  if (!basic.category)
    notes.push({
      label: 'Thể loại',
      detail: 'Chưa chọn thể loại sự kiện',
      step: 0,
      field: 'event-category',
    });
  if (!basic.organizerName.trim())
    notes.push({
      label: 'Tên ban tổ chức',
      detail: 'Chưa có tên hiển thị',
      step: 0,
      field: 'organizer-name',
    });
  if (!settings.supportContactName.trim() || !settings.supportContactPhone.trim())
    notes.push({
      label: 'Liên hệ hỗ trợ',
      detail: 'Cần tên và số điện thoại',
      step: 2,
      field: settings.supportContactName.trim() ? 'support-phone' : 'support-name',
    });
  const fields = [
    ['bankName', 'bk-name'],
    ['bankBranch', 'bk-branch'],
    ['accountNumber', 'bk-acc'],
    ['accountHolder', 'bk-holder'],
  ] as const;
  const empty = fields.find(([key]) => !bank[key].trim());
  if (empty && canEditPayout)
    notes.push({
      label: 'Tài khoản nhận tiền',
      detail: 'Chưa đủ thông tin tài khoản',
      step: 2,
      field: empty[1],
    });
  return { rows, offline, missing, source, copyTargets, totals, notes };
}
