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

test('wallet opens combined details and QR in the account page and preserves filters', async ({ page }, testInfo) => {
  const fixture = await installTicketingFixture(page, { multipleOrders: true });
  await page.goto('/account/tickets');
  await expect(page.getByRole('heading', { name: 'Vé của tôi' })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Danh sách đơn hàng', exact: true }).getByRole('article')).toHaveCount(3);
  expect(fixture.requests.some((item) => item.path.endsWith('/qr'))).toBe(false);
  await page.screenshot({ path: testInfo.outputPath('wallet-orders.png'), fullPage: true, scale: 'css' });
  const filter = page.getByRole('button', { name: 'Bộ lọc', exact: true });
  await filter.click();
  await page.getByLabel('Suất diễn từ ngày').fill('2030-01-01');
  await page.getByLabel('Đến ngày').fill('2031-01-01');
  await page.getByRole('button', { name: 'Áp dụng' }).click();
  await expect(filter).toBeFocused();
  await page.getByRole('link', { name: /Chi tiết & mã QR: Vé số 2 · Đơn hàng order-preview/ }).click();
  const detail = page.getByRole('region', { name: 'Chi tiết & mã QR', exact: true });
  await expect(detail).toBeVisible();
  await expect(detail.getByText('demo-ticket-2', { exact: true })).toBeVisible();
  await expect(detail.getByText('Khu A · A12', { exact: true })).toBeVisible();
  await expect(detail.getByText('order-preview', { exact: true })).toBeVisible();
  await expect(detail.getByRole('img', { name: /Mã QR vào cổng/ })).toBeVisible();
  await expect(page.getByRole('dialog')).toHaveCount(0);
  expect(await page.evaluate(() => document.body.style.overflow)).not.toBe('hidden');
  await expectNoOverflow(page);
  await page.screenshot({ path: testInfo.outputPath('wallet-details-and-qr.png'), fullPage: true, scale: 'css' });
  await detail.getByRole('button', { name: 'Vé trước' }).click();
  await expect(page).toHaveURL(/demo-ticket-1\?.*from=2030-01-01/);
  await expect(detail.getByRole('img', { name: /Mã QR vào cổng/ })).toBeVisible();
  await expect(detail.getByRole('button', { name: 'Vé trước' })).toBeDisabled();
  expect(page.url()).not.toContain('DEMO-NOT-FOR-ADMISSION');
  expect(await page.evaluate(() => JSON.stringify({ ...sessionStorage, ...localStorage }))).not.toContain('DEMO-NOT-FOR-ADMISSION');
  await detail.getByRole('button', { name: 'Quay lại vé của tôi' }).click();
  await expect(page).toHaveURL(/account\/tickets\?.*from=2030-01-01/);
  await expect(page.getByRole('region', { name: 'Danh sách đơn hàng', exact: true })).toBeVisible();
});
test('layouts fit narrow phones, tablets and desktop while retaining vertical account navigation', async ({
  page,
}, testInfo) => {
  test.setTimeout(60_000);
  await installTicketingFixture(page, { accountLocale: 'en' });
  const chrome = () => page.evaluate(async () => {
    await document.fonts.ready;
    const measure = (selector: string) => {
      const element = document.querySelector(selector)!;
      const { x, width, height } = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      return { x, width, height, font: style.fontFamily, background: style.background };
    };
    return {
      header: measure('#root > div > header'),
      footer: measure('footer'),
      shell: measure('.account-settings-shell'),
      sidebar: measure('.account-settings-sidebar'),
      content: measure('.account-settings-content'),
      heading: measure('.account-page-heading'),
      title: measure('.account-page-heading h1'),
    };
  });
  for (const width of [320, 390, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 1000 });
    await page.goto('/account/tickets');
    await expect(page.getByRole('article', { name: 'Đơn hàng order-preview', exact: true })).toBeVisible();
    await expect(page.locator('.account-settings-language')).toHaveCount(0);
    await expectNoOverflow(page);
    const wallet = await chrome();
    const ticket = await page.getByRole('article', { name: 'Đơn hàng order-preview', exact: true }).boundingBox();
    expect(ticket!.x).toBeCloseTo(wallet.content.x);
    expect(ticket!.width).toBeCloseTo(wallet.content.width);
    await expect(page.getByRole('navigation', { name: 'Chọn sự kiện' })).toHaveCount(0);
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
    await page.goto('/account/profile');
    await expect(page.getByRole('heading', { name: 'Hồ sơ cá nhân' })).toBeVisible();
    await expect(page.locator('.account-settings-language')).toHaveCount(0);
    expect(await page.evaluate(() => localStorage.getItem('ticketbox.account.locale'))).toBe('en');
    await expectNoOverflow(page);
    const profile = await chrome();
    expect(profile.header).toEqual(wallet.header);
    expect(profile.footer).toEqual(wallet.footer);
    for (const key of ['shell', 'sidebar', 'content', 'heading', 'title'] as const) {
      expect(profile[key].x).toBeCloseTo(wallet[key].x);
      expect(profile[key].width).toBeCloseTo(wallet[key].width);
    }
    expect(profile.heading.height).toBeCloseTo(wallet.heading.height);
    expect(profile.title.height).toBeCloseTo(wallet.title.height);
    if (width < 1024) {
      await expect(nav).toBeHidden();
      await page.getByRole('button', { name: 'Cài đặt tài khoản' }).click();
      await expect(nav).toBeVisible();
      await nav.getByRole('link', { name: 'Vé của tôi', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Vé của tôi' })).toBeVisible();
      await expect(nav).toBeHidden();
    } else {
      expect(profile.sidebar.width).toBe(240);
    }
    await page.goto('/checkout/hold-preview');
    await expect(page.getByRole('heading', { name: 'Thông tin nhận vé' })).toBeVisible();
    await expectNoOverflow(page);
    await expect(page.getByRole('banner')).toHaveCount(1);
    await expect(page.getByRole('contentinfo')).toHaveCount(1);
    expect(await page.getByRole('banner').evaluate((element) => {
      const { width, height } = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      return { x: element.getBoundingClientRect().x, width, height, font: style.fontFamily, background: style.background };
    })).toEqual(wallet.header);
    await expect(page.getByRole('contentinfo')).toContainText('Ứng dụng Ticketbox');
    const mainFont = await page.locator('#checkout').evaluate((element) => getComputedStyle(element).fontFamily);
    expect(mainFont).toBe(wallet.header.font);
    const title = await page.getByRole('heading', { name: 'Thông tin nhận vé' }).boundingBox();
    const brand = await page.getByRole('banner').locator('a[href="/"]').boundingBox();
    expect(title!.x).toBeCloseTo(brand!.x);
    await page.screenshot({
      path: testInfo.outputPath(`checkout-${width}.png`),
      fullPage: true,
      scale: 'css',
    });
  }
});

test('wallet lists repeated-event orders and supports individual and global collapse', async ({ page }, testInfo) => {
  await installTicketingFixture(page, { multipleOrders: true });
  for (const width of [320, 390, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 1000 });
    await page.goto('/account/tickets');
    const orders = page.getByRole('region', { name: 'Danh sách đơn hàng', exact: true });
    await expect(orders.getByRole('article')).toHaveCount(3);
    await expect(orders.getByRole('heading', { name: 'Live Stage: Phiên Đặc Biệt', exact: true })).toHaveCount(2);
    const content = await page.locator('.account-settings-content').boundingBox();
    for (const order of await orders.getByRole('article').all()) {
      const box = await order.boundingBox();
      expect(box!.width).toBeCloseTo(content!.width);
      expect(box!.x).toBeCloseTo(content!.x);
    }
    await expect(page.getByRole('button', { name: 'Thu gọn đơn hàng order-preview', exact: true })).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('button', { name: 'Mở rộng đơn hàng order-second', exact: true })).toHaveAttribute('aria-expanded', 'false');
    await page.getByRole('button', { name: 'Mở rộng tất cả', exact: true }).click();
    await expect(orders.getByRole('link', { name: /Chi tiết & mã QR/ })).toHaveCount(5);
    await expectNoOverflow(page);
    await page.screenshot({ path: testInfo.outputPath(`wallet-orders-expanded-${width}.png`), fullPage: true, scale: 'css' });
    await page.getByRole('button', { name: 'Thu gọn tất cả', exact: true }).click();
    await expect(orders.getByRole('link', { name: /Chi tiết & mã QR/ })).toHaveCount(0);
    await page.screenshot({ path: testInfo.outputPath(`wallet-orders-collapsed-${width}.png`), fullPage: true, scale: 'css' });
    await page.getByRole('button', { name: 'Mở rộng đơn hàng order-second', exact: true }).click();
    await page.getByRole('link', { name: /Chi tiết & mã QR: Vé số 1 · Đơn hàng order-second/ }).click();
    await expect(page.getByRole('img', { name: /Mã QR vào cổng/ })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Vé trước', exact: true })).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Vé tiếp theo', exact: true })).toBeDisabled();
    await expectNoOverflow(page);
    await page.goto('/account/tickets/demo-ticket-1/qr?tab=all');
    await expect(page).toHaveURL(/account\/tickets\/demo-ticket-1\?tab=all$/);
    await expect(page.getByRole('img', { name: /Mã QR vào cổng/ })).toBeVisible();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  }
});
