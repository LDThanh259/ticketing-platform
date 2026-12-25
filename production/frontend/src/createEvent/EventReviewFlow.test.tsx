import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../components/ui/Toast';
import type {
  CatalogEventDto,
  EventEditorDto,
  ShowEditorDto,
  ShowPreviewDto,
  TicketPreviewDto,
} from '../shared/catalogApi';
import type { MapSectionDto } from '../shared/mapApi';
import CreateEventPage from './CreateEventPage';

vi.mock('../shared/auth', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../shared/auth')>()),
  useAuth: () => ({
    isAuthenticated: true,
    hasPermission: () => true,
    login: vi.fn(),
    logout: vi.fn(),
  }),
}));
vi.mock('../shared/ScopedMediaImage', () => ({ default: () => null }));

const venue = { id: 'venue', name: 'Cat&Mouse Live Music' };
const showIds = ['show-1', 'show-2', 'show-3'];
const local = (day: number, time: string) => new Date('2027-03-' + day + 'T' + time).toISOString();

function showFixture(day: number, index: number): ShowEditorDto {
  const showId = 'show-' + (index + 1);
  const sections: MapSectionDto[] = ['Sát sân khấu', 'Vàng', 'Bạc', 'Sân sau'].map((name, i) => {
    const id = showId + '-zone-' + i;
    const rows = ['', 'AB', 'CD', ''][i].split('').map((rowLabel, displayOrder) => ({
      id: id + rowLabel,
      rowLabel,
      displayOrder,
      seatCount: 10,
      seats: Array.from({ length: 10 }, (_, n) => ({
        id: id + rowLabel + n,
        seatNumber: String(n + 1),
        isActive: true,
      })),
    }));
    return {
      id,
      name,
      type: rows.length ? 1 : 0,
      gaCapacity: [40, 0, 0, 60][i],
      seatCount: rows.length * 10,
      rows,
    };
  });
  return {
    showId,
    startAt: local(day, '19:30'),
    endAt: local(day, '21:30'),
    status: index === 3 ? 3 : 0,
    mapVersionId: null,
    configRevision: 1,
    showMapRevision: 1,
    showMap: { venueId: venue.id, sections },
    ticketTypes: sections.map((section, i) => ({
      id: showId + '-tier-' + i,
      showId,
      name: section.name,
      price: [550000, 850000, 650000, 350000][i],
      currency: 'VND',
      status: 0,
      revision: 2,
      capacity: section.gaCapacity || section.seatCount,
      salesMode: 2,
      seatMapSectionId: section.id,
      seatDefinitionIds: section.rows.flatMap((row) => row.seats!.map((seat) => seat.id)),
      minPerOrder: 1,
      maxPerOrder: 4,
      saleStartAt: local(10, '09:00'),
      saleEndAt: local(day, '19:00'),
    })),
  };
}

function fixture() {
  const shows = [20, 27, 31, 22].map(showFixture);
  const event: CatalogEventDto = {
    id: 'demo',
    title: 'Đêm bên sông',
    description: '<p>Ba đêm nhạc tháng Ba</p>',
    startAt: shows[0].startAt,
    endAt: shows[2].endAt,
    createdAt: local(10, '08:00'),
    updatedAt: local(10, '08:00'),
    categorySlugs: ['live-music'],
    mode: 0,
    status: 0,
    currency: 'VND',
    organizerId: 'org',
    venueId: venue.id,
    venueSnapshot: venue,
    bannerMediaId: 'cover',
    // Chỉ bản chỉnh sửa đúng phiên bản hạng vé có danh sách ghế đã gắn.
    shows: shows.map(({ showId, startAt, endAt, status, ticketTypes }) => ({
      id: showId,
      eventId: 'demo',
      startAt,
      endAt,
      status,
      mapVersionId: null,
      ticketTypes: ticketTypes.map((t) => ({ ...t, seatDefinitionIds: undefined })),
    })),
  };
  const editor: EventEditorDto = {
    eventId: event.id,
    eventTitle: event.title,
    eventStatus: 'Draft',
    venueId: venue.id,
    venueTemplateMap: shows[1].showMap,
    shows: [...shows].reverse(),
  };
  const previews: ShowPreviewDto[] = shows.map(({ showMap, ticketTypes, ...show }) => ({
    ...show,
    map: showMap ? { ...showMap } : null,
    isReadyForSale: true,
    validationIssues: [],
    tickets: ticketTypes.map(({ id, name, price, capacity, seatMapSectionId, status }) => ({
      id,
      name,
      price,
      capacity,
      seatMapSectionId,
      status,
      currency: 'VND',
      salesMode: 2,
    })),
  }));
  return { event, editor, previews };
}

