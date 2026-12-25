import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import CreateEventPage from './CreateEventPage';
import { plannedSeatType } from '../map/plannedSeatType';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { ToastProvider } from '../components/ui/Toast';

// Mock map view & tiptap editor if needed
vi.mock('@tiptap/react', () => ({
  useEditor: ({ content }: { content: string }) => ({
    getHTML: () => content || '',
    commands: { setContent: vi.fn() },
    setEditable: vi.fn(),
    chain: () => ({
      focus: () => ({
        setParagraph: () => ({ run: vi.fn() }),
        toggleHeading: () => ({ run: vi.fn() }),
        setColor: () => ({ run: vi.fn() }),
        toggleBold: () => ({ run: vi.fn() }),
        toggleItalic: () => ({ run: vi.fn() }),
        toggleUnderline: () => ({ run: vi.fn() }),
        setTextAlign: () => ({ run: vi.fn() }),
        toggleBulletList: () => ({ run: vi.fn() }),
        toggleOrderedList: () => ({ run: vi.fn() }),
      }),
    }),
    isActive: () => false,
  }),
  EditorContent: () => <div data-testid="tiptap-editor" />,
}));

// Mock auth hook to authenticated organizer
vi.mock('../shared/auth', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../shared/auth')>();
  return {
    ...actual,
    useAuth: () => ({
      isAuthenticated: true,
      hasPermission: () => true,
      user: { id: 'org-user-1', name: 'Test Organizer' },
      login: vi.fn(),
      logout: vi.fn(),
    }),
  };
});

const mockEventDraft = {
  id: 'event-123',
  title: 'Hòa Nhạc Mùa Thu',
  description: '<p>Chi tiết hòa nhạc</p>',
  categorySlugs: ['music'],
  mode: 0, // Offline
  venueId: 'venue-456',
  bannerMediaId: 'banner-pc-1',
  bannerMobileMediaId: 'banner-mb-1',
  organizerName: 'Ban Tổ Chức Nhạc',
  organizerInfo: 'Đơn vị tổ chức uy tín',
  deliveryMode: 'E-Ticket',
  refundPolicy: 'Refundable',
  supportContactName: 'CSKH',
  supportContactPhone: '19001234',
  seoKeywords: 'concert, music',
  bankName: 'Vietcombank',
  bankAccountNumber: '987654321',
  bankAccountHolder: 'NGUYEN VAN A',
  bankBranch: 'CN Sai Gon',
  status: 0, // Draft
  startAt: '2026-10-15T19:00:00Z',
  endAt: '2026-10-15T22:00:00Z',
  shows: [
    {
      id: 'show-1',
      eventId: 'event-123',
      startAt: '2026-10-15T19:00:00Z',
      endAt: '2026-10-15T22:00:00Z',
      status: 0,
      ticketTypes: [
        {
          id: 'ticket-1',
          showId: 'show-1',
          name: 'Vé VIP',
          price: 500000,
          capacity: 100,
          minPerOrder: 1,
          maxPerOrder: 5,
          saleStartAt: '2026-09-01T00:00:00Z',
          saleEndAt: '2026-10-14T23:59:00Z',
          description: 'Vé khu vực trung tâm',
          status: 0,
        },
      ],
    },
  ],
};

const mockVenue = {
  id: 'venue-456',
  name: 'Nhà Hát Thành Phố',
  province: 'TP. Hồ Chí Minh',
  district: 'Quận 1',
  ward: 'Phường Bến Nghé',
  addressDetail: 'Số 7 Công Trường Lam Sơn',
};

function jsonResponse(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status >= 200 && status < 300, data }), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}



function problemResponse(status: number, message: string) {
  return new Response(
    JSON.stringify({
      type: 'https://tools.ietf.org/html/rfc7231#section-6.5.8',
      title: 'Conflict',
      status,
      message,
    }),
    {
      status,
      headers: { 'Content-Type': 'application/problem+json' },
    }
  );
}

async function uploadCover() {
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:cover') });
  setCurrentOrganizationId('org-1');
  fireEvent.change(screen.getByLabelText('Ảnh bìa ngang'), { target: { files: [new File(['cover'], 'cover.png', { type: 'image/png' })] } });
  await screen.findByText(/Đã tải ảnh bìa ngang/);
}

function renderEditPage(eventId = 'event-123') {
  return render(
    <ToastProvider>
      <MemoryRouter initialEntries={[`/edit/${eventId}`]}>
        <Routes>
          <Route path="/edit/:id" element={<CreateEventPage />} />
        </Routes>
      </MemoryRouter>
    </ToastProvider>
  );
}

function renderCreatePage() {
  sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
  return render(
    <ToastProvider>
      <MemoryRouter initialEntries={['/create']}>
        <Routes><Route path="/create" element={<CreateEventPage />} /></Routes>
      </MemoryRouter>
    </ToastProvider>,
  );
}

