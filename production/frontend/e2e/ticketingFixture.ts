import type { Page } from '@playwright/test';

// Isolated browser fixtures: no live booking, provider or admission request is sent.
export async function installTicketingFixture(
  page: Page,
  options: { paid?: boolean; restoreOrder?: boolean; accountLocale?: 'vi' | 'en'; multipleOrders?: boolean } = {}
) {
  const requests: { path: string; method: string; body: Record<string, unknown> | null }[] = [];
  const expiresAt = new Date(Date.now() + 15 * 60_000).toISOString();
  const order = {
    orderId: 'order-preview',
    holdId: 'hold-preview',
    status: options.paid ? 'Paid' : 'PendingPayment',
    amountMinor: 4944,
    currency: 'USD',
    expiresAt,
    createdAt: new Date().toISOString(),
    ticketSubtotalMinor: 4944,
    platformFeeMinor: 0,
    vatOnFeeMinor: 0,
    buyerTotalMinor: 4944,
    feeBearer: 'Organizer',
    feePolicyId: 'policy-preview',
    feePolicyVersion: 1,
    eventName: 'Live Stage: Phiên Đặc Biệt',
    showStartAt: '2030-12-14T03:00:00Z',
    venueName: 'Vườn Sự Kiện',
    items: [
      {
        ticketTypeId: 'standard',
        ticketTypeName: 'Vé tiêu chuẩn',
        quantity: 2,
        unitPriceMinor: 2472,
      },
    ],
  };
  const tickets = [1, 2].map((ordinal) => ({
    ticketId: `demo-ticket-${ordinal}`,
    orderId: order.orderId,
    orderItemId: 'item-preview',
    ordinal,
    showId: 'show-preview',
    status: 'Issued',
    tokenVersion: 1,
    seatLabel: ordinal === 2 ? 'Khu A · A12' : null,
    eventName: order.eventName,
    showStartAt: order.showStartAt,
    venueName: order.venueName,
    createdAt: order.createdAt,
  }));
  if (options.multipleOrders) tickets.push(
    { ...tickets[0], ticketId: 'second-order-ticket', orderId: 'order-second', ordinal: 1, seatLabel: 'Khu B · B05' },
    ...[1, 2].map((ordinal) => ({ ...tickets[0], ticketId: `workshop-ticket-${ordinal}`, orderId: 'order-workshop', ordinal, showId: 'show-workshop', eventName: 'Workshop: Nghệ thuật kể chuyện', showStartAt: '2030-12-20T07:00:00Z', venueName: 'Không gian sáng tạo', seatLabel: `Bàn ${ordinal}` }))
  );
  await page.addInitScript(
    ({ restoreOrder, accountLocale }) => {
      localStorage.setItem('ticketbox.account.locale', accountLocale);
      sessionStorage.setItem(
        'ticketing.checkout.hold',
        JSON.stringify({ holdId: 'hold-preview', showId: 'show-preview', eventId: 'event-preview' })
      );
      if (restoreOrder)
        sessionStorage.setItem(
          'ticketing.checkout.order',
          JSON.stringify({ orderId: 'order-preview', holdId: 'hold-preview' })
        );
      document.cookie = 'XSRF-TOKEN=local-browser-test; path=/';
    },
    { restoreOrder: options.restoreOrder ?? false, accountLocale: options.accountLocale ?? 'vi' }
  );
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const method = request.method();
    const body = request.postData() ? (request.postDataJSON() as Record<string, unknown>) : null;
    requests.push({ path, method, body });
    let json: unknown;
    if (path === '/api/v1/session')
      json = {
        authenticated: true,
        authStrength: 'oidc',
        subject: 'local-test',
        userName: 'Người dùng thử',
        roles: [],
        permissions: [],
        expiresAt: '2035-01-01T00:00:00Z',
      };
    else if (path.endsWith('/my-organizations')) json = [];
    else if (path === '/api/v1/me/tickets')
      json = { items: tickets, hasMore: false, nextCursor: null };
    else if (path.startsWith('/api/v1/me/tickets/') && path.endsWith('/qr')) {
      const ticketId = decodeURIComponent(path.split('/').at(-2)!);
      json = {
        ticketId,
        showId: tickets.find((ticket) => ticket.ticketId === ticketId)?.showId ?? 'show-preview',
        token: `DEMO-NOT-FOR-ADMISSION-${ticketId}`,
        kid: 'demo',
        expiresAt,
      };
    } else if (path.endsWith('/receipt'))
      json = {
        buyerFullName: 'Nguyễn Minh Anh',
        buyerEmail: 'minhanh@example.test',
        buyerPhone: '0900000000',
      };
    else if (path.endsWith('/quote')) json = { ...order, currency: 'USD' };
    else if (path === '/api/booking/orders' && method === 'POST') json = order;
    else if (path === '/api/booking/orders')
      json = { items: [], totalCount: 0, page: 1, pageSize: 20 };
    else if (path === '/api/booking/orders/order-preview') json = order;
    else if (path === '/api/booking/holds/hold-preview')
      json = {
        id: 'hold-preview',
        showId: 'show-preview',
        status: options.paid ? 'Converted' : 'Active',
        effectiveStatus: options.paid ? 'Converted' : 'Active',
        expiresAt,
        serverTime: new Date().toISOString(),
        items: [{ inventoryUnitId: null, bucketId: 'bucket-preview', quantity: 2 }],
      };
    else if (path.endsWith('/availability'))
      json = {
        showId: 'show-preview',
        snapshotVersion: 1,
        serverTime: new Date().toISOString(),
        seats: [],
        buckets: [{ id: 'bucket-preview', ticketTypeId: 'standard', capacity: 100, available: 50 }],
      };
    else if (path === '/api/catalog/events/event-preview')
      json = {
        id: 'event-preview',
        title: order.eventName,
        status: 2,
        mode: 0,
        currency: 'USD',
        venueId: 'venue-preview',
        venueSnapshot: {
          name: order.venueName,
          addressDetail: 'Khu sự kiện',
          province: 'TP. Hồ Chí Minh',
        },
        shows: [
          {
            id: 'show-preview',
            startAt: order.showStartAt,
            endAt: '2030-12-14T05:00:00Z',
            ticketTypes: [
              {
                id: 'standard',
                name: 'Vé tiêu chuẩn',
                price: 24.72,
                status: 1,
                minPerOrder: 1,
                maxPerOrder: 4,
              },
            ],
          },
        ],
      };
    else if (path.endsWith('/paypal/attempts'))
      json = {
        attemptId: 'paypal-attempt',
        provider: 'PayPal',
        providerReference: 'demo',
        status: 'Pending',
        redirectUrl: 'https://payments.example.test/paypal',
      };
    else if (path.endsWith('/payments/attempts'))
      json = { attemptId: 'vnpay-attempt', redirectUrl: 'https://payments.example.test/vnpay' };
    else if (path.includes('/account/') || path.endsWith('/profile'))
      json = { displayName: 'Người dùng thử', email: 'preview@example.test' };
    else {
      await route.fulfill({ status: 404, json: { message: `Unmocked API: ${path}` } });
      return;
    }
    await route.fulfill({ json });
  });
  await page.route('https://payments.example.test/**', (route) =>
    route.fulfill({ contentType: 'text/html', body: '<h1>Isolated provider redirect</h1>' })
  );
  return { requests, order, tickets };
}
