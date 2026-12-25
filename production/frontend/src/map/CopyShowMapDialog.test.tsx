import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import * as client from '../shared/apiClient.v2';
import {
  catalogApi,
  TicketSalesMode,
  type EventEditorDto,
  type ShowEditorDto,
  type ShowPreviewDto,
  type TicketTypeDto,
} from '../shared/catalogApi';
import { type VenueMapDto } from '../shared/mapApi';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { CopyShowMapDialog } from './CopyShowMapDialog';
import { rememberSeatType } from './plannedSeatType';
import { assessTarget, copyPayload, draftIds, saveCopy } from './showMapCopy';

const map: VenueMapDto = {
  venueId: 'venue',
  version: 7,
  mapImageRotation: 90,
  mapImageUrl: '/api/media/cover/download',
  sections: [
    {
      id: 'ga',
      name: 'Sân sau',
      type: 0,
      points: [0, 0, 100, 0, 100, 200],
      seatCount: 0,
      gaCapacity: 60,
      rows: [],
    },
    {
      id: 'seats',
      name: 'Hạng Bạc',
      type: 1,
      seatCount: 20,
      rows: [
        {
          id: 'row',
          rowLabel: 'A',
          displayOrder: 0,
          seatCount: 20,
          seats: Array.from({ length: 21 }, (_, i) => ({
            id: 'seat-' + i,
            seatNumber: String(i + 1),
            positionX: 10 * i,
            positionY: 20,
            isActive: i !== 20,
          })),
        },
      ],
    },
  ],
};

function show(day: string): ShowEditorDto {
  const ticket = (id: string, name: string, capacity: number): TicketTypeDto => ({
    id: day + id,
    showId: day,
    name,
    capacity,
    salesMode: TicketSalesMode.Unconfigured,
    price: 500000,
    minPerOrder: 1,
    maxPerOrder: 4,
    saleStartAt: '2027-01-01T00:00:00Z',
    saleEndAt: '2027-03-19T00:00:00Z',
    status: 0,
  });
  return {
    showId: day,
    startAt: `2027-03-${day}T12:30:00Z`,
    endAt: `2027-03-${day}T14:30:00Z`,
    configRevision: 3,
    status: 0,
    ticketTypes: [ticket('standing', 'Sân sau', 60), ticket('chair', 'Hạng Bạc', 20)],
  };
}
const original = show('20');
original.showMap = map;
original.showMapRevision = 1;
original.ticketTypes = original.ticketTypes.map((t, i) => ({
  ...t,
  seatMapSectionId: map.sections[i].id,
  salesMode: TicketSalesMode.Mapped,
}));
const source = { show: original, map };
const target = show('27');
const other = show('31');
const event: EventEditorDto = {
  eventId: 'event',
  eventTitle: 'Đêm bên sông',
  eventStatus: 'Draft',
  venueId: map.venueId,
  shows: [original, target, other],
};
function preview(s: ShowEditorDto): ShowPreviewDto {
  return {
    ...s,
    tickets: s.ticketTypes.map((t) => ({ ...t, currency: 'VND', salesMode: t.salesMode ?? 0 })),
    validationIssues: [],
    isReadyForSale: false,
  };
}

function setup(shows = event.shows) {
  const previews = new Map(shows.map((s) => [s.showId, preview(s)]));
  vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue({ ...event, shows });
  vi.spyOn(catalogApi, 'getShowPreview').mockImplementation(async (id) => previews.get(id)!);
  const save = vi
    .spyOn(catalogApi, 'saveShowConfiguration')
    .mockImplementation(async (id, request) => {
      const prev = previews.get(id)!;
      const saved = {
        ...prev,
        configRevision: 4,
        map: request.mapSnapshot,
        mapVersionId: 'v' + id,
        isReadyForSale: true,
        tickets: prev.tickets.map((t) => {
          const a = request.ticketAssignments.find((it) => it.ticketTypeId === t.id)!;
          return { ...t, salesMode: a.salesMode, seatMapSectionId: a.sectionId };
        }),
      };
      previews.set(id, saved);
      return {
        ...saved,
        updatedAt: '2027-01-01T00:00:00Z',
        tickets: saved.tickets.map((t) => ({
          ...t,
          ticketTypeId: t.id,
          revision: 2,
          allocatedSeatsCount: t.seatMapSectionId ? 20 : 0,
        })),
      };
    });
  const onSaved = vi.fn(),
    onClose = vi.fn();
  render(
    <CopyShowMapDialog eventId="event" sourceShowId="20" onClose={onClose} onSaved={onSaved} />
  );
  return { save, onSaved, onClose, previews };
}
afterEach(() => vi.restoreAllMocks());

