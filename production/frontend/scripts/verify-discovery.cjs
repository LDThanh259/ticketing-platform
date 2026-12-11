// UI verification uses synthetic events and posters; no production API is called.
const { chromium } = require(process.env.PLAYWRIGHT_MODULE_PATH || 'playwright');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const origin = process.env.DISCOVERY_PREVIEW_URL || 'http://127.0.0.1:5178';
if (!/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(origin)) throw new Error('Only local preview origins are supported.');
const out = process.env.DISCOVERY_REPORT_DIR
  ? path.resolve(process.env.DISCOVERY_REPORT_DIR)
  : path.resolve(__dirname, '../../../docs/reports/home-catalog-performance-2026-12-11');
fs.mkdirSync(out, { recursive: true });
const categories = [
  { slug: 'live-music', name: 'Nhạc sống' },
  { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' },
  { slug: 'workshop', name: 'Hội thảo & Workshop' },
];
const all = Array.from({ length: 80 }, (_, index) => ({
  id: `event-${index + 1}`, title: `${index % 2 ? 'Đêm nhạc mùa đông' : 'Sân khấu cuối tuần'} · ${index + 1}`,
  categorySlug: categories[index % categories.length].slug,
  categoryName: categories[index % categories.length].name,
  bannerMediaId: `poster-${index + 1}`, status: 2, mode: 0, currency: 'VND',
  startAt: '2030-12-14T12:00:00Z', endAt: '2030-12-14T15:00:00Z',
  venueSnapshot: { name: 'Nhà hát Thành phố', district: 'Quận 1', province: 'TP. Hồ Chí Minh' },
  shows: [{ id: `show-${index}`, status: 0, startAt: '2030-12-14T12:00:00Z', endAt: '2030-12-14T15:00:00Z',
    ticketTypes: [{ id: `ticket-${index}`, price: 350000, name: 'Phổ thông', capacity: 100, minPerOrder: 1, maxPerOrder: 4,
      saleStartAt: '2026-01-01T00:00:00Z', saleEndAt: '2030-12-14T12:00:00Z', status: 1 }] }],
}));
const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="960" height="540"><defs><linearGradient id="a"><stop stop-color="#173e47"/><stop offset="1" stop-color="#4f2358"/></linearGradient></defs><path fill="url(#a)" d="M0 0h960v540H0z"/><circle cx="700" cy="200" r="180" fill="#51cf9c" opacity=".3"/><text x="65" y="225" fill="#fff" font-family="sans-serif" font-size="54" font-weight="bold">LIVE EXPERIENCE</text><text x="65" y="295" fill="#a5f3c3" font-family="sans-serif" font-size="28">LOCAL UX VERIFICATION</text></svg>';
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const results = [];
  try {
    for (const width of [1440, 390, 320]) {
      const context = await browser.newContext({ viewport: { width, height: 900 }, reducedMotion: 'reduce', serviceWorkers: 'block' });
      const page = await context.newPage();
      const errors = [], requests = [], scripts = [];
      page.on('pageerror', error => errors.push(error.message));
      page.on('response', response => { if (/\/assets\/.*\.js$/.test(response.url())) scripts.push(response.url().split('/').pop()); });
      await page.route('**/api/**', async route => {
        const url = new URL(route.request().url());
        if (url.pathname.includes('/media/')) return route.fulfill({ contentType: 'image/svg+xml', body: svg });
        if (url.pathname.endsWith('/session')) return route.fulfill({ json: { authenticated: false, authStrength: 'guest' } });
        if (url.pathname.endsWith('/categories')) return route.fulfill({ json: { success: true, data: categories } });
        if (url.pathname.endsWith('/events')) {
          requests.push(url.search);
          let items = all;
          const p = url.searchParams;
          if (p.has('category')) items = items.filter(item => item.categorySlug === p.get('category'));
          if (p.has('q')) items = items.filter(item => item.title.toLowerCase().includes(p.get('q').toLowerCase()));
          if (p.has('uncategorized')) items = [];
          const size = Number(p.get('pageSize') || 12), number = Number(p.get('page') || 1);
          return route.fulfill({ json: { success: true, data: { items: items.slice((number - 1) * size, number * size),
            totalCount: items.length, pageNumber: number, pageSize: size, totalPages: Math.ceil(items.length / size),
            hasNext: number * size < items.length, hasPrevious: number > 1 } } });
        }
        return route.fulfill({ status: 404, json: { title: 'Fixture endpoint unavailable' } });
      });
      await page.goto(origin);
      await page.getByRole('link', { name: 'Xem chi tiết', exact: true }).first().waitFor();
      await page.getByRole('heading', { name: 'Nhạc sống', exact: true }).waitFor();
      await page.screenshot({ path: path.join(out, `home-${width}.png`) });
      assert(!(await page.getByRole('button', { name: 'Xem video' }).count()));
      const hero = await page.locator('main img').first().evaluate(img => ({ loading: img.loading, priority: img.fetchPriority }));
      assert.deepEqual(hero, { loading: 'eager', priority: 'high' });
      const initialScripts = [...new Set(scripts)];
      assert(!initialScripts.some(name => /konva|CreateEvent|CheckoutPage|UsersPage/.test(name)), 'Unrelated page was loaded on Home');
      assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'Home overflows');
      await page.goto(`${origin}/catalog`);
      await page.locator('[data-catalog-event]').first().waitFor();
      await page.screenshot({ path: path.join(out, `catalog-${width}.png`) });
      const card = page.locator('[data-catalog-event]').first();
      assert.equal(await card.getAttribute('href'), '/event/event-1');
      const before = requests.length;
      await page.getByRole('searchbox', { name: 'Tìm kiếm', exact: true }).fill('nhạc');
      await page.waitForURL('**/catalog?q=*');
      await page.getByText('“nhạc” · 40 sự kiện', { exact: true }).waitFor();
      const searchRequests = requests.slice(before).map(search => new URLSearchParams(search));
      assert.equal(searchRequests.filter(params => params.get('q') === 'nhạc' && params.get('page') === '1').length, 1, 'Search repeats the first page');
      await page.getByRole('button', { name: 'Xóa tất cả bộ lọc', exact: true }).click();
      await page.waitForURL('**/catalog');
      assert.equal(await page.getByRole('searchbox', { name: 'Tìm kiếm', exact: true }).inputValue(), '');
      await page.getByText('Tất cả các ngày', { exact: true }).click();
      const date = await page.getByLabel('Từ ngày (UTC)').boundingBox();
      assert(date.x >= 0 && date.x + date.width <= width, 'Date filter overflows');
      await page.screenshot({ path: path.join(out, `catalog-dates-${width}.png`) });
      await page.getByText('Tất cả các ngày', { exact: true }).click();
      await page.getByText('Bộ lọc', { exact: true }).click();
      const select = await page.locator('select').boundingBox();
      assert(select.x >= 0 && select.x + select.width <= width, 'Category filter overflows');
      assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'Catalog overflows');
      assert.deepEqual(errors, []);
      results.push({ width, initialScripts, passed: true, errors });
      await context.close();
    }
    fs.writeFileSync(path.join(out, 'browser-verification.json'), JSON.stringify({ fixtureData: true, browser: browser.version(), results }, null, 2));
    console.log(JSON.stringify(results, null, 2));
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exit(1); });
