import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import {
  catalogApi,
  TicketSalesMode,
  type EventEditorDto,
  type TicketTypeDto,
} from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import { ConfirmProvider } from '../components/ui/ConfirmDialog';
import MapEditorPage from './MapEditorPage';
import { zoneDraft, summarizeMap } from './showMapLayout';
import { rememberSeatType } from './plannedSeatType';
import { sectionToEditorZone } from './mapModel';

vi.mock('../components/ui/Toast', () => ({
  useToast: () => ({ success: vi.fn(), error: vi.fn() }),
}));
vi.mock('../organizer/OrganizerLayout', () => ({
  default: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));
vi.mock('react-konva', async () => {
  const { forwardRef } = await import('react');
  const Frame = forwardRef<HTMLDivElement, { children?: React.ReactNode }>(({ children }, ref) => (
    <div ref={ref}>{children}</div>
  ));
  Frame.displayName = 'Frame';
  const item = () => null;
  return { Stage: Frame, Layer: Frame, Line: item, Rect: item, Circle: item, Image: item, Text: item };
});
vi.mock('./VenueSeatingMapView', () => ({ default: () => null }));
const map: VenueMapDto = {
  venueId: 'hall',
  sections: [
    {
      id: 'floor',
      type: 0,
      name: 'Sát sân khấu',
      gaCapacity: 0,
      seatCount: 0,
      points: [0, 0, 200, 0, 200, 80, 0, 80],
      rows: [],
    },
    {
      id: 'gold',
      type: 1,
      name: 'Hạng Vàng',
      seatCount: 20,
      points: [0, 90, 200, 90, 200, 200, 0, 200],
      rows: ['A', 'B'].map((rowLabel, displayOrder) => ({
        id: rowLabel,
        rowLabel,
        displayOrder,
        seatCount: 10,
      })),
    },
  ],
};
const startAt = '2027-03-31T12:30:00Z',
  endAt = '2027-03-31T14:30:00Z';
const tickets: TicketTypeDto[] = map.sections.map((s, i) => ({
  id: s.id + '-ticket',
  showId: 'last',
  name: i ? 'Vàng' : 'GA Sát sân khấu',
  price: i ? 850000 : 550000,
  capacity: i ? 20 : 40,
  currency: 'VND',
  minPerOrder: 1,
  maxPerOrder: 4,
  saleStartAt: '2027-01-01T00:00:00Z',
  saleEndAt: startAt,
  status: 0,
  salesMode: TicketSalesMode.Mapped,
  seatMapSectionId: s.id,
  revision: 1,
}));
const event: EventEditorDto = {
  eventId: 'concert',
  eventStatus: 'Draft',
  eventTitle: 'Đêm bên sông',
  venueId: 'hall',
  venueTemplateMap: { venueId: 'hall', sections: [] },
  shows: [
    {
      showId: 'first',
      startAt: '2027-03-20T12:30:00Z',
      endAt: '2027-03-20T14:30:00Z',
      configRevision: 1,
      status: 0,
      ticketTypes: [],
    },
    {
      showId: 'last',
      startAt,
      endAt,
      configRevision: 3,
      status: 0,
      showMap: map,
      showMapRevision: 2,
      mapVersionId: 'old',
      ticketTypes: tickets,
    },
  ],
};
function Destination() {
  const loc = useLocation();
  return <p>{loc.pathname + loc.search}</p>;
}
function openEditor(step: string, data = event, showId = 'last') {
  vi.spyOn(catalogApi, 'getEventEditor').mockResolvedValue(data);
  vi.spyOn(catalogApi, 'getShowPreview').mockResolvedValue({
    showId,
    startAt,
    endAt,
    status: 0,
    configRevision: 3,
    map,
    isReadyForSale: true,
    tickets: [],
    validationIssues: [],
  });
  vi.spyOn(mapApi, 'getMapVersion').mockRejectedValue(new Error('Không dùng bản cũ'));
  render(
    <MemoryRouter
      initialEntries={['/my-events/concert/map?showId=' + showId + '&returnStep=' + step]}
    >
      <Routes>
        <Route
          path="/my-events/:eventId/map"
          element={
            <ConfirmProvider>
              <MapEditorPage />
            </ConfirmProvider>
          }
        />
        <Route path="/edit/:id" element={<Destination />} />
      </Routes>
    </MemoryRouter>
  );
}
function mockSaves() {
  const draft = vi
    .spyOn(catalogApi, 'saveEventDraft')
    .mockResolvedValue({ revision: 1, updatedAt: startAt });
  const save = vi
    .spyOn(catalogApi, 'saveShowConfiguration')
    .mockImplementation(async (showId, request) => ({
      showId,
      configRevision: request.expectedShowRevision + 1,
      updatedAt: startAt,
      tickets: request.ticketAssignments.map(({ ticketTypeId, salesMode, sectionId }) => {
        const section = request.mapSnapshot?.sections.find((s) => s.id === sectionId);
        return {
          ticketTypeId,
          salesMode,
          seatMapSectionId: sectionId,
          capacity: section?.seatCount || 40,
          allocatedSeatsCount: section?.seatCount ?? 0,
          revision: 2,
        };
      }),
    }));
  return { draft, save };
}
afterEach(() => vi.restoreAllMocks());
describe('Điều hướng và số vé của sơ đồ suất', () => {
  it('mở bản riêng của suất đã chọn, dùng số vé GA khi không có giới hạn vật lý và quay về đúng suất', async () => {
    openEditor('4');
    expect(await screen.findByTestId('show-map-preview')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Chọn suất diễn' })).toHaveValue('last');
    expect(screen.getByText(/GA\s*·\s*40 vé/)).toBeInTheDocument();
    expect(screen.getByText(/2 hạng, 60 vé/, { selector: 'span' })).toBeInTheDocument();
    expect(mapApi.getMapVersion).not.toHaveBeenCalled();
    fireEvent.click(screen.getAllByRole('button', { name: 'Về kiểm tra' })[0]);
    expect(await screen.findByText('/edit/concert?step=4&showId=last')).toBeInTheDocument();
  });
  it('quay về lịch suất từ bố cục', async () => {
    openEditor('2');
    expect(await screen.findByTestId('map-canvas-container')).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: 'Về suất diễn' })[0]);
    expect(await screen.findByText('/edit/concert?step=2&showId=last')).toBeInTheDocument();
  });
  it('mở gắn vé khi chỉ có bố cục và không cho lưu cấu hình thiếu hạng', async () => {
    openEditor('4', {
      ...event,
      shows: [
        {
          ...event.shows[1],
          ticketTypes: tickets.map((t) => ({
            ...t,
            salesMode: TicketSalesMode.Unconfigured,
            seatMapSectionId: undefined,
          })),
        },
      ],
    });
    const first = await screen.findByLabelText('Hạng vé khu Sát sân khấu');
    const save = screen.getByText('Lưu và xem trước');
    expect(save).toBeDisabled();
    fireEvent.change(first, { target: { value: tickets[0].id } });
    fireEvent.change(screen.getByLabelText('Hạng vé khu Hạng Vàng'), {
      target: { value: tickets[1].id },
    });
    expect(save).toBeEnabled();
  });
  it('không sửa nhầm suất nếu URL có showId không hợp lệ', async () => {
    openEditor('2', event, 'missing');
    expect(await screen.findByText(/Không tìm thấy suất diễn này/)).toBeInTheDocument();
    expect(screen.queryByTestId('map-canvas-container')).not.toBeInTheDocument();
  });
  it('dùng phiên bản suất mới cho cả bản nháp và cấu hình sau khi tạo, sửa, xóa vé', async () => {
    const { draft, save } = mockSaves();
    const ticket = {
      ...tickets[0],
      id: 'new',
      name: 'VIP mới',
      seatMapSectionId: undefined,
      salesMode: TicketSalesMode.Unconfigured,
    };
    vi.spyOn(catalogApi, 'createTicketType').mockResolvedValue(ticket);
    vi.spyOn(catalogApi, 'updateTicketType').mockResolvedValue({
      ...ticket,
      name: 'VIP A',
      revision: 2,
    });
    vi.spyOn(catalogApi, 'deleteTicketType').mockResolvedValue();
    openEditor('2');
    fireEvent.click(await screen.findByRole('button', { name: /Tạo vé/i }));
    fireEvent.change(screen.getByPlaceholderText(/VIP 1, Tiêu chuẩn/i), {
      target: { value: ticket.name },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo loại vé' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Sửa vé VIP mới' }));
    fireEvent.change(screen.getByDisplayValue(ticket.name), { target: { value: 'VIP A' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Xóa vé VIP A' }));
    await waitFor(() =>
      expect(screen.queryByRole('button', { name: 'Xóa vé VIP A' })).not.toBeInTheDocument()
    );
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(draft).toHaveBeenCalledOnce());
    expect(JSON.parse(draft.mock.calls[0][1].draftJson).shows.last.showConfigRevision).toBe(5);
    fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình suất' }));
    await waitFor(() =>
      expect(save).toHaveBeenCalledWith(
        'last',
        expect.objectContaining({ expectedShowRevision: 5 })
      )
    );
  });
  it('cần xác nhận khi lưu làm thay đổi nhóm ghế đã chọn và bỏ cảnh báo sau khi lưu đủ ghế', async () => {
    const { save, draft } = mockSaves();
    const partial = {
      ...tickets[1],
      capacity: 10,
      plannedCapacity: 20,
      seatDefinitionIds: Array.from({ length: 10 }, (_, i) => 'seat-' + i),
    };
    openEditor('4', {
      ...event,
      shows: [{ ...event.shows[1], ticketTypes: [tickets[0], partial] }],
    });
    expect(await screen.findByText('50 vé')).toBeInTheDocument();
    const commit = () => fireEvent.click(screen.getByRole('button', { name: 'Lưu cấu hình suất' }));
    commit();
    expect(screen.getByRole('alertdialog')).toHaveTextContent(
      '“Vàng” đang gắn 10 ghế, sau khi lưu sẽ gắn 20 ghế'
    );
    fireEvent.click(screen.getByRole('button', { name: 'Hủy' }));
    expect(save).not.toHaveBeenCalled();
    expect(draft).not.toHaveBeenCalled();
    commit();
    fireEvent.click(screen.getByRole('button', { name: 'Gắn tất cả và lưu' }));
    await waitFor(() => expect(save).toHaveBeenCalledOnce());
    expect(await screen.findByText('60 vé')).toBeInTheDocument();
    commit();
    await waitFor(() => expect(save).toHaveBeenCalledTimes(2));
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
  });
  it('ưu tiên loại chỗ đã chọn hơn tên khu khi vẽ, bỏ qua lựa chọn cũ khi vé thay đổi', () => {
    const ticket = {
      ...tickets[0],
      id: 'standing-ticket',
      name: 'Sát sân khấu',
      salesMode: TicketSalesMode.Unconfigured,
      seatMapSectionId: undefined,
    };
    rememberSeatType(ticket, 'ga');
    expect(zoneDraft([], [ticket])).toMatchObject({ type: 0, gaCapacity: 40, rows: [] });
    expect(zoneDraft([], [{ ...ticket, revision: 2 }]).type).toBe(1);
    rememberSeatType(ticket, 'seat');
    expect(zoneDraft([], [{ ...ticket, name: 'GA' }]).type).toBe(1);
    rememberSeatType(ticket);
    expect(zoneDraft([], [{ ...ticket, name: 'GA' }]).type).toBe(0);
  });
  it('tạo lưới theo lượng vé dự kiến và tách GA khỏi số ghế', () => {
    const zones = map.sections.map(sectionToEditorZone);
    expect(summarizeMap(zones, tickets)).toMatchObject({
      ga: 40,
      seats: 20,
      count: 60,
      issues: [],
    });
    expect(zoneDraft([], tickets)).toMatchObject({ type: 0, gaCapacity: 40 });
    expect(zoneDraft([zones[0]], tickets)).toMatchObject({
      type: 1,
      rows: [
        { label: 'A', seatCount: 10 },
        { label: 'B', seatCount: 10 },
      ],
    });
  });
});
