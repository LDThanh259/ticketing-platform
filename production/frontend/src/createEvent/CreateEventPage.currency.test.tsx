import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import CreateEventPage from './CreateEventPage';
import { ToastProvider } from '../components/ui/Toast';

vi.mock('@tiptap/react', () => ({
  useEditor: ({ content }: { content: string }) => ({
    getHTML: () => content || '',
    commands: { setContent: vi.fn() },
    setEditable: vi.fn(),
    chain: () => ({
      focus: () => ({
        setParagraph: () => ({ run: vi.fn() }),
        setHeading: () => ({ run: vi.fn() }),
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

const mockVenue = {
  id: 'venue-456',
  name: 'Nhà hát Lê Duẩn',
  province: 'TP. Hồ Chí Minh',
  district: 'Quận 1',
  ward: 'Bến Thành',
  addressDetail: 'Số 7 Công Trường Lam Sơn',
};

const draftEvent = (currency?: string) => ({
  id: 'event-123',
  title: 'Hòa Nhạc Mùa Thu',
  description: '<p>Chi tiết</p>',
  categorySlugs: ['music'],
  mode: 0,
  venueId: 'venue-456',
  bannerMediaId: 'banner-pc-1',
  organizerName: 'Ban Tổ Chức',
  status: 0,
  startAt: '2026-10-15T19:00:00Z',
  endAt: '2026-10-15T22:00:00Z',
  ...(currency ? { currency } : {}),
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
          maxPerOrder: 10,
          saleStartAt: '2026-10-01T00:00:00Z',
          saleEndAt: '2026-10-15T00:00:00Z',
          status: 0,
        },
      ],
    },
  ],
});

function jsonResponse(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status >= 200 && status < 300, data }), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function problemResponse(status: number, message: string, code?: number) {
  return new Response(
    JSON.stringify({
      type: 'https://tools.ietf.org/html/rfc7231#section-6.6.1',
      title: status === 409 ? 'Conflict' : 'Bad Request',
      status,
      ...(code !== undefined ? { code } : {}),
      message,
    }),
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

function stubApi(overrides: { event?: unknown; onSave?: (body: unknown) => Response | Promise<Response> } = {}) {
  const saves: unknown[] = [];
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'PUT' || init?.method === 'POST') {
      const body = init.body ? JSON.parse(String(init.body)) : null;
      saves.push(body);
      if (overrides.onSave) return overrides.onSave(body);
      return jsonResponse({ ...(overrides.event as object), id: 'event-123' });
    }
    if (url.includes('/api/catalog/events/mine/event-123')) {
      return jsonResponse(overrides.event ?? draftEvent());
    }
    if (url.includes('/api/catalog/venues/venue-456')) return jsonResponse(mockVenue);
    if (url.includes('/api/map/venues/')) return jsonResponse({ sections: [] });
    return jsonResponse(null, 404);
  });
  vi.stubGlobal('fetch', fetchMock);
  return saves;
}

function renderEditPage(eventId = 'event-123') {
  return render(
    <ToastProvider>
      <MemoryRouter initialEntries={[`/edit/${eventId}`]}>
        <Routes>
          <Route path="/edit/:id" element={<CreateEventPage />} />
        </Routes>
      </MemoryRouter>
    </ToastProvider>,
  );
}

function renderCreatePage() {
  return render(
    <ToastProvider>
      <MemoryRouter initialEntries={['/create']}>
        <Routes>
          <Route path="/create" element={<CreateEventPage />} />
        </Routes>
      </MemoryRouter>
    </ToastProvider>,
  );
}

const currencySelect = () => screen.getByLabelText(/Tiền tệ giá vé/i) as HTMLSelectElement;

describe('CreateEventPage — currency', () => {
  beforeEach(() => {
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

  it('defaults a new event to USD', async () => {
    sessionStorage.setItem('ticketing.create-event-policy-acknowledged', 'true');
    stubApi();
    renderCreatePage();

    await waitFor(() => expect(currencySelect().value).toBe('USD'));
  });

  it('defaults an event without a currency field to VND', async () => {
    stubApi({ event: draftEvent() }); // không có `currency` — sự kiện cũ
    renderEditPage();

    await waitFor(() => expect(currencySelect().value).toBe('VND'));
  });

  it('shows the currency the backend stored on the event', async () => {
    stubApi({ event: draftEvent('USD') });
    renderEditPage();

    await waitFor(() => expect(currencySelect().value).toBe('USD'));
  });

  it('offers exactly the currencies the backend catalog accepts', async () => {
    stubApi();
    renderEditPage();
    await waitFor(() => expect(currencySelect()).toBeInTheDocument());

    const values = Array.from(currencySelect().options).map((option) => option.value);
    // Danh sách phải khớp CurrencyCatalog, không phải mọi ISO currency.
    expect(values).toEqual(['VND', 'USD', 'EUR', 'GBP']);
  });

  it('lets the organizer change the currency and keeps it across steps', async () => {
    const saves = stubApi();
    renderEditPage();
    await waitFor(() => expect(currencySelect().value).toBe('VND'));

    fireEvent.change(currencySelect(), { target: { value: 'GBP' } });
    expect(currencySelect().value).toBe('GBP');

    // Rời bước rồi quay lại: lựa chọn phải còn, không bị mất khi chuyển bước.
    fireEvent.click(screen.getAllByRole('button', { name: /^(Tiếp tục đến|Kiểm tra bản nháp)/i })[0]);
    fireEvent.click(screen.getAllByRole('button', { name: /^Thông tin sự kiện$/i })[1]);

    await waitFor(() => expect(currencySelect().value).toBe('GBP'));
    expect(saves).toEqual([]);
  });

  it('locks the currency once the event is no longer a draft', async () => {
    stubApi({ event: { ...draftEvent('VND'), status: 2 } }); // Published
    renderEditPage();

    await waitFor(() => expect(currencySelect()).toBeDisabled());
    // Giá cũ đã chốt theo đơn vị này nên form phải nói rõ, không im lặng khoá.
    expect(screen.getByText(/Chỉ sửa được khi sự kiện còn ở bản nháp/i)).toBeInTheDocument();
  });

  it('reports a rejected currency change and keeps the rest of the form', async () => {
    // 3020 = EVENT_CURRENCY_CHANGE_LOCKED. Đây KHÔNG phải xung đột dữ liệu tạm thời,
    // nên không được dắt người dùng đi tải lại — tải lại cũng không giúp.
    stubApi({
      event: draftEvent(),
      onSave: () => problemResponse(409, 'Sự kiện đã có đơn hàng nên không thể đổi tiền tệ.', 3020),
    });
    renderEditPage();
    await waitFor(() => expect(currencySelect().value).toBe('VND'));

    fireEvent.change(currencySelect(), { target: { value: 'USD' } });
    fireEvent.click(screen.getByRole('button', { name: /^Lưu nháp$/ }));

    expect(await screen.findByText(/đã có đơn hàng nên không thể đổi tiền tệ/i)).toBeInTheDocument();
    expect(screen.queryByText(/Xung đột dữ liệu \(409 Conflict\)/i)).not.toBeInTheDocument();
    // Dữ liệu form giữ nguyên: tiêu đề và lựa chọn tiền tệ không bị mất.
    expect(currencySelect().value).toBe('USD');
    expect(screen.getByDisplayValue('Hòa Nhạc Mùa Thu')).toBeInTheDocument();
  });
});
