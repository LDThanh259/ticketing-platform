import { expect, test, type Page } from '@playwright/test';
import { installTicketingFixture } from './ticketingFixture';

async function fillBuyer(page: Page) {
  await page.getByLabel(/Họ và tên/).fill('Nguyễn Minh Anh');
  await page.getByLabel(/Email nhận vé/).fill('minhanh@example.test');
  await page.getByLabel(/Số điện thoại/).fill('0900000000');
  await page.getByRole('checkbox').check();
  await page.getByRole('button', { name: /Tiếp tục thanh toán/ }).click();
}

async function expectNoOverflow(page: Page) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true
  );
}

test('checkout keeps the booking contract through organizer confirmation and success', async ({
  page,
}, testInfo) => {
  const fixture = await installTicketingFixture(page);
  await page.goto('/checkout/hold-preview');
  await expect(page.getByRole('heading', { name: 'Thông tin nhận vé' })).toBeVisible();
  await expectNoOverflow(page);
  await page.screenshot({
    path: testInfo.outputPath('checkout-information.png'),
    fullPage: true,
    scale: 'css',
  });
  if (testInfo.project.name === 'mobile') {
    await page.getByRole('button', { name: /Xem tóm tắt đơn hàng/ }).click();
    await expect(page.getByRole('heading', { name: 'Đơn hàng của bạn' })).toBeVisible();
    await page.getByRole('button', { name: /Xem tóm tắt đơn hàng/ }).click();
  }
  await fillBuyer(page);
  expect(
    fixture.requests.filter((item) => item.path === '/api/booking/orders' && item.method === 'POST')
  ).toHaveLength(1);
  expect(
    fixture.requests.find((item) => item.path === '/api/booking/orders' && item.method === 'POST')
      ?.body
  ).toMatchObject({
    acceptedTotal: 4944,
    acceptedCurrency: 'USD',
    termsAccepted: true,
    buyer: { fullName: 'Nguyễn Minh Anh', email: 'minhanh@example.test', phone: '0900000000' },
  });
  await expect(page.getByRole('radio', { name: /VNPay/ })).toBeEnabled();
  await page.screenshot({
    path: testInfo.outputPath('checkout-payment.png'),
    fullPage: true,
    scale: 'css',
  });
  await page.getByRole('radio', { name: /Thanh toán trực tiếp/ }).check();
  await page.getByRole('button', { name: 'Theo dõi xác nhận thanh toán' }).click();
  await expect(page.getByRole('heading', { name: 'Chờ xác nhận thanh toán' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Đặt vé thành công!' })).toHaveCount(0);
  expect(fixture.requests.some((item) => item.path.includes('/payments/'))).toBe(false);
  await page.screenshot({
    path: testInfo.outputPath('checkout-awaiting.png'),
    fullPage: true,
    scale: 'css',
  });
  fixture.order.status = 'Paid';
  await page.getByRole('button', { name: 'Kiểm tra trạng thái' }).click();
  await expect(page.getByRole('heading', { name: 'Đặt vé thành công!' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Hiện mã QR' })).toBeVisible();
  await expect(page.getByRole('timer')).toHaveCount(0);
  expect(fixture.requests.some((item) => item.path.endsWith('/qr'))).toBe(false);
  await page.getByRole('button', { name: 'Hiện mã QR' }).click();
  await expect(page.getByRole('img', { name: /Mã QR vé/ })).toBeVisible();
  await page.screenshot({
    path: testInfo.outputPath('checkout-success.png'),
    fullPage: true,
    scale: 'css',
  });
  await expectNoOverflow(page);
});

for (const provider of ['VNPay', 'PayPal']) {
  test(`checkout redirects to the server supplied ${provider} URL`, async ({ page }) => {
    const fixture = await installTicketingFixture(page, { restoreOrder: true });
    await page.goto('/checkout/hold-preview');
    await page.getByRole('radio', { name: new RegExp(provider) }).check();
    await page.getByRole('button', { name: new RegExp(`Thanh toán .* qua ${provider}`) }).click();
    await expect(page).toHaveURL(`https://payments.example.test/${provider.toLowerCase()}`);
    const request = fixture.requests.find((item) => item.path.includes('/payments/'));
    expect(request?.body).toEqual({ orderId: 'order-preview' });
  });
}

test('wallet selects tickets, presents QR, preserves filters and opens accessible sheets', async ({
  page,
}, testInfo) => {
  const fixture = await installTicketingFixture(page);
  await page.goto('/account/tickets');
  await expect(page.getByRole('heading', { name: 'Vé của tôi' })).toBeVisible();
  await page.getByRole('button', { name: 'Vé số 2', exact: true }).click();
  await expect(
    page.getByRole('article', { name: 'Sự kiện đã chọn' }).getByText('Khu A · A12')
  ).toBeVisible();
  expect(fixture.requests.some((item) => item.path.endsWith('/qr'))).toBe(false);
  await expectNoOverflow(page);
  await page.screenshot({ path: testInfo.outputPath('wallet.png'), fullPage: true, scale: 'css' });
  const filter = page.getByRole('button', { name: 'Bộ lọc', exact: true });
  await filter.click();
  await expect(page.getByRole('dialog', { name: 'Bộ lọc' })).toBeVisible();
  await page.getByLabel('Suất diễn từ ngày').fill('2030-01-01');
  await page.getByLabel('Đến ngày').fill('2031-01-01');
  await page.screenshot({
    path: testInfo.outputPath('wallet-filter.png'),
    fullPage: true,
    scale: 'css',
  });
  await page.getByRole('button', { name: 'Áp dụng' }).click();
  await expect(filter).toBeFocused();
  await expect(page).toHaveURL(/from=2030-01-01.*to=2031-01-01/);
  await page.getByRole('link', { name: 'Chi tiết: Vé số 2' }).click();
  const detail = page.getByRole('dialog', { name: 'CHI TIẾT VÉ' });
  await expect(detail).toBeVisible();
  await expect(detail.getByText('demo-ticket-2', { exact: true })).toBeVisible();
  await page.screenshot({
    path: testInfo.outputPath('wallet-detail.png'),
    fullPage: true,
    scale: 'css',
  });
  await detail.getByRole('link', { name: 'Mở mã QR', exact: true }).click();
  const presentation = page.getByRole('dialog', { name: 'Mã QR vào cổng' });
  await expect(presentation.getByRole('img', { name: /Mã QR vào cổng/ })).toBeVisible();
  const qrBounds = await presentation.locator('canvas').boundingBox();
  expect(qrBounds!.y + qrBounds!.height).toBeLessThanOrEqual(page.viewportSize()!.height);
  await page.screenshot({ path: testInfo.outputPath('wallet-qr.png'), scale: 'css' });
  await presentation.getByRole('button', { name: 'Vé trước' }).click();
  await expect(page).toHaveURL(/demo-ticket-1\/qr\?.*from=2030-01-01/);
  await expect(presentation.getByText('demo-ticket-1', { exact: true })).toBeVisible();
  expect(page.url()).not.toContain('DEMO-NOT-FOR-ADMISSION');
  expect(
    await page.evaluate(() => JSON.stringify({ ...sessionStorage, ...localStorage }))
  ).not.toContain('DEMO-NOT-FOR-ADMISSION');
  await presentation.getByRole('button', { name: 'Đóng', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'CHI TIẾT VÉ' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
});

test('layouts fit narrow phones, tablets and desktop while retaining vertical account navigation', async ({
  page,
}, testInfo) => {
  await installTicketingFixture(page);
  for (const width of [320, 390, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 1000 });
    await page.goto('/account/tickets');
    await expect(page.getByRole('article', { name: 'Sự kiện đã chọn' })).toBeVisible();
    await expectNoOverflow(page);
    const nav = page.getByRole('navigation', { name: 'Cài đặt tài khoản' });
    if (width >= 1024) {
      await expect(nav).toBeVisible();
      const profile = await nav.getByRole('link', { name: 'Hồ sơ' }).boundingBox();
      const security = await nav.getByRole('link', { name: 'Bảo mật' }).boundingBox();
      expect(security!.y).toBeGreaterThan(profile!.y);
    } else {
      await expect(nav).toBeHidden();
      await page.getByRole('button', { name: 'Cài đặt tài khoản' }).click();
      await expect(nav).toBeVisible();
      await page.getByRole('button', { name: 'Cài đặt tài khoản' }).click();
    }
    await page.goto('/checkout/hold-preview');
    await expect(page.getByRole('heading', { name: 'Thông tin nhận vé' })).toBeVisible();
    await expectNoOverflow(page);
    await page.screenshot({
      path: testInfo.outputPath(`checkout-${width}.png`),
      fullPage: true,
      scale: 'css',
    });
  }
});
