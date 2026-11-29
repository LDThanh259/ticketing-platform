import { createElement, forwardRef, type ReactNode } from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { catalogApi, type CatalogEventDto } from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { ApiError } from '../shared/apiTypes';
import { sectionToEditorZone } from './mapModel';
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
      <Routes><Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} /></Routes>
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
    vi.spyOn(mapApi, 'getShowMap').mockImplementation(async (showId, signal) => {
      const snapshot = await mapApi.getVenueMap('venue-1', signal);
      return snapshot ? { showId, revision: Number(snapshot.version ?? snapshot.expectedVersion ?? 0), configRevision: 1, schemaVersion: 1, map: snapshot } : null;
    });
    vi.spyOn(mapApi, 'saveShowMap').mockImplementation(async (showId, snapshot, expectedRevision) => ({
      showId, revision: expectedRevision + 1, configRevision: 2, schemaVersion: 1, map: snapshot,
    }));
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
    expect(screen.getByText(/Trạng thái event: 2/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu cấu hình suất' })).toBeDisabled();
  });

  it('locks a pending-review event through the editor endpoint', async () => {
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(editorDto('PendingReview') as never);
    renderEditor();
    await screen.findByText(/Sơ đồ sự kiện/);
    expect(screen.getByText(/trạng thái chỉ xem/)).toBeInTheDocument();
  });

  it('keeps dirty and retries a relink after the map save succeeds', async () => {
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    const select = await screen.findByRole('combobox');
    fireEvent.change(select, { target: { value: 'ticket-1' } });
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(mapApi.saveShowMap).toHaveBeenCalled());
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1));
    expect(screen.getByText('Chưa lưu')).toBeInTheDocument();
    expect(toast.info).toHaveBeenCalledWith(expect.stringContaining('cần thử lại liên kết hạng vé'));
    await waitFor(() => {
      const draft = JSON.parse(sessionStorage.getItem(draftKey)!);
      expect(draft.versionResourceId).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(2));
    expect(mapApi.saveShowMap).toHaveBeenCalledTimes(1);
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





  it('stops repeated saves after a 4004 revision conflict', async () => {
    sessionStorage.setItem(draftKey, JSON.stringify({
      eventId: 'event-1', scope: draftScope, schemaVersion: 2, savedAt: Date.now(), venueId: 'venue-1',
      mapImageRotation: 0, expectedVersion: 3, mapDirty: true, pendingRelinks: [],
      zones: [{
        id: 'section-server', clientId: 'draft-zone', name: 'Premium', type: 0,
        points: [0, 0, 10, 0, 10, 10, 0, 10], color: '#3b82f6', gaCapacity: 10, seatCount: 0, rows: [],
      }],
    }));
    vi.mocked(mapApi.saveShowMap).mockRejectedValue(new ApiError(
      409, 'Revision conflict', { status: 409, code: 4004, message: 'Revision conflict' },
    ));

    renderEditor();
    const save = await screen.findByRole('button', { name: 'Lưu sơ đồ' });
    fireEvent.click(save);
    await waitFor(() => expect(mapApi.saveShowMap).toHaveBeenCalledTimes(1));
    expect(await screen.findByText(/không thể gửi lại với revision cũ/)).toBeInTheDocument();
    expect(save).toBeDisabled();

    fireEvent.click(save);
    expect(mapApi.saveShowMap).toHaveBeenCalledTimes(1);
    const reload = screen.getByRole('button', { name: 'Tải bản mới & bỏ nháp' });
    fireEvent.click(reload);
    expect(sessionStorage.getItem(draftKey)).toBeNull();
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
    await waitFor(() => expect(mapApi.saveShowMap).toHaveBeenCalled());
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
      .mockImplementationOnce(async (_id, request) => ({
        ...event.shows![0]!.ticketTypes![0]!,
        seatMapSectionId: request.seatMapSectionId,
      }));
    renderEditor();
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.change(await screen.findByRole('combobox'), { target: { value: 'ticket-1' } });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(1));
    expect(mapApi.saveShowMap).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));
    await waitFor(() => expect(catalogApi.updateTicketType).toHaveBeenCalledTimes(2));
    expect(mapApi.saveShowMap).toHaveBeenCalledTimes(1);
    await waitFor(() => expect(screen.queryByText('Chưa lưu')).not.toBeInTheDocument());
  });

  describe('direct venue map route (/my-events/venues/:venueId/map)', () => {
    it('loads template map directly when organizer has access to the venue', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      renderVenueEditor('venue-1');

      expect(await screen.findByText(/Sơ đồ mẫu — My Grand Hall/)).toBeInTheDocument();
      expect(await screen.findByText('Premium')).toBeInTheDocument();
      expect(screen.queryByRole('combobox')).not.toBeInTheDocument();
    });

    it('rejects access with forbidden message when venue is not in organizer venues', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'other-venue', name: 'Other' }]);
      renderVenueEditor('venue-1');

      expect(await screen.findByText('Bạn không có quyền quản lý địa điểm này.')).toBeInTheDocument();
      expect(mapApi.saveVenueMap).not.toHaveBeenCalled();
    });

    it('saves template map directly via mapApi.saveVenueMap without touching tickets', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      renderVenueEditor('venue-1');

      fireEvent.click(await screen.findByText('Premium'));
      fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

      await waitFor(() => expect(mapApi.saveVenueMap).toHaveBeenCalledWith(
        'venue-1',
        expect.objectContaining({
          sections: expect.arrayContaining([
            expect.objectContaining({ name: 'Premium', color: '#ef4444' }),
          ]),
        }),
        expect.objectContaining({ expectedVersion: 0 }),
      ));
      expect(catalogApi.updateTicketType).not.toHaveBeenCalled();
    });

    it('preserves edits and displays conflict message on concurrency conflict (409)', async () => {
      vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'My Grand Hall' }]);
      vi.mocked(mapApi.saveVenueMap).mockRejectedValueOnce(new ApiError(409, 'conflict'));
      renderVenueEditor('venue-1');

      fireEvent.click(await screen.findByText('Premium'));
      fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
      fireEvent.click(screen.getByRole('button', { name: 'Lưu sơ đồ' }));

      expect(await screen.findByText(/Sơ đồ mẫu đã bị thay đổi bởi phiên khác/)).toBeInTheDocument();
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

      fireEvent.click(await screen.findByText('Premium'));
      fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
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
      fireEvent.click(await screen.findByText('Premium'));
      fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));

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
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));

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
    fireEvent.click(await screen.findByText('Premium'));
    fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));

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
    fireEvent.click(screen.getByText('Premium Draft'));
    fireEvent.click(screen.getByRole('button', { name: 'Chọn màu #ef4444' }));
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
