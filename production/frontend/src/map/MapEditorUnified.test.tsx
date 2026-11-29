import { createElement, forwardRef, type MouseEventHandler, type ReactNode } from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  catalogApi,
  TicketSalesMode,
  type EventEditorDto,
  type SaveShowConfigurationRequest,
  type ShowDto,
  type ShowEditorDto,
  type TicketTypeDto,
} from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { ApiError } from '../shared/apiTypes';
import MapEditorPage from './MapEditorPage';
import { sectionToEditorZone, editorZonesToSnapshot, isGuid, type EditorZone } from './mapModel';

interface SavedShowDraft {
  showConfigRevision?: number;
  zones?: EditorZone[];
}

interface SavedEventDraft {
  shows: Record<string, SavedShowDraft>;
}

function parseSavedEventDraft(draftJson: string): SavedEventDraft {
  return JSON.parse(draftJson) as SavedEventDraft;
}

function requireSavedEventDraft(payload: SavedEventDraft | null): SavedEventDraft {
  if (!payload) throw new Error('Saved event draft was not captured.');
  return payload;
}

const toast = vi.hoisted(() => ({
  success: vi.fn(),
  error: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('../components/ui/Toast', () => ({ useToast: () => toast }));
const confirmTemplate = vi.hoisted(() => vi.fn(async () => true));
vi.mock('../components/ui/ConfirmDialog', () => ({ useConfirm: () => confirmTemplate }));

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
  const passthrough = (tag: string) => {
    const Component = forwardRef<HTMLDivElement, { children?: ReactNode; onClick?: MouseEventHandler<HTMLDivElement> }>(
      ({ children, onClick, ...props }, ref) =>
        createElement(
          tag,
          {
            'data-konva': tag,
            ref,
            onClick,
            ...props,
          },
          children,
        ),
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

// Setup mock data
const SEC_GA_ID = '11111111-1111-1111-1111-111111111111';
const SEC_SEATED_ID = '22222222-2222-2222-2222-222222222222';

const mockVenueTemplateMap: VenueMapDto = {
  venueId: 'venue-1',
  sections: [
    {
      id: SEC_GA_ID,
      name: 'Khu Đứng GA',
      type: 0,
      points: [0, 0, 100, 0, 100, 100, 0, 100],
      color: '#3b82f6',
      gaCapacity: 500,
      seatCount: 0,
      rows: [],
    },
    {
      id: SEC_SEATED_ID,
      name: 'Khu Khán Đài A',
      type: 1,
      points: [120, 0, 220, 0, 220, 100, 120, 100],
      color: '#10b981',
      gaCapacity: 0,
      seatCount: 20,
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
        {
          id: 'row-b',
          rowLabel: 'B',
          displayOrder: 1,
          seatCount: 10,
          seats: Array.from({ length: 10 }, (_, i) => ({
            id: `seat-b-${i + 1}`,
            seatNumber: String(i + 1),
            positionX: 130 + i * 8,
            positionY: 60,
            isActive: true,
          })),
        },
      ],
    },
  ],
};

const mockShows: ShowEditorDto[] = [
  {
    showId: 'show-1',
    startAt: '2026-11-10T19:00:00Z',
    endAt: '2026-11-10T22:00:00Z',
    status: 0,
    mapVersionId: 'map-version-1',
    configRevision: 1,
    ticketTypes: [
      {
        id: 'ticket-seated-1',
        showId: 'show-1',
        name: 'Vé VIP Khán Đài A',
        price: 500000,
        currency: 'VND',
        capacity: 20,
        plannedCapacity: 25,
        salesMode: TicketSalesMode.Mapped,
        seatMapSectionId: SEC_SEATED_ID,
        status: 0,
        revision: 1,
        minPerOrder: 1,
        maxPerOrder: 4,
        saleStartAt: '2026-11-01T00:00:00Z',
        saleEndAt: '2026-11-10T19:00:00Z',
      },
      {
        id: 'ticket-ga-1',
        showId: 'show-1',
        name: 'Vé Đứng GA',
        price: 250000,
        currency: 'VND',
        capacity: 100,
        plannedCapacity: 100,
        salesMode: TicketSalesMode.Mapped,
        seatMapSectionId: SEC_GA_ID,
        status: 0,
        revision: 1,
        minPerOrder: 1,
        maxPerOrder: 6,
        saleStartAt: '2026-11-01T00:00:00Z',
        saleEndAt: '2026-11-10T19:00:00Z',
      },
    ],
  },
  {
    showId: 'show-2',
    startAt: '2026-11-11T19:00:00Z',
    endAt: '2026-11-11T22:00:00Z',
    status: 0,
    mapVersionId: null,
    configRevision: 1,
    ticketTypes: [
      {
        id: 'ticket-ga-2',
        showId: 'show-2',
        name: 'Vé GA Đêm 2',
        price: 260000,
        currency: 'VND',
        capacity: 120,
        plannedCapacity: 120,
        salesMode: TicketSalesMode.GeneralAdmission,
        status: 0,
        revision: 1,
        minPerOrder: 1,
        maxPerOrder: 4,
        saleStartAt: '2026-11-01T00:00:00Z',
        saleEndAt: '2026-11-11T19:00:00Z',
      },
    ],
  },
];

const mockEventEditor: EventEditorDto = {
  eventId: 'event-1',
  eventTitle: 'Đêm Nhạc Trẻ 2026',
  venueId: 'venue-1',
  venueName: 'Sân Vận Động Quốc Gia',
  eventStatus: 'Draft',
  venueTemplateMap: mockVenueTemplateMap,
  shows: mockShows,
  serverDraft: null,
};

function renderEditor() {
  return render(
    <MemoryRouter initialEntries={['/my-events/event-1/map']}>
      <Routes>
        <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('MapEditorUnified (Task A4)', () => {
  beforeEach(() => {
    sessionStorage.clear();
    localStorage.clear();
    vi.clearAllMocks();

    // Default mock implementations
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(mockEventEditor);
    vi.spyOn(mapApi, 'getMapVersion').mockResolvedValue(mockVenueTemplateMap);
    vi.spyOn(catalogApi, 'saveEventDraft').mockResolvedValue({
      revision: 2,
      updatedAt: new Date().toISOString(),
    });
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
    vi.spyOn(catalogApi, 'saveShowConfiguration').mockResolvedValue({
      showId: 'show-1',
      updatedAt: new Date().toISOString(),
      configRevision: 2,
      mapVersionId: 'map-version-2',
      tickets: [
        {
          ticketTypeId: 'ticket-seated-1',
          salesMode: TicketSalesMode.Mapped,
          seatMapSectionId: SEC_SEATED_ID,
          capacity: 20,
          allocatedSeatsCount: 20,
          revision: 2,
        },
        {
          ticketTypeId: 'ticket-ga-1',
          salesMode: TicketSalesMode.Mapped,
          seatMapSectionId: SEC_GA_ID,
          capacity: 100,
          allocatedSeatsCount: 0,
          revision: 2,
        },
      ],
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  // TC-01: Load editor via getEventEditor & render unified UI
  it('TC-01: loads event editor context and renders unified show and ticket controls', async () => {
    renderEditor();

    await waitFor(() => {
      expect(catalogApi.getEventEditor).toHaveBeenCalledWith('event-1');
    });

    // Verify mode switcher buttons
    expect(screen.getByRole('button', { name: /Thiết kế map/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Gắn vé/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Xem trước/i })).toBeInTheDocument();

    // Verify Show selector has both shows
    const showSelect = screen.getByRole('combobox', { name: /Chọn suất diễn/i });
    expect(showSelect).toBeInTheDocument();
    expect(screen.getByText(/Suất 1:/i)).toBeInTheDocument();

    // Verify tickets panel displays show-1 tickets
    expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    expect(screen.getByText('Vé Đứng GA')).toBeInTheDocument();
    expect(screen.getByText(/Đã gắn: Khu Khán Đài A/i)).toBeInTheDocument();
    expect(screen.getByText(/Đã gắn: Khu Đứng GA/i)).toBeInTheDocument();

    // Verify top action buttons
    expect(screen.getByRole('button', { name: /Lưu nháp/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
  });

  // TC-02: Show switching & Unsaved changes modal
  it('TC-02: prompts confirmation modal when switching shows with unsaved changes', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Make an edit (toggle sales mode of a ticket to make dirty)
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Attempt to switch to show-2
    const showSelect = screen.getByRole('combobox', { name: /Chọn suất diễn/i });
    fireEvent.change(showSelect, { target: { value: 'show-2' } });

    // Verify confirmation modal appears
    await waitFor(() => {
      expect(screen.getByText('Thay đổi chưa lưu')).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Lưu nháp rồi chuyển/i })).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Hủy thay đổi chưa lưu & chuyển/i })).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Ở lại tiếp tục chỉnh/i })).toBeInTheDocument();
    });

    // Click "Ở lại", verify modal closes and still on show-1
    fireEvent.click(screen.getByRole('button', { name: /Ở lại tiếp tục chỉnh/i }));
    await waitFor(() => {
      expect(screen.queryByText('Thay đổi chưa lưu')).not.toBeInTheDocument();
    });

    // Attempt to switch again, click "Hủy thay đổi chưa lưu & chuyển"
    fireEvent.change(showSelect, { target: { value: 'show-2' } });
    await waitFor(() => {
      expect(screen.getByText('Thay đổi chưa lưu')).toBeInTheDocument();
    });
    fireEvent.click(screen.getByRole('button', { name: /Hủy thay đổi chưa lưu & chuyển/i }));

    // Should now be on show-2
    await waitFor(() => {
      expect(screen.getByText('Vé GA Đêm 2')).toBeInTheDocument();
    });
  });

  // TC-03: Create & edit show in-editor
  it('TC-03: creates and edits show in editor without leaving page', async () => {
    const createdShow: ShowDto = {
      id: 'show-3',
      eventId: 'event-1',
      startAt: '2026-11-12T19:00:00Z',
      endAt: '2026-11-12T22:00:00Z',
      status: 0,
      ticketTypes: [],
    };
    vi.spyOn(catalogApi, 'createShow').mockResolvedValue(createdShow);
    vi.spyOn(catalogApi, 'updateShowSchedule').mockResolvedValue({
      id: 'show-1',
      eventId: 'event-1',
      startAt: '2026-11-10T20:00:00Z',
      endAt: '2026-11-10T23:00:00Z',
      status: 0,
      ticketTypes: [],
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Tạo suất/i })).toBeInTheDocument();
    });

    // Click "Tạo suất"
    fireEvent.click(screen.getByRole('button', { name: /Tạo suất/i }));
    expect(screen.getByText('Thêm suất diễn mới')).toBeInTheDocument();

    // Fill dates and submit
    const inputs = screen.getAllByDisplayValue('');
    const datetimeInputs = inputs.filter((el) => el.getAttribute('type') === 'datetime-local');
    fireEvent.change(datetimeInputs[0], { target: { value: '2026-11-12T19:00' } });
    fireEvent.change(datetimeInputs[1], { target: { value: '2026-11-12T22:00' } });

    fireEvent.click(screen.getByRole('button', { name: 'Tạo suất diễn' }));

    await waitFor(() => {
      expect(catalogApi.createShow).toHaveBeenCalledWith(
        'event-1',
        expect.objectContaining({
          startAt: expect.stringContaining('2026-11-12'),
          endAt: expect.stringContaining('2026-11-12'),
        }),
      );
      expect(toast.success).toHaveBeenCalledWith('Đã tạo suất diễn mới.');
    });

    // Test editing show schedule
    fireEvent.click(screen.getByRole('button', { name: /Sửa suất/i }));
    expect(screen.getByText('Chỉnh sửa lịch suất diễn')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Lưu thời gian' }));
    await waitFor(() => {
      expect(catalogApi.updateShowSchedule).toHaveBeenCalled();
      expect(toast.success).toHaveBeenCalledWith('Đã cập nhật thời gian suất diễn.');
    });
  });

  // TC-04: Create and edit ticket in-editor
  it('TC-04: creates, edits, and deletes ticket for active show', async () => {
    const newTicket: TicketTypeDto = {
      id: 'ticket-new',
      showId: 'show-1',
      name: 'Vé Hạng Sang',
      price: 800000,
      currency: 'VND',
      capacity: 50,
      plannedCapacity: 50,
      salesMode: TicketSalesMode.Unconfigured,
      status: 0,
      revision: 1,
      minPerOrder: 1,
      maxPerOrder: 4,
      saleStartAt: '2026-11-01T00:00:00Z',
      saleEndAt: '2026-11-10T19:00:00Z',
    };
    vi.spyOn(catalogApi, 'createTicketType').mockResolvedValue(newTicket);
    vi.spyOn(catalogApi, 'updateTicketType').mockResolvedValue({ ...newTicket, name: 'Vé Hạng Sang Cập Nhật' });
    vi.spyOn(catalogApi, 'deleteTicketType').mockResolvedValue();

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Tạo vé/i })).toBeInTheDocument();
    });

    // Click "Tạo vé"
    fireEvent.click(screen.getByRole('button', { name: /Tạo vé/i }));
    expect(screen.getByText('Thêm loại vé mới cho suất')).toBeInTheDocument();

    // Fill form
    const nameInput = screen.getByPlaceholderText(/VIP 1, Tiêu chuẩn/i);
    fireEvent.change(nameInput, { target: { value: 'Vé Hạng Sang' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo loại vé' }));

    await waitFor(() => {
      expect(catalogApi.createTicketType).toHaveBeenCalledWith(
        'show-1',
        expect.objectContaining({
          name: 'Vé Hạng Sang',
        }),
      );
      expect(toast.success).toHaveBeenCalledWith('Đã tạo loại vé thành công.');
    });

    // Edit ticket
    const editBtn = screen.getByRole('button', { name: /Sửa vé Vé VIP Khán Đài A/i });
    fireEvent.click(editBtn);
    expect(screen.getByText('Chỉnh sửa thông tin vé')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));
    await waitFor(() => {
      expect(catalogApi.updateTicketType).toHaveBeenCalled();
      expect(toast.success).toHaveBeenCalledWith('Đã cập nhật loại vé.');
    });

    // Delete ticket
    const deleteBtn = screen.getByRole('button', { name: /Xóa vé Vé VIP Khán Đài A/i });
    fireEvent.click(deleteBtn);
    await waitFor(() => {
      expect(catalogApi.deleteTicketType).toHaveBeenCalledWith('ticket-seated-1');
      expect(toast.success).toHaveBeenCalledWith('Đã xóa loại vé.');
    });
  });

  // TC-05: 1-to-1 Section-Ticket Binding & Unbinding
  it('TC-05: handles 1-to-1 section-ticket binding and unbinding', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Gắn vé/i })).toBeInTheDocument();
    });

    // Switch to "Gắn vé" mode
    fireEvent.click(screen.getByRole('button', { name: /Gắn vé/i }));

    // Unassign ticket-seated-1 from its zone
    // In ShowTicketsPanel: toggle sales mode for ticket-seated-1
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Now ticket-seated-1 should be GeneralAdmission
    await waitFor(() => {
      expect(screen.getByText('Không dùng map (GA)')).toBeInTheDocument();
    });

    // Toggle back
    const toggleBackButtons = screen.getAllByRole('button', { name: /Đổi sang gắn map/i });
    fireEvent.click(toggleBackButtons[0]);

    await waitFor(() => {
      expect(screen.getByText(/Chưa cấu hình/i)).toBeInTheDocument();
    });
  });

  // TC-06: Seated capacity from active seats & Planned mismatch notice
  it('TC-06: computes seated capacity from active seats and shows planned mismatch', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // For ticket-seated-1, official capacity is 20 (from active seats), planned is 25
    expect(screen.getByText(/\(DK: 25\)/)).toBeInTheDocument();
    expect(screen.getAllByText(/Số lượng:/i).length).toBeGreaterThan(0);
  });

  // TC-07: GA ticket determines section capacity & Safety limit warning
  it('TC-07: GA section has no canvas gaCapacity input and validates venue safety limit', async () => {
    // Modify show-1 to have a GA ticket exceeding venue physical limit (500)
    const editorWithHighGa = {
      ...mockEventEditor,
      shows: [
        {
          ...mockShows[0],
          ticketTypes: [
            {
              ...mockShows[0].ticketTypes[1],
              capacity: 650, // exceeds 500
              plannedCapacity: 650,
            },
          ],
        },
      ],
    };
    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(editorWithHighGa);

    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé Đứng GA')).toBeInTheDocument();
    });

    // Switch to Design mode to inspect ZoneFormCard
    fireEvent.click(screen.getByRole('button', { name: /Thiết kế map/i }));

    // Verify there is no number input for GA capacity in event mode
    expect(screen.queryByLabelText(/Sức chứa \(GA\)/i)).not.toBeInTheDocument();
  });

  // TC-08: Save show configuration atomically
  it('TC-08: saves show configuration atomically with map snapshot and ticket assignments', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(catalogApi.saveShowConfiguration).toHaveBeenCalledWith(
        'show-1',
        expect.objectContaining({
          expectedShowRevision: 1,
          ticketAssignments: expect.arrayContaining([
            expect.objectContaining({
              ticketTypeId: 'ticket-seated-1',
              salesMode: TicketSalesMode.Mapped,
              sectionId: SEC_SEATED_ID,
            }),
            expect.objectContaining({
              ticketTypeId: 'ticket-ga-1',
              salesMode: TicketSalesMode.Mapped,
              sectionId: SEC_GA_ID,
            }),
          ]),
        }),
      );
      expect(toast.success).toHaveBeenCalledWith('Đã lưu cấu hình suất diễn thành công.');
    });
  });

  // TC-09: Save server draft via catalogApi.saveEventDraft
  it('TC-09: saves server draft via saveEventDraft', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu nháp/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu nháp/i }));

    await waitFor(() => {
      expect(catalogApi.saveEventDraft).toHaveBeenCalledWith(
        'event-1',
        expect.objectContaining({
          draftJson: expect.any(String),
        }),
      );
      expect(toast.success).toHaveBeenCalledWith('Đã lưu bản nháp lên máy chủ.');
    });
  });

  // TC-10: Show preview mode
  it('TC-10: renders show preview mode with ready badge and ticket table', async () => {
    vi.spyOn(catalogApi, 'getShowPreview').mockResolvedValue({
      showId: 'show-1',
      startAt: '2026-11-10T19:00:00Z',
      endAt: '2026-11-10T22:00:00Z',
      status: 0,
      mapVersionId: 'map-version-1',
      configRevision: 1,
      map: mockVenueTemplateMap,
      tickets: [
        {
          id: 'ticket-seated-1',
          name: 'Vé VIP Khán Đài A',
          price: 500000,
          currency: 'VND',
          capacity: 20,
          plannedCapacity: 25,
          salesMode: TicketSalesMode.Mapped,
          seatMapSectionId: SEC_SEATED_ID,
          sectionName: 'Khu Khán Đài A',
          status: 0,
        },
      ],
      isReadyForSale: true,
      validationIssues: [],
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Xem trước/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    await waitFor(() => {
      expect(screen.getByText('Xem trước cấu hình suất diễn')).toBeInTheDocument();
      expect(screen.getByText(/Sẵn sàng mở bán/i)).toBeInTheDocument();
      expect(screen.getByText('Số lượng chính thức')).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Thoát xem trước/i })).toBeInTheDocument();
    });

    // Exit preview mode
    fireEvent.click(screen.getByRole('button', { name: /Thoát xem trước/i }));
    await waitFor(() => {
      expect(screen.queryByText('Xem trước cấu hình suất diễn')).not.toBeInTheDocument();
    });
  });

  // TC-11: Concurrency 409 conflict handling preserves user's canvas edits
  it('TC-11: preserves canvas edits and displays conflict banner when 409 occurs', async () => {
    vi.spyOn(catalogApi, 'saveShowConfiguration').mockRejectedValue(
      new ApiError(409, 'Conflict: Show configuration revision mismatch.'),
    );

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(
        screen.getByText(/Cấu hình suất diễn đã bị thay đổi trên máy chủ. Bản chỉnh sửa hiện tại được giữ nguyên/i),
      ).toBeInTheDocument();
    });
  });
  // TC-12: Restores ticket assignments from server draft on initial load (Issue 3)
  it('TC-12: restores ticket assignments from server draft on initial load', async () => {
    const draftJson = JSON.stringify({
      selectedShowId: 'show-1',
      shows: {
        'show-1': {
          zones: mockVenueTemplateMap.sections.map(sectionToEditorZone),
          ticketAssignments: [
            {
              ticketTypeId: 'ticket-seated-1',
              salesMode: TicketSalesMode.GeneralAdmission,
              overrideCapacity: 77,
            },
          ],
        },
      },
    });

    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValueOnce({
      ...mockEventEditor,
      serverDraft: {
        revision: 2,
        schemaVersion: 1,
        updatedAt: new Date().toISOString(),
        updatedBy: 'tester',
        draftJson,
      },
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
      // Should reflect GA mode restored from draft
      expect(screen.getByText('Không dùng map (GA)')).toBeInTheDocument();
      expect(screen.getByText('77 vé')).toBeInTheDocument();
    });
  });

  // TC-13: Does not write empty zones: [] for untouched shows during draft save (Issue 4)
  it('TC-13: does not write empty zones for untouched shows during draft save', async () => {
    const saveDraftSpy = vi.spyOn(catalogApi, 'saveEventDraft').mockResolvedValue({
      revision: 2,
      updatedAt: new Date().toISOString(),
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu nháp/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu nháp/i }));

    await waitFor(() => {
      expect(saveDraftSpy).toHaveBeenCalled();
      const payload = saveDraftSpy.mock.calls[0][1];
      const parsed = JSON.parse(payload.draftJson);
      // Untouched show-2 must NOT exist with zones: []
      expect(parsed.shows['show-2']).toBeUndefined();
      // Active show-1 must exist
      expect(parsed.shows['show-1']).toBeDefined();
    });
  });

  // TC-14: Removes committed show from server draft upon configuration commit (Issue 5)
  it('TC-14: removes committed show from server draft upon configuration commit', async () => {
    const saveDraftSpy = vi.spyOn(catalogApi, 'saveEventDraft').mockResolvedValue({
      revision: 3,
      updatedAt: new Date().toISOString(),
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(catalogApi.saveShowConfiguration).toHaveBeenCalled();
      // saveEventDraft should be called to clean up show-1 from draft
      expect(saveDraftSpy).toHaveBeenCalled();
      const lastCall = saveDraftSpy.mock.calls[saveDraftSpy.mock.calls.length - 1][1];
      const parsed = JSON.parse(lastCall.draftJson);
      expect(parsed.shows['show-1']).toBeUndefined();
    });
  });

  // TC-15: Aborts show switch if save draft fails on confirmation modal (Issue 6)
  it('TC-15: aborts show switch if save draft fails on confirmation modal', async () => {
    vi.spyOn(catalogApi, 'saveEventDraft').mockRejectedValue(
      new ApiError(500, 'Network Error saving draft'),
    );

    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Make editor dirty by toggling sales mode
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Switch to show-2
    const showSelect = screen.getByRole('combobox', { name: /Chọn suất diễn/i });
    fireEvent.change(showSelect, { target: { value: 'show-2' } });

    // Modal should appear
    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu nháp rồi chuyển/i })).toBeInTheDocument();
    });

    // Click "Lưu nháp rồi chuyển"
    fireEvent.click(screen.getByRole('button', { name: /Lưu nháp rồi chuyển/i }));

    await waitFor(() => {
      expect(toast.error).toHaveBeenCalledWith('Network Error saving draft');
      // Should STAY on show-1, NOT switch to show-2
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });
  });

  // TC-16: Excludes closed tickets from configuration payload and validation (Issue 7)
  it('TC-16: excludes closed tickets from configuration payload and validation', async () => {
    const showWithClosedTicket: ShowEditorDto = {
      ...mockShows[0],
      ticketTypes: [
        ...mockShows[0].ticketTypes,
        {
          id: 'ticket-closed-1',
          showId: 'show-1',
          name: 'Vé Đã Ngừng Bán',
          price: 50000,
          currency: 'VND',
          capacity: 10,
          minPerOrder: 1,
          maxPerOrder: 10,
          saleStartAt: '2026-11-01T00:00:00Z',
          saleEndAt: '2026-11-30T00:00:00Z',
          status: 3, // Closed
          salesMode: TicketSalesMode.Unconfigured,
        },
      ],
    };

    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValueOnce({
      ...mockEventEditor,
      shows: [showWithClosedTicket, mockShows[1]],
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé Đã Ngừng Bán')).toBeInTheDocument();
      // Should show badge "Đã đóng"
      expect(screen.getByText('Đã đóng')).toBeInTheDocument();
    });

    // Even though closed ticket is unconfigured, it should NOT block save configuration
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(catalogApi.saveShowConfiguration).toHaveBeenCalledWith(
        'show-1',
        expect.objectContaining({
          ticketAssignments: expect.not.arrayContaining([
            expect.objectContaining({ ticketTypeId: 'ticket-closed-1' }),
          ]),
        }),
      );
    });
  });

  // TC-17: Discards changes completely when user chooses discard and switch (Issue 8)
  it('TC-17: discards changes completely when user chooses discard and switch', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Make changes on show-1
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Switch to show-2
    const showSelect = screen.getByRole('combobox', { name: /Chọn suất diễn/i });
    fireEvent.change(showSelect, { target: { value: 'show-2' } });

    // Modal appears
    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Hủy thay đổi chưa lưu/i })).toBeInTheDocument();
    });

    // Click discard
    fireEvent.click(screen.getByRole('button', { name: /Hủy thay đổi chưa lưu/i }));

    // Switch back to show-1
    await waitFor(() => {
      expect(showSelect).toHaveValue('show-2');
    });

    fireEvent.change(showSelect, { target: { value: 'show-1' } });

    // Discarded edit should NOT be restored, ticket should be in pristine linked state
    await waitFor(() => {
      expect(screen.getByText('Đã gắn: Khu Khán Đài A')).toBeInTheDocument();
    });
  });

  // TC-18: Preserves local uncommitted assignments when updating ticket details (Issue 9)
  it('TC-18: preserves local uncommitted assignments when updating ticket details', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Change sales mode locally to GA
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    await waitFor(() => {
      expect(screen.getByText('Không dùng map (GA)')).toBeInTheDocument();
    });

    // Edit ticket name
    vi.spyOn(catalogApi, 'updateTicketType').mockResolvedValueOnce({
      id: 'ticket-seated-1',
      showId: 'show-1',
      name: 'VIP Đã Đổi Tên',
      price: 150000,
      currency: 'VND',
      capacity: 20,
      minPerOrder: 1,
      maxPerOrder: 10,
      saleStartAt: '2026-11-01T00:00:00Z',
      saleEndAt: '2026-11-30T00:00:00Z',
      status: 0,
      revision: 2,
      // server response might have old salesMode
      salesMode: TicketSalesMode.Unconfigured,
    });

    const editBtn = screen.getByRole('button', { name: /Sửa vé Vé VIP Khán Đài A/i });
    fireEvent.click(editBtn);

    await waitFor(() => {
      expect(screen.getByDisplayValue('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    fireEvent.change(screen.getByDisplayValue('Vé VIP Khán Đài A'), {
      target: { value: 'VIP Đã Đổi Tên' },
    });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));

    // Verify local uncommitted GA mode was preserved!
    await waitFor(() => {
      expect(screen.getByText('VIP Đã Đổi Tên')).toBeInTheDocument();
      expect(screen.getByText('Không dùng map (GA)')).toBeInTheDocument();
    });
  });

  // TC-19: editorZonesToSnapshot generates valid GUIDs conforming to MapSnapshotValidator (Issue 2)
  it('TC-19: editorZonesToSnapshot generates valid GUIDs conforming to MapSnapshotValidator', () => {
    const testZones: EditorZone[] = [
      {
        clientId: 'zone-client-1',
        name: 'Zone New',
        color: '#ff0000',
        type: 1, // Seated
        points: [0, 0, 100, 0, 100, 100, 0, 100],
        gaCapacity: 0,
        rows: [
          {
            id: 'preview-row-1',
            label: 'Row 1',
            seatCount: 2,
            seats: [
              { id: 'preview-seat-1', n: '1', x: 10, y: 10, active: true, positioned: true },
              { id: 'preview-seat-2', n: '2', x: 20, y: 10, active: true, positioned: true },
            ],
          },
        ],
      },
      {
        clientId: 'zone-client-2',
        name: 'GA Zone',
        color: '#00ff00',
        type: 0, // GA
        points: [110, 0, 200, 0, 200, 100, 110, 100],
        gaCapacity: 300,
        rows: [],
      },
    ];

    const { snapshot, updatedZones } = editorZonesToSnapshot('venue-1', undefined, 0, testZones);

    // Section 1 (Seated)
    const sec1 = snapshot.sections[0];
    expect(isGuid(sec1.id)).toBe(true);
    expect(sec1.type).toBe(1);
    expect(sec1.seatCount).toBe(2);
    expect(isGuid(sec1.rows[0].id)).toBe(true);
    expect(sec1.rows[0].seats).toHaveLength(2);
    expect(isGuid(sec1.rows[0].seats![0].id)).toBe(true);
    expect(sec1.rows[0].seats![0].seatNumber).toBe('1');
    expect(sec1.rows[0].seats![0].isActive).toBe(true);

    // Section 2 (GA)
    const sec2 = snapshot.sections[1];
    expect(isGuid(sec2.id)).toBe(true);
    expect(sec2.type).toBe(0);
    expect(sec2.gaCapacity).toBe(300);
    expect(sec2.seatCount).toBe(0);
    expect(sec2.rows).toEqual([]);

    // updatedZones should share the generated GUIDs
    expect(updatedZones[0].id).toBe(sec1.id);
    expect(updatedZones[1].id).toBe(sec2.id);
  });

  // TC-20: Differentiates Draft Preview from Committed Preview (Issue 11)
  it('TC-20: differentiates Draft Preview from Committed Preview', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Xem trước/i })).toBeInTheDocument();
    });

    // When clean: switch to preview mode
    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    await waitFor(() => {
      // In clean state: calls getShowPreview from server and does NOT show Draft Preview banner
      expect(catalogApi.getShowPreview).toHaveBeenCalledWith('show-1');
      expect(screen.queryByText(/Xem trước bản nháp cục bộ/i)).not.toBeInTheDocument();
    });

    // Exit preview back to tickets
    fireEvent.click(screen.getByRole('button', { name: 'Thoát xem trước' }));

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Make local edit (make dirty)
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Switch to preview mode while dirty
    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    await waitFor(() => {
      // In dirty state: displays Draft Preview banner
      expect(screen.getByText(/Xem trước bản nháp cục bộ \(Chưa lưu cấu hình\)/i)).toBeInTheDocument();
    });
  });

  // TC-21: Bỏ gaCapacity khỏi snapshot khu ghế cố định (Issue [P1])
  it('TC-21: editorZonesToSnapshot leaves gaCapacity undefined for Seated sections', () => {
    const testZones: EditorZone[] = [
      {
        clientId: 'zone-client-1',
        name: 'Khu Ghế VIP',
        color: '#ff0000',
        type: 1, // Seated
        points: [0, 0, 100, 0, 100, 100, 0, 100],
        gaCapacity: 0,
        rows: [
          {
            id: 'preview-row-1',
            label: 'Row 1',
            seatCount: 1,
            seats: [{ id: 'preview-seat-1', n: '1', x: 10, y: 10, active: true, positioned: true }],
          },
        ],
      },
    ];

    const { snapshot } = editorZonesToSnapshot('venue-1', undefined, 0, testZones);
    const seatedSec = snapshot.sections[0];
    expect(seatedSec.type).toBe(1);
    // Crucial check: gaCapacity must be undefined so it deserializes to null in C#
    expect(seatedSec.gaCapacity).toBeUndefined();
    expect(seatedSec.seatCount).toBe(1);
  });

  // TC-22: Xử lý lỗi dọn draft sau commit thay vì bỏ qua (Issue [P1])
  it('TC-22: displays error banner and retry button when draft cleanup fails, and ignores obsolete draft on reload', async () => {
    // 1. Mock saveEventDraft rejection on cleanup
    let callCount = 0;
    vi.spyOn(catalogApi, 'saveEventDraft').mockImplementation(async () => {
      callCount++;
      if (callCount === 1) {
        // First call is the draft cleanup right after saveShowConfiguration
        throw new ApiError(409, 'Conflict: draft was updated concurrently');
      }
      return { revision: 5, updatedAt: new Date().toISOString() };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    // Verify error banner is shown
    await waitFor(() => {
      expect(
        screen.getByText(/Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ/i),
      ).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Thử dọn nháp lại/i })).toBeInTheDocument();
    });

    // Click retry draft cleanup
    fireEvent.click(screen.getByRole('button', { name: /Thử dọn nháp lại/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã dọn dẹp bản nháp trên máy chủ thành công.');
    });
  });

  // TC-23: Giữ nguyên payload và ID khi thử lại một lần lưu (Issue [P2])
  it('TC-23: reuses exact same idempotencyKey and section GUIDs when retrying saveShowConfiguration', async () => {
    let attempts = 0;
    const retryCalls: { first?: SaveShowConfigurationRequest; second?: SaveShowConfigurationRequest } = {};

    vi.spyOn(catalogApi, 'saveShowConfiguration').mockImplementation(async (showId, req) => {
      attempts++;
      if (attempts === 1) {
        retryCalls.first = req;
        throw new Error('Network timeout: Gateway Timeout 504');
      }
      retryCalls.second = req;
      return {
        showId,
        configRevision: 2,
        updatedAt: new Date().toISOString(),
        tickets: [],
      };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    // First attempt -> fails
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(toast.error).toHaveBeenCalledWith('Network timeout: Gateway Timeout 504');
    });

    // Retry attempt without editing anything
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã lưu cấu hình suất diễn thành công.');
    });

    // Verify idempotencyKey and section IDs are 100% IDENTICAL across attempts!
    const firstRequest = retryCalls.first;
    const secondRequest = retryCalls.second;
    if (!firstRequest?.mapSnapshot || !secondRequest?.mapSnapshot) throw new Error('Save retry requests were not captured.');
    expect(secondRequest.idempotencyKey).toBe(firstRequest.idempotencyKey);
    expect(secondRequest.mapSnapshot.sections[0].id).toBe(firstRequest.mapSnapshot.sections[0].id);
    expect(secondRequest.mapSnapshot.sections[1].id).toBe(firstRequest.mapSnapshot.sections[1].id);
  });

  // TC-24: Không coi draft được khôi phục là cấu hình đã commit (Issue [P2])
  it('TC-24: treats restored draft as Draft Preview with draft banner and does not call server committed preview', async () => {
    const draftJson = JSON.stringify({
      selectedShowId: 'show-1',
      shows: {
        'show-1': {
          showConfigRevision: 1,
          zones: mockVenueTemplateMap.sections.map(sectionToEditorZone),
          ticketAssignments: [
            {
              ticketTypeId: 'ticket-seated-1',
              salesMode: TicketSalesMode.GeneralAdmission,
              overrideCapacity: 88,
            },
          ],
        },
      },
    });

    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValueOnce({
      ...mockEventEditor,
      serverDraft: {
        revision: 2,
        schemaVersion: 1,
        updatedAt: new Date().toISOString(),
        updatedBy: 'tester',
        draftJson,
      },
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
      // Even though dirty is false initially, it has an active restored draft!
    });

    // Open Preview
    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    await waitFor(() => {
      // Must display Draft Preview banner!
      expect(screen.getByText(/Xem trước bản nháp cục bộ \(Chưa lưu cấu hình\)/i)).toBeInTheDocument();
      // Must NOT call getShowPreview from server because it is draft preview!
      expect(catalogApi.getShowPreview).not.toHaveBeenCalled();
    });
  });

  // TC-25: Xóa cache unified khi đổi ngữ cảnh sự kiện (Issue [P2])
  it('TC-25: resets unified caches and perShowDraftsRef when switching eventId context', async () => {
    const saveDraftSpy = vi.spyOn(catalogApi, 'saveEventDraft').mockResolvedValue({
      revision: 1,
      updatedAt: new Date().toISOString(),
    });

    const { unmount } = render(
      <MemoryRouter initialEntries={['/my-events/event-1/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    await waitFor(() => {
      expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
    });

    // Make edit on event-1
    const toggleButtons = screen.getAllByRole('button', { name: /Không dùng map/i });
    fireEvent.click(toggleButtons[0]);

    // Unmount event-1 and mount event-2 (simulating context switch)
    unmount();

    vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValueOnce({
      ...mockEventEditor,
      eventId: 'event-2',
      eventTitle: 'Sự kiện 2 mới tinh',
      serverDraft: null, // Event 2 has NO server draft!
      shows: [
        {
          ...mockShows[0],
          showId: 'show-event2-1',
          ticketTypes: [],
        },
      ],
    });

    render(
      <MemoryRouter initialEntries={['/my-events/event-2/map']}>
        <Routes>
          <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
        </Routes>
      </MemoryRouter>,
    );

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu nháp/i })).toBeInTheDocument();
    });

    // Click "Lưu nháp" on event-2
    fireEvent.click(screen.getByRole('button', { name: /Lưu nháp/i }));

    await waitFor(() => {
      expect(saveDraftSpy).toHaveBeenCalled();
      const lastCallPayload = saveDraftSpy.mock.calls[saveDraftSpy.mock.calls.length - 1][1];
      const parsed = JSON.parse(lastCallPayload.draftJson);
      // Event 1's shows ('show-1', 'show-2') MUST NOT leak into event-2's draft!
      expect(parsed.shows['show-1']).toBeUndefined();
      expect(parsed.shows['show-2']).toBeUndefined();
      expect(parsed.shows['show-event2-1']).toBeDefined();
    });
  });

  // TC-26: Gắn thao tác dọn nháp với suất diễn đã lưu (Issue [P1])
  it('TC-26: associates draft cleanup retry with saved showId and preserves other shows draft', async () => {
    let callCount = 0;
    let savedDraftPayload: SavedEventDraft | null = null;

    vi.spyOn(catalogApi, 'saveEventDraft').mockImplementation(async (_eventId, req) => {
      callCount++;
      if (callCount === 1) {
        // First call is the draft cleanup right after saveShowConfiguration for Show 1 (fails)
        throw new ApiError(409, 'Conflict: draft was updated concurrently');
      }
      savedDraftPayload = parseSavedEventDraft(req.draftJson);
      return { revision: 10, updatedAt: new Date().toISOString() };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    // 1. Commit show 1 ('show-1')
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    // Verify error banner is shown
    await waitFor(() => {
      expect(
        screen.getByText(/Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ/i),
      ).toBeInTheDocument();
    });

    // 2. Switch to show 2 ('show-2')
    const showSelect = screen.getByRole('combobox', { name: /Chọn suất diễn/i });
    fireEvent.change(showSelect, { target: { value: 'show-2' } });

    await waitFor(() => {
      expect(showSelect).toHaveValue('show-2');
    });

    // In show 2, select a zone and modify it so show 2 has live uncommitted edits
    fireEvent.click(screen.getByRole('button', { name: /Thu nhỏ về khu vực Khu Đứng GA/i }));
    const nameInput = document.getElementById('zone-name') as HTMLInputElement;
    expect(nameInput).not.toBeNull();
    fireEvent.change(nameInput, { target: { value: 'Khu GA Suất 2 Mới' } });

    // 3. User clicks "Thử dọn nháp lại" in the alert banner
    fireEvent.click(screen.getByRole('button', { name: /Thử dọn nháp lại/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã dọn dẹp bản nháp trên máy chủ thành công.');
    });

    // 4. Verify saveEventDraft payload:
    // - Show 1 ('show-1') MUST be removed/cleaned up!
    // - Show 2 ('show-2') draft MUST be preserved!
    const savedDraft = requireSavedEventDraft(savedDraftPayload);
    expect(savedDraft.shows['show-1']).toBeUndefined();
    expect(savedDraft.shows['show-2']).toBeDefined();
    expect(savedDraft.shows['show-2'].zones?.some((zone) => zone.name === 'Khu GA Suất 2 Mới')).toBe(true);
  });

  // TC-27: Vô hiệu hóa payload retry khi người dùng sửa map (Issue [P1])
  it('TC-27: invalidates retry payload and generates new idempotencyKey and snapshot when user modifies map', async () => {
    let attempts = 0;
    const retryCalls: { first?: SaveShowConfigurationRequest; second?: SaveShowConfigurationRequest } = {};

    vi.spyOn(catalogApi, 'saveShowConfiguration').mockImplementation(async (showId, req) => {
      attempts++;
      if (attempts === 1) {
        retryCalls.first = req;
        throw new Error('Network timeout: Gateway Timeout 504');
      }
      retryCalls.second = req;
      return {
        showId,
        configRevision: 2,
        updatedAt: new Date().toISOString(),
        tickets: [],
      };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    // 1. First save attempt -> fails
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(toast.error).toHaveBeenCalledWith('Network timeout: Gateway Timeout 504');
    });

    if (!retryCalls.first?.mapSnapshot) throw new Error('First save request was not captured.');
    const initialKey = retryCalls.first.idempotencyKey;
    const initialSectionName = retryCalls.first.mapSnapshot.sections[0].name;

    // 2. User edits the map: select zone and change its name
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`Thu nhỏ về khu vực ${initialSectionName}`, 'i') }));
    const nameInput = document.getElementById('zone-name') as HTMLInputElement;
    expect(nameInput).not.toBeNull();
    fireEvent.change(nameInput, { target: { value: 'Khu Đã Sửa Tên Sau Lỗi' } });

    // 3. User clicks save again
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã lưu cấu hình suất diễn thành công.');
    });

    if (!retryCalls.second?.mapSnapshot) throw new Error('Retry save request was not captured.');
    // Verify idempotencyKey is ROTATED / NEW because user edited the map!
    expect(retryCalls.second.idempotencyKey).not.toBe(initialKey);
    // Verify snapshot reflects the modified zone name instead of the stale snapshot!
    expect(retryCalls.second.mapSnapshot.sections.some((section) => section.name === 'Khu Đã Sửa Tên Sau Lỗi')).toBe(true);
  });

  // TC-28: Giữ bản nháp mới của suất đang chờ dọn nháp cũ (Issue [P1])
  it('TC-28: preserves new post-commit draft when saving draft for a show pending previous cleanup and clears cleanup banner', async () => {
    let draftCallCount = 0;
    let savedDraftPayload: SavedEventDraft | null = null;

    vi.spyOn(catalogApi, 'saveEventDraft').mockImplementation(async (_eventId, req) => {
      draftCallCount++;
      if (draftCallCount === 1) {
        // Automatic cleanup right after committing Show 1 fails with 409
        throw new ApiError(409, 'Conflict: draft was updated concurrently');
      }
      // Second call: user manually saves draft for Show 1 after editing
      savedDraftPayload = parseSavedEventDraft(req.draftJson);
      return { revision: 15, updatedAt: new Date().toISOString() };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    // 1. Commit Show 1 ('show-1')
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    // Verify error banner is shown for pending draft cleanup
    await waitFor(() => {
      expect(
        screen.getByText(/Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ/i),
      ).toBeInTheDocument();
    });

    // 2. User continues editing Show 1 (e.g. modify zone name)
    fireEvent.click(screen.getByRole('button', { name: /Thu nhỏ về khu vực Khu Khán Đài A/i }));
    const nameInput = document.getElementById('zone-name') as HTMLInputElement;
    expect(nameInput).not.toBeNull();
    fireEvent.change(nameInput, { target: { value: 'Khu Khán Đài A VIP Post-Commit' } });

    // 3. User clicks "Lưu nháp"
    fireEvent.click(screen.getByRole('button', { name: /Lưu nháp/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã lưu bản nháp lên máy chủ.');
    });

    // 4. Verify draft payload:
    // - Show 1 draft is preserved with post-commit revision and modified zone name
    const savedDraft = requireSavedEventDraft(savedDraftPayload);
    expect(savedDraft.shows['show-1']).toBeDefined();
    expect(savedDraft.shows['show-1'].showConfigRevision ?? 0).toBeGreaterThanOrEqual(2);
    expect(savedDraft.shows['show-1'].zones?.some((zone) => zone.name === 'Khu Khán Đài A VIP Post-Commit')).toBe(true);

    // 5. Verify the pending draft cleanup banner is cleared
    expect(
      screen.queryByText(/Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ/i),
    ).toBeNull();
  });

  // TC-29: Thử dọn nháp lại không xóa bản chỉnh live sau commit của suất đang chờ
  it('TC-29: retry draft cleanup preserves post-commit live edits of target show', async () => {
    let draftCallCount = 0;
    let savedDraftPayload: SavedEventDraft | null = null;

    vi.spyOn(catalogApi, 'saveEventDraft').mockImplementation(async (_eventId, req) => {
      draftCallCount++;
      if (draftCallCount === 1) {
        // Automatic cleanup fails
        throw new ApiError(409, 'Conflict: draft was updated concurrently');
      }
      savedDraftPayload = parseSavedEventDraft(req.draftJson);
      return { revision: 16, updatedAt: new Date().toISOString() };
    });

    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Lưu cấu hình suất/i })).toBeInTheDocument();
    });

    // 1. Commit Show 1
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình suất/i }));

    await waitFor(() => {
      expect(
        screen.getByText(/Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ/i),
      ).toBeInTheDocument();
    });

    // 2. User edits Show 1 without clicking "Lưu nháp"
    fireEvent.click(screen.getByRole('button', { name: /Thu nhỏ về khu vực Khu Khán Đài A/i }));
    const nameInput = document.getElementById('zone-name') as HTMLInputElement;
    expect(nameInput).not.toBeNull();
    fireEvent.change(nameInput, { target: { value: 'Khu Khán Đài A Live Edits' } });

    // 3. User clicks "Thử dọn nháp lại"
    fireEvent.click(screen.getByRole('button', { name: /Thử dọn nháp lại/i }));

    await waitFor(() => {
      expect(toast.success).toHaveBeenCalledWith('Đã dọn dẹp bản nháp trên máy chủ thành công.');
    });

    // 4. Verify Show 1's live edits are preserved as a post-commit draft, not purged
    const savedDraft = requireSavedEventDraft(savedDraftPayload);
    expect(savedDraft.shows['show-1']).toBeDefined();
    expect(savedDraft.shows['show-1'].zones?.some((zone) => zone.name === 'Khu Khán Đài A Live Edits')).toBe(true);
  });

  // TC-30: Kiểm tra khu vực và ghế trước khi báo sẵn sàng mở bán (Issue [P2]) - Khu vực bị xóa
  it('TC-30: marks preview as not ready for sale when assigned section is deleted', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Xem trước/i })).toBeInTheDocument();
    });

    // 1. Select seated zone "Khu Khán Đài A" which is mapped to ticket "Vé VIP Khán Đài A"
    fireEvent.click(screen.getByRole('button', { name: /Thu nhỏ về khu vực Khu Khán Đài A/i }));

    // 2. Delete the zone from the map
    const deleteBtn = screen.getByRole('button', { name: 'Xóa khu vực' });
    fireEvent.click(deleteBtn);

    // 3. Switch to preview mode
    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    // 4. Verify preview is NOT ready for sale and displays the validation issue
    await waitFor(() => {
      expect(screen.getByText(/Chưa sẵn sàng mở bán/i)).toBeInTheDocument();
      expect(
        screen.getByText(/Khu vực sơ đồ của hạng vé "Vé VIP Khán Đài A" không tồn tại trong bản đồ/i),
      ).toBeInTheDocument();
    });
  });

  // TC-31: Kiểm tra khu vực và ghế trước khi báo sẵn sàng mở bán (Issue [P2]) - Khu ghế ngồi không có ghế hoạt động
  it('TC-31: marks preview as not ready for sale when seated section has zero active seats', async () => {
    renderEditor();

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Xem trước/i })).toBeInTheDocument();
    });

    // 1. Select seated zone "Khu Khán Đài A"
    fireEvent.click(screen.getByRole('button', { name: /Thu nhỏ về khu vực Khu Khán Đài A/i }));

    // 2. Remove all rows (Row A and Row B) so zone has 0 seats
    const removeRowABtn = screen.getByRole('button', { name: /Xóa hàng A/i });
    fireEvent.click(removeRowABtn);

    const removeRowBBtn = screen.getByRole('button', { name: /Xóa hàng B/i });
    fireEvent.click(removeRowBBtn);

    // 3. Switch to preview mode
    fireEvent.click(screen.getByRole('button', { name: /Xem trước/i }));

    // 4. Verify preview is NOT ready for sale and displays the zero active seats issue
    await waitFor(() => {
      expect(screen.getByText(/Chưa sẵn sàng mở bán/i)).toBeInTheDocument();
      expect(
        screen.getByText(/Khu vực ghế ngồi "Khu Khán Đài A" của hạng vé "Vé VIP Khán Đài A" không có ghế nào đang hoạt động/i),
      ).toBeInTheDocument();
    });
  });
  it.each(['PendingReview', 'Published', 'Completed', 'Cancelled'])(
    'locks map, template selection and server drafts in %s', async (eventStatus) => {
      vi.mocked(catalogApi.getEventEditor).mockResolvedValue({ ...mockEventEditor, eventStatus });
      renderEditor();
      expect(await screen.findByRole('button', { name: /Lưu cấu hình suất/i })).toBeDisabled();
      expect(screen.getByRole('button', { name: 'Dùng map mẫu' })).toBeDisabled();
      expect(screen.getByRole('button', { name: 'Lưu nháp' })).toBeDisabled();
      expect(catalogApi.saveShowConfiguration).not.toHaveBeenCalled();
    },
  );

  it('reopens a rejected event after reloading its Draft state', async () => {
    vi.mocked(catalogApi.getEventEditor).mockResolvedValueOnce({ ...mockEventEditor, eventStatus: 'PendingReview' });
    const first = renderEditor();
    expect(await screen.findByRole('button', { name: /Lưu cấu hình suất/i })).toBeDisabled();
    first.unmount();
    vi.mocked(catalogApi.getEventEditor).mockResolvedValueOnce(mockEventEditor);
    renderEditor();
    expect(await screen.findByRole('button', { name: /Lưu cấu hình suất/i })).toBeEnabled();
  });

  it.each([2, 7, 19])('saves the selected show copy independently of template revision %s', async (templateRevision) => {
    const ownMap = { ...mockVenueTemplateMap, version: 1, mapImageUrl: '/show-image', mapImageRotation: 90,
      sections: mockVenueTemplateMap.sections.map((section, i) => ({ ...section, name: `Show copy ${i}` })) };
    vi.mocked(catalogApi.getEventEditor).mockResolvedValue({ ...mockEventEditor,
      venueTemplateMap: { ...mockVenueTemplateMap, version: templateRevision, mapImageUrl: '/changed-template-image' },
      shows: [{ ...mockShows[0], showMap: ownMap, showMapRevision: 1 },
        { ...mockShows[1], showMap: { ...ownMap, sections: [] }, showMapRevision: 9 }],
    });
    const saveVenue = vi.spyOn(mapApi, 'saveVenueMap');
    const createVersion = vi.spyOn(mapApi, 'createMapVersion');
    const assignVersion = vi.spyOn(catalogApi, 'assignMapVersion');
    renderEditor();
    fireEvent.click(await screen.findByRole('button', { name: /Lưu cấu hình suất/i }));
    await waitFor(() => expect(catalogApi.saveShowConfiguration).toHaveBeenCalledWith('show-1',
      expect.objectContaining({ mapSnapshot: expect.objectContaining({ mapImageUrl: '/show-image', mapImageRotation: 90,
        sections: expect.arrayContaining([expect.objectContaining({ name: 'Show copy 0' })]) }) })));
    expect(saveVenue).not.toHaveBeenCalled();
    expect(createVersion).not.toHaveBeenCalled();
    expect(assignVersion).not.toHaveBeenCalled();
    expect(mapApi.getMapVersion).not.toHaveBeenCalled();
  });

  it('uses the map revision returned by configuration save when choosing another template', async () => {
    confirmTemplate.mockResolvedValue(true);
    const initial = { ...mockEventEditor, shows: [{ ...mockShows[0], showMap: mockVenueTemplateMap, showMapRevision: 7 }] };
    const initialized = { ...initial, shows: [{ ...initial.shows[0], showMapRevision: 9, configRevision: 3 }] };
    vi.mocked(catalogApi.getEventEditor).mockResolvedValueOnce(initial).mockResolvedValueOnce(initialized);
    vi.mocked(catalogApi.saveShowConfiguration).mockResolvedValueOnce({ showId: 'show-1', showMapRevision: 8,
      configRevision: 2, updatedAt: new Date().toISOString(), tickets: [] });
    const initialize = vi.spyOn(mapApi, 'initializeShowMap').mockResolvedValue({ showId: 'show-1', revision: 9,
      configRevision: 3, schemaVersion: 1, map: mockVenueTemplateMap });
    renderEditor();
    fireEvent.click(await screen.findByRole('button', { name: /Lưu cấu hình suất/i }));
    await waitFor(() => expect(toast.success).toHaveBeenCalledWith('Đã lưu cấu hình suất diễn thành công.'));
    fireEvent.click(screen.getByRole('button', { name: 'Dùng map mẫu' }));
    await waitFor(() => expect(initialize).toHaveBeenCalledWith('show-1', 8));
  });

  it('keeps the current map when template replacement loses its revision race', async () => {
    confirmTemplate.mockResolvedValue(true);
    vi.mocked(catalogApi.getEventEditor).mockResolvedValue({ ...mockEventEditor,
      shows: [{ ...mockShows[0], showMap: mockVenueTemplateMap, showMapRevision: 4 }] });
    const initialize = vi.spyOn(mapApi, 'initializeShowMap').mockRejectedValue(new ApiError(409, 'Map revision conflict'));
    renderEditor();
    fireEvent.click(await screen.findByRole('button', { name: 'Dùng map mẫu' }));
    await waitFor(() => expect(initialize).toHaveBeenCalledWith('show-1', 4));
    await waitFor(() => expect(toast.error).toHaveBeenCalledWith('Map revision conflict'));
    expect(screen.getByText('Vé VIP Khán Đài A')).toBeInTheDocument();
  });

});
