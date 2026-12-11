// Synthetic schedule and sales fixtures. Run against a local production preview.
const { chromium } = require(process.env.PLAYWRIGHT_MODULE_PATH || 'playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const origin = process.env.DISCOVERY_PREVIEW_URL || 'http://127.0.0.1:5178';
if (!/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(origin)) throw new Error('Only local preview origins are supported.');
const out = path.resolve(__dirname, '../../../docs/reports/discovery-status-2026-12-11');
fs.mkdirSync(out, { recursive: true });
const now = Date.parse('2030-12-11T13:00:00Z');
const category = { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' };
const ticket = (status = 1, price = 12) => ({ id: 'ticket', name: 'GA', status, price, capacity: 100, minPerOrder: 1, maxPerOrder: 4,
  saleStartAt: '2030-12-01T00:00:00Z', saleEndAt: '2030-12-17T00:00:00Z' });
const show = (overrides = {}) => ({ id: 'show', status: 0, startAt: '2030-12-17T12:30:00Z', endAt: '2030-12-17T15:30:00Z', ticketTypes: [ticket()], ...overrides });
const event = (id, title, shows, overrides = {}) => ({ id, title, shows, categorySlug: category.slug, categoryName: category.name,
  bannerMediaId: id, status: 2, mode: 1, currency: 'USD', startAt: '2030-12-09T12:30:00Z', endAt: '2030-12-17T15:30:00Z', ...overrides });
const all = [
  event('live', 'Hồn Ai Nấy Giữ — đang diễn ra', [show({ status: 1, startAt: '2030-12-11T12:30:00Z', endAt: '2030-12-11T15:30:00Z', ticketTypes: [ticket(3)] })]),
  event('recurring', 'Tấm Cám — suất tiếp theo', [show({ id: 'old', status: 2, startAt: '2030-12-09T12:30:00Z', endAt: '2030-12-09T15:30:00Z', ticketTypes: [ticket(3, 1)] }), show()]),
  event('soldout', 'Sự kiện hết vé', [show({ ticketTypes: [ticket(2)] })]),
  event('notopen', 'Sự kiện chưa mở bán', [show({ ticketTypes: [ticket(0)] })]),
  event('free', 'Sự kiện miễn phí', [show({ ticketTypes: [ticket(1, 0)] })]),
  event('unknown', 'Sự kiện chưa công bố giá', [show({ ticketTypes: [] })]),
  event('closed', 'Sự kiện đã ngừng bán', [show({ ticketTypes: [ticket(3)] })]),
  event('past', '12 Bà Mụ — đã kết thúc', [show({ status: 2, startAt: '2030-12-10T12:30:00Z', endAt: '2030-12-10T15:30:00Z', ticketTypes: [ticket(3)] })], { status: 3 }),
];
const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="960" height="540"><defs><linearGradient id="g"><stop stop-color="#183f46"/><stop offset="1" stop-color="#503063"/></linearGradient></defs><path fill="url(#g)" d="M0 0h960v540H0z"/><text x="60" y="280" font-size="48" font-family="sans-serif" fill="white">LOCAL STATUS FIXTURE</text></svg>';
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const results = [];
  try {
    for (const width of [1440, 390, 320]) {
      const context = await browser.newContext({ viewport: { width, height: 900 }, serviceWorkers: 'block', timezoneId: 'Asia/Ho_Chi_Minh', reducedMotion: 'reduce' });
      const page = await context.newPage();
      await page.addInitScript(({ now }) => {
        Date.now = () => now;
        // Exercise deterministic manual paging; auto-loading has separate coverage.
        window.IntersectionObserver = undefined;
      }, { now });
      const errors = [];
      page.on('pageerror', error => errors.push(error.message));
      await page.route('**/api/**', route => {
        const url = new URL(route.request().url());
        if (url.pathname.includes('/media/')) return route.fulfill({ contentType: 'image/svg+xml', body: svg });
        if (url.pathname.endsWith('/session')) return route.fulfill({ json: { authenticated: false, authStrength: 'guest' } });
        if (url.pathname.endsWith('/categories')) return route.fulfill({ json: { success: true, data: [category] } });
        if (url.pathname.endsWith('/events')) {
          const params = url.searchParams;
          const items = params.has('uncategorized') || (params.has('category') && params.get('category') !== category.slug) ? [] : all;
          const number = Number(params.get('page') || 1), size = Number(params.get('pageSize') || 12);
          return route.fulfill({ json: { success: true, data: { items: items.slice((number - 1) * size, number * size),
            totalCount: items.length, pageNumber: number, pageSize: size, totalPages: Math.ceil(items.length / size),
            hasNext: number * size < items.length, hasPrevious: number > 1 } } });
        }
        return route.fulfill({ status: 404, json: {} });
      });
      await page.goto(`${origin}/catalog?pageSize=2`);
      await page.getByText('Tấm Cám — suất tiếp theo', { exact: true }).waitFor();
      const anchor = page.locator('[data-catalog-event="recurring"]');
      const anchorNode = await anchor.elementHandle();
      for (let attempts = 0; attempts < 6; attempts++) {
        if (await page.locator('[data-catalog-event="past"]').count()) break;
        const more = page.getByRole('button', { name: /Xem thêm sự kiện|Đang tải…/ });
        await more.waitFor();
        await more.click();
        await page.waitForFunction(() => !document.querySelector('button[disabled]'));
      }
      await page.locator('[data-catalog-event="past"]').waitFor();
      assert(await anchor.evaluate((node, previous) => node === previous, anchorNode), 'Existing card was replaced during paging');
      for (const heading of ['Đang diễn ra', 'Sắp diễn ra', 'Đã diễn ra']) assert.equal(await page.getByRole('heading', { name: heading, exact: true }).count(), 1);
      const expected = { live: ['Đã ngừng bán'], soldout: ['Hết vé'], notopen: ['Chưa mở bán'], free: ['Miễn phí'], unknown: ['Giá chưa công bố'], closed: ['Đã ngừng bán'], past: ['Đã kết thúc'] };
      for (const [id, labels] of Object.entries(expected)) {
        const card = page.locator(`[data-catalog-event="${id}"]`);
        for (const label of labels) assert.equal(await card.getByText(label, { exact: true }).count(), 1, `${id}: ${label}`);
        assert.equal(await card.getByText('Đang diễn ra', { exact: true }).count(), 0, `${id} has a second status badge`);
        assert(!/Từ|Đang cập nhật/.test(await card.innerText()), `${id} advertises an unavailable price`);
      }
      assert((await anchor.innerText()).includes('17/12'), 'Recurring card uses the old show date');
      assert(/Từ\s+12,00\s+US\$/.test(await anchor.innerText()), 'Paid card lost its price');
      await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'instant' }));
      await page.screenshot({ path: path.join(out, `catalog-${width}.png`), fullPage: true });
      await page.goto(origin);
      const homeSection = page.locator('section#stage-art');
      await homeSection.getByRole('heading', { name: 'Tấm Cám — suất tiếp theo', exact: true }).waitFor();
      await homeSection.getByText('Đã ngừng bán', { exact: true }).first().waitFor();
      for (const [id, labels] of Object.entries(expected)) {
        const card = homeSection.locator(`a[href="/event/${id}"]`);
        for (const label of labels) assert.equal(await card.getByText(label, { exact: true }).count(), 1, `Home ${id}: ${label}`);
        assert.equal(await card.getByText('Đang diễn ra', { exact: true }).count(), 0, `Home ${id} has a second status badge`);
        assert(!/Từ|Đang cập nhật/.test(await card.innerText()));
      }
      const recurringHome = homeSection.locator('a[href="/event/recurring"]');
      assert((await recurringHome.innerText()).includes('17/12'));
      assert(/Từ\s+12,00\s+US\$/.test(await recurringHome.innerText()));
      assert(await page.getByText('Đã ngừng bán', { exact: true }).count() >= 4, 'Home posters/hero lost labels');
      assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Page overflows');
      await page.screenshot({ path: path.join(out, `home-${width}.png`) });
      await homeSection.scrollIntoViewIfNeeded();
      await page.screenshot({ path: path.join(out, `home-status-${width}.png`) });
      assert.deepEqual(errors, []);
      results.push({ width, passed: true, errors });
      await context.close();
    }
    fs.writeFileSync(path.join(out, 'browser-verification.json'), JSON.stringify({ fixtureData: true, fixedTime: new Date(now).toISOString(), browser: browser.version(), results }, null, 2));
    console.log(JSON.stringify(results, null, 2));
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exit(1); });
