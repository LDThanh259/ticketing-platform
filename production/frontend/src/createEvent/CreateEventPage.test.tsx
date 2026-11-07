import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import CreateEventPage from './CreateEventPage';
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
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/ }));
    expect((await screen.findAllByText(/Vui lòng chọn địa điểm đã lưu hoặc bấm/)).length).toBeGreaterThan(0);
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false);

    await screen.findByRole('option', { name: new RegExp(mockVenue.name) });
    fireEvent.change(screen.getByLabelText('Địa điểm đã lưu'), { target: { value: mockVenue.id } });
    const venueName = await screen.findByDisplayValue(mockVenue.name);
    expect(venueName).not.toBeDisabled();
    fireEvent.change(venueName, { target: { value: 'Venue snapshot for new concert' } });
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/ }));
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
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/ }));
    await screen.findAllByText(/Event save failed/);
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/ }));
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
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toBe(true));
    const eventWrite = fetchMock.mock.calls.find(([url, init]) =>
      url.includes('/api/catalog/events/event-123') && init?.method === 'PUT');
    expect(JSON.parse(eventWrite![1]!.body as string).venueSnapshot).toMatchObject({
      id: mockVenue.id, name: 'Địa điểm bản sao', addressDetail: 'Địa chỉ bản sao',
    });
    expect(fetchMock.mock.calls.some(([url, init]) => url.includes('/api/catalog/venues/') && init?.method === 'PUT')).toBe(false);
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
    expect(screen.getByText(/Trạng thái: Bản nháp \(Draft\)/i)).toBeInTheDocument();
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

    fireEvent.click(await screen.findByRole('button', { name: /Tiếp theo →/i }));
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
    const fileInputs = document.querySelectorAll<HTMLInputElement>('input[type="file"]');
    fireEvent.change(fileInputs[1], { target: { files: [file] } });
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
    const fileInputs = document.querySelectorAll<HTMLInputElement>('input[type="file"]');
    fireEvent.change(fileInputs[1], { target: { files: [file] } });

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
    const nextBtn = await screen.findByRole('button', { name: /Tiếp theo →/i });
    fireEvent.click(nextBtn);

    // Show times should be disabled because show-1 has backendId
    const lockedLabels = await screen.findAllByText(/Đã lưu — không thể sửa/i);
    expect(lockedLabels.length).toBeGreaterThanOrEqual(1);
    // Verify the datetime-local inputs for the backend show are disabled (timezone-agnostic)
    const timeInputs = Array.from(document.querySelectorAll<HTMLInputElement>('input[type="datetime-local"]'));
    expect(timeInputs.length).toBeGreaterThanOrEqual(2);
    expect(timeInputs[0]).toBeDisabled();
    expect(timeInputs[1]).toBeDisabled();

    // Delete show button should be disabled
    const deleteShowBtn = screen.getByTitle(/Suất diễn đã lưu trên hệ thống không thể xóa/i);
    expect(deleteShowBtn).toBeDisabled();
  });

  it('trong modal cập nhật loại vé đã lưu: cho sửa chi tiết khi sự kiện còn nháp', async () => {
    const fetchMock = vi.fn(async (url: string) => {
      if (url.includes('/api/catalog/events/mine/event-123')) return jsonResponse(mockEventDraft);
      if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
      if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [{ id: 'sec-1', name: 'VIP Zone', type: 0, gaCapacity: 100 }] });
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();

    // Move to Step 2
    fireEvent.click(await screen.findByRole('button', { name: /Tiếp theo →/i }));

    // Click edit ticket
    const editTicketBtn = await screen.findByTitle('Chỉnh sửa vé');
    fireEvent.click(editTicketBtn);

    // Modal opens with existing ticket notice
    expect(await screen.findByText(/Lưu ý về hạng vé đã lưu:/i)).toBeInTheDocument();
    expect(screen.getByText(/chỉ được chỉnh sửa khi sự kiện còn nháp/i)).toBeInTheDocument();

    // The backend accepts ticket details while the event remains a draft.
    const nameInput = screen.getByDisplayValue('Vé VIP');
    expect(nameInput).toBeEnabled();

    const priceInput = screen.getByDisplayValue('500000');
    expect(priceInput).toBeEnabled();

    const saleStart = screen.getByText('Thời gian bắt đầu bán vé').parentElement?.querySelector('input');
    const saleEnd = screen.getByText('Thời gian kết thúc bán vé').parentElement?.querySelector('input');
    expect(saleStart).toBeEnabled();
    expect(saleEnd).toBeEnabled();

    // Capacity is ENABLED
    const capacityInput = screen.getByDisplayValue('100');
    expect(capacityInput).not.toBeDisabled();

    // Section dropdown is ENABLED
    const sectionCombos = screen.getAllByRole('combobox');
    const sectionSelect = sectionCombos[1] ?? sectionCombos[0];
    expect(sectionSelect).not.toBeDisabled();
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
    fireEvent.click(await screen.findByRole('button', { name: /Tiếp theo →/i }));

    // Click "Tạo loại vé mới"
    const addTicketBtn = await screen.findByRole('button', { name: /Tạo loại vé mới/i });
    fireEvent.click(addTicketBtn);

    // Modal title is "Tạo loại vé mới" and no existing-ticket locked notice
    expect(await screen.findByRole('heading', { name: /Tạo loại vé mới/i })).toBeInTheDocument();
    expect(screen.queryByText(/Lưu ý về hạng vé đã lưu:/i)).not.toBeInTheDocument();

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
    const saveBtn = screen.getByRole('button', { name: /^Lưu$/ });
    expect(saveBtn).toBeDisabled();

    // Navigate to Step 2
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));

    // Adding shows and tickets are disabled
    expect(screen.getByRole('button', { name: /Tạo suất diễn/i })).toBeDisabled();
    expect(screen.getByRole('button', { name: /Tạo loại vé mới/i })).toBeDisabled();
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

    // Banner PendingReview
    expect(await screen.findByText(/Trạng thái: Chờ duyệt/i)).toBeInTheDocument();

    // Select dropdown saved venue is disabled
    const venueSelect = screen.getByLabelText(/Địa điểm đã lưu/i);
    expect(venueSelect).toBeDisabled();

    // "Tạo mới" venue button is disabled
    expect(screen.getByRole('button', { name: /Tạo mới/i })).toBeDisabled();

    // Mode buttons (Offline/Online) are disabled
    const offlineBtn = screen.getByRole('button', { name: /^Offline$/i });
    const onlineBtn = screen.getByRole('button', { name: /^Online$/i });
    expect(offlineBtn).toBeDisabled();
    expect(onlineBtn).toBeDisabled();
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
    const saveBtn = screen.getByRole('button', { name: /^Lưu$/ });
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
    const saveBtn = screen.getByRole('button', { name: /^Lưu$/ });
    fireEvent.click(saveBtn);
    fireEvent.click(saveBtn);

    await waitFor(() => {
      expect(fetchMock.mock.calls.filter(([url, init]) =>
        String(url).includes('/api/catalog/events/event-123') && init?.method === 'PUT')).toHaveLength(1);
    });
    releaseUpdate?.();
  });

  it('tạo và gán map version trước khi ghi hạng reserved và submit event offline', async () => {
    const draftWithReservedTicket = {
      ...mockEventDraft,
      shows: [{
        ...mockEventDraft.shows[0],
        mapVersionId: 'old-map-version',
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
      if (url.includes('/api/map/versions/old-map-version')) {
        return jsonResponse({ venueId: 'venue-456', version: 3, sections: [] });
      }
      if (url.includes('/api/map/venues/venue-456/versions')) {
        return jsonResponse({
          versionId: 'map-version-1',
          venueId: 'venue-456',
          versionNumber: 1,
          schemaVersion: 1,
          createdAt: '2026-09-20T00:00:00Z',
        }, 201);
      }
      if (url.includes('/api/map/venues/venue-456')) {
        return jsonResponse({ venueId: 'venue-456', version: 4, sections: [] });
      }
      if (init?.method === 'PUT' && url.includes('/api/catalog/events/event-123')) {
        return jsonResponse({
          ...draftWithReservedTicket,
          shows: [{ ...draftWithReservedTicket.shows[0], mapVersionId: null }],
        });
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-1/map-version')) {
        return jsonResponse({ ...draftWithReservedTicket.shows[0], mapVersionId: 'map-version-1' });
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/shows/show-1/ticket-types')) {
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
        }, 201);
      }
      if (init?.method === 'POST' && url.includes('/api/catalog/events/event-123/submit')) {
        return jsonResponse({ ...draftWithReservedTicket, status: 1 });
      }
      return jsonResponse(null, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    renderEditPage();
    await screen.findByDisplayValue('Hòa Nhạc Mùa Thu');
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Gửi duyệt sự kiện/i }));

    await waitFor(() => {
      expect(fetchMock.mock.calls.some(([url, init]) =>
        String(url).includes('/api/catalog/events/event-123/submit') && init?.method === 'POST')).toBe(true);
    });

    const callIndex = (fragment: string, method: string) => fetchMock.mock.calls.findIndex(
      ([url, init]) => String(url).includes(fragment) && init?.method === method,
    );
    const versionIndex = callIndex('/api/map/venues/venue-456/versions', 'POST');
    const assignIndex = callIndex('/api/catalog/shows/show-1/map-version', 'POST');
    const ticketIndex = callIndex('/api/catalog/shows/show-1/ticket-types', 'POST');
    expect(versionIndex).toBeGreaterThanOrEqual(0);
    expect(versionIndex).toBeLessThan(assignIndex);
    expect(assignIndex).toBeLessThan(ticketIndex);
    const versionRequest = fetchMock.mock.calls[versionIndex];
    const versionBody = JSON.parse(String(versionRequest?.[1]?.body)) as { resourceId?: string; expectedVersion?: number };
    expect(versionBody.resourceId).toBeTruthy();
    expect(versionBody.resourceId).not.toBe('event-123');
    expect(versionBody.expectedVersion).toBe(4);
    expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/map/versions/old-map-version'))).toBe(true);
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
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /^Lưu$/i }));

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
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    expect(await screen.findByText('Vé VIP')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(screen.getByRole('button', { name: /Gửi duyệt sự kiện/i }));

    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) =>
      String(url).includes('/api/map/venues/venue-456'))).toBe(true));
    expect((await screen.findAllByText(/Sự kiện offline cần sơ đồ venue trước khi gửi duyệt/i)).length).toBeGreaterThan(0);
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
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));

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
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));

    fireEvent.click(await screen.findByRole('button', { name: /Tạo loại vé mới/i }));
    fireEvent.change(screen.getByPlaceholderText(/Nhập tên loại vé/i), { target: { value: 'Vé Hàng A' } });
    fireEvent.change(screen.getByLabelText(/Khu vực sơ đồ ghế/i), { target: { value: 'sec-seated' } });

    // Uncheck seat A-2 so only A-1 remains selected
    const seatA2 = await screen.findByText('A-2');
    fireEvent.click(seatA2);

    // Save ticket in modal
    const modalSaveButtons = screen.getAllByRole('button', { name: /^Lưu$/ });
    fireEvent.click(modalSaveButtons[modalSaveButtons.length - 1]!);

    // Click top header Save to persist draft
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu$/ })[0]!);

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
    fireEvent.click(screen.getByRole('button', { name: /Tiếp theo →/i }));
    fireEvent.click(await screen.findByTitle('Chỉnh sửa vé'));
    fireEvent.change(await screen.findByLabelText(/Khu vực sơ đồ ghế/i), { target: { value: 'sec-new' } });

    const modalSaveButtons = screen.getAllByRole('button', { name: /^Lưu$/ });
    fireEvent.click(modalSaveButtons[modalSaveButtons.length - 1]!);

    // Click header Save
    fireEvent.click(screen.getAllByRole('button', { name: /^Lưu$/ })[0]!);

    await waitFor(() => {
      expect(ticketPutPayloads).toHaveLength(2);
    });
    // First PUT unlinks old section before assignMapVersion
    expect(ticketPutPayloads[0]?.seatMapSectionId).toBeUndefined();
    expect(ticketPutPayloads[0]?.expectedRevision).toBe(2);
    // Second PUT links the newly selected section 'sec-new'
    expect(ticketPutPayloads[1]?.seatMapSectionId).toBe('sec-new');
    expect(ticketPutPayloads[1]?.expectedRevision).toBe(3);
  });
});