describe('CreateEventPage (Task C: Edit Existing Event)', () => {
  beforeEach(() => {
    // Mock default cookie and CSRF
    Object.defineProperty(document, 'cookie', {
      writable: true,
      value: 'XSRF-TOKEN=test-csrf-token',
    });
    sessionStorage.removeItem('ticketing.create-event-policy-acknowledged');
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it('requires choosing a saved venue or clicking create, then saves edited selected details as a snapshot on a new event', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.endsWith('/api/media') || url.endsWith('/api/media/cover')) return jsonResponse({ id: 'cover', ownerModule: 'Catalog', status: 3 });
      if (url.endsWith('/api/catalog/venues/mine')) return jsonResponse([mockVenue]);
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (url.endsWith('/api/catalog/events') && init?.method === 'POST') {
        return jsonResponse({ ...mockEventDraft, id: 'new-event', shows: [] });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderCreatePage();
    fireEvent.change(screen.getByPlaceholderText('Nhập tên sự kiện...'), { target: { value: 'New concert' } });
    expect(screen.getByPlaceholderText('Tên địa điểm tổ chức...')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    expect((await screen.findAllByText(/Vui lòng chọn địa điểm đã lưu hoặc bấm/)).length).toBeGreaterThan(0);
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false);

    await screen.findByRole('option', { name: new RegExp(mockVenue.name) });
    await uploadCover();
    fireEvent.change(screen.getByLabelText('Địa điểm đã lưu'), { target: { value: mockVenue.id } });
    const venueName = await screen.findByDisplayValue(mockVenue.name);
    expect(venueName).not.toBeDisabled();
    fireEvent.change(venueName, { target: { value: 'Venue snapshot for new concert' } });
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) => url.endsWith('/api/catalog/events') && init?.method === 'POST')).toBe(true));
    const write = fetchMock.mock.calls.find(([url, init]) => url.endsWith('/api/catalog/events') && init?.method === 'POST');
    expect(JSON.parse(write![1]!.body as string).venueSnapshot).toMatchObject({ id: mockVenue.id, name: 'Venue snapshot for new concert' });
    expect(fetchMock.mock.calls.some(([url, init]) => url.includes('/api/catalog/venues') && ['POST', 'PUT'].includes(init?.method ?? ''))).toBe(false);
  });

  it('in create mode, clicking create opens popup and selecting new venue populates form and select', async () => {
    const createdVenue = {
      id: 'venue-brand-new',
      name: 'Nhà hát Hòa Bình Mới',
      province: 'TP. Hồ Chí Minh',
      district: 'Quận 10',
      ward: 'Phường 12',
      addressDetail: '240 Ba Tháng Hai',
    };
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.endsWith('/api/catalog/venues/mine')) return jsonResponse([mockVenue]);
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (url.endsWith('/api/catalog/venues') && init?.method === 'POST') {
        return jsonResponse(createdVenue);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderCreatePage();

    expect(screen.queryByText('Địa điểm riêng của sự kiện')).not.toBeInTheDocument();
    expect(screen.queryByText(/Khi lưu, thông tin chỉ cập nhật vào bản chụp/)).not.toBeInTheDocument();

    const selection = screen.getByLabelText('Địa điểm đã lưu');
    expect(selection).toHaveValue('');

    fireEvent.click(screen.getByRole('button', { name: 'Tạo mới' }));
    const popup = await screen.findByRole('dialog', { name: 'Tạo địa điểm mới' });
    expect(popup).toBeInTheDocument();

    fireEvent.change(within(popup).getByLabelText(/Tên địa điểm/), { target: { value: createdVenue.name } });
    fireEvent.change(within(popup).getByLabelText(/Tỉnh \/ Thành phố/), { target: { value: createdVenue.province } });
    fireEvent.change(within(popup).getByLabelText(/Quận \/ Huyện/), { target: { value: createdVenue.district } });
    fireEvent.change(within(popup).getByLabelText(/Phường \/ Xã/), { target: { value: createdVenue.ward } });
    fireEvent.change(within(popup).getByLabelText(/Địa chỉ chi tiết/), { target: { value: createdVenue.addressDetail } });

    fireEvent.click(within(popup).getByRole('button', { name: 'Tạo địa điểm' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    expect(selection).toHaveValue(createdVenue.id);
    expect(screen.getByRole('option', { name: new RegExp(createdVenue.name) })).toBeInTheDocument();

    expect(screen.getByPlaceholderText('Tên địa điểm tổ chức...')).toHaveValue(createdVenue.name);
    expect(screen.getByPlaceholderText('Nhập tỉnh/thành phố')).toHaveValue(createdVenue.province);
    expect(screen.getByPlaceholderText('Nhập quận/huyện')).toHaveValue(createdVenue.district);
    expect(screen.getByPlaceholderText('Nhập phường/xã')).toHaveValue(createdVenue.ward);
    expect(screen.getByPlaceholderText('Số nhà, tên đường...')).toHaveValue(createdVenue.addressDetail);

    expect(screen.queryByText('Địa điểm riêng của sự kiện')).not.toBeInTheDocument();
  });

  it('creates a saved venue only after clicking create and reuses it when retrying a failed event save', async () => {
    const newVenue = { ...mockVenue, id: 'new-venue', name: 'New saved hall' };
    let writes = 0;
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse({ ...mockEventDraft, shows: [] });
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (url.endsWith('/api/catalog/venues') && init?.method === 'POST') return jsonResponse(newVenue);
      if (url.includes('/api/catalog/events/event-123') && init?.method === 'PUT') {
        writes++;
        return writes === 1 ? problemResponse(500, 'Event save failed') : jsonResponse({ ...mockEventDraft, venueId: newVenue.id, shows: [] });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderEditPage();
    fireEvent.click(await screen.findByRole('button', {name: 'Đổi địa điểm'}));
    await screen.findByDisplayValue(mockVenue.name);
    fireEvent.click(screen.getByRole('button', { name: 'Tạo mới' }));
    const popup = await screen.findByRole('dialog', { name: 'Tạo địa điểm mới' });
    fireEvent.change(within(popup).getByLabelText(/Tên địa điểm/), { target: { value: newVenue.name } });
    fireEvent.click(within(popup).getByRole('button', { name: 'Tạo địa điểm' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByLabelText('Địa điểm đã lưu')).toHaveValue(newVenue.id);
    expect(screen.getByRole('option', { name: new RegExp(newVenue.name) })).toBeInTheDocument();
    expect(screen.getByPlaceholderText('Tên địa điểm tổ chức...')).toHaveValue(newVenue.name);
    expect(writes).toBe(0);
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await screen.findAllByText(/Event save failed/);
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await waitFor(() => expect(writes).toBe(2));
    expect(fetchMock.mock.calls.filter(([url, init]) => url.endsWith('/api/catalog/venues') && init?.method === 'POST')).toHaveLength(1);
    const eventWrites = fetchMock.mock.calls.filter(([url, init]) => url.includes('/api/catalog/events/event-123') && init?.method === 'PUT');
    expect(eventWrites.every(([, init]) => JSON.parse(init!.body as string).venueId === newVenue.id)).toBe(true);
  });

  it('shows venue selection and create controls when editing a duplicated event with persisted shows', async () => {
    const nextVenue = {
      id: 'venue-next', name: 'Nhà hát mới', province: 'Đà Nẵng',
      district: 'Hải Châu', ward: 'Hải Châu I', addressDetail: 'Địa chỉ nhà hát mới',
    };
    const fetchMock = vi.fn(async (url: string, _init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse({
        ...mockEventDraft, title: 'Sự kiện nhân bản', venueSnapshot: mockVenue,
      });
      if (url.endsWith('/api/catalog/venues/mine')) return jsonResponse([mockVenue, nextVenue]);
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderEditPage();
    fireEvent.click(await screen.findByRole('button', {name: 'Đổi địa điểm'}));
    await screen.findByDisplayValue('Sự kiện nhân bản');
    await screen.findByRole('option', { name: /Nhà hát mới/ });
    const selection = screen.getByLabelText('Địa điểm đã lưu');
    expect(selection).toHaveValue(mockVenue.id);
    expect(screen.getByRole('button', { name: 'Tạo mới' })).toBeEnabled();
    fireEvent.change(selection, { target: { value: nextVenue.id } });
    for (const value of [nextVenue.name, nextVenue.province, nextVenue.district, nextVenue.ward, nextVenue.addressDetail]) {
      expect(await screen.findByDisplayValue(value)).toBeEnabled();
    }
    fireEvent.click(screen.getByRole('button', { name: 'Tạo mới' }));
    const popup = await screen.findByRole('dialog', { name: 'Tạo địa điểm mới' });
    expect(screen.getByPlaceholderText('Tên địa điểm tổ chức...')).toHaveValue(nextVenue.name);
    expect(within(popup).getByLabelText(/Tên địa điểm/)).toHaveValue('');
    fireEvent.click(within(popup).getByRole('button', { name: 'Hủy' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(selection).toHaveValue(nextVenue.id);
    expect(screen.queryByText('Địa điểm riêng của sự kiện')).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false);
  });

  it('saves venue details of a duplicated draft on the event without updating the shared venue', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse({
        ...mockEventDraft, title: 'Hòa Nhạc Mùa Thu (Bản sao)', venueSnapshot: mockVenue,
      });
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse({ ...mockEventDraft, shows: mockEventDraft.shows });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderEditPage();
    const venueName = await screen.findByDisplayValue(mockVenue.name);
    expect(venueName).not.toBeDisabled();
    fireEvent.change(venueName, { target: { value: 'Địa điểm bản sao' } });
    fireEvent.change(screen.getByDisplayValue(mockVenue.addressDetail), { target: { value: 'Địa chỉ bản sao' } });
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toBe(true));
    const eventWrite = fetchMock.mock.calls.find(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT');
    expect(JSON.parse(eventWrite![1]!.body as string).venueSnapshot).toMatchObject({
      id: mockVenue.id, name: 'Địa điểm bản sao', addressDetail: 'Địa chỉ bản sao',
    });
    expect(fetchMock.mock.calls.some(([url, init]) => url.includes('/api/catalog/venues/') && init?.method === 'PUT')).toBe(false);
    // Tài khoản nhận tiền không đổi: không gọi PUT .../payout (người không có quyền vẫn lưu được).
    expect(fetchMock.mock.calls.some(([url]) => url.includes('/payout'))).toBe(false);
  });

  it('thiếu event.payout.update: gửi lại đúng tài khoản đã tải và không gọi /payout', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/event-123/access'))
        return jsonResponse({ permissions: ['event.read', 'event.update', 'event.shows.manage'] });
      if (url.includes('/api/catalog/events/mine/event-123'))
        return jsonResponse({ ...mockEventDraft, venueSnapshot: mockVenue });
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse({ ...mockEventDraft, shows: mockEventDraft.shows });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderEditPage();
    await screen.findByDisplayValue(mockEventDraft.title);
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toBe(true));
    const eventWrite = fetchMock.mock.calls.find(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT');
    const body = JSON.parse(eventWrite![1]!.body as string);
    // Gửi lại nguyên giá trị: flag tắt thì PUT vẫn ghi các trường này, bỏ trống sẽ xóa tài khoản.
    expect(body.bankName).toBe(mockEventDraft.bankName);
    expect(body.bankAccountNumber).toBe(mockEventDraft.bankAccountNumber);
    expect(body.bankBranch).toBe(mockEventDraft.bankBranch);
    expect(fetchMock.mock.calls.some(([url]) => url.includes('/payout'))).toBe(false);
  });

  it('không kiểm tra được quyền (lỗi 500): khóa tài khoản nhưng vẫn giữ nguyên giá trị khi lưu', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/event-123/access')) return jsonResponse(null, 500);
      if (url.includes('/api/catalog/events/mine/event-123'))
        return jsonResponse({ ...mockEventDraft, venueSnapshot: mockVenue });
      if (url.includes('/api/map/venues/')) return jsonResponse(null, 404);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) return jsonResponse(mockEventDraft);
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    renderEditPage();
    await screen.findByDisplayValue(mockEventDraft.title);
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toBe(true));
    const eventWrite = fetchMock.mock.calls.find(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT');
    expect(JSON.parse(eventWrite![1]!.body as string).bankAccountNumber).toBe(mockEventDraft.bankAccountNumber);
    expect(fetchMock.mock.calls.some(([url]) => url.includes('/payout'))).toBe(false);
  });

  it('tải đúng dữ liệu sự kiện thật từ API và không hiện policy modal tạo mới', async () => {
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) {
        return jsonResponse(mockEventDraft);
      }
      if (url.includes('/api/catalog/venues/venue-456')) {
        return jsonResponse(mockVenue);
      }
      if (url.includes('/api/map/venues/')) {
        return jsonResponse({ sections: [] });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Verify title loaded
    const titleInput = await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    expect(titleInput).toBeInTheDocument();

    // Verify policy modal is NOT shown for existing event
    expect(screen.queryByText(/LƯU Ý KHI ĐĂNG TẢI SỰ KIỆN/i)).not.toBeInTheDocument();

    // Verify status banner displays Draft status
    expect(screen.getByText('Đã lưu nháp')).toBeInTheDocument();
  });

  it('dùng snapshot đã gán cho dropdown khu vực thay vì live map', async () => {
    const assignedDraft = {
      ...mockEventDraft,
      shows: [{ ...mockEventDraft.shows[0], mapVersionId: 'snapshot-1' }],
    };
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(assignedDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/versions/snapshot-1')) {
        return jsonResponse({
          venueId: 'venue-456',
          version: 3,
          sections: [{ id: 'snapshot-section', name: 'Snapshot Zone', type: 0, gaCapacity: 7, seatCount: 0, rows: [] }],
        });
      }
      if (url.includes('/api/map/venues/')) {
        return jsonResponse({
          venueId: 'venue-456',
          version: 4,
          sections: [{ id: 'live-section', name: 'Live Zone', type: 0, gaCapacity: 99, seatCount: 0, rows: [] }],
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    expect(await screen.findByDisplayValue('Hòa Nhạc Mùa Thu')).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/map/versions/snapshot-1'))).toBe(true);
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/map/venues/'))).toBe(false);

    fireEvent.click(await screen.findByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(await screen.findByTitle('Chỉnh sửa vé'));
    expect(await screen.findByRole('option', { name: /Snapshot Zone · Tự do · 7 chỗ/ })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: /Live Zone/ })).not.toBeInTheDocument();
  });

  it('cho phép nạp sơ đồ khi các suất có nhiều map version khác nhau', async () => {
    const mixedDraft = {
      ...mockEventDraft,
      shows: [
        { ...mockEventDraft.shows[0], mapVersionId: 'map-version-a' },
        { ...mockEventDraft.shows[0], id: 'show-2', mapVersionId: 'map-version-b' },
      ],
    };
    const mockMapA = {
      venueId: 'venue-456',
      version: 1,
      sections: [{ id: 'sec-a', name: 'Section A', type: 0, points: [0,0,10,0,10,10,0,10], gaCapacity: 10, rows: [] }],
    };
    const mockMapB = {
      venueId: 'venue-456',
      version: 1,
      sections: [{ id: 'sec-b', name: 'Section B', type: 0, points: [0,0,10,0,10,10,0,10], gaCapacity: 15, rows: [] }],
    };
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mixedDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/versions/map-version-a')) return jsonResponse(mockMapA);
      if (url.includes('/api/map/versions/map-version-b')) return jsonResponse(mockMapB);
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    expect(await screen.findByDisplayValue('Hòa Nhạc Mùa Thu')).toBeInTheDocument();
    expect(screen.queryByText(/nhiều map version/i)).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/map/versions/map-version-a'))).toBe(true);
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/api/map/versions/map-version-b'))).toBe(true);
  });

  it('does not show the create policy again after a page reload in the same session', async () => {
    const fetchMock = vi.fn(async (_url: string, _init?: RequestInit) => jsonResponse(null, 404));
    vi.stubGlobal('fetch', fetchMock);
    const renderCreate = () => render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <Routes><Route path="/create" element={<CreateEventPage />} /></Routes>
        </MemoryRouter>
      </ToastProvider>
    );

    const first = renderCreate();
    expect(screen.getByText(/LƯU Ý KHI ĐĂNG TẢI SỰ KIỆN/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'OK' }));
    first.unmount();

    renderCreate();
    expect(screen.queryByText(/LƯU Ý KHI ĐĂNG TẢI SỰ KIỆN/i)).not.toBeInTheDocument();
  });

  it('sends the selected banner file to the media API and renders its preview', async () => {
    const asset = { id: 'media-1', ownerModule: 'Catalog', fileName: 'banner.png', contentType: 'image/png', sizeBytes: 10, status: 3, storageKey: 'banner.png', createdAt: '' };
    const fetchMock = vi.fn(async (url: string, _init?: RequestInit) => {
      if (url.endsWith('/api/media')) return jsonResponse(asset);
      if (url.includes('/api/media/media-1')) return jsonResponse(asset);
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:banner-preview') });
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    localStorage.setItem('ticketing.currentOrganizationId', 'org-1');

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <Routes><Route path="/create" element={<CreateEventPage />} /></Routes>
        </MemoryRouter>
      </ToastProvider>
    );

    const file = new File(['banner'], 'banner.png', { type: 'image/png' });
    fireEvent.change(screen.getByLabelText('Ảnh bìa ngang'), { target: { files: [file] } });
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/api/media'))).toBe(true));
    const uploadCall = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/api/media'));
    expect(new Headers(uploadCall?.[1]?.headers).get('X-Organization-Id')).toBe('org-1');
    expect(await screen.findByAltText('PC banner')).toBeInTheDocument();
  });

  it('renders a local banner preview before rejecting files over the direct upload limit', async () => {
    const fetchMock = vi.fn(async () => jsonResponse(null, 404));
    vi.stubGlobal('fetch', fetchMock);
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:large-banner-preview') });
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    localStorage.setItem('ticketing.currentOrganizationId', 'org-1');

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <Routes><Route path="/create" element={<CreateEventPage />} /></Routes>
        </MemoryRouter>
      </ToastProvider>
    );

    const file = new File(['banner'], 'banner.png', { type: 'image/png' });
    Object.defineProperty(file, 'size', { value: 11 * 1024 * 1024 });
    fireEvent.change(screen.getByLabelText('Ảnh bìa ngang'), { target: { files: [file] } });

    expect(await screen.findByAltText('PC banner')).toBeInTheDocument();
    const calledMediaUpload = fetchMock.mock.calls.some((call) => JSON.stringify(call).includes('/api/media"'));
    expect(calledMediaUpload).toBe(false);
  });

  it('khóa sửa thời gian và nút xóa cho show đã lưu trên backend', async () => {
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Move to Step 2 (Thời gian & Loại vé)
    const nextBtn = await screen.findByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i });
    fireEvent.click(nextBtn);

    // Đã lưu thì chỉ hiển thị giờ đọc, có lối sang quản lý suất.
    expect(await screen.findByText(/Giờ diễn đã lưu/i)).toBeInTheDocument();
    expect(document.querySelector('input[type="datetime-local"]')).toBeNull();
    expect(screen.getByRole('button', { name: 'Quản lý suất' })).toBeEnabled();

    // Delete show button should be disabled
    const deleteShowBtn = screen.getByTitle(/Suất diễn đã lưu trên hệ thống không thể xóa/i);
    expect(deleteShowBtn).toBeDisabled();
  });

  it('trong modal cập nhật loại vé đã lưu: cho sửa chi tiết khi sự kiện còn nháp', async () => {
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/catalog/events/event-123/editor')) return jsonResponse({
        shows: [{ showId: 'show-1', showMap: null, ticketTypes: [] }],
        venueTemplateMap: { sections: [{ id: 'sec-1', name: 'VIP Zone', type: 0, gaCapacity: 100, rows: [] }] },
      });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Move to Step 2
    fireEvent.click(await screen.findByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Click edit ticket
    const editTicketBtn = await screen.findByTitle('Chỉnh sửa vé');
    fireEvent.click(editTicketBtn);

    // Modal opens with existing ticket notice
    expect(await screen.findByText(/chỉ được chỉnh sửa khi sự kiện còn nháp/i)).toBeInTheDocument();

    // The backend accepts ticket details while the event remains a draft.
    const nameInput = screen.getByDisplayValue('Vé VIP');
    expect(nameInput).toBeEnabled();

    const priceInput = screen.getByDisplayValue('500000');
    expect(priceInput).toBeEnabled();

    const saleStart = screen.getByLabelText('Mở bán');
    const saleEnd = screen.getByLabelText('Đóng bán');
    expect(saleStart).toBeEnabled();
    expect(saleEnd).toBeEnabled();

    // Capacity is ENABLED
    const capacityInput = screen.getByDisplayValue('100');
    expect(capacityInput).not.toBeDisabled();

    // Địa điểm có mẫu nhưng chưa có sơ đồ riêng cho suất nên chưa thể gắn khu.
    expect(document.getElementById('ticket-map-section')).toBeNull();
  });

  it('với vé mới thêm trong phiên: cho phép chỉnh sửa toàn bộ các trường', async () => {
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Move to Step 2
    fireEvent.click(await screen.findByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Click "Thêm hạng vé"
    const addTicketBtn = await screen.findByRole('button', { name: /Thêm hạng vé/i });
    fireEvent.click(addTicketBtn);

    // Modal title is "Thêm hạng vé" and no existing-ticket locked notice
    expect(await screen.findByRole('heading', { name: /Thêm hạng vé/i })).toBeInTheDocument();
    expect(screen.queryByText(/chỉ được chỉnh sửa khi sự kiện còn nháp/i)).not.toBeInTheDocument();

    // All fields are editable for new tickets
    const nameInput = screen.getByPlaceholderText(/Nhập tên loại vé/i);
    expect(nameInput).not.toBeDisabled();
    fireEvent.change(nameInput, { target: { value: 'Vé Thường' } });

    const priceInput = screen.getByPlaceholderText('0');
    expect(priceInput).not.toBeDisabled();
    fireEvent.change(priceInput, { target: { value: '200000' } });
    expect(priceInput).toHaveValue(200000);
  });

  it('khóa toàn bộ chỉnh sửa khi sự kiện đã xuất bản (status = 2)', async () => {
    const publishedEvent = {
      ...mockEventDraft,
      status: 2, // Published
    };

    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(publishedEvent);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Status banner displays Published status
    expect(await screen.findByText(/Trạng thái: Đã xuất bản \(Published\)/i)).toBeInTheDocument();

    // Title input in step 0 is disabled (via fieldset disabled)
    const titleInput = screen.getByDisplayValue('Hòa Nhạc Mùa Thu');
    expect(titleInput.closest('fieldset')).toBeDisabled();

    // Header Save & Submit buttons are disabled
    const saveBtn = screen.getByRole('button', { name: /^Lưu nháp$/ });
    expect(saveBtn).toBeDisabled();

    // Navigate to Step 2
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Adding shows and tickets are disabled
    expect(screen.getByRole('button', { name: /Thêm suất diễn/i })).toBeDisabled();
    expect(screen.getByRole('button', { name: /Thêm hạng vé/i })).toBeDisabled();
  });

  it('khóa chọn địa điểm và đổi hình thức khi sự kiện đang chờ duyệt (status = 1)', async () => {
    const pendingEvent = {
      ...mockEventDraft,
      status: 1, // PendingReview
    };

    const otherVenue = {
      id: 'venue-999',
      name: 'Nhà thi đấu khác',
      province: 'TP. Hồ Chí Minh',
    };

    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(pendingEvent);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/catalog/venues')) return jsonResponse([mockVenue, otherVenue]);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    fireEvent.click(await screen.findByRole('button', {name: 'Đổi địa điểm'}));

    // Banner PendingReview
    expect(await screen.findByText(/Trạng thái: Chờ duyệt/i)).toBeInTheDocument();

    // Select dropdown saved venue is disabled
    const venueSelect = screen.getByLabelText(/Địa điểm đã lưu/i);
    expect(venueSelect).toBeDisabled();

    // "Tạo mới" venue button is disabled
    expect(screen.getByRole('button', { name: /Tạo mới/i })).toBeDisabled();

    expect(screen.getByLabelText('Hình thức')).toBeDisabled();
  });

  it('khi backend trả 409 Conflict: hiển thị banner cảnh báo xung đột rõ ràng, không nuốt lỗi, và có nút tải lại', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return problemResponse(409, 'Event can only be modified in Draft, current status is Published.');
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');

    // Click "Lưu" to trigger update
    const saveBtn = screen.getByRole('button', { name: /^Lưu nháp$/ });
    fireEvent.click(saveBtn);

    // Conflict banner should appear with 409 details
    expect(await screen.findByText(/Xung đột dữ liệu \(409 Conflict\)/i)).toBeInTheDocument();
    expect(screen.getByText(/Event can only be modified in Draft, current status is Published./i)).toBeInTheDocument();

    // Reload button exists and can be clicked to re-fetch
    const reloadBtn = screen.getByRole('button', { name: /Tải lại dữ liệu/i });
    expect(reloadBtn).toBeInTheDocument();
    fireEvent.click(reloadBtn);

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('/api/catalog/events/mine/event-123'),
        expect.anything()
      );
    });
  });

  it('double save trước khi POST đầu tiên trả về chỉ tạo một request event', async () => {
    let releaseUpdate: (() => void) | undefined;
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return new Promise<Response>((resolve) => {
          releaseUpdate = () => resolve(jsonResponse(mockEventDraft));
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    const saveBtn = screen.getByRole('button', { name: /^Lưu nháp$/ });
    fireEvent.click(saveBtn);
    fireEvent.click(saveBtn);

    await waitFor(() => {
      expect(fetchMock.mock.calls.filter(([url, init]) =>
        String(url).includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toHaveLength(1);
    });
    releaseUpdate?.();
  });

  it('lưu nháp sự kiện và hạng vé mà không tự đồng bộ map version cho các suất (A5)', async () => {
    const createdTicketPayloads: Array<Record<string, unknown>> = [];
    const draftWithReservedTicket = {
      ...mockEventDraft,
      shows: [{
        ...mockEventDraft.shows[0],
        mapVersionId: 'snapshot-show-1',
        ticketTypes: [
          ...mockEventDraft.shows[0].ticketTypes,
          {
            name: 'Vé Bàn A',
            price: 300000,
            capacity: 10,
            minPerOrder: 1,
            maxPerOrder: 5,
            saleStartAt: '2026-09-01T00:00:00Z',
            saleEndAt: '2026-10-14T23:59:00Z',
            seatMapSectionId: 'section-1',
          },
        ],
      }],
    };
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(draftWithReservedTicket);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(draftWithReservedTicket);
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-1/ticket-types')) {
        createdTicketPayloads.push(JSON.parse(String(init.body)) as Record<string, unknown>);
        return jsonResponse({
          id: 'ticket-new-created',
          showId: 'show-1',
          name: 'Vé Bàn A',
          price: 300000,
          capacity: 10,
          minPerOrder: 1,
          maxPerOrder: 5,
          saleStartAt: '2026-09-01T00:00:00Z',
          saleEndAt: '2026-10-14T23:59:00Z',
          seatMapSectionId: 'section-1',
          salesMode: 2,
        }, 201);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu nháp$/i })[0]!);

    await waitFor(() => {
      expect(createdTicketPayloads).toHaveLength(1);
    });
    // Bỏ tự đồng bộ map: không gọi createMapVersion hay assignMapVersion
    expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/map/venues/venue-456/versions'))).toBe(false);
    expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/catalog/shows/show-1/map-version'))).toBe(false);
    expect(createdTicketPayloads[0].salesMode).toBe(2);
    expect(createdTicketPayloads[0].seatMapSectionId).toBe('section-1');
  });

  it('bỏ qua suất đã đóng: không tạo map version và không ghi hạng vé của suất đó', async () => {
    const closedShowDraft = {
      ...mockEventDraft,
      shows: [
        { ...mockEventDraft.shows[0] },
        {
          id: 'show-2',
          eventId: 'event-123',
          status: 3, // Cancelled — read-only
          startAt: '2026-10-15T14:00:00Z',
          endAt: '2026-10-15T16:00:00Z',
          mapVersionId: 'map-version-closed',
          ticketTypes: [{
            id: 'ticket-2',
            showId: 'show-2',
            name: 'Vé Bàn A',
            price: 300000,
            capacity: 10,
            minPerOrder: 1,
            maxPerOrder: 5,
            saleStartAt: '2026-09-01T00:00:00Z',
            saleEndAt: '2026-10-14T23:59:00Z',
            status: 3,
            seatMapSectionId: 'section-1',
          }],
        },
      ],
    };
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(closedShowDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(closedShowDraft);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/i }));

    await waitFor(() => {
      expect(fetchMock.mock.calls.some(([url, init]) =>
        String(url).includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toBe(true);
    });
    // Suất đã hủy không được nhận map version hay ghi hạng vé.
    expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/map/venues/venue-456/versions'))).toBe(false);
    expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/catalog/shows/show-2/'))).toBe(false);
  });

  it('báo rõ khi event offline chưa có sơ đồ venue và không gọi submit', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/venue-456')) return jsonResponse(null, 404);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(mockEventDraft);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    expect(await screen.findByText('Vé VIP')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    expect(screen.queryByRole('button', { name: /^Gửi duyệt/ })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Tạo sơ đồ suất/ })).toBeEnabled();
    expect(screen.getByText('Chưa có sơ đồ')).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url, init]) =>
      String(url).includes('/api/catalog/events/event-123/submit') && init?.method === 'POST')).toBe(false);
  });

  it('navigates to /my-events/venues when clicking Địa điểm in organizer nav', async () => {
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/venues/mine')) return jsonResponse([mockVenue]);
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <Routes>
            <Route path="/create" element={<CreateEventPage />} />
            <Route path="/my-events/venues" element={<div data-testid="venues-page">Venues Page</div>} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>,
    );

    const venuesBtn = await screen.findByRole('button', { name: /Địa điểm/i });
    fireEvent.click(venuesBtn);
    expect(await screen.findByTestId('venues-page')).toBeInTheDocument();
  });

  it('reloads available venues when ticketing:organization-changed event fires', async () => {
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    setCurrentOrganizationId('org-1');
    let callCount = 0;
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/venues/mine')) {
        callCount++;
        return jsonResponse(callCount === 1 ? [mockVenue] : [{ ...mockVenue, id: 'venue-org-2', name: 'Org 2 Venue' }]);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <CreateEventPage />
        </MemoryRouter>
      </ToastProvider>,
    );

    expect(await screen.findByRole('option', { name: /Nhà Hát Thành Phố/i })).toBeInTheDocument();

    act(() => {
      setCurrentOrganizationId('org-2');
    });

    expect(await screen.findByRole('option', { name: /Org 2 Venue/i })).toBeInTheDocument();
  });

  it('bỏ qua phản hồi Venue trễ từ organization cũ khi đổi organization liên tiếp', async () => {
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    setCurrentOrganizationId('org-1');
    let resolveOrg1!: (value: Response) => void;
    let callCount = 0;
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/venues/mine')) {
        callCount++;
        if (callCount === 1) {
          return new Promise<Response>((resolve) => {
            resolveOrg1 = resolve;
          });
        }
        return jsonResponse([{ ...mockVenue, id: 'venue-org-2', name: 'Địa điểm Org Mới' }]);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <CreateEventPage />
        </MemoryRouter>
      </ToastProvider>,
    );

    act(() => {
      setCurrentOrganizationId('org-2');
    });

    expect(await screen.findByRole('option', { name: /Địa điểm Org Mới/i })).toBeInTheDocument();

    act(() => {
      resolveOrg1(jsonResponse([{ ...mockVenue, id: 'venue-org-1', name: 'Địa điểm Org Cũ' }]));
    });

    await waitFor(() => {
      expect(screen.getByRole('option', { name: /Địa điểm Org Mới/i })).toBeInTheDocument();
    });
    expect(screen.queryByRole('option', { name: /Địa điểm Org Cũ/i })).not.toBeInTheDocument();
  });

  it('xóa Venue đang chọn nếu không thuộc organization mới khi đổi organization ở màn tạo sự kiện', async () => {
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    setCurrentOrganizationId('org-1');

    let currentOrg = 'org-1';
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/venues/mine')) {
        if (currentOrg === 'org-1') {
          return jsonResponse([{ ...mockVenue, id: 'venue-org-1', name: 'Địa điểm Org A' }]);
        }
        return jsonResponse([{ ...mockVenue, id: 'venue-org-2', name: 'Địa điểm Org B' }]);
      }
      if (url.includes('/api/map/venues/')) {
        return jsonResponse({ venueId: 'venue-org-1', version: 1, sections: [] });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/create']}>
          <CreateEventPage />
        </MemoryRouter>
      </ToastProvider>,
    );

    const venueSelect = await screen.findByLabelText(/Địa điểm đã lưu/i);
    await screen.findByRole('option', { name: /Địa điểm Org A/i });
    fireEvent.change(venueSelect, { target: { value: 'venue-org-1' } });
    expect((venueSelect as HTMLSelectElement).value).toBe('venue-org-1');

    act(() => {
      currentOrg = 'org-2';
      setCurrentOrganizationId('org-2');
    });

    await waitFor(() => {
      expect(screen.getByRole('option', { name: /Địa điểm Org B/i })).toBeInTheDocument();
    });
    expect(screen.queryByRole('option', { name: /Địa điểm Org A/i })).not.toBeInTheDocument();
    expect((venueSelect as HTMLSelectElement).value).toBe('');
  });

  it('giới hạn dropdown khu vực theo snapshot của suất đang sửa', async () => {
    const twoShowDraft = {
      ...mockEventDraft,
      shows: [
        { ...mockEventDraft.shows[0], id: 'show-1', mapVersionId: 'snapshot-a' },
        {
          ...mockEventDraft.shows[0],
          id: 'show-2',
          startAt: '2026-10-16T19:00:00Z',
          endAt: '2026-10-16T22:00:00Z',
          mapVersionId: 'snapshot-b',
          ticketTypes: [{
            ...mockEventDraft.shows[0].ticketTypes[0],
            id: 'ticket-2',
            showId: 'show-2',
            name: 'Vé Suất 2',
          }],
        },
      ],
    };
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(twoShowDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/versions/snapshot-a')) {
        return jsonResponse({
          venueId: 'venue-456',
          version: 1,
          sections: [{ id: 'sec-shared', name: 'Khu Chung', type: 0, gaCapacity: 50, rows: [] }],
        });
      }
      if (url.includes('/api/map/versions/snapshot-b')) {
        return jsonResponse({
          venueId: 'venue-456',
          version: 2,
          sections: [
            { id: 'sec-shared', name: 'Khu Chung', type: 0, gaCapacity: 120, rows: [] },
            { id: 'sec-only-b', name: 'Khu Riêng Suất 2', type: 0, gaCapacity: 30, rows: [] },
          ],
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Edit ticket on show-1: should only see Khu Chung (50 chỗ), NOT Khu Riêng Suất 2 or 120 chỗ
    const editButtons = await screen.findAllByTitle('Chỉnh sửa vé');
    fireEvent.click(editButtons[0]!);
    expect(await screen.findByRole('option', { name: /Khu Chung · Tự do · 50 chỗ/ })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: /Khu Riêng Suất 2/ })).not.toBeInTheDocument();
  });

  it('cho phép chọn một phần ghế trong khu ghế cố định và gửi seatDefinitionIds khi lưu', async () => {
    const seatedSection = {
      id: 'sec-seated',
      name: 'Khu Ghế VIP',
      type: 1,
      seatCount: 2,
      rows: [{
        id: 'row-a',
        rowLabel: 'A',
        seatCount: 2,
        seats: [
          { id: 'seat-a1', seatNumber: '1', isActive: true },
          { id: 'seat-a2', seatNumber: '2', isActive: true },
        ],
      }],
    };
    const draftWithShow = {
      ...mockEventDraft,
      shows: [{ ...mockEventDraft.shows[0], mapVersionId: 'snapshot-seated' }],
    };
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(draftWithShow);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/versions/snapshot-seated')) {
        return jsonResponse({ venueId: 'venue-456', version: 1, sections: [seatedSection] });
      }
      if (url.includes('/api/map/venues/venue-456')) {
        return jsonResponse({ venueId: 'venue-456', version: 1, sections: [seatedSection] });
      }
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(draftWithShow);
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-1/ticket-types')) {
        const body = JSON.parse(String(init.body));
        return jsonResponse({
          id: 'ticket-seated-1',
          showId: 'show-1',
          ...body,
        }, 201);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    fireEvent.click(await screen.findByRole('button', { name: /Thêm hạng vé/i }));
    fireEvent.change(screen.getByPlaceholderText(/Nhập tên loại vé/i), { target: { value: 'Vé Hàng A' } });
    fireEvent.change(screen.getByLabelText(/Khu vực sơ đồ ghế/i), { target: { value: 'sec-seated' } });

    // Uncheck seat A-2 so only A-1 remains selected
    const seatA2 = await screen.findByText('A-2');
    fireEvent.click(seatA2);

    // Save ticket in modal
    fireEvent.click(screen.getByRole('button', { name: 'Lưu hạng vé' }));

    // Click top header Save to persist draft
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu nháp$/ })[0]!);

    await waitFor(() => {
      const postCall = fetchMock.mock.calls.find(
        ([url, init]) => String(url).includes('/api/catalog/shows/show-1/ticket-types') && init?.method === 'POST',
      );
      expect(postCall).toBeTruthy();
      const payload = JSON.parse(String(postCall?.[1]?.body));
      expect(payload.seatMapSectionId).toBe('sec-seated');
      expect(payload.seatDefinitionIds).toEqual(['seat-a1']);
      expect(payload.capacity).toBe(1);
    });
  });

  it('giữ liên kết khu vực mới của hạng vé đã lưu sau khi gỡ liên kết cũ lúc đổi Venue', async () => {
    const oldVenue = { ...mockVenue, id: 'venue-old', name: 'Nhà Hát Cũ' };
    const newVenue = { ...mockVenue, id: 'venue-new', name: 'Nhà Hát Mới' };
    const draftWithLinkedTicket = {
      ...mockEventDraft,
      venueId: 'venue-new',
      shows: [{
        ...mockEventDraft.shows[0],
        mapVersionId: undefined,
        ticketTypes: [{
          ...mockEventDraft.shows[0].ticketTypes[0],
          id: 'ticket-1',
          revision: 2,
          seatMapSectionId: 'sec-old',
        }],
      }],
    };
    const newVenueMap = {
      venueId: 'venue-new',
      version: 1,
      sections: [{ id: 'sec-new', name: 'Khu Mới', type: 0, gaCapacity: 80, rows: [] }],
    };

    const ticketPutPayloads: Array<Record<string, unknown>> = [];
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(draftWithLinkedTicket);
      if (url.includes('/api/catalog/events/event-123/editor')) return jsonResponse({
        eventId: 'event-123',
        shows: [{ showId: 'show-1', showMap: newVenueMap, ticketTypes: draftWithLinkedTicket.shows[0].ticketTypes }],
      });
      if (url.includes('/api/catalog/venues/mine')) return jsonResponse([oldVenue, newVenue]);
      if (url.includes('/api/catalog/venues/venue-new')) return jsonResponse(newVenue);
      if (url.includes('/api/map/venues/venue-new/versions') && init?.method === 'POST') {
        return jsonResponse({
          versionId: 'ver-new-1',
          venueId: 'venue-new',
          versionNumber: 1,
          schemaVersion: 1,
          createdAt: '2026-09-20T00:00:00Z',
        }, 201);
      }
      if (url.includes('/api/map/venues/venue-new')) return jsonResponse(newVenueMap);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(draftWithLinkedTicket);
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-1/map-version')) {
        return jsonResponse({ ...draftWithLinkedTicket.shows[0], mapVersionId: 'ver-new-1' });
      }
      if (init?.method === 'PUT' && url.includes('/api/catalog/ticket-types/ticket-1')) {
        const body = JSON.parse(String(init.body)) as Record<string, unknown>;
        ticketPutPayloads.push(body);
        return jsonResponse({
          ...draftWithLinkedTicket.shows[0].ticketTypes[0],
          seatMapSectionId: body.seatMapSectionId ?? null,
          capacity: body.capacity ?? 100,
          revision: Number(body.expectedRevision ?? 2) + 1,
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');

    // Step 2: select new section 'sec-new' for existing ticket-1 (which was persisted with 'sec-old')
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));
    fireEvent.click(await screen.findByTitle('Chỉnh sửa vé'));
    fireEvent.change(await screen.findByLabelText(/Khu vực sơ đồ ghế/i), { target: { value: 'sec-new' } });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu hạng vé' }));

    // Click header Save
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu nháp$/ })[0]!);

    await waitFor(() => {
      expect(ticketPutPayloads).toHaveLength(1);
    });
    // Direct update: preserves section assignment and sends salesMode without forced unlinking
    expect(ticketPutPayloads[0]?.seatMapSectionId).toBe('sec-new');
    expect(ticketPutPayloads[0]?.expectedRevision).toBe(2);
    expect(ticketPutPayloads[0]?.salesMode).toBe(2);
  });
});

  it('TC-01: Tạo sự kiện với suất và vé chưa có map, bấm "Tạo sơ đồ" lưu vé Unconfigured và điều hướng', async () => {
    let createdEventPayload: Record<string, unknown> | null = null;
    let createdShowPayload: Record<string, unknown> | null = null;
    const createdTicketPayloads: Array<Record<string, unknown>> = [];
    const eventId = 'new-event-tc01';

    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.endsWith('/api/media') || url.endsWith('/api/media/cover')) return jsonResponse({ id: 'cover', ownerModule: 'Catalog', status: 3 });
      if (url.includes('/api/catalog/venues/mine')) return jsonResponse([mockVenue]);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/venue-456')) return jsonResponse({ venueId: 'venue-456', version: 1, sections: [] });
      if (init?.method === 'POST' && url.includes('/api/catalog/events') && !url.includes('/shows')) {
        createdEventPayload = JSON.parse(String(init.body));
        return jsonResponse({
          id: eventId,
          title: String(createdEventPayload?.title ?? ''),
          status: 0,
          mode: 0,
          venueId: 'venue-456',
          shows: [],
        }, 201);
      }
      if (init?.method === 'POST' && url.includes(`/api/catalog/events/${eventId}/shows`)) {
        createdShowPayload = JSON.parse(String(init.body));
        return jsonResponse({
          id: 'show-tc01-1',
          eventId,
          startAt: String(createdShowPayload?.startAt ?? ''),
          endAt: String(createdShowPayload?.endAt ?? ''),
          status: 0,
          ticketTypes: [],
        }, 201);
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-tc01-1/ticket-types')) {
        const payload = JSON.parse(String(init.body));
        createdTicketPayloads.push(payload);
        return jsonResponse({
          id: `ticket-tc01-${createdTicketPayloads.length}`,
          showId: 'show-tc01-1',
          ...payload,
          status: 0,
          revision: 1,
        }, 201);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/events/new']}>
          <Routes>
            <Route path="/events/new" element={<CreateEventPage />} />
            <Route path="/my-events/:eventId/map" element={<div data-testid="map-editor-screen">Map Editor Screen</div>} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>
    );

    // Step 1: Điền thông tin cơ bản
    fireEvent.change(await screen.findByPlaceholderText('Nhập tên sự kiện...'), {
      target: { value: 'Sự kiện Chưa Map' },
    });
    await screen.findByRole('option', { name: new RegExp(mockVenue.name) });
    await uploadCover();
    fireEvent.change(screen.getByLabelText('Địa điểm đã lưu'), {
      target: { value: mockVenue.id },
    });

    // Step 2: Thêm suất diễn và vé
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Bấm Thêm suất diễn
    fireEvent.click(await screen.findByRole('button', { name: /Thêm suất diễn/i }));
    const showInputs = screen.getAllByDisplayValue('');
    const startInput = showInputs.find((el) => el.getAttribute('type') === 'datetime-local');
    if (startInput) {
      fireEvent.change(startInput, { target: { value: '2026-11-20T19:00' } });
    }
    const endInput = screen.getAllByDisplayValue('').find((el) => el.getAttribute('type') === 'datetime-local');
    if (endInput) {
      fireEvent.change(endInput, { target: { value: '2026-11-20T22:00' } });
    }

    // Tạo loại vé
    fireEvent.click(await screen.findByRole('button', { name: /Thêm hạng vé/i }));
    fireEvent.change(screen.getByPlaceholderText(/Nhập tên loại vé/i), { target: { value: 'Vé Sớm' } });
    fireEvent.click(screen.getByRole('radio', { name: 'Khu đứng GA' }));

    // Lưu vé trong modal
    fireEvent.click(screen.getByRole('button', { name: 'Lưu hạng vé' }));

    // Bấm nút "Tạo sơ đồ"
    const openMapButtons = await screen.findAllByRole('button', { name: /Tạo sơ đồ/i });
    fireEvent.click(openMapButtons[0]!);

    // Đợi lưu và điều hướng đến Map Editor
    await waitFor(() => {
      expect(screen.getByTestId('map-editor-screen')).toBeInTheDocument();
    });

    expect(createdEventPayload).toBeTruthy();
    expect(createdTicketPayloads).toHaveLength(1);
    expect(createdTicketPayloads[0].name).toBe('Vé Sớm');
    // Vé chưa gán sơ đồ được lưu ở chế độ Unconfigured (0), không tự ép về GA
    expect(createdTicketPayloads[0].salesMode).toBe(0);
    expect(createdTicketPayloads[0].seatMapSectionId).toBeUndefined();
    expect(plannedSeatType({ id: 'ticket-tc01-1', revision: 1, salesMode: 0 })).toBe('ga');
  });

  it('lưu thay đổi chế độ bán salesMode khi các trường khác giữ nguyên', async () => {
    const ticketPutPayloads: Array<Record<string, unknown>> = [];
    const draftWithUnconfiguredTicket = {
      ...mockEventDraft,
      shows: [{
        ...mockEventDraft.shows[0],
        ticketTypes: [{
          ...mockEventDraft.shows[0].ticketTypes[0],
          id: 'ticket-unconfigured-1',
          name: 'Vé Thường',
          price: 100000,
          capacity: 50,
          salesMode: 0, // Unconfigured
          seatMapSectionId: null,
          revision: 1,
        }],
      }],
    };

    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(draftWithUnconfiguredTicket);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/venue-456')) return jsonResponse({ venueId: 'venue-456', version: 1, sections: [{ id: 'sec-1', name: 'Khu A', type: 0, gaCapacity: 100, rows: [] }] });
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(draftWithUnconfiguredTicket);
      }
      if (init?.method === 'PUT' && url.includes('/api/catalog/ticket-types/ticket-unconfigured-1')) {
        ticketPutPayloads.push(JSON.parse(String(init.body)) as Record<string, unknown>);
        return jsonResponse({
          ...draftWithUnconfiguredTicket.shows[0].ticketTypes[0],
          ...ticketPutPayloads[ticketPutPayloads.length - 1],
          revision: 2,
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Mở modal sửa vé
    fireEvent.click(await screen.findByTitle('Chỉnh sửa vé'));

    // Chỉ đổi sang GA tự do, giữ nguyên tên, giá và số lượng
    fireEvent.click(screen.getByRole('radio', { name: 'Tự do, không gắn khu' }));

    // Lưu trong modal
    fireEvent.click(screen.getByRole('button', { name: 'Lưu hạng vé' }));

    // Bấm Lưu ở header
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu nháp$/i })[0]!);

    await waitFor(() => {
      expect(ticketPutPayloads).toHaveLength(1);
    });
    expect(ticketPutPayloads[0].salesMode).toBe(1); // GeneralAdmission
    expect(ticketPutPayloads[0].expectedRevision).toBe(1);
    expect(ticketPutPayloads[0].seatMapSectionId).toBeUndefined();
  });

  it('chuyển ID suất mới từ client ID sang backend ID trước khi điều hướng sang Map Editor', async () => {
    const eventId = 'event-multi-show-id';
    const show1BackendId = 'show-guid-backend-1';
    const show2BackendId = 'show-guid-backend-2';

    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.endsWith('/api/media') || url.endsWith('/api/media/cover')) return jsonResponse({ id: 'cover', ownerModule: 'Catalog', status: 3 });
      if (url.includes('/api/catalog/venues/mine')) return jsonResponse([mockVenue]);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/venue-456')) return jsonResponse({ venueId: 'venue-456', version: 1, sections: [] });
      if (init?.method === 'POST' && url.includes('/api/catalog/events') && !url.includes('/shows')) {
        return jsonResponse({
          id: eventId,
          title: 'Sự kiện 2 suất',
          status: 0,
          mode: 0,
          venueId: 'venue-456',
          shows: [],
        }, 201);
      }
      if (init?.method === 'POST' && url.includes(`/api/catalog/events/${eventId}/shows`)) {
        const body = JSON.parse(String(init.body));
        const isShow2 = body.startAt.includes('11-21');
        return jsonResponse({
          id: isShow2 ? show2BackendId : show1BackendId,
          eventId,
          startAt: body.startAt,
          endAt: body.endAt,
          status: 0,
          ticketTypes: [],
        }, 201);
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');

    const MapEditorProbe = () => {
      const location = useLocation();
      const params = new URLSearchParams(location.search);
      return <div data-testid="map-editor-screen" data-showid={params.get('showId') || ''}>Map Editor Screen</div>;
    };

    render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/events/new']}>
          <Routes>
            <Route path="/events/new" element={<CreateEventPage />} />
            <Route path="/my-events/:eventId/map" element={<MapEditorProbe />} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>
    );

    // Step 1: Cơ bản
    fireEvent.change(await screen.findByPlaceholderText('Nhập tên sự kiện...'), {
      target: { value: 'Sự kiện 2 suất' },
    });
    await screen.findByRole('option', { name: new RegExp(mockVenue.name) });
    await uploadCover();
    fireEvent.change(screen.getByLabelText('Địa điểm đã lưu'), {
      target: { value: mockVenue.id },
    });

    // Step 2: Tạo 2 suất diễn
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Suất 1
    fireEvent.click(await screen.findByRole('button', { name: /Thêm suất diễn/i }));
    const inputs1 = screen.getAllByDisplayValue('');
    const start1 = inputs1.find((el) => el.getAttribute('type') === 'datetime-local');
    if (start1) fireEvent.change(start1, { target: { value: '2026-11-20T19:00' } });
    const end1 = screen.getAllByDisplayValue('').find((el) => el.getAttribute('type') === 'datetime-local');
    if (end1) fireEvent.change(end1, { target: { value: '2026-11-20T22:00' } });

    // Suất 2
    fireEvent.click(screen.getByRole('button', { name: /Thêm suất diễn/i }));
    const inputs2 = screen.getAllByDisplayValue('');
    const start2 = inputs2.find((el) => el.getAttribute('type') === 'datetime-local');
    if (start2) fireEvent.change(start2, { target: { value: '2026-11-21T19:00' } });
    const end2 = screen.getAllByDisplayValue('').find((el) => el.getAttribute('type') === 'datetime-local');
    if (end2) fireEvent.change(end2, { target: { value: '2026-11-21T22:00' } });

    // Chỉ có một lối vào sơ đồ của suất đang chọn.
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo sơ đồ' }));

    // Chờ màn hình Map Editor xuất hiện
    const probe = await screen.findByTestId('map-editor-screen');
    expect(probe).toBeInTheDocument();

    // Xác nhận URL được điều hướng có tham số showId là show2BackendId (backend GUID), KHÔNG phải client temp id
    expect(probe).toHaveAttribute('data-showid', show2BackendId);
  });

  it('cho phép sửa số lượng vé GA và cho phép bỏ chọn GA chuyển về Chưa cấu hình khi địa điểm chưa có map', async () => {
    const ticketPutPayloads: Array<Record<string, unknown>> = [];
    const venueWithoutMap = {
      ...mockVenue,
      id: 'venue-no-map',
      name: 'Địa Điểm Chưa Map',
      hasSeatMap: false,
    };
    const draftWithGaTicket = {
      ...mockEventDraft,
      venueId: 'venue-no-map',
      shows: [{
        ...mockEventDraft.shows[0],
        ticketTypes: [{
          ...mockEventDraft.shows[0].ticketTypes[0],
          id: 'ticket-ga-1',
          name: 'Vé GA Tự Do',
          price: 150000,
          capacity: 100,
          salesMode: 1, // GeneralAdmission
          seatMapSectionId: null,
          revision: 1,
        }],
      }],
    };

    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(draftWithGaTicket);
      if (url.includes('/api/catalog/venues/venue-no-map')) return jsonResponse(venueWithoutMap);
      if (url.includes('/api/map/venues/venue-no-map')) return jsonResponse(null, 404);
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse(draftWithGaTicket);
      }
      if (init?.method === 'PUT' && url.includes('/api/catalog/ticket-types/ticket-ga-1')) {
        ticketPutPayloads.push(JSON.parse(String(init.body)) as Record<string, unknown>);
        return jsonResponse({
          ...draftWithGaTicket.shows[0].ticketTypes[0],
          ...ticketPutPayloads[ticketPutPayloads.length - 1],
          revision: 2,
        });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i }));

    // Mở modal sửa vé GA
    fireEvent.click(await screen.findByTitle('Chỉnh sửa vé'));

    // Kiểm tra ô capacity KHÔNG bị disabled (không bị khóa bởi giả giá trị __ga__)
    const capacityInput = screen.getByLabelText(/Số vé dự kiến/i) as HTMLInputElement;
    expect(capacityInput).not.toBeDisabled();
    fireEvent.change(capacityInput, { target: { value: '120' } });

    // Chọn khu GA để gắn sau, hạng sẽ về Chưa cấu hình.
    const gaRadio = screen.getByRole('radio', { name: 'Tự do, không gắn khu' });
    expect(gaRadio).toBeChecked();
    fireEvent.click(screen.getByRole('radio', { name: 'Khu đứng GA' }));
    expect(gaRadio).not.toBeChecked();

    // Lưu trong modal
    fireEvent.click(screen.getByRole('button', { name: 'Lưu hạng vé' }));

    // Bấm Lưu ở header
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu nháp$/i })[0]!);

    await waitFor(() => {
      expect(ticketPutPayloads).toHaveLength(1);
    });
    // Vé phải chuyển sang Unconfigured (0), sức chứa được cập nhật thành 120, không bị ép về GA
    expect(ticketPutPayloads[0].salesMode).toBe(0);
    expect(ticketPutPayloads[0].capacity).toBe(120);
    expect(ticketPutPayloads[0].seatMapSectionId).toBeUndefined();
  });