function mapDraft() {
  return {
    revision: 3,
    schemaVersion: 1,
    updatedAt: local(10, '10:30'),
    updatedBy: 'org',
    draftJson: JSON.stringify({ shows: { 'show-3': { showConfigRevision: 1 } } }),
  };
}

function Destination() {
  const location = useLocation();
  return <output>{location.pathname + location.search}</output>;
}

function mount({ event, editor, previews } = fixture(), search = 'step=4') {
  const writes: string[] = [];
  const reads: string[] = [];
  const checked: string[] = [];
  const response = (data: unknown, status = 200) =>
    new Response(JSON.stringify({ success: status < 400, data }), {
      status,
      headers: { 'Content-Type': 'application/json' },
    });
  document.cookie = 'XSRF-TOKEN=test; path=/';
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init?: RequestInit) => {
      const path = new URL(url, 'http://localhost').pathname;
      if (init?.method && init.method !== 'GET') {
        writes.push(init.method + ' ' + path);
        if (path === '/api/catalog/events/demo/submit') return response({ ...event, status: 1 });
        if (path === '/api/catalog/events/demo') return response(event);
        return response(null, 405);
      }
      reads.push(path);
      if (path === '/api/v1/identity/my-organizations')
        return response([{ id: 'test-organization', displayName: 'La Maritza Show' }]);
      if (path === '/api/v1/account/profile') return response({ displayName: 'Ban tổ chức' });
      if (path === '/api/catalog/venues/mine') return response([venue]);
      if (path === '/api/catalog/events/mine/demo') return response(event);
      if (path === '/api/catalog/events/demo/editor') return response(editor);
      const id = path.match(/^\/api\/catalog\/shows\/([^/]+)\/preview$/)?.[1];
      if (id) {
        checked.push(id);
        return response(previews[showIds.indexOf(id)]);
      }
      return response(null, 404);
    })
  );
  render(
    <ToastProvider>
      <MemoryRouter initialEntries={['/edit/demo?' + search]}>
        <Routes>
          <Route
            path="/edit/:id"
            element={
              <>
                <CreateEventPage />
                <Destination />
              </>
            }
          />
          <Route path="/my-events/:eventId/map" element={<Destination />} />
          <Route path="/my-events" element={<Destination />} />
        </Routes>
      </MemoryRouter>
    </ToastProvider>
  );
  return { writes, reads, checked };
}

afterEach(() => {
  vi.unstubAllGlobals();
  document.cookie = 'XSRF-TOKEN=; max-age=0; path=/';
});

async function validate() {
  fireEvent.click(await screen.findByRole('button', { name: 'Kiểm tra điều kiện gửi' }));
}

const changeShow = (patch: Partial<ShowPreviewDto>) => (preview: ShowPreviewDto) =>
  Object.assign(preview, patch);
const changeTicket = (patch: Partial<TicketPreviewDto>) => (preview: ShowPreviewDto) =>
  Object.assign(preview.tickets[1], patch);