describe('Sao chép sơ đồ nhiều suất', () => {
  it('ghép theo tên đã chuẩn hóa, giữ ghế tắt, không dùng lại mã giữa các suất', () => {
    const reversed = show('27');
    reversed.ticketTypes.reverse();
    reversed.ticketTypes[0].name = ' hạng  BẠC ';
    const candidate = assessTarget(source, reversed, true);
    const first = copyPayload(source, candidate);
    const next = copyPayload(source, assessTarget(source, other, true));
    expect(first.snapshot.version).toBeUndefined();
    expect(first.ticketAssignments).toEqual([
      {
        ticketTypeId: '27standing',
        salesMode: 2,
        sectionId: first.snapshot.sections[0].id,
        overrideCapacity: 60,
      },
      {
        ticketTypeId: '27chair',
        salesMode: 2,
        sectionId: first.snapshot.sections[1].id,
        overrideCapacity: null,
      },
    ]);
    expect(first.snapshot.sections[1].rows[0].seats?.[20]).toMatchObject({
      isActive: false,
      positionX: 200,
      positionY: 20,
    });
    const ids = [map, first.snapshot, next.snapshot].flatMap((m) =>
      m.sections.flatMap((s) => [
        s.id,
        ...s.rows.flatMap((r) => [r.id, ...r.seats!.map((seat) => seat.id)]),
      ])
    );
    expect(new Set(ids).size).toBe(ids.length);
    expect(original.ticketTypes[1].seatMapSectionId).toBe('seats');
  });
  it('loại suất đã có bản đồ, hạng trùng tên, sai loại, bản nháp mới hoặc sai trạng thái', () => {
    expect(assessTarget(source, { ...target, showMapRevision: 1 }, false).reason).toBeTruthy();
    expect(assessTarget(source, { ...target, showMap: map }, true).reason).toBeTruthy();
    expect(assessTarget(source, { ...target, status: 3 }, true).reason).toBeTruthy();
    expect(assessTarget(source, target, true, true).reason).toBeTruthy();
    const duplicate = show('27');
    duplicate.ticketTypes[1].name = 'Sân sau';
    expect(assessTarget(source, duplicate, true).status).toBe('Trùng tên hạng');
    const ga = show('27');
    ga.ticketTypes[1].salesMode = 1;
    expect(assessTarget(source, ga, true).status).toBe('Khác loại chỗ');
    const draftJson = JSON.stringify({
      shows: { 27: { showConfigRevision: 3 }, 31: { showConfigRevision: 2 } },
    });
    expect([
      ...draftIds({
        ...event,
        serverDraft: { draftJson, revision: 1, schemaVersion: 1, updatedAt: '', updatedBy: '' },
      }),
    ]).toEqual(['27']);
  });
  it('chỉ sao chép bố cục khi hạng cùng tên và số lượng nhưng khác loại chỗ dự kiến', () => {
    const mismatched = show('28');
    rememberSeatType(mismatched.ticketTypes[1], 'ga');
    expect(assessTarget(source, mismatched, true).status).toBe('Khác loại chỗ');
    expect(assessTarget(source, mismatched, false).reason).toBeUndefined();
    rememberSeatType(mismatched.ticketTypes[1]);
  });
  it('26G lưu hai suất và đọc lại từng sơ đồ trước khi báo thành công', async () => {
    const { save, onSaved, onClose } = setup();
    fireEvent.click(await screen.findByRole('button', { name: 'Sao chép vào 2 suất' }));
    await waitFor(() => expect(onClose).toHaveBeenCalledOnce());
    expect(save.mock.calls.map((c) => c[0])).toEqual(['27', '31']);
    expect(save.mock.calls[0][1].idempotencyKey).not.toEqual(save.mock.calls[1][1].idempotencyKey);
    expect(catalogApi.getShowPreview).toHaveBeenCalledTimes(4);
    expect(onSaved).toHaveBeenCalledWith([
      expect.objectContaining({ showId: '27' }),
      expect.objectContaining({ showId: '31' }),
    ]);
  });
  it('dừng trước khi ghi nếu suất gốc thay đổi trong lúc chọn suất nhận', async () => {
    const { save, onSaved } = setup();
    const button = await screen.findByRole('button', { name: 'Sao chép vào 2 suất' });
    vi.mocked(catalogApi.getEventEditor).mockResolvedValueOnce({
      ...event,
      shows: [{ ...original, configRevision: 4 }, target, other],
    });
    fireEvent.click(button);
    expect(await screen.findByRole('alert')).toHaveTextContent('Suất gốc đã thay đổi');
    expect(save).not.toHaveBeenCalled();
    expect(onSaved).not.toHaveBeenCalled();
  });
  it('26U thông báo lệch ghế, chỉ chọn và lưu suất tương thích', async () => {
    const mismatch = show('31');
    mismatch.mapVersionId = 'old';
    mismatch.ticketTypes[1].capacity = 18;
    const { save, onSaved } = setup([original, target, mismatch]);
    expect(await screen.findByText('Lệch 2 ghế')).toBeVisible();
    expect(screen.getByRole('checkbox', { name: /31\/03/ })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Chỉ sao chép vào 27/03' }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());
    expect(save.mock.calls.map((c) => c[0])).toEqual(['27']);
  });
  it('bỏ qua suất vừa được lưu nơi khác, giữ kết quả của suất còn lại', async () => {
    const { save, onSaved, previews } = setup();
    previews.get('27')!.map = map;
    fireEvent.click(await screen.findByRole('button', { name: 'Sao chép vào 2 suất' }));
    expect(await screen.findByText(/Đã xác nhận 1\/2 suất/)).toBeVisible();
    expect(save.mock.calls.map((c) => c[0])).toEqual(['31']);
    fireEvent.click(screen.getByRole('button', { name: 'Quay lại' }));
    expect(onSaved).toHaveBeenCalledWith([expect.objectContaining({ showId: '31' })]);
  });
  it('không báo thành công nếu đọc lại thiếu bản đồ', async () => {
    const { save, onSaved } = setup([original, target]);
    save.mockResolvedValueOnce({
      showId: '27',
      configRevision: 4,
      mapVersionId: 'wrong',
      updatedAt: '',
      tickets: [],
    });
    fireEvent.click(await screen.findByRole('button', { name: 'Chỉ sao chép vào 27/03' }));
    expect(await screen.findByText(/Chưa xác nhận được bản sao/)).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Quay lại' }));
    expect(onSaved).not.toHaveBeenCalled();
  });
  it('chỉ sao chép bố cục bằng PUT tạo mới, không đổi cấu hình vé', async () => {
    setCurrentOrganizationId('org');
    const prior = preview(target);
    const read = vi.spyOn(catalogApi, 'getShowPreview').mockResolvedValueOnce(prior);
    const write = vi.spyOn(client, 'apiFetch').mockImplementation(async (_url, options) => {
      const { expectedRevision, snapshot } = JSON.parse(String(options?.body));
      expect(expectedRevision).toBe(0);
      read.mockResolvedValueOnce({
        ...prior,
        configRevision: 4,
        map: snapshot,
        mapVersionId: 'v27',
      });
    });
    const result = await saveCopy(
      source,
      assessTarget(source, target, false),
      new AbortController().signal
    );
    expect(write).toHaveBeenCalledWith(
      '/api/catalog/shows/27/map',
      expect.objectContaining({ method: 'PUT' })
    );
    expect(result.mapVersionId).toBe('v27');
    expect(result.tickets[0].salesMode).toBe(0);
  });
});
