import { createElement, forwardRef, type ReactNode } from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Link, MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { catalogApi, type CatalogEventDto } from '../shared/catalogApi';
import * as catalog from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { ApiError } from '../shared/apiTypes';
import { buildExportPayload, sectionToEditorZone, type EditorZone } from './mapModel';
import MapEditorPage, {
  MAP_DRAFT_MAX_BYTES,
  mapDraftStorageKey,
  mapDraftStorageScope,
  pendingRelinkStorageKey,
  persistMapDraft,
} from './MapEditorPage';

const toast = vi.hoisted(() => ({
  success: vi.fn(),
  error: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('../components/ui/Toast', () => ({ useToast: () => toast }));
vi.mock('../organizer/OrganizerLayout', () => ({
  default: ({ children, title, headerActions }: { children: ReactNode; title: ReactNode; headerActions?: ReactNode }) => (
    <div><header>{title}{headerActions}</header><main>{children}</main></div>
  ),
}));
vi.mock('../map/VenueSeatingMapView', () => ({
  default: ({
    onSelectSection,
    onSeatAssignmentChange,
    seatAssignment,
  }: {
    onSelectSection?: (sectionId: string | null) => void;
    onSeatAssignmentChange?: (seatIds: string[]) => void;
    seatAssignment?: { sectionId: string; selectedSeatIds: string[] };
  }) => (
    <div data-testid="map-viewer">
      <div data-testid="assigned-seats">{(seatAssignment?.selectedSeatIds ?? []).join(',')}</div>
      <button type="button" onClick={() => onSelectSection?.('section-seated')}>Select seated section</button>
      <button type="button" onClick={() => onSelectSection?.('section-a')}>Select section A</button>
      <button type="button" onClick={() => onSeatAssignmentChange?.(['seat-1'])}>Assign seat-1</button>
      <button type="button" onClick={() => onSeatAssignmentChange?.([...(seatAssignment?.selectedSeatIds ?? []), 'seat-a1'])}>Add seat-a1</button>
    </div>
  ),
}));
vi.mock('react-konva', () => {
  const passthrough = (tag: string) => {
    const Component = forwardRef<HTMLDivElement, { children?: ReactNode }>(
      ({ children }, ref) => createElement(tag, { 'data-konva': tag, ref }, children),
    );
    Component.displayName = `Konva${tag}`;
    return Component;
  };
  return {
    Stage: passthrough('div'),
    Layer: passthrough('div'),
    Line: passthrough('div'),
    Rect: passthrough('div'),
    Circle: passthrough('span'),
    Image: passthrough('img'),
    Text: passthrough('span'),
  };
});

const event = {
  id: 'event-1',
  title: 'Concert',
  mode: 0,
  status: 0,
  venueId: 'venue-1',
  organizerId: 'organizer-1',
  startAt: '2026-10-01T10:00:00Z',
  endAt: '2026-10-01T12:00:00Z',
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  shows: [{
    id: 'show-1',
    eventId: 'event-1',
    status: 0,
    startAt: '2026-10-01T10:00:00Z',
    endAt: '2026-10-01T12:00:00Z',
    ticketTypes: [{
      id: 'ticket-1', showId: 'show-1', name: 'Standard', price: 100, capacity: 1,
      minPerOrder: 1, maxPerOrder: 4, status: 0, revision: 1,
      saleStartAt: '2026-01-01T00:00:00Z', saleEndAt: '2026-10-01T00:00:00Z',
    }],
  }],
} as CatalogEventDto;

const map: VenueMapDto = {
  venueId: 'venue-1',
  sections: [{
    id: undefined as unknown as string, name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10],
    color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
  }],
};

/** EventEditorDto mà GET /events/{id}/editor trả về (status dạng chuỗi). */
function editorDto(eventStatus: string) {
  return {
    eventId: 'event-1',
    eventTitle: 'Concert',
    eventStatus,
    venueId: 'venue-1',
    venueName: 'Hall',
    venueTemplateMap: map,
    shows: [],
    serverDraft: null,
  };
}

const draftScope = mapDraftStorageScope('organizer-1');
const draftKey = mapDraftStorageKey('event-1', draftScope)!;
const pendingKey = pendingRelinkStorageKey('event-1', draftScope)!;

function storedDraft(overrides: Record<string, unknown> = {}) {
  return JSON.stringify({
    eventId: 'event-1',
    scope: draftScope,
    schemaVersion: 2,
    savedAt: Date.now(),
    venueId: 'venue-1',
    mapImageRotation: 0,
    mapDirty: true,
    pendingRelinks: [],
    zones: [{
      id: 'section-server', clientId: 'draft-zone', name: 'Draft geometry', type: 0,
      points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
    }],
    ...overrides,
  });
}

function renderEditor() {
  return render(
    <MemoryRouter initialEntries={['/my-events/event-1/map']}>
      <Routes><Route path="/my-events/:eventId/map" element={<MapEditorPage />} /></Routes>
    </MemoryRouter>,
  );
}

function renderVenueEditor(venueId = 'venue-1') {
  return render(
    <MemoryRouter initialEntries={[`/my-events/venues/${venueId}/map`]}>
      <Routes>
        <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        <Route path="/my-events/venues" element={<div>Danh sách địa điểm</div>} />
      </Routes>
    </MemoryRouter>,
  );
}

async function changeTemplateColor(zoneName = 'Premium') {
  fireEvent.click(await screen.findByRole('button', { name: 'Thu nhỏ về khu vực ' + zoneName }));
  fireEvent.click(screen.getByText('Màu khu vực'));
  fireEvent.change(screen.getByLabelText('Màu tùy chỉnh'), { target: { value: '#ef4444' } });
}

describe('MapEditorPage relink state', () => {
  beforeEach(() => {
    sessionStorage.clear();
    localStorage.clear();
    vi.stubGlobal('ResizeObserver', class {
      observe() {}
      disconnect() {}
    });
    vi.spyOn(catalogApi, 'getMyEvent').mockResolvedValue(event);
    vi.spyOn(catalogApi, 'getMyEventsPaged').mockResolvedValue({
      items: [], totalCount: 0, pageNumber: 1, pageSize: 100, totalPages: 0, hasNext: false, hasPrevious: false,
    });
    vi.spyOn(catalogApi, 'getVenue').mockResolvedValue({ id: 'venue-1', name: 'Hall' } as never);
    vi.spyOn(mapApi, 'getVenueMap').mockResolvedValue(map);
    vi.spyOn(mapApi, 'createMapVersion').mockResolvedValue({
      versionId: 'map-version-1', venueId: 'venue-1', versionNumber: 1, schemaVersion: 1, createdAt: '2026-01-01T00:00:00Z',
    });
    vi.spyOn(catalogApi, 'assignMapVersion').mockImplementation(async (showId: string) => ({
      ...event.shows!.find((show) => show.id === showId)!, mapVersionId: 'map-version-1',
    }));
    vi.spyOn(mapApi, 'saveVenueMap').mockResolvedValue({
      venueId: 'venue-1',
      sections: [{ ...map.sections[0]!, id: 'section-server' }],
    });
    vi.spyOn(catalogApi, 'updateTicketType').mockRejectedValue(new Error('section/show conflict'));
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('does not download an invalid export', async () => {
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({ ...map, sections: [] });
    renderEditor();
    fireEvent.click(await screen.findByRole('button', { name: 'Xuất JSON' }));
    expect(toast.error).toHaveBeenCalledWith(expect.stringContaining('Không thể xuất'));
  });

  it('locks a published event with a server reason', async () => {
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue({ ...event, status: 2 });
    renderEditor();
    expect(await screen.findByText(/trạng thái chỉ xem/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu sơ đồ' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Nhập JSON' })).toBeDisabled();
  });

  // Editor endpoint là đường tải chính; nó không đi qua getMyEvent nên phải tự khoá.
  it('locks a published event loaded through the editor endpoint', async () => {
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(editorDto('Published') as never);
    renderEditor();
    expect(await screen.findByText(/trạng thái chỉ xem/)).toBeInTheDocument();
    // Mã trạng thái thô là chữ debug, không hiện cho người dùng.
    expect(screen.queryByText(/Trạng thái event/)).toBeNull();
    expect(screen.getByRole('button', { name: 'Lưu cấu hình suất' })).toBeDisabled();
  });

  it('keeps a pending-review event editable through the editor endpoint', async () => {
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(editorDto('PendingReview') as never);
    renderEditor();
    await screen.findByText(/Sơ đồ sự kiện/);
    expect(screen.queryByText(/trạng thái chỉ xem/)).not.toBeInTheDocument();
  });

  it('keeps dirty and retries a relink after the map save succeeds', async () => {
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    const select = await screen.findByRole('combobox');
    fireEvent.change(select, { target: { value: 'ticket-1' } });
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalled());
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1));
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();
    expect(toast.info).toHaveBeenCalledWith(expect.stringContaining('cần thử lại liên kết hạng vé'));
    await waitFor(() => {
      const draft = JSON.parse(sessionStorage.getItem(draftKey)!);
      expect(draft.versionResourceId).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(2));
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();
  });

  it('does not restore a draft across account scope', async () => {
    sessionStorage.setItem(draftKey, storedDraft());
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue({ ...event, organizerId: 'organizer-2' });

    renderEditor();

    expect(await screen.findByText('Premium')).toBeInTheDocument();
    expect(screen.queryByText('Draft geometry')).not.toBeInTheDocument();
  });

  it('does not restore a draft across organization scope', async () => {
    sessionStorage.setItem(draftKey, storedDraft());
    localStorage.setItem('ticketing.currentOrganizationId', 'org-2');

    renderEditor();

    expect(await screen.findByText('Premium')).toBeInTheDocument();
    expect(screen.queryByText('Draft geometry')).not.toBeInTheDocument();
  });

  it('discards expired and incompatible draft envelopes', async () => {
    sessionStorage.setItem(draftKey, storedDraft({ savedAt: Date.now() - 25 * 60 * 60 * 1000 }));
    sessionStorage.setItem(mapDraftStorageKey('event-2', draftScope)!, storedDraft({ schemaVersion: 1 }));

    renderEditor();

    expect(await screen.findByText('Premium')).toBeInTheDocument();
    expect(sessionStorage.getItem(draftKey)).toBeNull();
    expect(sessionStorage.getItem(mapDraftStorageKey('event-2', draftScope)!)).toBeNull();
  });

  it.each([
    ['object', { revision: 3 }],
    ['null', null],
    ['unbounded string', 'e'.repeat(513)],
    ['header control characters', 'etag\r\nX-Injected: yes'],
    ['negative number', -1],
    ['fractional number', 1.5],
    ['non-numeric string', 'abc'],
    ['blank digit string', ' 3 '],
  ])('rejects malformed expectedVersion (%s)', async (_label, expectedVersion) => {
    sessionStorage.setItem(draftKey, storedDraft({ expectedVersion }));

    renderEditor();

    expect(await screen.findByText('Premium')).toBeInTheDocument();
    expect(sessionStorage.getItem(draftKey)).toBeNull();
  });

  it.each([
    ['number', 3],
    ['digit string', '3'],
  ])('keeps a draft with a canonical %s expectedVersion', async (_label, expectedVersion) => {
    sessionStorage.setItem(draftKey, storedDraft({ expectedVersion }));

    renderEditor();

    expect(await screen.findByText('Draft geometry')).toBeInTheDocument();
    await waitFor(() => expect(sessionStorage.getItem(draftKey)).toBeTruthy());
  });

  it('keeps Map Editor storage entries bounded without dropping the active draft', async () => {
    const now = Date.now();
    sessionStorage.setItem(draftKey, storedDraft({ savedAt: now - 1_000 }));
    for (let index = 2; index <= 26; index += 1) {
      sessionStorage.setItem(mapDraftStorageKey(`event-${index}`, draftScope)!, JSON.stringify({
        scope: draftScope,
        schemaVersion: 2,
        savedAt: now + index,
      }));
    }

    renderEditor();

    await waitFor(() => expect(sessionStorage.getItem(draftKey)).toBeTruthy());
    expect(await screen.findByText('Draft geometry')).toBeInTheDocument();
    await waitFor(() => expect(sessionStorage.length).toBeLessThanOrEqual(20));
    expect(sessionStorage.getItem(draftKey)).toBeTruthy();
  });

  it('keeps committed server IDs in the retry draft when version sync fails', async () => {
    vi.mocked(mapApi.createMapVersion).mockRejectedValueOnce(new Error('temporary version sync failure'));
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    await waitFor(() => {
      const raw = sessionStorage.getItem(draftKey);
      expect(raw).toBeTruthy();
      const draft = JSON.parse(raw!);
      expect(draft.zones[0]?.id).toBe('section-server');
      expect(draft.versionResourceId).toBeTruthy();
      expect(draft.versionSyncStage).toBe('first');
    });
    const resourceId = JSON.parse(sessionStorage.getItem(draftKey)!).versionResourceId;

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(2));
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[1]?.[1]).toBe(resourceId);
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
  });

  it('rotates the version resource after a partial assignment and a later map edit', async () => {
    let snapshotNumber = 0;
    vi.mocked(mapApi.createMapVersion).mockImplementation(async (_venueId, resourceId) => ({
      versionId: resourceId,
      venueId: 'venue-1',
      versionNumber: ++snapshotNumber,
      schemaVersion: 1,
      createdAt: '2026-09-20T00:00:00Z',
    }));
    vi.mocked(catalogApi.assignMapVersion).mockImplementation(async (showId, mapVersionId) => ({
      ...event.shows![0]!,
      id: showId,
      eventId: event.id,
      mapVersionId,
    } as never));
    vi.mocked(catalogApi.assignMapVersion)
      .mockRejectedValueOnce(new Error('temporary assignment failure'))
      .mockRejectedValueOnce(new Error('temporary assignment retry failure'));
    vi.mocked(mapApi.saveVenueMap).mockImplementation(async (_venueId, payload) => ({
      venueId: 'venue-1',
      version: 1,
      sections: payload.sections.map((section) => ({
        ...section,
        id: section.id ?? 'section-server',
        name: section.name,
        seatCount: section.gaCapacity ?? 0,
        rows: [],
      })) as never,
    }));
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByLabelText('Tên'), { target: { value: 'Premium updated' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(catalogApi.assignMapVersion).toHaveBeenCalledTimes(1));
    expect(toast.error).toHaveBeenCalledWith(expect.stringContaining('temporary assignment failure'));
    const firstResourceId = vi.mocked(mapApi.createMapVersion).mock.calls[0]?.[1];

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(2));
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[1]?.[1]).toBe(firstResourceId);
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
    expect(toast.error).toHaveBeenCalledWith(expect.stringContaining('temporary assignment retry failure'));

    fireEvent.click(await screen.findByText('Premium updated'));
    fireEvent.change(await screen.findByLabelText('Tên'), { target: { value: 'Premium edited again' } });
    await waitFor(() => {
      const draft = JSON.parse(sessionStorage.getItem(draftKey)!);
      expect(draft.versionResourceId).toBeTruthy();
      expect(draft.versionResourceId).not.toBe(firstResourceId);
      expect(draft.versionSyncStage).toBe('first-put');
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(3));
    expect(catalogApi.assignMapVersion).toHaveBeenCalledTimes(3);
    expect(toast.error).not.toHaveBeenCalledWith(expect.stringContaining('nhiều map version'));
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[2]?.[1]).not.toBe(firstResourceId);
  });

  it('stops repeated saves after a 4004 revision conflict', async () => {
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1',
      mapImageRotation: 0, expectedVersion: 3, mapDirty: true, pendingRelinks: [],
      zones: [{
        id: 'section-server', clientId: 'draft-zone', name: 'Premium', type: 0,
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    }));
    vi.mocked(mapApi.saveVenueMap).mockRejectedValue(new ApiError(
      409, 'Revision conflict', { status: 409, code: 4004, message: 'Revision conflict' },
    ));

    renderEditor();
    const save = await screen.findByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(save);
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    expect(await screen.findByText(/không thể gửi lại với revision cũ/)).toBeInTheDocument();
    expect(save).toBeDisabled();

    fireEvent.click(save);
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
    const reload = screen.getByRole('button', { name: 'Tải bản mới & bỏ nháp' });
    fireEvent.click(reload);
    expect(sessionStorage.getItem(draftKey)).toBeNull();
  });

  it('rejects mixed show versions instead of collapsing them', async () => {
    const mixed = {
      ...event,
      shows: [
        { ...event.shows![0]!, mapVersionId: 'map-version-old' },
        { ...event.shows![0]!, id: 'show-2', eventId: 'event-1', mapVersionId: 'map-version-new' },
      ],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(mixed);
    renderEditor();
    expect(await screen.findByText(/nhiều map version/)).toBeInTheDocument();
    expect(mapApi.getVenueMap).not.toHaveBeenCalled();
  });

  it('skips cancelled shows when syncing a map version', async () => {
    const closedShow = {
      ...event.shows![0]!,
      id: 'show-closed',
      status: 3 as const,
      mapVersionId: undefined,
      ticketTypes: [],
    };
    const openShow = {
      ...event.shows![0]!,
      id: 'show-open',
      eventId: 'event-1',
    };
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue({
      ...event,
      shows: [closedShow, openShow],
    } as CatalogEventDto);
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...openShow.ticketTypes[0]!,
      showId: openShow.id,
      seatMapSectionId: 'section-server',
    } as never);

    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(catalogApi.assignMapVersion).toHaveBeenCalledWith('show-open', 'map-version-1', expect.any(AbortSignal)));
    expect(catalogApi.assignMapVersion).not.toHaveBeenCalledWith('show-closed', expect.anything(), expect.anything());
  });

  it('defers mixed-version capacity validation to Catalog for a resumable draft', async () => {
    const mixed = {
      ...event,
      shows: [
        { ...event.shows![0]!, mapVersionId: 'map-version-old' },
        {
          ...event.shows![0]!,
          id: 'show-2',
          eventId: 'event-1',
          mapVersionId: 'map-version-new',
          ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-2', showId: 'show-2', capacity: 11 }],
        },
      ],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(mixed);
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0,
      expectedVersion: 3, mapVersionId: 'map-version-target', versionResourceId: 'resume-resource',
      eventShows: [
        { id: 'show-1', mapVersionId: 'map-version-old' },
        { id: 'show-2', mapVersionId: 'map-version-new' },
      ],
      mapDirty: true, pendingRelinks: [],
      zones: [{
        id: 'section-server', clientId: 'draft-zone', name: 'Premium', type: 0,
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    }));

    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    expect(screen.getByText(/kiểm tra sức chứa sẽ do Catalog thực hiện/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    expect(mapApi.createMapVersion).toHaveBeenCalledWith('venue-1', 'resume-resource', 3, expect.any(AbortSignal));
    expect(toast.info).toHaveBeenCalledWith(expect.stringContaining('kiểm tra sức chứa'));
    expect(toast.error).not.toHaveBeenCalledWith(expect.stringContaining('vượt sức chứa'));
  });

  it('uses the assigned snapshot revision as the live-map concurrency token', async () => {
    const assignedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, mapVersionId: 'snapshot-1' }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(assignedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({ ...map, version: 4 });
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue({ ...map, version: 3 });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0, mapDirty: true,
      pendingRelinks: [], zones: [{ ...map.sections[0]!, id: 'section-server', clientId: 'draft-zone' }],
    }));

    renderEditor();
    await screen.findByText('Premium');
    await screen.findByText('Chưa lưu');
    expect(screen.getByText(/Bản snapshot đã cũ hơn bản sơ đồ hiện tại/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalled());
    expect(vi.mocked(mapApi.saveVenueMap).mock.calls[0]![2]?.expectedVersion).toBe(3);
  });

  it('fails closed when an assigned snapshot has no revision', async () => {
    const assignedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, mapVersionId: 'map-version-old' }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(assignedEvent);
    // A snapshot without a version cannot prove staleness; the live token must
    // not be substituted for it.
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue({ ...map, version: undefined } as never);

    renderEditor();

    expect(await screen.findByText(/không có revision nên không thể kiểm tra xung đột/)).toBeInTheDocument();
    expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
  });

  it('reuses a persisted version resource ID when resuming a partial assignment', async () => {
    const targetVersion = 'map-version-target';
    const resumableEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, mapVersionId: undefined }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(resumableEvent);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue({
      ...map,
      sections: [{ ...map.sections[0]!, id: 'section-server' }],
    });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0,
      expectedVersion: 7, mapVersionId: targetVersion, versionResourceId: 'resume-resource',
      eventShows: [{ id: 'show-1', mapVersionId: targetVersion }], mapDirty: true, pendingRelinks: [],
      zones: [{
        id: 'section-server', clientId: 'draft-zone', name: 'Premium', type: 0,
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    }));
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'section-server',
    } as never);

    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledWith('venue-1', 'resume-resource', 7, expect.any(AbortSignal)));
  });

  it('keeps a pending relink across an SPA remount', async () => {
    const view = renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();
    view.unmount();
    expect(sessionStorage.getItem(pendingKey)).toBeTruthy();

    renderEditor();
    expect(await screen.findByText('Chưa lưu')).toBeInTheDocument();
  });

  it('restores the complete unsaved map draft across an SPA remount', async () => {
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageUrl: '/api/media/draft/download', mapImageRotation: 90,
      expectedVersion: 7, mapDirty: true, pendingRelinks: [],
      zones: [{
        id: 'section-server', clientId: 'draft-zone', name: 'Draft geometry', type: 0,
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 12, rows: [],
      }],
    }));
    renderEditor();
    expect(await screen.findByText('Draft geometry')).toBeInTheDocument();
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();
  });

  it('retains a linked section until the move is relinked, then removes it', async () => {
    const linkedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'old-section' }] }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(linkedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      ...map,
      expectedVersion: 9,
      sections: [{ ...map.sections[0]!, id: 'old-section', name: 'Old section' }],
    });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0, expectedVersion: 2,
      mapDirty: true, pendingRelinks: [],
      zones: [
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
    }));
    vi.mocked(mapApi.saveVenueMap).mockImplementation(async (_venue, payload) => ({
      venueId: 'venue-1',
      version: payload.sections.length,
      sections: payload.sections.map((section) => ({
        id: section.id ?? (section.name === 'New section' ? 'new-server' : 'server-section'),
        name: section.name, type: section.type, points: section.points ?? [], color: section.color,
        gaCapacity: section.gaCapacity, seatCount: section.gaCapacity ?? 0, rows: [],
      })),
    }));
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...linkedEvent.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'new-server',
    } as never);

    renderEditor();
    fireEvent.click(await screen.findByText('New section'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByText('Old section'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(2));
    expect(vi.mocked(mapApi.saveVenueMap).mock.calls[0]![2]?.expectedVersion).toBe(2);
    const firstPayload = vi.mocked(mapApi.saveVenueMap).mock.calls[0]![1];
    const secondPayload = vi.mocked(mapApi.saveVenueMap).mock.calls[1]![1];
    expect(firstPayload.sections.map((section) => section.id)).toContain('old-section');
    expect(secondPayload.sections).toHaveLength(1);
    expect(secondPayload.sections[0]?.name).toBe('New section');
    expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1);
    expect(mapApi.createMapVersion).toHaveBeenCalledTimes(2);
    expect(mapApi.createMapVersion).toHaveBeenNthCalledWith(1, 'venue-1', expect.any(String), 2, expect.any(AbortSignal));
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[0]?.[1])
      .not.toBe(vi.mocked(mapApi.createMapVersion).mock.calls[1]?.[1]);
  });

  it('replays a failed first-phase relink before the second PUT', async () => {
    const linkedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'old-section' }] }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(linkedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      ...map,
      expectedVersion: 9,
      sections: [{ ...map.sections[0]!, id: 'old-section', name: 'Old section' }],
    });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0, expectedVersion: 2,
      mapDirty: true, pendingRelinks: [],
      zones: [
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
    }));
    vi.mocked(mapApi.saveVenueMap).mockImplementation(async (_venue, payload) => ({
      venueId: 'venue-1',
      version: payload.sections.length === 2 ? 3 : 4,
      sections: payload.sections.map((section) => ({
        id: section.id ?? 'new-server', name: section.name, type: section.type, points: section.points ?? [],
        color: section.color, gaCapacity: section.gaCapacity, seatCount: section.gaCapacity ?? 0, rows: [],
      })),
    }));
    vi.mocked(catalogApi.updateTicketType)
      .mockRejectedValueOnce(new Error('temporary relink failure'))
      .mockResolvedValueOnce({
        ...linkedEvent.shows![0]!.ticketTypes![0]!,
        seatMapSectionId: 'new-server',
      } as never);
    vi.mocked(mapApi.createMapVersion).mockImplementation(async (_venue, resourceId) => ({
      versionId: resourceId,
      venueId: 'venue-1', versionNumber: 1, schemaVersion: 1, createdAt: '2026-01-01T00:00:00Z',
    }));
    vi.mocked(catalogApi.assignMapVersion).mockImplementation(async (showId, mapVersionId) => ({
      ...linkedEvent.shows![0]!, id: showId, mapVersionId,
    }));

    renderEditor();
    fireEvent.click(await screen.findByText('New section'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByText('Old section'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1));
    const firstResourceId = vi.mocked(mapApi.createMapVersion).mock.calls[0]?.[1];
    expect(firstResourceId).toBeTruthy();
    await waitFor(() => {
      const draft = JSON.parse(sessionStorage.getItem(draftKey)!);
      expect(draft.versionSyncStage).toBe('second-put');
      expect(draft.versionResourceId).toBe(firstResourceId);
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(2));
    expect(mapApi.createMapVersion).toHaveBeenCalledTimes(3);
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[1]?.[1]).toBe(firstResourceId);
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[2]?.[1]).not.toBe(firstResourceId);
    expect(vi.mocked(mapApi.saveVenueMap).mock.calls[0]![1].sections.map((section) => section.id)).toContain('old-section');
    expect(vi.mocked(mapApi.saveVenueMap).mock.calls[1]![1].sections).toHaveLength(1);
    await waitFor(() => expect(sessionStorage.getItem(draftKey)).toBeNull());
  });

  it('restores the first committed snapshot when the second two-phase PUT returns an invalid response', async () => {
    const linkedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'old-section' }] }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(linkedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      ...map,
      expectedVersion: 9,
      sections: [{ ...map.sections[0]!, id: 'old-section', name: 'Old section' }],
    });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0, expectedVersion: 2,
      mapDirty: true, pendingRelinks: [],
      zones: [
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
    }));
    vi.mocked(mapApi.saveVenueMap)
      .mockResolvedValueOnce({
        venueId: 'venue-1', version: 3,
        sections: [
          { id: 'old-section', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 10, rows: [] },
          { id: 'new-server', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 10, rows: [] },
        ],
      })
      .mockResolvedValueOnce({ venueId: 'venue-1', version: 4, sections: [] });
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...linkedEvent.shows![0]!.ticketTypes![0]!,
      seatMapSectionId: 'new-server',
    } as never);

    renderEditor();
    fireEvent.click(await screen.findByText('New section'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByText('Old section'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(toast.error).toHaveBeenCalledWith(expect.stringContaining('bản nháp')));
    await waitFor(() => {
      const raw = sessionStorage.getItem(draftKey);
      expect(raw).toBeTruthy();
      const draft = JSON.parse(raw!);
      expect(draft.zones.map((zone: { id?: string }) => zone.id)).toEqual(['old-section', 'new-server']);
      expect(draft.expectedVersion).toBe(3);
      expect(draft.versionResourceId).toBeTruthy();
      expect(draft.versionSyncStage).toBe('second-put');
    });
  });

  it('reuses the second version resource when its response is lost', async () => {
    const linkedEvent = {
      ...event,
      shows: [{ ...event.shows![0]!, ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'old-section' }] }],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(linkedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      ...map,
      expectedVersion: 9,
      sections: [{ id: 'old-section', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] }],
    });
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1', mapImageRotation: 0, expectedVersion: 2,
      mapDirty: true, pendingRelinks: [],
      zones: [
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
    }));
    vi.mocked(mapApi.saveVenueMap)
      .mockResolvedValueOnce({
        venueId: 'venue-1', version: 3,
        sections: [
          { id: 'old-section', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 10, rows: [] },
          { id: 'new-server', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 10, rows: [] },
        ],
      })
      .mockResolvedValueOnce({
        venueId: 'venue-1', version: 4,
        sections: [{ id: 'new-server', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, seatCount: 10, rows: [] }],
      });
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...linkedEvent.shows![0]!.ticketTypes![0]!,
      seatMapSectionId: 'new-server',
    } as never);
    vi.mocked(catalogApi.assignMapVersion).mockImplementation(async (showId, mapVersionId) => ({
      ...linkedEvent.shows![0]!, id: showId, mapVersionId,
    }));
    vi.mocked(mapApi.createMapVersion)
      .mockResolvedValueOnce({ versionId: 'map-v1', venueId: 'venue-1', versionNumber: 1, schemaVersion: 1, createdAt: '2026-01-01T00:00:00Z' })
      .mockRejectedValueOnce(new Error('temporary second version response loss'))
      .mockResolvedValueOnce({ versionId: 'map-v2', venueId: 'venue-1', versionNumber: 2, schemaVersion: 1, createdAt: '2026-01-01T00:00:00Z' });

    renderEditor();
    fireEvent.click(await screen.findByText('New section'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });
    fireEvent.click(screen.getByText('Old section'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(toast.error).toHaveBeenCalledWith(expect.stringContaining('temporary second version')));
    const secondResourceId = vi.mocked(mapApi.createMapVersion).mock.calls[1]?.[1];
    expect(secondResourceId).toBeTruthy();
    await waitFor(() => {
      const draft = JSON.parse(sessionStorage.getItem(draftKey)!);
      expect(draft.versionSyncStage).toBe('second-sync');
      expect(draft.versionResourceId).toBe(secondResourceId);
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.createMapVersion).toHaveBeenCalledTimes(3));
    expect(vi.mocked(mapApi.createMapVersion).mock.calls[2]?.[1]).toBe(secondResourceId);
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(2);
    await waitFor(() => expect(sessionStorage.getItem(draftKey)).toBeNull());
  });

  it('allows a section to be shared by shows when each show fits capacity', async () => {
    const sharedEvent = {
      ...event,
      shows: [
        { ...event.shows![0]!, ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'section-server', capacity: 6 }] },
        { ...event.shows![0]!, id: 'show-2', eventId: 'event-1', ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-2', showId: 'show-2', seatMapSectionId: 'section-server', capacity: 6 }] },
      ],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(sharedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({ ...map, sections: [{ ...map.sections[0]!, id: 'section-server', gaCapacity: 10 }] });
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalled());
    expect(toast.error).not.toHaveBeenCalledWith(expect.stringContaining('vượt'));
  });

  it('offers another ticket type from the same show for this zone', async () => {
    const twoSectionEvent = {
      ...event,
      shows: [
        {
          ...event.shows![0]!,
          ticketTypes: [
            { ...event.shows![0]!.ticketTypes![0]!, seatMapSectionId: 'section-a' },
            { ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-2', name: 'Standard', seatMapSectionId: 'section-b' },
          ],
        },
        {
          ...event.shows![0]!,
          id: 'show-2',
          eventId: 'event-1',
          ticketTypes: [{ ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-3', showId: 'show-2' }],
        },
      ],
    } as CatalogEventDto;
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(twoSectionEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      ...map,
      sections: [
        { ...map.sections[0]!, id: 'section-a', name: 'Premium' },
        { ...map.sections[0]!, id: 'section-b', name: 'Standard' },
      ],
    });
    renderEditor();

    fireEvent.click(await screen.findByText('Premium'));
    const combo = await screen.findByRole('combobox');
    const offered = Array.from(combo.querySelectorAll('option')).map((o) => o.getAttribute('value'));

    // A show can have multiple ticket categories linked to the same map section.
    expect(offered).toContain('ticket-3');
    expect(offered).toContain('ticket-2');
  });

  it('retries a resolved relink without another map PUT', async () => {
    vi.mocked(catalogApi.updateTicketType)
      .mockRejectedValueOnce(new Error('temporary catalog failure'))
      .mockResolvedValueOnce({
        ...event.shows![0]!.ticketTypes![0]!,
        seatMapSectionId: 'section-server',
      });
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1));
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(2));
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
    expect(screen.queryByText('Chưa lưu')).not.toBeInTheDocument();
  });

  describe('direct venue map route (/my-events/venues/:venueId/map)', () => {
    it('opens the shared drawing workspace with venue actions only and returns to the venue list', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      const loadEvent = vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(editorDto('Draft'));
      renderVenueEditor('venue-1');

      expect(await screen.findByText(/Sơ đồ mẫu — My Grand Hall/)).toBeInTheDocument();
      expect(screen.getByRole('main')).toHaveClass('show-map', 'sm-design');
      expect(screen.getByRole('button', { name: 'Thu nhỏ về khu vực Premium' })).toBeEnabled();
      expect(screen.getByRole('button', { name: 'Lưu sơ đồ' })).toBeEnabled();
      expect(screen.queryByRole('combobox')).not.toBeInTheDocument();
      expect(screen.queryByRole('button', { name: /Gắn hạng vé/i })).not.toBeInTheDocument();
      expect(screen.queryByText(/Quản lý hạng vé/)).not.toBeInTheDocument();
      fireEvent.click(screen.getByLabelText('Tùy chọn sơ đồ'));
      expect(screen.getByRole('button', { name: 'Nhập JSON' })).toBeEnabled();
      expect(screen.getByRole('button', { name: 'Xuất JSON' })).toBeEnabled();
      expect(screen.queryByText('Lưu cấu hình suất')).not.toBeInTheDocument();
      expect(loadEvent).not.toHaveBeenCalled();
      expect(catalogApi.getMyEvent).not.toHaveBeenCalled();
      fireEvent.click(screen.getAllByRole('button', { name: 'Về địa điểm' })[0]);
      expect(await screen.findByText('Danh sách địa điểm')).toBeInTheDocument();
    });

    it('can cancel drawing a template zone and undo or redo edits before previewing locally', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      const preview = vi.spyOn(catalogApi, 'getShowPreview').mockRejectedValue(new Error('Unexpected show preview'));
      renderVenueEditor();

      fireEvent.click(await screen.findByRole('button', { name: 'Vẽ khu' }));
      expect(screen.getByRole('heading', { name: 'Khu vực mới' })).toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Hoàn tất khu vực' })).toBeDisabled();
      expect(screen.getByRole('button', { name: 'Lưu sơ đồ' })).toBeDisabled();
      fireEvent.click(screen.getByRole('button', { name: 'Hủy' }));
      fireEvent.click(screen.getByRole('button', { name: 'Thu nhỏ về khu vực Premium' }));
      fireEvent.change(screen.getByRole('textbox', { name: 'Tên khu vực' }), { target: { value: 'VIP' } });
      fireEvent.click(screen.getByRole('button', { name: 'Hoàn tác' }));
      expect(screen.getByText('Premium')).toBeInTheDocument();
      fireEvent.click(screen.getByRole('button', { name: 'Làm lại' }));
      expect(screen.getByText('VIP')).toBeInTheDocument();

      fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
      expect(await screen.findByTestId('show-map-preview')).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Vẽ khu' })).not.toBeInTheDocument();
      expect(screen.queryByText('Chi tiết vé')).not.toBeInTheDocument();
      fireEvent.click(screen.getByText('Bố cục'));
      expect(await screen.findByRole('button', { name: 'Thu nhỏ về khu vực VIP' })).toBeEnabled();
      expect(preview).not.toHaveBeenCalled();
      expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
    });

    it('rejects access with forbidden message when venue is not in organizer venues', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'other-venue', name: 'Other' }]);
      renderVenueEditor('venue-1');

      expect(await screen.findByText('Bạn không có quyền quản lý địa điểm này.')).toBeInTheDocument();
      expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
    });

    it('saves template map directly via mapApi.saveVenueMap without touching tickets', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      const saveShow = vi.spyOn(catalogApi, 'saveShowConfiguration').mockRejectedValue(new Error('Unexpected show save'));
      const saveDraft = vi.spyOn(catalogApi, 'saveEventDraft').mockRejectedValue(new Error('Unexpected event draft'));
      vi.mocked(mapApi.getVenueMap).mockResolvedValue({ ...map, version: 7 });
      renderVenueEditor('venue-1');

      await changeTemplateColor();
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

      await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: expect.arrayContaining([
            expect.objectContaining({ name: 'Premium', color: '#ef4444' }),
          ]),
        }),
        expect.objectContaining({ expectedVersion: 7 }),
      ));
      expect(saveShow).not.toHaveBeenCalled();
      expect(saveDraft).not.toHaveBeenCalled();
      expect(mapApi.createMapVersion).not.toHaveBeenCalled();
      expect(catalogApi.assignMapVersion).not.toHaveBeenCalled();
      expect(catalogApi.updateTicketType).not.toHaveBeenCalled();
    });

    it('undoes deletion and background removal independently and saves the restored layout', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
      const mapImageUrl = 'https://cdn.example/plan.png';
      vi.mocked(mapApi.getVenueMap).mockResolvedValue({
        ...map, version: 5, mapImageUrl, mapImageRotation: 90,
        sections: [{ ...map.sections[0]!, id: 'sec-1' }],
      });
      renderVenueEditor();
      await changeTemplateColor();
      fireEvent.click(screen.getByRole('button', { name: 'Ảnh mặt bằng' }));
      fireEvent.click(screen.getByRole('button', { name: 'Gỡ ảnh' }));
      fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }));
      expect(screen.queryByText('Premium')).not.toBeInTheDocument();

      const undo = screen.getByRole('button', { name: 'Hoàn tác' });
      const redo = screen.getByRole('button', { name: 'Làm lại' });
      fireEvent.click(undo);
      expect(screen.getByText('Premium')).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Gỡ ảnh' })).not.toBeInTheDocument();
      fireEvent.click(undo);
      expect(screen.getByRole('button', { name: 'Gỡ ảnh' })).toBeEnabled();
      fireEvent.click(redo);
      expect(screen.queryByRole('button', { name: 'Gỡ ảnh' })).not.toBeInTheDocument();
      fireEvent.click(redo);
      expect(screen.queryByText('Premium')).not.toBeInTheDocument();
      fireEvent.click(undo);
      fireEvent.click(undo);
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
      await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
        'venue-1',
        expect.objectContaining({
          mapImageUrl, removeMapImage: false, mapImageRotation: 90,
          sections: [expect.objectContaining({ id: 'sec-1', name: 'Premium', color: '#ef4444' })],
        }),
        expect.objectContaining({ expectedVersion: 5 }),
      ));
    });

    it('waits for image dimensions before rotating and restores geometry and rotation together', async () => {
      const image = document.createElement('img');
      image.width = 600;
      image.height = 400;
      vi.stubGlobal('Image', function () { return image; });
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
      vi.mocked(mapApi.getVenueMap).mockResolvedValue({
        ...map, version: 5, mapImageUrl: 'https://cdn.example/plan.png',
      });
      renderVenueEditor();
      fireEvent.click(await screen.findByRole('button', { name: 'Ảnh mặt bằng' }));
      const rotate = screen.getByRole('button', { name: /Xoay ảnh nền/ });
      expect(rotate).toBeDisabled();
      fireEvent.load(image);
      expect(rotate).toBeEnabled();
      fireEvent.click(rotate);
      expect(rotate).toHaveTextContent('90°');
      fireEvent.click(screen.getByRole('button', { name: 'Hoàn tác' }));
      expect(rotate).toHaveTextContent('0°');
      fireEvent.click(screen.getByRole('button', { name: 'Làm lại' }));
      expect(rotate).toHaveTextContent('90°');
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
      await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
        'venue-1',
        expect.objectContaining({
          mapImageRotation: 90,
          sections: [expect.objectContaining({ points: [400, 0, 400, 10, 390, 10, 390, 0] })],
        }),
        expect.objectContaining({ expectedVersion: 5 }),
      ));
    });

    it('saves an explicit removal when the organizer clears a venue background', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
      vi.mocked(mapApi.getVenueMap).mockResolvedValue({
        ...map, version: 5, mapImageUrl: 'https://cdn.example/plan.png', mapImageRotation: 90,
      });
      renderVenueEditor();
      fireEvent.click(await screen.findByRole('button', { name: 'Ảnh mặt bằng' }));
      fireEvent.click(screen.getByRole('button', { name: 'Gỡ ảnh' }));
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
      await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
        'venue-1',
        expect.objectContaining({ mapImageUrl: null, removeMapImage: true, mapImageRotation: 0 }),
        expect.objectContaining({ expectedVersion: 5 }),
      ));
    });

    it('preserves edits and displays conflict message on concurrency conflict (409)', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      vi.mocked(mapApi.saveVenueMap).mockRejectedValueOnce(new ApiError(409, 'conflict'));
      renderVenueEditor('venue-1');

      await changeTemplateColor();
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

      expect(await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/)).toBeInTheDocument();
      expect(vi.mocked(mapApi.saveVenueMap).mock.calls[0][2]?.expectedVersion).toBe(0);
      expect(screen.getByText('Premium')).toBeInTheDocument();
    });

    it('allows updating revision to retry saving without discarding edits in direct venue mode', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      vi.mocked(mapApi.saveVenueMap)
        .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }))
        .mockResolvedValueOnce({
          venueId: 'venue-1',
          version: 2,
          sections: [{ id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 10, seatCount: 0, rows: [] }],
        });
      vi.mocked(mapApi.getVenueMap).mockResolvedValue({
        venueId: 'venue-1',
        version: 2,
        sections: [{ id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] }],
      });
      renderVenueEditor('venue-1');

      await changeTemplateColor();
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

      const refreshBtn = await screen.findByRole('button', { name: 'Cập nhật revision & giữ bản sửa' });
      fireEvent.click(refreshBtn);

      await waitFor(() => {
        expect(screen.queryByText(/Cập nhật revision & giữ bản sửa/)).not.toBeInTheDocument();
      });

      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
      await waitFor(() => {
        expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
          'venue-1',
          expect.objectContaining({
            sections: expect.arrayContaining([
              expect.objectContaining({ name: 'Premium', color: '#ef4444' }),
            ]),
          }),
          expect.objectContaining({ expectedVersion: 2 }),
        );
      });
    });

    it('blocks direct save after 409 conflict and merges newly added server sections on refresh', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      vi.mocked(mapApi.saveVenueMap)
        .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }))
        .mockResolvedValueOnce({
          venueId: 'venue-1',
          version: 3,
          sections: [
            { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 10, seatCount: 0, rows: [] },
            { id: 'sec-2', name: 'Concurrent VIP', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 25, seatCount: 0, rows: [] },
          ],
        });
      vi.mocked(mapApi.getVenueMap)
        .mockResolvedValueOnce({
          venueId: 'venue-1',
          version: 1,
          sections: [{ id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] }],
        })
        .mockResolvedValueOnce({
          venueId: 'venue-1',
          version: 2,
          sections: [
            { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
            { id: 'sec-2', name: 'Concurrent VIP', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 25, seatCount: 0, rows: [] },
          ],
        });

      renderVenueEditor('venue-1');
      await changeTemplateColor();

      const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
      fireEvent.click(saveBtn);

      await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);
      expect(saveBtn).toBeDisabled();

      fireEvent.click(saveBtn);
      expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);

      fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
      expect(await screen.findByText('Concurrent VIP')).toBeInTheDocument();
      expect(saveBtn).not.toBeDisabled();

      fireEvent.click(saveBtn);
      await waitFor(() => {
        expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
          'venue-1',
          expect.objectContaining({
            sections: expect.arrayContaining([
              expect.objectContaining({ name: 'Premium', color: '#ef4444' }),
              expect.objectContaining({ id: 'sec-2', name: 'Concurrent VIP' }),
            ]),
          }),
          expect.objectContaining({ expectedVersion: 2 }),
        );
      });
    });
  });

  it('loads and saves when an event has multiple valid show snapshots at the same venue revision', async () => {
    const validMultiSnapshotEvent = {
      ...event,
      shows: [
        { ...event.shows![0]!, id: 'show-1', mapVersionId: 'ver-a' },
        { ...event.shows![0]!, id: 'show-2', eventId: 'event-1', mapVersionId: 'ver-b' },
      ],
    } as CatalogEventDto;
    const snapshotMap: VenueMapDto = {
      venueId: 'venue-1',
      version: 3,
      sections: [{
        id: 'section-server', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10],
        color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    };
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(validMultiSnapshotEvent);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(snapshotMap);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(snapshotMap);
    vi.mocked(mapApi.saveVenueMap).mockResolvedValue({
      venueId: 'venue-1',
      version: 4,
      sections: [{ ...snapshotMap.sections[0]!, color: '#ef4444' }],
    });
    vi.mocked(catalogApi.assignMapVersion).mockImplementation(async (showId, mapVersionId) => ({
      ...validMultiSnapshotEvent.shows!.find((s) => s.id === showId)!,
      mapVersionId,
    }));

    renderEditor();

    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(catalogApi.assignMapVersion).toHaveBeenCalledWith('show-1', 'map-version-1', expect.any(AbortSignal)));
    await waitFor(() => expect(catalogApi.assignMapVersion).toHaveBeenCalledWith('show-2', 'map-version-1', expect.any(AbortSignal)));
  });

  it('preserves concurrent server updates and deletions on untouched sections when refreshing revision', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
    vi.mocked(mapApi.saveVenueMap)
      .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }))
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 3,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 10, seatCount: 0, rows: [] },
          { id: 'sec-2', name: 'Untouched GA', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 80, seatCount: 0, rows: [] },
        ],
      });
    vi.mocked(mapApi.getVenueMap)
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 1,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
          { id: 'sec-2', name: 'Untouched GA', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 25, seatCount: 0, rows: [] },
          { id: 'sec-3', name: 'Deleted By Other', type: 0, points: [40, 0, 50, 0, 50, 10, 40, 10], color: '#f59e0b', gaCapacity: 15, seatCount: 0, rows: [] },
        ],
      })
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 2,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
          { id: 'sec-2', name: 'Untouched GA', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 80, seatCount: 0, rows: [] },
        ],
      });

    renderVenueEditor('venue-1');
    await changeTemplateColor();

    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    await waitFor(() => {
      expect(screen.queryByText('Deleted By Other')).not.toBeInTheDocument();
    });

    fireEvent.click(saveBtn);
    await waitFor(() => {
      expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: [
            expect.objectContaining({ id: 'sec-1', name: 'Premium', color: '#ef4444', gaCapacity: 10 }),
            expect.objectContaining({ id: 'sec-2', name: 'Untouched GA', gaCapacity: 80 }),
          ],
        }),
        expect.objectContaining({ expectedVersion: 2 }),
      );
    });
  });

  it('merges concurrent changes on the same section and background image, and blocks when the same field conflicts', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
    vi.mocked(mapApi.saveVenueMap)
      .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }))
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 3,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 75, seatCount: 0, rows: [] },
        ],
      });
    vi.mocked(mapApi.getVenueMap)
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 1,
        mapImageUrl: 'https://cdn.example/old-bg.png',
        mapImageRotation: 0,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
        ],
      })
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 2,
        mapImageUrl: 'https://cdn.example/new-bg.png',
        mapImageRotation: 90,
        sections: [
          { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 75, seatCount: 0, rows: [] },
        ],
      });

    renderVenueEditor('venue-1');
    await changeTemplateColor();

    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    await waitFor(() => expect(saveBtn).not.toBeDisabled());

    fireEvent.click(saveBtn);
    await waitFor(() => {
      expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
        'venue-1',
        expect.objectContaining({
          mapImageUrl: 'https://cdn.example/new-bg.png',
          mapImageRotation: 90,
          sections: [
            expect.objectContaining({ id: 'sec-1', name: 'Premium', color: '#ef4444', gaCapacity: 75 }),
          ],
        }),
        expect.objectContaining({ expectedVersion: 2 }),
      );
    });
  });

  it('restores baselineZones from sessionStorage draft so post-reload conflict merge preserves draft edits', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
    const venueDraftKey = mapDraftStorageKey(undefined, 'venue', 'venue-1')!;
    window.sessionStorage.setItem(venueDraftKey, JSON.stringify({
      venueId: 'venue-1',
      scope: 'venue',
      schemaVersion: 2,
      savedAt: Date.now(),
      expectedVersion: 1,
      mapImageRotation: 0,
      mapDirty: true,
      pendingRelinks: [],
      zones: [
        { clientId: 'c1', id: 'sec-1', name: 'Premium Reloaded', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
      baselineZones: [
        { clientId: 'c1', id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [] },
      ],
    }));
    vi.mocked(mapApi.getVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1',
      version: 2,
      sections: [
        { id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 60, seatCount: 0, rows: [] },
      ],
    });
    vi.mocked(mapApi.saveVenueMap)
      .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }))
      .mockResolvedValueOnce({
        venueId: 'venue-1',
        version: 3,
        sections: [
          { id: 'sec-1', name: 'Premium Reloaded', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#ef4444', gaCapacity: 60, seatCount: 0, rows: [] },
        ],
      });

    renderVenueEditor('venue-1');
    expect(await screen.findByText('Premium Reloaded')).toBeInTheDocument();

    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    await waitFor(() => expect(saveBtn).not.toBeDisabled());

    fireEvent.click(saveBtn);
    await waitFor(() => {
      expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: [
            expect.objectContaining({ id: 'sec-1', name: 'Premium Reloaded', color: '#ef4444', gaCapacity: 60 }),
          ],
        }),
        expect.objectContaining({ expectedVersion: 2 }),
      );
    });
  });

  const premium = (overrides: Partial<VenueMapDto['sections'][number]> = {}): VenueMapDto['sections'][number] => ({
    id: 'sec-1', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10],
    color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [], ...overrides,
  });
  const storeVenueDraft = (draft: Record<string, unknown>) => {
    window.sessionStorage.setItem(mapDraftStorageKey(undefined, 'venue', 'venue-1')!, JSON.stringify({
      venueId: 'venue-1', scope: 'venue', schemaVersion: 2, savedAt: Date.now(),
      expectedVersion: 1, mapImageRotation: 0, mapDirty: true, pendingRelinks: [], ...draft,
    }));
  };
  const conflictOnFirstSave = () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
    vi.mocked(mapApi.saveVenueMap)
      .mockRejectedValueOnce(new ApiError(409, 'conflict', { status: 409, code: 4004, message: 'Revision conflict' }));
  };

  async function importVenueLayout(container: HTMLElement, zones: EditorZone[]) {
    const file = new File([], 'map.json', { type: 'application/json' });
    file.text = async () => JSON.stringify(buildExportPayload(undefined, 0, zones, 'venue-1', undefined, 1));
    fireEvent.click(screen.getByLabelText('Tùy chọn sơ đồ'));
    await act(async () => {
      fireEvent.change(container.querySelector('input[accept="application/json"]')!, { target: { files: [file] } });
    });
  }

  it('saves a numbering change on positioned seats without inventing a polygon', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
    const live = {
      venueId: 'venue-1', version: 1, sections: [premium({
        type: 1, points: [], gaCapacity: 0, seatCount: 2,
        rows: [{
          id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 2,
          seats: [30, 60].map((positionX, i) => ({
            id: 's' + i, seatNumber: String(i + 1), positionX, positionY: 40, isActive: true,
          })),
        }],
      })],
    };
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(live);
    vi.mocked(mapApi.saveVenueMap).mockResolvedValue({ ...live, version: 2 });
    renderVenueEditor();
    fireEvent.click(await screen.findByRole('button', { name: 'Thu nhỏ về khu vực Premium' }));
    fireEvent.change(screen.getByRole('combobox', { name: 'Đánh số ghế' }), { target: { value: 'reverse' } });
    expect(screen.queryByText('Tạo lại lưới')).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    expect(mapApi.saveVenueMap).toHaveBeenCalledOnce();
    expect(vi.mocked(mapApi.saveVenueMap).mock.calls[0][1].sections[0]).toMatchObject({
      id: 'sec-1', points: undefined,
      rows: [{ id: 'row-1', seatCount: 2, seats: [
        { id: 's0', seatNumber: '2', positionX: 30 },
        { id: 's1', seatNumber: '1', positionX: 60 },
      ] }],
    });
  });

  it('keeps a generated row without a polygon intact in the individual seat controls', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      venueId: 'venue-1', version: 1, sections: [premium({
        type: 1, points: [], gaCapacity: 0, seatCount: 2,
        rows: [{ id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 2, isGenerated: true }],
      })],
    });
    renderVenueEditor();
    fireEvent.click(await screen.findByRole('button', { name: 'Thu nhỏ về khu vực Premium' }));
    fireEvent.click(screen.getByText('Chỉnh từng ghế'));
    const reverse = screen.getByText('N, N−1, N−2…');
    fireEvent.click(reverse);
    expect(screen.getByLabelText('Số ghế hàng A')).toHaveValue(2);
    expect(reverse).toBeDisabled();
    expect(screen.queryByText('Thêm ghế')).not.toBeInTheDocument();
  });

  it('reindexes removed sections, rows and seats from the matching live revision when the draft omits its baseline', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
    const balcony = premium({
      id: 'sec-2', name: 'Balcony', type: 1, gaCapacity: 0, seatCount: 1, rows: [{
        id: 'row-2', rowLabel: 'A', displayOrder: 0, seatCount: 1, isGenerated: true,
        seats: [{ id: 's-2', seatNumber: '1', isActive: true, positionX: null, positionY: null }],
      }],
    });
    const live = { venueId: 'venue-1', version: 1, sections: [premium(), balcony] };
    const original = live.sections.map(sectionToEditorZone);
    storeVenueDraft({ zones: original.slice(0, 1), retiredZones: original.slice(1) });
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(live);
    vi.mocked(mapApi.saveVenueMap).mockResolvedValue({ ...live, version: 2 });

    const { container } = renderVenueEditor();
    await screen.findByText('Premium');
    expect(screen.queryByText('Balcony')).not.toBeInTheDocument();
    await importVenueLayout(container, original);
    expect(screen.getByText('Balcony')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
      'venue-1',
      expect.objectContaining({ sections: [
        expect.objectContaining({ id: 'sec-1' }),
        expect.objectContaining({ id: 'sec-2', rows: [expect.objectContaining({ id: 'row-2', seatIds: ['s-2'] })] }),
      ] }),
      expect.objectContaining({ expectedVersion: 1 }),
    ));
  });

  it('does not retire an active section when undoing an import with uppercase UUIDs', async () => {
    conflictOnFirstSave();
    const id = '12345678-aaaa-4321-adcb-123456789012';
    const live = { venueId: 'venue-1', version: 2, sections: [premium({ id, gaCapacity: 60 })] };
    vi.mocked(mapApi.getVenueMap)
      .mockResolvedValueOnce({ venueId: 'venue-1', version: 1, sections: [premium({ id })] })
      .mockResolvedValue(live);
    vi.mocked(mapApi.saveVenueMap).mockResolvedValue({ ...live, version: 3 });
    const { container } = renderVenueEditor();
    await screen.findByText('Premium');
    await importVenueLayout(container, [sectionToEditorZone(premium({ id: id.toUpperCase(), name: 'Imported' }))]);
    expect(screen.getByText('Imported')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tác' }));
    expect(screen.getByText('Premium')).toBeInTheDocument();
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);
    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    await waitFor(() => expect(saveBtn).not.toBeDisabled());
    fireEvent.click(saveBtn);
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
      'venue-1',
      expect.objectContaining({ sections: [expect.objectContaining({ id, name: 'Premium', gaCapacity: 60 })] }),
      expect.objectContaining({ expectedVersion: 2 }),
    ));
  });

  it('starts undo history at the restored venue draft', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
    storeVenueDraft({
      zones: [{ ...premium({ name: 'VIP' }), clientId: 'c1' }],
      baselineZones: [{ ...premium(), clientId: 'c1' }],
    });

    renderVenueEditor();
    expect(await screen.findByText('VIP')).toBeInTheDocument();
    const undo = screen.getByRole('button', { name: 'Hoàn tác' });
    expect(undo).toHaveAttribute('aria-disabled', 'true');
    await changeTemplateColor('VIP');
    fireEvent.click(undo);
    expect(screen.getByText('VIP')).toBeInTheDocument();
    expect(undo).toHaveAttribute('aria-disabled', 'true');
  });

  it('exports the current venue revision with saved section, row and seat IDs', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Hall' }]);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      venueId: 'venue-1', version: 12, sections: [premium({
        type: 1, gaCapacity: 0, seatCount: 1, rows: [{
          id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 1, isGenerated: false,
          seats: [{ id: 'seat-1', seatNumber: '1', positionX: 5, positionY: 5, isActive: true }],
        }],
      })],
    });
    const download = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    const createObjectURL = vi.fn((_file: Blob) => 'blob:map');
    vi.stubGlobal('URL', class extends URL {
      static createObjectURL = createObjectURL;
      static revokeObjectURL = vi.fn();
    });

    renderVenueEditor();
    fireEvent.click(await screen.findByLabelText('Tùy chọn sơ đồ'));
    fireEvent.click(screen.getByRole('button', { name: 'Xuất JSON' }));
    expect(download).toHaveBeenCalledOnce();
    const file = createObjectURL.mock.calls[0][0];
    const reader = new FileReader();
    const content = new Promise<string>((resolve) => { reader.onload = () => resolve(String(reader.result)); });
    reader.readAsText(file);
    expect(JSON.parse(await content)).toMatchObject({
      venueId: 'venue-1', sourceVersion: 12,
      sections: [{ id: 'sec-1', rows: [{ id: 'row-1', seats: [{ id: 'seat-1' }] }] }],
    });
    expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
  });

  it('restores retired zones from the draft so delete-vs-edit is detected after reload', async () => {
    conflictOnFirstSave();
    storeVenueDraft({
      zones: [{ ...premium(), clientId: 'c1' }],
      retiredZones: [{ ...premium({ id: 'sec-2', name: 'Deleted Locally' }), clientId: 'c2' }],
      baselineZones: [
        { ...premium(), clientId: 'c1' },
        { ...premium({ id: 'sec-2', name: 'Deleted Locally' }), clientId: 'c2' },
      ],
    });
    vi.mocked(mapApi.getVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1', version: 2,
      sections: [premium(), premium({ id: 'sec-2', name: 'Deleted Locally', gaCapacity: 99 })],
    });

    renderVenueEditor('venue-1');
    await screen.findByText('Premium');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    expect(await screen.findByText(/Không thể tự động hợp nhất/)).toBeInTheDocument();
    expect(saveBtn).toBeDisabled();
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
  });

  it('refuses to merge a legacy draft when the live revision no longer matches the draft revision', async () => {
    conflictOnFirstSave();
    storeVenueDraft({ expectedVersion: 1, zones: [{ ...premium({ name: 'Renamed By A' }), clientId: 'c1' }] });
    vi.mocked(mapApi.getVenueMap).mockResolvedValue({
      venueId: 'venue-1', version: 2, sections: [premium({ gaCapacity: 60 })],
    });

    renderVenueEditor('venue-1');
    await screen.findByText('Renamed By A');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    expect(await screen.findByText(/không còn lưu bản gốc/)).toBeInTheDocument();
    expect(saveBtn).toBeDisabled();
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
    // The guessed ancestor must not be persisted for the next reload either.
    const persisted = JSON.parse(window.sessionStorage.getItem(mapDraftStorageKey(undefined, 'venue', 'venue-1')!)!);
    expect(persisted.baselineZones).toBeUndefined();
  });

  it('keeps edits made while the new revision is loading', async () => {
    conflictOnFirstSave();
    vi.mocked(mapApi.saveVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1', version: 3,
      sections: [premium({ name: 'Premium Draft', color: '#ef4444', gaCapacity: 60 })],
    });
    storeVenueDraft({
      zones: [{ ...premium({ name: 'Premium Draft' }), clientId: 'c1' }],
      baselineZones: [{ ...premium(), clientId: 'c1' }],
    });
    let resolveLive!: (value: VenueMapDto) => void;
    vi.mocked(mapApi.getVenueMap).mockImplementationOnce(() => new Promise((resolve) => { resolveLive = resolve; }));

    renderVenueEditor('venue-1');
    await screen.findByText('Premium Draft');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    // Edit while the revision request is still pending.
    await changeTemplateColor('Premium Draft');
    resolveLive({ venueId: 'venue-1', version: 2, sections: [premium({ gaCapacity: 60 })] });
    await waitFor(() => expect(saveBtn).not.toBeDisabled());

    fireEvent.click(saveBtn);
    await waitFor(() => {
      expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: [expect.objectContaining({ id: 'sec-1', name: 'Premium Draft', color: '#ef4444', gaCapacity: 60 })],
        }),
        expect.objectContaining({ expectedVersion: 2 }),
      );
    });
  });

  it('rejects loading when multiple show snapshots have identical layout but different seat IDs', async () => {
    const divergentSeatIdsEvent = {
      ...event,
      shows: [
        { ...event.shows![0]!, id: 'show-1', mapVersionId: 'ver-a' },
        { ...event.shows![0]!, id: 'show-2', eventId: 'event-1', mapVersionId: 'ver-b' },
      ],
    } as CatalogEventDto;
    const makeSeatedSnapshot = (seatId: string): VenueMapDto => ({
      venueId: 'venue-1',
      version: 3,
      sections: [{
        id: 'section-seated',
        name: 'VIP Seated',
        type: 1,
        points: [0, 0, 100, 0, 100, 100, 0, 100],
        color: '#3b82f6',
        seatCount: 1,
        rows: [{
          id: 'row-a',
          rowLabel: 'A',
          displayOrder: 0,
          seatCount: 1,
          seats: [{ id: seatId, seatNumber: '1', positionX: 10, positionY: 10, isActive: true }],
        }],
      }],
    });
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(divergentSeatIdsEvent);
    vi.spyOn(mapApi, 'getMapVersion').mockImplementation(async (verId) => (
      verId === 'ver-a' ? makeSeatedSnapshot('seat-old-1') : makeSeatedSnapshot('seat-new-1')
    ));
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(makeSeatedSnapshot('seat-new-1'));

    renderEditor();

    expect(await screen.findByText(/nhiều map version/)).toBeInTheDocument();
    expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
  });

  it('rejects loading when multiple show snapshots have different section or seat layouts despite matching revision', async () => {
    const divergentMultiSnapshotEvent = {
      ...event,
      shows: [
        { ...event.shows![0]!, id: 'show-1', mapVersionId: 'ver-a' },
        { ...event.shows![0]!, id: 'show-2', eventId: 'event-1', mapVersionId: 'ver-b' },
      ],
    } as CatalogEventDto;
    const snapshotA: VenueMapDto = {
      venueId: 'venue-1',
      version: 3,
      sections: [{
        id: 'section-server', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10],
        color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    };
    const snapshotB: VenueMapDto = {
      venueId: 'venue-1',
      version: 3,
      sections: [{
        id: 'section-server', name: 'Premium', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10],
        color: '#3b82f6', gaCapacity: 50, seatCount: 0, rows: [],
      }],
    };
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(divergentMultiSnapshotEvent);
    vi.spyOn(mapApi, 'getMapVersion').mockImplementation(async (verId) => (
      verId === 'ver-a' ? snapshotA : snapshotB
    ));
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(snapshotA);

    renderEditor();

    expect(await screen.findByText(/nhiều map version/)).toBeInTheDocument();
    expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
  });

  it('scopes assigned seats to the active preview section when switching to a ticket from another section', async () => {
    const twoSeatedEvent = {
      ...event,
      shows: [{
        ...event.shows![0]!,
        ticketTypes: [
          { ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-a', name: 'Ticket A', seatMapSectionId: 'section-a', seatDefinitionIds: ['seat-a1'] },
          { ...event.shows![0]!.ticketTypes![0]!, id: 'ticket-b', name: 'Ticket B', seatMapSectionId: 'section-b', seatDefinitionIds: ['seat-b1', 'seat-b2'] },
        ],
      }],
    } as CatalogEventDto;
    const twoSeatedMap: VenueMapDto = {
      venueId: 'venue-1',
      version: 1,
      sections: [
        {
          id: 'section-a',
          name: 'Zone A',
          type: 1,
          points: [0, 0, 100, 0, 100, 100, 0, 100],
          color: '#3b82f6',
          seatCount: 2,
          rows: [{
            id: 'row-a',
            rowLabel: 'A',
            displayOrder: 0,
            seatCount: 2,
            seats: [
              { id: 'seat-a1', seatNumber: '1', positionX: 10, positionY: 10, isActive: true },
              { id: 'seat-a2', seatNumber: '2', positionX: 20, positionY: 10, isActive: true },
            ],
          }],
        },
        {
          id: 'section-b',
          name: 'Zone B',
          type: 1,
          points: [200, 0, 300, 0, 300, 100, 200, 100],
          color: '#10b981',
          seatCount: 2,
          rows: [{
            id: 'row-b',
            rowLabel: 'B',
            displayOrder: 0,
            seatCount: 2,
            seats: [
              { id: 'seat-b1', seatNumber: '1', positionX: 210, positionY: 10, isActive: true },
              { id: 'seat-b2', seatNumber: '2', positionX: 220, positionY: 10, isActive: true },
            ],
          }],
        },
      ],
    };
    vi.mocked(catalogApi.getMyEvent).mockResolvedValue(twoSeatedEvent);
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(twoSeatedMap);
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...twoSeatedEvent.shows![0]!.ticketTypes![1]!,
      seatMapSectionId: 'section-a',
      seatDefinitionIds: ['seat-a1'],
      capacity: 1,
    });

    renderEditor();
    await screen.findByText('Zone A');

    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));
    fireEvent.click(await screen.findByRole('button', { name: 'Select section A' }));
    expect(screen.getByTestId('assigned-seats')).toHaveTextContent('seat-a1');

    // Switch dropdown to Ticket B (which is currently linked to section-b with seat-b1, seat-b2)
    fireEvent.change(screen.getByLabelText('Hạng vé phân bổ ghế'), { target: { value: 'ticket-b' } });
    expect(screen.getByTestId('assigned-seats')).toHaveTextContent('');

    // Add seat-a1 in Section A for Ticket B -> should only send ['seat-a1'], not seat-b1/seat-b2
    fireEvent.click(screen.getByRole('button', { name: 'Add seat-a1' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => {
      expect(catalogApi.updateTicketType).toHaveBeenCalledWith(
        'ticket-b',
        expect.objectContaining({
          seatMapSectionId: 'section-a',
          seatDefinitionIds: ['seat-a1'],
          seatDefinitionIdsSpecified: true,
          capacity: 1,
        }),
        expect.any(AbortSignal),
      );
    });
  });

  it('persists seat selection from preview mode to ticket type on save', async () => {
    const seatedMap: VenueMapDto = {
      venueId: 'venue-1',
      version: 1,
      sections: [{
        id: 'section-seated',
        name: 'VIP Seated',
        type: 1,
        points: [0, 0, 100, 0, 100, 100, 0, 100],
        color: '#3b82f6',
        seatCount: 2,
        rows: [{
          id: 'row-a',
          rowLabel: 'A',
          displayOrder: 0,
          seatCount: 2,
          seats: [
            { id: 'seat-1', seatNumber: '1', positionX: 10, positionY: 10, isActive: true },
            { id: 'seat-2', seatNumber: '2', positionX: 20, positionY: 10, isActive: true },
          ],
        }],
      }],
    };
    vi.mocked(mapApi.getVenueMap).mockResolvedValue(seatedMap);
    vi.mocked(catalogApi.updateTicketType).mockResolvedValue({
      ...event.shows![0]!.ticketTypes![0]!,
      seatMapSectionId: 'section-seated',
      seatDefinitionIds: ['seat-1'],
      capacity: 1,
    });

    renderEditor();
    await screen.findByText('VIP Seated');

    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));
    fireEvent.click(await screen.findByRole('button', { name: 'Select seated section' }));
    fireEvent.click(screen.getByRole('button', { name: 'Assign seat-1' }));

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    await waitFor(() => {
      expect(catalogApi.updateTicketType).toHaveBeenCalledWith(
        'ticket-1',
        expect.objectContaining({
          seatMapSectionSpecified: true,
          seatMapSectionId: 'section-seated',
          seatDefinitionIds: ['seat-1'],
          seatDefinitionIdsSpecified: true,
          capacity: 1,
          expectedRevision: 1,
        }),
        expect.any(AbortSignal),
      );
    });
  });

  it('matches sections strictly by ID so a locally edited section is flagged in conflict if deleted on server', async () => {
    conflictOnFirstSave();
    storeVenueDraft({
      expectedVersion: 1,
      zones: [{ ...premium({ id: 'sec-1', name: 'VIP', gaCapacity: 25 }), clientId: 'c1' }],
      baselineZones: [{ ...premium({ id: 'sec-1', name: 'VIP', gaCapacity: 10 }), clientId: 'c1' }],
    });
    // Server deleted sec-1 and created sec-2 with the same name "VIP"
    vi.mocked(mapApi.getVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1',
      version: 2,
      sections: [premium({ id: 'sec-2', name: 'VIP', gaCapacity: 50 })],
    });

    renderVenueEditor('venue-1');
    await screen.findByText('VIP');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    expect(await screen.findByText(/Không thể tự động hợp nhất/)).toBeInTheDocument();
    expect(saveBtn).toBeDisabled();
    expect(mapApi.saveVenueMap).toHaveBeenCalledTimes(1);
  });

  it('gracefully degrades oversized draft by omitting baseline and warns without deleting draft', async () => {
    const key = mapDraftStorageKey(undefined, 'venue', 'venue-1')!;
    // 1. Baseline causes overflow -> baseline dropped, draft saved
    const bigString = 'x'.repeat(1100 * 1024);
    const draftWithBigBaseline = {
      venueId: 'venue-1',
      scope: 'venue',
      expectedVersion: 1,
      mapImageRotation: 0,
      mapDirty: true,
      pendingRelinks: [],
      zones: [{ ...sectionToEditorZone(premium()), clientId: 'c1' }],
      baselineZones: [{ ...sectionToEditorZone(premium({ name: bigString })), clientId: 'c1' }],
    };
    const res1 = persistMapDraft(undefined, 'venue', draftWithBigBaseline, 'venue-1');
    expect(res1.success).toBe(true);
    const saved1 = JSON.parse(window.sessionStorage.getItem(key)!);
    expect(saved1.zones).toBeDefined();
    expect(saved1.baselineZones).toBeUndefined();

    // 2. Zones alone cause overflow -> does NOT wipe existing storage, returns too-large
    const draftWithGiantZones = {
      venueId: 'venue-1',
      scope: 'venue',
      expectedVersion: 1,
      mapImageRotation: 0,
      mapDirty: true,
      pendingRelinks: [],
      zones: [{ ...sectionToEditorZone(premium({ name: 'y'.repeat(MAP_DRAFT_MAX_BYTES + 100) })), clientId: 'c1' }],
    };
    const res2 = persistMapDraft(undefined, 'venue', draftWithGiantZones, 'venue-1');
    expect(res2.success).toBe(false);
    expect(res2.reason).toBe('too-large');
    // Existing storage was preserved!
    expect(window.sessionStorage.getItem(key)).not.toBeNull();
  });

  it('preserves casing changes when refreshing revision and saving', async () => {
    conflictOnFirstSave();
    vi.mocked(mapApi.saveVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1',
      version: 3,
      sections: [premium({ id: 'sec-1', name: 'VIP', gaCapacity: 60 })],
    });
    // Draft changes case from 'vip' to 'VIP'
    storeVenueDraft({
      expectedVersion: 1,
      zones: [{ ...premium({ id: 'sec-1', name: 'VIP', gaCapacity: 10 }), clientId: 'c1' }],
      baselineZones: [{ ...premium({ id: 'sec-1', name: 'vip', gaCapacity: 10 }), clientId: 'c1' }],
    });
    // Server changed capacity from 10 to 60 while preserving name 'vip'
    vi.mocked(mapApi.getVenueMap).mockResolvedValueOnce({
      venueId: 'venue-1',
      version: 2,
      sections: [premium({ id: 'sec-1', name: 'vip', gaCapacity: 60 })],
    });

    renderVenueEditor('venue-1');
    await screen.findByText('VIP');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));
    await waitFor(() => expect(saveBtn).not.toBeDisabled());

    fireEvent.click(saveBtn);
    await waitFor(() => {
      expect(mapApi.saveVenueMap).toHaveBeenLastCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: [
            expect.objectContaining({
              id: 'sec-1',
              name: 'VIP',
              gaCapacity: 60,
            }),
          ],
        }),
        expect.objectContaining({ expectedVersion: 2 }),
      );
    });
  });


  it.each(['image', 'json', 'legacy baseline'])('ignores a late %s when switching venue templates', async (operation) => {
    let finish!: () => void;
    const pending = new Promise<void>((resolve) => { finish = resolve; });
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([
      { id: 'venue-1', name: 'Venue 1' }, { id: 'venue-2', name: 'Venue 2' },
    ]);
    const load = vi.mocked(mapApi.getVenueMap).mockImplementation(async (venueId) => {
      if (venueId === 'venue-1') {
        if (operation === 'legacy baseline') await pending;
        return { ...map, version: 1 };
      }
      return {
        venueId, version: 2, mapImageUrl: 'https://cdn.example/second.png',
        sections: [premium({ id: 'sec-2', name: 'Second' })],
      };
    });
    if (operation === 'legacy baseline') storeVenueDraft({ zones: [{ ...premium(), clientId: 'c1' }] });
    const { container } = render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <Link to="/my-events/venues/venue-2/map">Switch venue</Link>
        <Routes><Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} /></Routes>
      </MemoryRouter>,
    );
    await waitFor(() => expect(load).toHaveBeenCalledWith('venue-1'));
    if (operation === 'image') {
      const upload = vi.spyOn(catalog, 'uploadMediaFile').mockImplementation(async () => {
        await pending;
        return { id: 'first-image' } as catalog.MediaAssetResponse;
      });
      const file = new File(['png'], 'first.png', { type: 'image/png' });
      fireEvent.change(container.querySelector('input[accept="image/*"]')!, { target: { files: [file] } });
      expect(upload).toHaveBeenCalledOnce();
    } else if (operation === 'json') {
      fireEvent.click(screen.getByLabelText('Tùy chọn sơ đồ'));
      const file = new File([], 'first.json', { type: 'application/json' });
      file.text = vi.fn(async () => {
        await pending;
        return JSON.stringify(buildExportPayload(undefined, 0, map.sections.map(sectionToEditorZone), 'venue-1', undefined, 1));
      });
      fireEvent.change(container.querySelector('input[accept="application/json"]')!, { target: { files: [file] } });
      expect(file.text).toHaveBeenCalledOnce();
    }
    fireEvent.click(screen.getByRole('link', { name: 'Switch venue' }));
    await screen.findByText('Second');
    await act(async () => { finish(); });
    expect(screen.getByText('Second')).toBeInTheDocument();
    expect(screen.queryByText('Premium')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Hoàn tác' })).toHaveAttribute('aria-disabled', 'true');
    fireEvent.click(screen.getByRole('button', { name: 'Ảnh mặt bằng' }));
    fireEvent.click(screen.getByRole('button', { name: 'Gỡ ảnh' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
      'venue-2',
      expect.objectContaining({ mapImageUrl: null, removeMapImage: true }),
      expect.objectContaining({ expectedVersion: 2 }),
    ));
  });

  it('ignores revision refresh response if user switched to another venue while pending', async () => {
    let resolveLiveMap!: (value: VenueMapDto) => void;
    vi.mocked(mapApi.getVenueMap).mockImplementation(async (vid) => {
      if (vid === 'venue-1') {
        return new Promise<VenueMapDto>((resolve) => { resolveLiveMap = resolve; });
      }
      return {
        venueId: 'venue-2',
        version: 1,
        sections: [premium({ id: 'sec-v2', name: 'Venue 2 Zone' })],
      };
    });

    conflictOnFirstSave();
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([
      { id: 'venue-1', name: 'Venue 1' },
      { id: 'venue-2', name: 'Venue 2' },
    ]);
    storeVenueDraft({
      expectedVersion: 1,
      zones: [{ ...premium({ id: 'sec-1', name: 'Venue 1 VIP' }), clientId: 'c1' }],
      baselineZones: [{ ...premium({ id: 'sec-1', name: 'Venue 1 VIP' }), clientId: 'c1' }],
    });

    let navigateFn!: (to: string) => void;
    function TestHarness() {
      const nav = useNavigate();
      navigateFn = nav;
      return (
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      );
    }

    render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <TestHarness />
      </MemoryRouter>,
    );

    await screen.findByText('Venue 1 VIP');
    const saveBtn = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn);
    await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/);

    // Trigger refresh for venue-1 (pending)
    fireEvent.click(screen.getByRole('button', { name: 'Cập nhật revision & giữ bản sửa' }));

    // User navigates to venue-2
    navigateFn('/my-events/venues/venue-2/map');
    await screen.findByText('Venue 2 Zone');

    // Now resolve the pending getVenueMap for venue-1
    resolveLiveMap({
      venueId: 'venue-1',
      version: 5,
      sections: [premium({ id: 'sec-1', name: 'Venue 1 Outdated Server' })],
    });

    // Wait a short moment and verify venue-2 state was NOT overwritten by venue-1's response
    await new Promise((r) => setTimeout(r, 50));
    expect(screen.getByText('Venue 2 Zone')).toBeInTheDocument();
    expect(screen.queryByText('Venue 1 Outdated Server')).not.toBeInTheDocument();
  });


  it('releases saving lock immediately when user switches from Venue A to Venue B while save is pending', async () => {
    let saveSignal!: AbortSignal;
    vi.mocked(mapApi.saveVenueMap).mockImplementation((_vid, _payload, opts) => {
      if (!opts?.signal) throw new Error('Save signal was not provided.');
      saveSignal = opts.signal;
      return new Promise(() => {}); // never resolves
    });
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([
      { id: 'venue-1', name: 'Venue 1' },
      { id: 'venue-2', name: 'Venue 2' },
    ]);
    vi.mocked(mapApi.getVenueMap).mockImplementation(async (vid) => ({
      venueId: vid,
      version: 1,
      sections: [premium({ id: `sec-${vid}`, name: `${vid} Zone` })],
    }));

    let navigateFn!: (to: string) => void;
    function TestHarness() {
      const nav = useNavigate();
      navigateFn = nav;
      return (
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      );
    }

    render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <TestHarness />
      </MemoryRouter>,
    );

    await screen.findByText('venue-1 Zone');
    const saveBtn1 = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(saveBtn1);

    // Verify saving is in progress and signal was passed
    expect(saveSignal).toBeDefined();
    expect(saveSignal.aborted).toBe(false);

    // Switch to venue-2
    navigateFn('/my-events/venues/venue-2/map');
    await screen.findByText('venue-2 Zone');

    // Venue 1's save signal MUST be aborted
    expect(saveSignal.aborted).toBe(true);

    // Venue 2 save button MUST NOT be disabled by Venue 1's pending save
    const saveBtn2 = screen.getByRole('button', { name: 'Lưu sơ đồ' });
    expect(saveBtn2).not.toBeDisabled();
  });

  it('ignores stale save response when navigating A -> B -> A', async () => {
    let resolveSaveA1!: (value: VenueMapDto) => void;
    vi.mocked(mapApi.saveVenueMap).mockImplementation((vid, _payload, opts) => {
      if (vid === 'venue-1') {
        return new Promise((resolve, reject) => {
          resolveSaveA1 = resolve;
          opts?.signal?.addEventListener('abort', () => reject(new Error('Aborted')));
        });
      }
      return Promise.resolve({
        venueId: vid,
        version: 1,
        sections: [premium({ id: 'sec-v2', name: 'Venue 2 Saved' })],
      });
    });
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([
      { id: 'venue-1', name: 'Venue 1' },
      { id: 'venue-2', name: 'Venue 2' },
    ]);
    vi.mocked(mapApi.getVenueMap).mockImplementation(async (vid) => ({
      venueId: vid,
      version: vid === 'venue-1' ? 1 : 2,
      sections: [premium({ id: `sec-${vid}`, name: `${vid} Initial` })],
    }));

    let navigateFn!: (to: string) => void;
    function TestHarness() {
      const nav = useNavigate();
      navigateFn = nav;
      return (
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      );
    }

    render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <TestHarness />
      </MemoryRouter>,
    );

    await screen.findByText('venue-1 Initial');
    // Start save on Venue 1 (session 1)
    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

    // Navigate A -> B
    navigateFn('/my-events/venues/venue-2/map');
    await screen.findByText('venue-2 Initial');

    // Navigate B -> A (session 2 of venue-1)
    navigateFn('/my-events/venues/venue-1/map');
    await screen.findByText('venue-1 Initial');

    // Now resolve the old save request from session 1 with stale data
    resolveSaveA1({
      venueId: 'venue-1',
      version: 99,
      sections: [premium({ id: 'sec-stale', name: 'Stale Section Session 1' })],
    });

    await new Promise((r) => setTimeout(r, 50));
    // Verify stale response did not corrupt session 2
    expect(screen.queryByText('Stale Section Session 1')).not.toBeInTheDocument();
    expect(screen.getByText('venue-1 Initial')).toBeInTheDocument();
  });

});
