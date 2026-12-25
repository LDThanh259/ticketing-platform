import { act, cleanup, configure, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { BrowserRouter, MemoryRouter, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from './App';
import { adminRoutes } from './routes';

// Mỗi test ở đây nạp route lazy thật (chỉ trang bên trong bị mock). Khi cả bộ test chạy song song,
// lần nạp chunk đầu tiên có thể quá 1 giây mặc định của findBy/waitFor.
configure({ asyncUtilTimeout: 5000 });

const state = vi.hoisted(() => ({
  isLoading: false,
  isAuthenticated: false,
  sessionError: null as unknown,
  session: {
    permissions: [] as string[], roles: [] as string[],
    isMfa: true as boolean | undefined, privilegedMfaRequired: true as boolean | undefined,
  },
  reloadSession: vi.fn(async () => {}),
  logout: vi.fn(async () => true),
  crash: false,
}));
vi.mock('./shared/auth', () => ({
  useAuth: () => ({
    ...state,
    hasPermission: (key: string) => state.session.permissions.includes(key),
    hasRole: (role: string) => state.session.roles.includes(role),
    logout: state.logout,
    rateLimited: { isRateLimited: false },
  }),
}));
vi.mock('./components/layout/Header', () => ({ default: () => <header>Public header</header> }));
vi.mock('./components/layout/Footer', () => ({ default: () => <footer>Public footer</footer> }));
vi.mock('./components/sidebar/Sidebar', () => ({ Sidebar: () => <aside>Admin sidebar</aside> }));
vi.mock('./components/navbar/NavbarAdmin', () => ({
  NavbarAdmin: () => <header>Admin header</header>,
}));
vi.mock('./components/footer/FooterAdmin', () => ({ FooterAdmin: () => null }));
vi.mock('./home/HomePage', () => ({ HomePage: () => <h1>Home page</h1> }));
vi.mock('./catalog/CatalogPage', () => ({ default: () => <h1>Catalog page</h1> }));
vi.mock('./catalog/EventDetailPage', () => ({
  default: function EventDetailPageMock() {
    const navigate = useNavigate();
    if (state.crash) throw new Error('secret internal exception');
    return (
      <>
        <h1>Event detail</h1>
        <button onClick={() => navigate('/catalog')}>Browse catalog</button>
      </>
    );
  },
  EventBookingPage: () => <h1>Event booking</h1>,
}));
vi.mock('./createEvent/CreateEventPage', () => ({ default: () => <h1>Event editor</h1> }));
vi.mock('./organizer/MyEventsPage', () => ({ default: () => <h1>My events</h1> }));
vi.mock('./organizer/AssignedEventsPage', () => ({ default: () => <h1>Assigned events</h1> }));
// Không có quyền nào trên sự kiện (hoặc flag tắt): route chỉ xét quyền tổ chức.
vi.mock('./shared/eventStaffApi', async () => {
  const { ApiError } = await import('./shared/apiTypes');
  return { eventStaffApi: { getAccess: () => Promise.reject(new ApiError(404, 'disabled')) } };
});
vi.mock('./organizer/EventOverviewPage', () => ({ default: () => <h1>Event overview page</h1> }));
vi.mock('./organizer/EventAttendeesPage', () => ({ default: () => <h1>Event attendees page</h1> }));
vi.mock('./organizer/EventReportsPage', () => ({ default: () => <h1>Event reports page</h1> }));
vi.mock('./map/SeatingMapPage', () => ({ default: () => <h1>Seat map</h1> }));
vi.mock('./map/MapEditorPage', () => ({ default: () => <h1>Map editor</h1> }));
vi.mock('./auth/AuthPage', () => ({
  AuthPage: ({ onContinue }: { onContinue: () => void }) => (
    <button onClick={onContinue}>Continue login</button>
  ),
}));
vi.mock('./auth/AccountFlows', () => ({
  ConfirmEmailPage: () => <h1>Confirm email</h1>,
  ForgotPasswordPage: () => <h1>Forgot password</h1>,
  ResendConfirmationPage: () => <h1>Resend confirmation</h1>,
  ResetPasswordPage: () => <h1>Reset password</h1>,
}));
vi.mock('./auth/AccountSecurityPage', () => ({
  AccountSecurityPage: () => <h1>Account security</h1>,
}));
vi.mock('./tickets/TicketWalletPage', () => ({
  TicketWalletPage: () => <Outlet />,
  TicketWalletListPage: () => <h1>Ticket wallet list</h1>,
  TicketDetailPage: () => <Outlet />,
  TicketQrPage: () => <h1>Ticket QR route</h1>,
}));
vi.mock('./payment/PaymentTestPage', () => ({ PaymentTestPage: () => <h1>Payment test</h1> }));
vi.mock('./payment/PaymentReturnPage', () => ({
  PaymentReturnPage: () => <h1>Payment return</h1>,
}));
vi.mock('./payment/PayPalPaymentTestPage', () => ({
  PayPalPaymentTestPage: () => <h1>PayPal payment</h1>,
}));
vi.mock('./payment/PayPalReturnPage', () => ({ PayPalReturnPage: () => <h1>PayPal return</h1> }));
vi.mock('./admin/users/UsersPage', () => ({ UsersPage: () => <h1>Users page</h1> }));
vi.mock('./admin/roles/RolesPage', () => ({ RolesPage: () => <h1>Roles page</h1> }));
vi.mock('./admin/permissions/PermissionsPage', () => ({
  PermissionsPage: () => <h1>Permissions page</h1>,
}));
vi.mock('./admin/orgs/OrgMembersPage', () => ({ OrgMembersPage: () => <h1>Org members</h1> }));
vi.mock('./admin/audit/AuditLogsPage', () => ({ AuditLogsPage: () => <h1>Audit logs</h1> }));
vi.mock('./admin/notification/NotificationsPage', () => ({
  NotificationsPage: () => <h1>Notifications page</h1>,
}));
vi.mock('./admin/notification/TemplatesPage', () => ({
  TemplatesPage: () => <h1>Templates page</h1>,
}));
vi.mock('./admin/notification/NotificationConfigPage', () => ({
  NotificationConfigPage: () => <h1>Notification config page</h1>,
}));
vi.mock('./admin/notification/PreferencesPage', () => ({
  PreferencesPage: () => <h1>Preferences page</h1>,
}));
vi.mock('./admin/notification/DeviceTokensPage', () => ({
  DeviceTokensPage: () => <h1>Device tokens</h1>,
}));
vi.mock('./theme/ThemeLab', () => ({ default: () => <h1>Theme lab</h1> }));
vi.mock('./views/admin/default', () => ({ default: () => <h1>Dashboard page</h1> }));
vi.mock('./views/admin/dataTables', () => ({ default: () => <h1>Data tables</h1> }));
vi.mock('./views/admin/marketplace', () => ({ default: () => <h1>Marketplace</h1> }));
vi.mock('./views/admin/profile', () => ({ default: () => <h1>Profile</h1> }));
vi.mock('./views/admin/rtl', () => ({ default: () => <h1>RTL</h1> }));

function HistoryControls() {
  const location = useLocation();
  const navigate = useNavigate();
  return (
    <>
      <output data-testid="url">
        {location.pathname}
        {location.search}
        {location.hash}
      </output>
      <button onClick={() => navigate(-1)}>Back</button>
      <button onClick={() => navigate('/catalog')}>Catalog link</button>
    </>
  );
}
async function open(path: string) {
  let view!: ReturnType<typeof render>;
  await act(async () => { view = render(
    <MemoryRouter initialEntries={[path]}>
      <HistoryControls />
      <App />
    </MemoryRouter>
  ); });
  // Route event-review lazy-load module thật (không mock) — từ khi trang này dùng
  // Arc (motion/Radix) module nặng hơn nên cần chờ lâu hơn ngưỡng mặc định 1s.
  await waitFor(() => expect(document.querySelector('main.page > .loading-state')?.textContent).not.toBe('Đang tải...'), { timeout: 10000 });
  return view;
}
function signIn(permissions: string[] = [], roles: string[] = []) {
  state.isAuthenticated = true;
  state.session = { permissions, roles, isMfa: true, privilegedMfaRequired: true };
}

beforeEach(() => {
  state.isLoading = false;
  state.isAuthenticated = false;
  state.sessionError = null;
  state.session = { permissions: [], roles: [], isMfa: true, privilegedMfaRequired: true };
  state.crash = false;
  vi.clearAllMocks();
  state.logout.mockResolvedValue(true);
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

describe('real application route matching', () => {
  it.each([
    ['/catalog?q=music', 'Catalog page'],
    ['/event/abc', 'Event detail'],
  ])('opens public deep link %s', async (path, heading) => {
    await open(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    expect(screen.getByText('Public header')).toBeInTheDocument();
  });

  it.each([
    ['/auth/confirm-email', 'Confirm email'],
    ['/auth/reset-password', 'Reset password'],
  ])('opens auth deep link %s with the auth header', async (path, heading) => {
    await open(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'ticketbox' })).toHaveAttribute('href', '/');
    expect(screen.getByRole('link', { name: 'Về trang chủ' })).toHaveAttribute('href', '/');
  });

  it('replaces the legacy wallet URL with the account wallet route', async () => {
    signIn();
    await open('/my-tickets');
    expect(await screen.findByRole('heading', { name: 'Ticket wallet list' })).toBeInTheDocument();
    expect(screen.getByTestId('url')).toHaveTextContent('/account/tickets');
  });

  it('matches the direct ticket QR route inside the protected account area', async () => {
    signIn();
    await open('/account/tickets/ticket-1/qr');
    expect(await screen.findByRole('heading', { name: 'Ticket QR route' })).toBeInTheDocument();
    expect(screen.getByTestId('url')).toHaveTextContent('/account/tickets/ticket-1/qr');
  });

  // Payment return đọc đơn owner-scoped nên cần phiên: khách chưa đăng nhập phải qua
  // auth flow thay vì thấy trạng thái thanh toán của người khác.
  it.each(['/payment/return', '/payment/paypal/cancel', '/payment/paypal/return'])(
    'guards the owner-scoped payment return at %s',
    async (path) => {
      await open(path);
      expect(screen.getByTestId('url')).toHaveTextContent(
        `/auth?redirect=${encodeURIComponent(path)}`
      );
    }
  );

  // Chọn vé là bước giữ chỗ của phiên mua hàng: khách phải đăng nhập trước khi vào.
  it('guards the booking screen behind login', async () => {
    await open('/event/event-1/booking');
    expect(screen.getByTestId('url')).toHaveTextContent(
      `/auth?redirect=${encodeURIComponent('/event/event-1/booking')}`
    );
    expect(screen.queryByText('Event booking')).not.toBeInTheDocument();
  });

  it('opens the booking screen for a signed-in buyer', async () => {
    signIn();
    await open('/event/event-1/booking');
    expect(await screen.findByRole('heading', { name: 'Event booking' })).toBeInTheDocument();
  });

  it.each([
    ['/payment/return', 'Payment return'],
    ['/payment/paypal/cancel', 'PayPal return'],
  ])('opens the signed-in payment return %s', async (path, heading) => {
    signIn();
    await open(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    expect(screen.getByText('Public header')).toBeInTheDocument();
    expect(screen.getByRole('contentinfo')).toBeInTheDocument();
    expect(screen.getByText('Public footer')).toBeInTheDocument();
  });

  // `/my-events/:eventId` GIỜ là route thật (Tổng quan của một sự kiện), nên nó không còn
  // thuộc danh sách 404 — dùng một sub-path không tồn tại để giữ nguyên ý của test.
  it.each(['/missing', '/admin/not-real', '/admin/users/extra', '/not-a-real-route/extra'])(
    'shows 404 at %s without fallback navigation',
    async (path) => {
      await open(path);
      expect(screen.getByText('404 — Không tìm thấy trang')).toBeInTheDocument();
      expect(screen.getByTestId('url')).toHaveTextContent(path);
      expect(screen.queryByText('Dashboard page')).not.toBeInTheDocument();
    }
  );

  // Ba màn hình Organizer Center phải mở được bằng deep link và cần đúng quyền của màn hình.
  it.each([
    ['/my-events/e-1', 'catalog.events.reports.read', 'Event overview page'],
    ['/my-events/e-1/reports', 'catalog.events.reports.read', 'Event reports page'],
    ['/my-events/e-1/attendees', 'catalog.events.attendees.read', 'Event attendees page'],
  ])('opens %s for a user holding %s', async (path, permission, heading) => {
    signIn([permission]);
    await open(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
  });

  it.each([
    ['/my-events/e-1', 'catalog.events.attendees.read'],
    ['/my-events/e-1/attendees', 'catalog.events.reports.read'],
  ])('does not open %s without the matching permission', async (path, wrongPermission) => {
    signIn([wrongPermission]);
    await open(path);
    expect(
      screen.queryByRole('heading', { name: /Event overview page|Event reports page|Event attendees page/ })
    ).toBeNull();
  });

  it('preserves the exact guest destination including query and hash', async () => {
    await open('/my-events?status=draft#list');
    expect(screen.getByTestId('url')).toHaveTextContent(
      '/auth?redirect=%2Fmy-events%3Fstatus%3Ddraft%23list'
    );
    expect(screen.queryByText('My events')).not.toBeInTheDocument();
  });

  it('does not mount privileged chrome or content before session resolution', async () => {
    state.isAuthenticated = false;
    state.session = { permissions: ['identity.users.read.global'], roles: ['admin'], isMfa: true, privilegedMfaRequired: true };
    state.isLoading = true;
    const view = await open('/admin/users');
    expect(screen.getByText('Đang kiểm tra phiên...')).toBeInTheDocument();
    expect(screen.queryByText('Admin sidebar')).not.toBeInTheDocument();
    expect(screen.queryByText('Users page')).not.toBeInTheDocument();
    state.isLoading = false;
    state.isAuthenticated = true;
    view.rerender(
      <MemoryRouter initialEntries={['/admin/users']}>
        <HistoryControls />
        <App />
      </MemoryRouter>
    );
    expect(await screen.findByRole('heading', { name: 'Users page' })).toBeInTheDocument();
  });

  it('keeps a session outage distinct from guest and offers retry', async () => {
    state.sessionError = new Error('secret backend failure');
    await open('/admin/users');
    expect(screen.getByRole('alert')).toHaveTextContent('Không thể kiểm tra phiên');
    expect(screen.getByTestId('url')).toHaveTextContent('/admin/users');
    expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
    expect(screen.queryByText('Admin sidebar')).not.toBeInTheDocument();
    expect(screen.queryByText('403 — Không có quyền truy cập')).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(state.reloadSession).toHaveBeenCalledOnce();
  });

  it.each(adminRoutes.filter((route) => !route.authenticatedOnly && route.path !== 'orgs'))(
    'denies unauthorized direct admin route $path',
    async ({ path }) => {
      // A different identity permission grants console entry, not this page.
      signIn(['identity.users.read.org']);
      await open(`/admin/${path}`);
      expect(screen.getByText('403 — Không có quyền truy cập')).toBeInTheDocument();
      expect(screen.queryByText('Dashboard page')).not.toBeInTheDocument();
    }
  );

  it.each(adminRoutes.filter((route) => route.permissionKey))(
    'admits exactly the BE permission for $path',
    async ({ path, permissionKey }) => {
      signIn([permissionKey!]);
      await open(`/admin/${path}`);
      expect(screen.queryByText('403 — Không có quyền truy cập')).not.toBeInTheDocument();
      expect((await screen.findAllByRole('heading')).length).toBeGreaterThan(0);
      expect(screen.queryByText('Public header')).not.toBeInTheDocument();
    }
  );

  it('admits the common org members route to an organization reader without an admin role', async () => {
    signIn(['identity.users.read.org']);
    await open('/admin/orgs?orgId=org-1');

    expect(await screen.findByRole('heading', { name: 'Org members' })).toBeInTheDocument();
    expect(screen.queryByText('403 — Không có quyền truy cập')).not.toBeInTheDocument();
  });

  it('routes the admin index to the first permitted page, not a hidden dashboard', async () => {
    signIn(['identity.users.read.global']);
    await open('/admin');
    expect(screen.getByTestId('url')).toHaveTextContent('/admin/users');
    expect(await screen.findByText('Users page')).toBeInTheDocument();
  });

  it.each(adminRoutes.filter((route) => route.requirePrivilegedMfa))(
    'shows MFA guidance before mounting privileged API content at $path',
    async ({ path, permissionKey, permissionKeys, roleName }) => {
      signIn(permissionKey ? [permissionKey] : permissionKeys?.slice(0, 1), roleName ? [roleName] : []);
      state.session.isMfa = false;

      await open(`/admin/${path}`);

      expect(await screen.findByRole('heading', { name: 'Cần xác thực hai bước' })).toBeInTheDocument();
      expect(screen.getByRole('link', { name: 'Thiết lập xác thực hai bước' }))
        .toHaveAttribute('href', '/account/security/two-factor/setup');
      expect(screen.queryByRole('heading', { name: '403 — Không có quyền truy cập' })).not.toBeInTheDocument();
    }
  );

  it.each([
    { required: true, isMfa: false, allowed: false },
    { required: undefined, isMfa: false, allowed: false },
    { required: true, isMfa: undefined, allowed: false },
    { required: false, isMfa: false, allowed: true },
    { required: true, isMfa: true, allowed: true },
    { required: undefined, isMfa: true, allowed: true },
  ])('uses session MFA policy $required and evidence $isMfa for privileged routes', async ({ required, isMfa, allowed }) => {
    signIn(['identity.roles.manage.global']);
    state.session.privilegedMfaRequired = required;
    state.session.isMfa = isMfa;

    await open('/admin/roles');

    expect(screen.queryByRole('heading', { name: 'Roles page' }) !== null).toBe(allowed);
    expect(screen.queryByRole('heading', { name: 'Cần xác thực hai bước' }) !== null).toBe(!allowed);
  });

  it.each([true, false])('checks permissions before MFA guidance when policy is %s', async (required) => {
    signIn(['identity.users.read.org'], ['admin']);
    state.session.isMfa = false;
    state.session.privilegedMfaRequired = required;

    await open('/admin/roles');

    expect(screen.getByText('403 — Không có quyền truy cập')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Cần xác thực hai bước' })).not.toBeInTheDocument();
  });

  it('keeps the MFA read gate scoped to the corresponding protected APIs', async () => {
    expect(adminRoutes.filter((route) => route.requirePrivilegedMfa).map((route) => route.path).sort())
      .toEqual(['audit', 'orgs', 'outbox', 'payment-review', 'permissions', 'roles', 'users']);
  });

  it('logs out only on request and preserves the privileged destination for a new MFA login', async () => {
    signIn(['identity.roles.manage.global']);
    state.session.isMfa = false;
    state.logout.mockImplementationOnce(async () => {
      state.isAuthenticated = false;
      return true;
    });
    await open('/admin/roles?scope=global#list');
    expect(state.logout).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Đăng xuất và đăng nhập lại' }));

    await waitFor(() => expect(screen.getByTestId('url')).toHaveTextContent(
      '/auth?redirect=%2Fadmin%2Froles%3Fscope%3Dglobal%23list'
    ));
    expect(state.logout).toHaveBeenCalledOnce();
  });

  it('shows assigned events at /my-events to a user without the organization events permission', async () => {
    signIn();
    const assigned = await open('/my-events');
    expect(await screen.findByRole('heading', { name: 'Assigned events' })).toBeInTheDocument();
    assigned.unmount();
    signIn(['catalog.events.read.own']);
    await open('/my-events');
    expect(await screen.findByRole('heading', { name: 'My events' })).toBeInTheDocument();
  });

  it.each([
    ['/create', 'catalog.events.create', 'Event editor'],
    ['/edit/abc', 'catalog.events.update', 'Event editor'],
    ['/my-events/abc/map', 'catalog.events.update', 'Map editor'],
  ])('checks organizer permission at %s', async (path, permission, heading) => {
    signIn();
    const denied = await open(path);
    expect(screen.getByText('403 — Không có quyền truy cập')).toBeInTheDocument();
    denied.unmount();
    signIn([permission]);
    await open(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
  });

  it('allows a buyer account without organizer or admin permissions', async () => {
    signIn([], ['customer']);
    state.session.isMfa = false;
    await open('/account/security');
    expect(await screen.findByRole('heading', { name: 'Account security' })).toBeInTheDocument();
  });

  it.each([
    ['/auth', '/'],
    ['/auth?redirect=https%3A%2F%2Fevil.example', '/'],
    ['/auth?redirect=%2Fcatalog%3Fq%3D100%2525%23list', '/catalog?q=100%25#list'],
    ['/auth?redirect=%2F%252Fexample.com', '/'],
  ])('continues login with one sanitized redirect from %s', async (path, target) => {
    await open(path);
    fireEvent.click(screen.getByRole('button', { name: 'Continue login' }));
    expect(screen.getByTestId('url').textContent).toBe(target);
  });

  it('sends an admin to the admin workspace after a login without a requested page', async () => {
    signIn(['identity.users.read.global'], ['admin']);
    await open('/post-login');
    await waitFor(() => expect(screen.getByTestId('url').textContent).toMatch(/^\/admin(\/|$)/));
  });

  it.each([
    ['a buyer', () => signIn([], ['customer'])],
    ['an organizer', () => signIn(['catalog.events.read.own'], ['organizer'])],
    ['an anonymous visitor', () => undefined],
  ])('sends %s to the storefront after a login without a requested page', async (_, setup) => {
    setup();
    await open('/post-login');
    expect(screen.getByTestId('url').textContent).toBe('/');
  });

  it('waits for the session before choosing the post-login landing page', async () => {
    state.isLoading = true;
    await open('/post-login');
    expect(screen.getByTestId('url').textContent).toBe('/post-login');
  });

  it.each([
    ['/auth', /^\/admin(\/|$)/],
    ['/auth?redirect=%2Fcatalog', /^\/catalog$/],
  ])('an already signed-in admin opening %s keeps an explicit redirect or lands in admin', async (path, target) => {
    signIn(['identity.users.read.global'], ['admin']);
    await open(path);
    await waitFor(() => expect(screen.getByTestId('url').textContent).toMatch(target));
  });

  it('supports event-to-catalog navigation and browser back', async () => {
    await open('/event/abc');
    fireEvent.click(screen.getByRole('button', { name: 'Browse catalog' }));
    expect(screen.getByText('Catalog page')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Back' }));
    expect(await screen.findByText('Event detail')).toBeInTheDocument();
  });

  it('remounts the application at an existing browser deep link (refresh)', async () => {
    signIn(['identity.users.read.global']);
    window.history.replaceState({}, '', '/admin/users?active=true');
    const first = render(
      <BrowserRouter>
        <App />
      </BrowserRouter>
    );
    expect(await screen.findByText('Users page')).toBeInTheDocument();
    first.unmount();
    render(
      <BrowserRouter>
        <App />
      </BrowserRouter>
    );
    expect(await screen.findByText('Users page')).toBeInTheDocument();
    expect(window.location.pathname).toBe('/admin/users');
    window.history.replaceState({}, '', '/');
  });

  it('renders a safe crash fallback, retries, and resets on navigation', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    state.crash = true;
    await open('/event/abc');
    expect(screen.getByRole('alert')).toHaveTextContent('Không thể hiển thị trang');
    expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
    state.crash = false;
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByText('Event detail')).toBeInTheDocument();
    state.crash = true;
    fireEvent.click(screen.getByRole('button', { name: 'Catalog link' }));
    fireEvent.click(screen.getByRole('button', { name: 'Back' }));
    expect(screen.getByRole('alert')).toBeInTheDocument();
    act(() => {
      fireEvent.click(screen.getByRole('button', { name: 'Catalog link' }));
    });
    expect(screen.getByText('Catalog page')).toBeInTheDocument();
  });
});