describe('Kiểm tra bản nháp nhiều suất', () => {
  it('mở rồi đóng bước đầu mà không đánh dấu bản nháp đã thay đổi', async () => {
    const { writes } = mount(fixture(), 'step=1');
    const close = await screen.findByRole('button', { name: 'Đóng' });
    expect(screen.getByText('Đã lưu nháp')).toBeVisible();
    fireEvent.click(close);
    expect(await screen.findByText('/my-events')).toBeVisible();
    expect(writes).toEqual([]);
  });

  it('dùng sơ đồ và ghế theo mã suất khi thiếu mapVersionId, bỏ suất hủy và kết xuất mô tả', async () => {
    const { writes, reads } = mount();
    expect(await screen.findByText('3/3 suất đã cấu hình')).toBeVisible();
    expect(screen.getByText('420 vé')).toBeVisible();
    expect(screen.getByText('300 chỗ đứng GA')).toBeVisible();
    expect(screen.getByText('120 ghế đánh số')).toBeVisible();
    expect(screen.getAllByRole('button', { name: /Đã gắn 4\/4/ })).toHaveLength(3);
    // The rich text viewer loads in a separate chunk on first use.
    expect(
      await screen.findByText('Ba đêm nhạc tháng Ba', {}, { timeout: 4000 })
    ).toBeInTheDocument();
    expect(screen.queryByText(/<p>/)).not.toBeInTheDocument();
    expect(reads).toContain('/api/catalog/events/demo/editor');
    expect(reads.some((p) => p.startsWith('/api/map/'))).toBe(false);
    expect(writes).toEqual([]);
  });

  it('không xem sơ đồ mẫu là sơ đồ đã lưu của suất thứ hai', async () => {
    const data = fixture();
    data.editor.shows.find((s) => s.showId === 'show-2')!.showMap = null;
    mount(data);
    expect(await screen.findByText('2/3 suất đã cấu hình')).toBeVisible();
    expect(screen.getByRole('button', { name: /^27 .*Chưa có sơ đồ.*Tạo sơ đồ/ })).toBeEnabled();
    expect(
      screen.queryByRole('button', { name: 'Kiểm tra điều kiện gửi' })
    ).not.toBeInTheDocument();
  });

  it('không nhập ghế từ sơ đồ có phiên bản hạng vé cũ', async () => {
    const data = fixture();
    data.editor.shows.find((s) => s.showId === 'show-2')!.ticketTypes[1].revision = 1;
    mount(data);
    expect(await screen.findByText('2/3 suất đã cấu hình')).toBeVisible();
    expect(screen.getByRole('button', { name: /^27 .*gắn 3\/4/i })).toBeEnabled();
  });

  it('chặn gửi và mở đúng suất còn bản nháp sơ đồ dù đã có đủ ghế', async () => {
    const data = fixture();
    data.editor.serverDraft = mapDraft();
    const { writes, checked } = mount(data);
    expect(await screen.findByText('2/3 suất đã cấu hình')).toBeVisible();
    expect(screen.getByRole('button', { name: /^31 .*Còn bản nháp sơ đồ/ })).toBeEnabled();
    expect(
      screen.queryByRole('button', { name: 'Kiểm tra điều kiện gửi' })
    ).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục sơ đồ suất 31/03' }));
    expect(await screen.findByText('/my-events/demo/map?showId=show-3&returnStep=4')).toBeVisible();
    expect(checked).toEqual([]);
    expect(writes).toEqual([]);
  });

  it('chỉ chuyển thao tác sửa vé sang sơ đồ ở suất còn bản nháp', async () => {
    const data = fixture();
    data.editor.serverDraft = mapDraft();
    const { writes } = mount(data, 'step=2&showId=show-3');
    const editSilver = () => screen.getByRole('button', { name: 'Chỉnh sửa vé Bạc' });
    expect(await screen.findByRole('button', { name: 'Thêm hạng vé' })).toBeDisabled();
    expect(editSilver()).toBeDisabled();
    expect(editSilver()).toHaveAccessibleDescription(/Quản lý hạng vé/);
    expect(screen.getByRole('button', { name: 'Nhân bản suất' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: /^27 .*140 vé/ }));
    expect(editSilver()).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Thêm hạng vé' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: /^31 .*140 vé/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục sơ đồ' }));
    expect(await screen.findByText('/my-events/demo/map?showId=show-3&returnStep=2')).toBeVisible();
    expect(writes).toEqual([]);
  });

  it('bỏ qua bản nháp sơ đồ cũ sau khi suất đã lưu cấu hình mới hơn', async () => {
    const data = fixture();
    data.editor.serverDraft = mapDraft();
    data.editor.shows.find((s) => s.showId === 'show-3')!.configRevision = 2;
    data.previews[2].configRevision = 2;
    const { writes, checked } = mount(data);
    expect(await screen.findByText('3/3 suất đã cấu hình')).toBeVisible();
    expect(screen.queryByText('Còn bản nháp sơ đồ')).not.toBeInTheDocument();
    await validate();
    expect(await screen.findByRole('dialog', { name: 'Gửi sự kiện để duyệt?' })).toBeVisible();
    expect(checked).toEqual(showIds);
    expect(writes).toEqual([]);
  });

  it('kiểm tra lại nếu phát sinh bản nháp sơ đồ sau khi mở bước kiểm tra', async () => {
    const data = fixture();
    const { writes, checked } = mount(data);
    expect(await screen.findByText('3/3 suất đã cấu hình')).toBeVisible();
    data.editor.serverDraft = mapDraft();
    await validate();
    expect(await screen.findByRole('alert')).toHaveTextContent('bản nháp sơ đồ đã thay đổi');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(checked).toEqual([]);
    expect(writes).toEqual([]);
  });

  it('giữ bước đang xem và mã suất đã lưu trên đường dẫn khi đổi ngày', async () => {
    const { writes } = mount(fixture(), 'step=4&showId=show-3');
    fireEvent.click(await screen.findByRole('button', { name: 'Suất diễn & vé' }));
    expect(screen.getByText('/edit/demo?step=2&showId=show-3')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /^27 .*140 vé/ }));
    expect(screen.getByText('/edit/demo?step=2&showId=show-2')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục đến cài đặt' }));
    expect(screen.getByText('/edit/demo?step=3&showId=show-2')).toBeInTheDocument();
    expect(writes).toEqual([]);
  });

  it.each([2, 4])('mở đúng sơ đồ suất 27/03 từ bước %i mà không ghi lại bản nháp', async (step) => {
    const { writes } = mount(fixture(), 'step=' + step + '&showId=show-2');
    const button = await screen.findByRole('button', {
      name: step === 4 ? /^27 .*Xem sơ đồ/ : 'Mở sơ đồ',
    });
    if (step === 4) expect(button).toHaveFocus();
    fireEvent.click(button);
    expect(
      await screen.findByText('/my-events/demo/map?showId=show-2&returnStep=' + step)
    ).toBeVisible();
    expect(writes).toEqual([]);
  });

  it('kiểm tra từng suất, cho hủy và chỉ gửi một lần khi xác nhận', async () => {
    const { writes, checked } = mount();
    await validate();
    const first = await screen.findByRole('dialog', { name: 'Gửi sự kiện để duyệt?' });
    expect(checked).toEqual(showIds);
    expect(within(first).getByText('3 suất · 420 vé')).toBeVisible();
    expect(within(first).getByText('12/12 hạng')).toBeVisible();
    expect(writes).toEqual([]);
    fireEvent.click(within(first).getByRole('button', { name: 'Quay lại kiểm tra' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await validate();
    const confirm = await screen.findByRole('dialog', { name: 'Gửi sự kiện để duyệt?' });
    expect(checked).toEqual([...showIds, ...showIds]);
    expect(writes).toEqual([]);
    fireEvent.click(within(confirm).getByRole('button', { name: 'Gửi duyệt' }));
    expect(await screen.findByRole('heading', { name: 'Đã gửi sự kiện để duyệt' })).toBeVisible();
    expect(writes).toEqual(['POST /api/catalog/events/demo/submit']);
  });

  it.each([
    [
      'suất chưa sẵn sàng',
      changeShow({ isReadyForSale: false, validationIssues: ['Thiếu hai ghế.'] }),
    ],
    ['nhầm mã suất', changeShow({ showId: 'show-1' })],
    ['nhầm địa điểm', changeShow({ map: { venueId: 'khac', sections: [] } })],
    ['suất bị hủy', changeShow({ status: 3 })],
    ['đổi phiên bản sơ đồ', changeShow({ showMapRevision: 2 })],
    ['đổi giờ bắt đầu', changeShow({ startAt: local(27, '19:45') })],
    ['đổi giờ kết thúc', changeShow({ endAt: local(27, '22:00') })],
    ['số vé thay đổi', changeTicket({ capacity: 19 })],
    ['hạng bị đóng', changeTicket({ status: 3 })],
    ['đổi chế độ bán', changeTicket({ salesMode: 1 })],
    ['đổi tiền tệ', changeTicket({ currency: 'USD' })],
    ['đổi giá', changeTicket({ price: 880000 })],
    ['đổi khu vực', changeTicket({ seatMapSectionId: 'show-2-zone-2' })],
  ] as const)('ngăn xác nhận khi bản xem trước khác bản nháp vì %s', async (_, change) => {
    const data = fixture();
    change(data.previews[1]);
    const { writes, checked } = mount(data);
    await validate();
    expect(await screen.findByRole('alert')).toHaveTextContent('27/03/2027');
    expect(checked).toEqual(['show-1', 'show-2']);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(writes).toEqual([]);
  });

  it('đưa tiêu điểm về ảnh ngang nếu mở thẳng bước kiểm tra mà chưa có ảnh', async () => {
    const data = fixture();
    delete data.event.bannerMediaId;
    const { writes, checked } = mount(data);
    await validate();
    const input = await screen.findByLabelText('Ảnh bìa ngang');
    expect(input).toHaveFocus();
    expect(input).toHaveAccessibleDescription('Tải ảnh bìa ngang để lưu bản nháp.');
    expect(checked).toEqual([]);
    expect(writes).toEqual([]);
  });
});
