import { createElement, forwardRef, type ReactNode } from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  catalogApi,
  TicketSalesMode,
  type EventEditorDto,
  type ShowEditorDto,
  type TicketTypeDto,
} from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { buildExportPayload, sectionToEditorZone } from './mapModel';
import MapEditorPage from './MapEditorPage';

const toast = vi.hoisted(() => ({
  success: vi.fn(),
  error: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

let setTestContainerSize = (_width: number, _height: number): void => undefined;

vi.mock('../components/ui/Toast', () => ({ useToast: () => toast }));

vi.mock('../organizer/OrganizerLayout', () => ({
  default: ({
    children,
    title,
    headerActions,
  }: {
    children: ReactNode;
    title: ReactNode;
    headerActions?: ReactNode;
  }) => (
    <div>
      <header>
        {title}
        {headerActions}
      </header>
      <main>{children}</main>
    </div>
  ),
}));

vi.mock('../map/VenueSeatingMapView', () => ({
  default: () => <div data-testid="venue-seating-map-view">VenueSeatingMapView Mock</div>,
}));

vi.mock('react-konva', () => {
  const passthrough = (name: string, tag = 'div') => {
    const Component = forwardRef<HTMLDivElement, { children?: ReactNode; onClick?: React.MouseEventHandler<HTMLDivElement>; width?: number; height?: number; listening?: boolean }>(
      ({ children, onClick, width, height, listening, ...props }, ref) =>
        createElement(
          tag,
          {
            'data-konva': name,
            'data-width': width,
            'data-height': height,
            'data-listening': listening,
            ref,
            onClick,
            ...props,
          },
          children,
        ),
    );
    Component.displayName = `Konva${name}`;
    return Component;
  };
  return {
    Stage: passthrough('Stage'),
    Layer: passthrough('Layer'),
    Line: passthrough('Line'),
    Rect: passthrough('Rect'),
    Circle: passthrough('Circle', 'span'),
    Image: passthrough('Image', 'img'),
    Text: passthrough('Text', 'span'),
  };
});

describe('MapEditorPage Canvas Sizing & Lifecycle Regression', () => {
  let resizeCallbacks: Array<(entries: ResizeObserverEntry[]) => void> = [];
  let observedElements: Element[] = [];
  let disconnectCount = 0;

  const mockShowTickets: TicketTypeDto[] = [
    {
      id: 'ticket-1',
      showId: 'show-1',
      name: 'Vé GA',
      price: 150000,
      currency: 'VND',
      capacity: 500,
      plannedCapacity: 500,
      minPerOrder: 1,
      maxPerOrder: 5,
      status: 0,
      salesMode: TicketSalesMode.Mapped,
      seatMapSectionId: '11111111-1111-1111-1111-111111111111',
      revision: 1,
      saleStartAt: '2026-11-01T00:00:00Z',
      saleEndAt: '2026-12-01T20:00:00Z',
    },
  ];

  const mockShows: ShowEditorDto[] = [
    {
      showId: 'show-1',
      startAt: '2026-12-01T20:00:00Z',
      endAt: '2026-12-01T23:00:00Z',
      status: 0,
      mapVersionId: 'map-version-1',
      configRevision: 1,
      ticketTypes: mockShowTickets,
    },
  ];

  const mockVenueTemplateMap: VenueMapDto = {
    venueId: 'venue-1',
    sections: [
      {
        id: '11111111-1111-1111-1111-111111111111',
        name: 'Khu Đứng GA',
        type: 0,
        points: [0, 0, 100, 0, 100, 100, 0, 100],
        color: '#3b82f6',
        gaCapacity: 500,
        seatCount: 0,
        rows: [],
      },
      {
        id: '22222222-2222-2222-2222-222222222222',
        name: 'Khu Ghế VIP',
        type: 1,
        points: [120, 0, 220, 0, 220, 100, 120, 100],
        color: '#10b981',
        gaCapacity: 0,
        seatCount: 10,
        rows: [
          {
            id: 'row-a',
            rowLabel: 'A',
            displayOrder: 0,
            seatCount: 10,
            seats: Array.from({ length: 10 }, (_, i) => ({
              id: `seat-a-${i + 1}`,
              seatNumber: String(i + 1),
              positionX: 130 + i * 8,
              positionY: 30,
              isActive: true,
            })),
          },
        ],
      },
    ],
  };

  const mockEventEditor: EventEditorDto = {
    eventId: 'event-1',
    eventTitle: 'Sự kiện kiểm thử sizing',
    venueId: 'venue-1',
    venueName: 'Nhà thi đấu A',
    eventStatus: 'Draft',
    venueTemplateMap: mockVenueTemplateMap,
    shows: mockShows,
    serverDraft: null,
  };

  beforeEach(() => {
    sessionStorage.clear();
    localStorage.clear();
    resizeCallbacks = [];
    observedElements = [];
    disconnectCount = 0;

    class TestResizeObserver implements ResizeObserver {
      callback: (entries: ResizeObserverEntry[]) => void;
      constructor(cb: (entries: ResizeObserverEntry[]) => void) {
        this.callback = cb;
        resizeCallbacks.push(cb);
      }
      observe(el: Element) {
        observedElements.push(el);
      }
      unobserve(el: Element) {
        observedElements = observedElements.filter((e) => e !== el);
      }
      disconnect() {
        disconnectCount++;
        observedElements = [];
      }
    }

    vi.stubGlobal('ResizeObserver', TestResizeObserver);

    // Mock clientWidth/clientHeight on HTMLElement prototype
    let containerWidth = 750;
    let containerHeight = 480;

    Object.defineProperty(HTMLElement.prototype, 'clientWidth', {
      configurable: true,
      get() {
        if (this.getAttribute?.('data-testid') === 'map-canvas-container') {
          return containerWidth;
        }
        return 0;
      },
    });

    Object.defineProperty(HTMLElement.prototype, 'clientHeight', {
      configurable: true,
      get() {
        if (this.getAttribute?.('data-testid') === 'map-canvas-container') {
          return containerHeight;
        }
        return 0;
      },
    });

    setTestContainerSize = (w: number, h: number) => {
      containerWidth = w;
      containerHeight = h;
    };
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('measures container dimensions upon mounting and sets Stage size correctly (not default 900x520)', async () => {
    setTestContainerSize(680, 450);

    let resolveContext!: (val: EventEditorDto) => void;
    vi.spyOn(catalogApi, 'getEventEditor').mockImplementation(
      () => new Promise((resolve) => { resolveContext = resolve; }),
    );
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(mockVenueTemplateMap);

    render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    // 1. Initial state is loading
    expect(screen.getByText('Đang tải sơ đồ...')).toBeInTheDocument();
    expect(screen.queryByTestId('map-canvas-container')).not.toBeInTheDocument();
    expect(observedElements.length).toBe(0);

    // 2. Loading finishes -> container mounts
    act(() => {
      resolveContext(mockEventEditor);
    });

    await waitFor(() => {
      expect(screen.queryByText('Đang tải sơ đồ...')).not.toBeInTheDocument();
    });

    const container = await screen.findByTestId('map-canvas-container');
    expect(container).toBeInTheDocument();
    expect(container.className).toContain('overflow-hidden');

    // 3. ResizeObserver was attached to the mounted container
    expect(observedElements).toContain(container);

    // 4. Stage was rendered with the measured dimensions, NOT 900x520
    const stage = container.querySelector('[data-konva="Stage"]');
    expect(stage).toBeInTheDocument();
    expect(stage).toHaveAttribute('data-width', '680');
    expect(stage).toHaveAttribute('data-height', '450');
  });

  it('updates Stage size when container resizes via ResizeObserver callback', async () => {
    setTestContainerSize(700, 500);
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(mockEventEditor);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(mockVenueTemplateMap);

    render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    const container = await screen.findByTestId('map-canvas-container');
    const stage = container.querySelector('[data-konva="Stage"]');
    expect(stage).toHaveAttribute('data-width', '700');
    expect(stage).toHaveAttribute('data-height', '500');

    // Simulate layout change / window resize where container shrinks to 550x380
    setTestContainerSize(550, 380);
    act(() => {
      for (const cb of resizeCallbacks) {
        cb([
          {
            target: container,
            contentRect: { width: 550, height: 380 } as DOMRectReadOnly,
          } as unknown as ResizeObserverEntry,
        ]);
      }
    });

    expect(stage).toHaveAttribute('data-width', '550');
    expect(stage).toHaveAttribute('data-height', '380');
  });

  it('updates size and does not keep stale dimensions when switching modes: Design -> Preview -> Design', async () => {
    setTestContainerSize(750, 500);
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(mockEventEditor);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(mockVenueTemplateMap);
    vi.spyOn(catalogApi, 'getShowPreview').mockResolvedValue({
      showId: 'show-1',
      startAt: '2026-11-10T19:00:00Z',
      endAt: '2026-11-10T22:00:00Z',
      status: 0,
      configRevision: 1,
      tickets: [],
      isReadyForSale: true,
      validationIssues: [],
    });

    render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    const container = await screen.findByTestId('map-canvas-container');
    expect(observedElements).toContain(container);

    // Switch to Preview mode
    const previewBtn = screen.getByRole('button', { name: 'Xem trước' });
    fireEvent.click(previewBtn);

    // In preview mode, map canvas container is unmounted
    await waitFor(() => {
      expect(screen.queryByTestId('map-canvas-container')).not.toBeInTheDocument();
    });
    // Disconnect was called upon unmount
    expect(disconnectCount).toBeGreaterThan(0);

    // Resize container while in preview (e.g., user resized window or sidebar adjusted)
    setTestContainerSize(620, 410);

    // Exit preview back to Tickets/Design mode
    const designBtn = screen.getByRole('button', { name: 'Thiết kế map' });
    fireEvent.click(designBtn);

    // Remounted container should have new dimensions, NOT old 750x500
    const remountedContainer = await screen.findByTestId('map-canvas-container');
    const remountedStage = remountedContainer.querySelector('[data-konva="Stage"]');
    expect(remountedStage).toHaveAttribute('data-width', '620');
    expect(remountedStage).toHaveAttribute('data-height', '410');
    expect(observedElements).toContain(remountedContainer);
  });

  it('venue template editor (direct venue mode) also bounds canvas and attaches ResizeObserver', async () => {
    setTestContainerSize(800, 520);
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Nhà thi đấu A' }]);
    vi.spyOn(mapApi, 'getVenueMap').mockResolvedValue(mockVenueTemplateMap);

    render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    const container = await screen.findByTestId('map-canvas-container');
    expect(container).toBeInTheDocument();
    expect(container.className).toContain('overflow-hidden');
    expect(observedElements).toContain(container);

    const stage = container.querySelector('[data-konva="Stage"]');
    expect(stage).toBeInTheDocument();
    expect(stage).toHaveAttribute('data-width', '800');
    expect(stage).toHaveAttribute('data-height', '520');
  });

  it('blocks canvas edits while the next show map is loading', async () => {
    const secondShow = { ...mockShows[0]!, showId: 'show-2', mapVersionId: 'map-version-2' };
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue({
      ...mockEventEditor, shows: [...mockShows, secondShow],
    });
    let finish!: (map: VenueMapDto) => void;
    vi.spyOn(mapApi, 'getMapVersion').mockImplementation(async (id) => {
      if (id === 'map-version-1') return mockVenueTemplateMap;
      return new Promise<VenueMapDto>((resolve) => { finish = resolve; });
    });
    render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );
    const canvas = await screen.findByTestId('map-canvas-container');
    const stage = () => canvas.querySelector('[data-konva="Stage"]');
    expect(stage()).toHaveAttribute('data-listening', 'true');
    fireEvent.change(screen.getByLabelText('Chọn suất diễn'), { target: { value: 'show-2' } });
    expect(stage()).toHaveAttribute('data-listening', 'false');
    await act(async () => { finish(mockVenueTemplateMap); });
    expect(stage()).toHaveAttribute('data-listening', 'true');
    expect(screen.getByLabelText('Chọn suất diễn')).toHaveValue('show-2');
  });

  it('fits the restored geometry when undoing or redoing an import far away from the initial map', async () => {
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Nhà thi đấu A' }]);
    vi.spyOn(mapApi, 'getVenueMap').mockResolvedValue({ ...mockVenueTemplateMap, version: 1 });
    const { container } = render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );
    const canvas = await screen.findByTestId('map-canvas-container');
    const offsetX = () => canvas.querySelector('[data-konva="Stage"]')!.getAttribute('x');
    const initial = offsetX();
    const zones = mockVenueTemplateMap.sections.map(sectionToEditorZone);
    for (const zone of zones) zone.points = zone.points.map((p) => p + 5000);
    const file = new File([], 'moved.json', { type: 'application/json' });
    file.text = async () => JSON.stringify(buildExportPayload(undefined, 0, zones, 'venue-1', undefined, 1));
    fireEvent.click(screen.getByLabelText('Tùy chọn sơ đồ'));
    fireEvent.change(container.querySelector('input[accept="application/json"]')!, { target: { files: [file] } });
    await waitFor(() => expect(Number(offsetX())).toBeLessThan(-1000));
    const moved = offsetX();
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tác' }));
    expect(offsetX()).toBe(initial);
    fireEvent.click(screen.getByRole('button', { name: 'Làm lại' }));
    expect(offsetX()).toBe(moved);
  });

  it('zooms and fits the venue preview on a narrow canvas', async () => {
    setTestContainerSize(390, 350);
    vi.spyOn(catalogApi, 'getMyVenues').mockResolvedValue([{ id: 'venue-1', name: 'Nhà thi đấu A' }]);
    vi.spyOn(mapApi, 'getVenueMap').mockResolvedValue(mockVenueTemplateMap);
    render(
      <MemoryRouter initialEntries={['/my-events/venues/venue-1/map']}>
        <Routes>
          <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    fireEvent.click(await screen.findByRole('button', { name: 'Xem trước' }));
    const preview = await screen.findByTestId('show-map-preview');
    expect(preview.querySelector('[data-konva="Stage"]')).toHaveAttribute('data-width', '390');
    const zoomIn = screen.getByRole('button', { name: 'Phóng to' });
    fireEvent.click(zoomIn);
    expect(screen.getByText('120%')).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Thu nhỏ' }));
    expect(screen.getByText('100%')).toBeVisible();
    fireEvent.click(zoomIn);
    fireEvent.click(screen.getByRole('button', { name: 'Vừa khung' }));
    expect(screen.getByText('100%')).toBeVisible();
  });

  it('keeps zone selected when changing to GA or removing a row', async () => {
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(mockEventEditor);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(mockVenueTemplateMap);

    render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    await screen.findByTestId('map-canvas-container');

    // Select the seated zone via the zone list focus button
    const vipZoneFocusBtn = await screen.findByRole('button', { name: /Thu nhỏ về khu vực Khu Ghế VIP/i });
    fireEvent.click(vipZoneFocusBtn);

    // Verify ZoneFormCard is open
    expect(screen.getByText('Thuộc tính khu vực')).toBeInTheDocument();
    expect(screen.getByDisplayValue('Khu Ghế VIP')).toBeInTheDocument();

    // Change type to "Tự do (GA)"
    const gaButton = screen.getByRole('button', { name: 'Tự do (GA)' });
    fireEvent.click(gaButton);

    // Zone MUST remain selected
    expect(screen.getByText('Thuộc tính khu vực')).toBeInTheDocument();
    expect(screen.getByDisplayValue('Khu Ghế VIP')).toBeInTheDocument();

    // Switch back to fixed seating to test remove row
    const seatedButton = screen.getByRole('button', { name: 'Ghế cố định' });
    fireEvent.click(seatedButton);
    expect(screen.getByText(/Danh sách hàng ghế/)).toBeInTheDocument();

    // Delete row A
    const deleteRowBtn = screen.getByRole('button', { name: /Xóa hàng A/i });
    fireEvent.click(deleteRowBtn);

    // Zone MUST still remain selected
    expect(screen.getByText('Thuộc tính khu vực')).toBeInTheDocument();

    // Escape deselects the zone
    fireEvent.keyDown(window, { code: 'Escape' });
    expect(screen.queryByText('Thuộc tính khu vực')).not.toBeInTheDocument();
    expect(screen.getByText(/Chọn một khu vực trên canvas/)).toBeInTheDocument();
  });
});
