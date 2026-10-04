import { createElement, forwardRef, type ReactNode } from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { catalogApi, type CatalogEventDto } from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { ApiError } from '../shared/apiTypes';
import MapEditorPage, {
  mapDraftStorageKey,
  mapDraftStorageScope,
  pendingRelinkStorageKey,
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
vi.mock('../map/VenueSeatingMapView', () => ({ default: () => <div data-testid="map-viewer" /> }));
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
      points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [],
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
    expect(await screen.findByText(/bất biến/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu sơ đồ' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Nhập JSON' })).toBeDisabled();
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
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [],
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
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [],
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
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [],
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
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, rows: [] },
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
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, rows: [] },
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
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, rows: [] },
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
        { id: 'old-section', clientId: 'old-client', name: 'Old section', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, rows: [] },
        { clientId: 'new-client', name: 'New section', type: 0, points: [20, 0, 30, 0, 30, 10, 20, 10], color: '#10b981', gaCapacity: 10, rows: [] },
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

  it('does not offer a ticket from a show that already has another ticket on this zone', async () => {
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

    // Catalog giữ unique (ShowId, SeatMapSectionId): show-1 đã có vé trên
    // 'section-a' nên vé còn lại của show-1 không được đề xuất thêm; vé show-2 thì vẫn dùng được.
    expect(offered).toContain('ticket-3');
    expect(offered).not.toContain('ticket-2');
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
});
