// Chụp ảnh minh chứng cho báo cáo từ dataset demo (Docker Compose local).
//
// Vì sao dùng Playwright: bản capture cũ (scripts/capture_datn_screenshots.py) điều khiển
// Chrome qua CDP và cần cookie export tay. Script này tự đăng nhập bằng UI nên không
// phải xử lý cookie/QR token trong log.
//
// Chạy:
//   npm i playwright@1.49.1 && npx playwright install chromium   # một lần, ở thư mục tạm
//   $env:PLAYWRIGHT_MODULE = "$env:TEMP\pwcap\node_modules\playwright\index.mjs"
//   node scripts/capture_datn_demo.mjs
//
// Ảnh ghi vào docs/datn/screenshots. Không ghi cookie/token/QR ra stdout.

import { mkdir, readFile } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const modulePath = process.env.PLAYWRIGHT_MODULE;
if (!modulePath) {
  console.error('Set PLAYWRIGHT_MODULE to the installed playwright entry (index.mjs).');
  process.exit(2);
}

const { chromium } = await import(pathToFileURL(resolve(modulePath)).href);

const BASE = process.env.CAPTURE_BASE_URL ?? 'http://localhost:3000';
const OUT = resolve(process.cwd(), 'docs/datn/screenshots');
const EVENT_VND = 'c1100000-0000-0000-0000-000000000001';
const EVENT_USD = 'c1100000-0000-0000-0000-000000000002';

// Load only capture credentials from the ignored local env file; never print them.
try {
  const localEnv = await readFile(resolve('production/.env'), 'utf8');
  for (const line of localEnv.split(/\r?\n/)) {
    const match = line.match(/^\s*(CAPTURE_CUSTOMER_EMAIL|CAPTURE_CUSTOMER_PASSWORD|CAPTURE_STAFF_EMAIL|CAPTURE_STAFF_PASSWORD)\s*=\s*(.*?)\s*$/);
    if (match && process.env[match[1]] === undefined) {
      process.env[match[1]] = match[2].replace(/^(["'])(.*)\1$/, '$2');
    }
  }
} catch {
  // The local env file is optional when the variables are supplied by a secret store.
}

const requiredEnv = (key) => {
  const value = process.env[key];
  if (!value) throw new Error(`Missing ${key}; set it in ignored production/.env or the process environment.`);
  return value;
};
const CUSTOMER = {
  email: process.env.CAPTURE_CUSTOMER_EMAIL ?? 'datn-demo2@example.test',
  password: requiredEnv('CAPTURE_CUSTOMER_PASSWORD'),
};
const STAFF = {
  email: process.env.CAPTURE_STAFF_EMAIL ?? 'staff.demo@example.test',
  password: requiredEnv('CAPTURE_STAFF_PASSWORD'),
};

const shot = async (page, name) => {
  await page.screenshot({ path: join(OUT, `${name}.png`), fullPage: true });
  console.log(`  ✓ ${name}.png`);
};

const login = async (page, creds) => {
  await page.goto(`${BASE}/auth/login`, { waitUntil: 'networkidle' });
  await page.getByLabel('Email').fill(creds.email);
  await page.getByLabel('Mật khẩu').fill(creds.password);
  await Promise.all([
    page.waitForURL((url) => !url.pathname.startsWith('/auth/login'), { timeout: 20000 }),
    page.locator('button[type="submit"]').click(),
  ]);
  await page.waitForLoadState('networkidle');
};

// Phiên OIDC có TTL ngắn; trang được bảo vệ tự chuyển về /auth khi hết phiên.
// Trước mỗi ảnh cần đăng nhập, kiểm tra lại và login lại nếu cần.
const ensureLogin = async (page, creds) => {
  if (!page.url().startsWith(BASE)) {
    await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
  }
  const state = await page.evaluate(async () => {
    const response = await fetch('/api/v1/session');
    const body = await response.json();
    return Boolean(body?.data?.authenticated);
  });
  if (!state) await login(page, creds);
};

await mkdir(OUT, { recursive: true });
const browser = await chromium.launch();

try {
  // ---- Khách chưa đăng nhập ------------------------------------------------
  const guest = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const home = await guest.newPage();
  await home.goto(`${BASE}/`, { waitUntil: 'networkidle' });
  await home.waitForTimeout(1200);
  await shot(home, 'datn-01-home');

  await home.goto(`${BASE}/catalog`, { waitUntil: 'networkidle' });
  await home.waitForTimeout(1200);
  await shot(home, 'datn-02-catalog');

  await home.goto(`${BASE}/event/${EVENT_VND}`, { waitUntil: 'networkidle' });
  await home.waitForTimeout(1500);
  await shot(home, 'datn-03-event-detail');

  await home.goto(`${BASE}/event/${EVENT_USD}`, { waitUntil: 'networkidle' });
  await home.waitForTimeout(1500);
  await shot(home, 'datn-05-event-usd');

  // ---- Customer: chọn ghế + ví vé ------------------------------------------
  const customer = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const buyer = await customer.newPage();
  await login(buyer, CUSTOMER);

  await buyer.goto(`${BASE}/event/${EVENT_VND}/booking`, { waitUntil: 'networkidle' });
  await buyer.waitForTimeout(2500);
  // Sơ đồ chỉ vẽ ghế sau khi chọn một khu vực — click "Khán đài A" để ảnh có ma trận ghế.
  const section = buyer.locator('text=Khán đài A').first();
  if (await section.count()) {
    await section.click();
    await buyer.waitForTimeout(2500);
  }
  await shot(buyer, 'datn-04-booking-seat');

  await buyer.goto(`${BASE}/account/tickets`, { waitUntil: 'networkidle' });
  await ensureLogin(buyer, CUSTOMER);
  await buyer.goto(`${BASE}/account/tickets`, { waitUntil: 'networkidle' });
  await buyer.waitForTimeout(2000);
  await shot(buyer, 'datn-06-tickets');

  const ticketId = process.env.CAPTURE_TICKET_ID;
  if (ticketId) {
    await ensureLogin(buyer, CUSTOMER);
    await buyer.goto(`${BASE}/account/tickets/${ticketId}/qr`, { waitUntil: 'networkidle' });
    // QR vẽ trên <canvas> sau khi API trả token — chờ canvas để ảnh không phải ví vé.
    try {
      await buyer.waitForSelector('canvas', { timeout: 10000 });
    } catch {
      console.log('  ! canvas QR chưa xuất hiện, ảnh có thể là ví vé');
    }
    await buyer.waitForTimeout(800);
    await shot(buyer, 'datn-07-ticket-qr');
  } else {
    console.log('  ! Skipping QR screenshot; set CAPTURE_TICKET_ID to a demo ticket when needed.');
  }

  // ---- PayPal sandbox: trang duyệt (KHÔNG approve) --------------------------
  const approvalUrl = process.env.CAPTURE_PAYPAL_APPROVAL_URL;
  if (approvalUrl) {
    const paypal = await guest.newPage();
    await paypal.goto(approvalUrl, { waitUntil: 'domcontentloaded' });
    await paypal.waitForTimeout(4000);
    await paypal.screenshot({ path: join(OUT, 'datn-08-paypal-sandbox.png'), fullPage: false });
    console.log('  ✓ datn-08-paypal-sandbox.png');
    await paypal.close();
  }

  // ---- Staff: màn hình quét/vé ---------------------------------------------
  const staff = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const scanner = await staff.newPage();
  await ensureLogin(scanner, STAFF);
  await scanner.goto(`${BASE}/scanner`, { waitUntil: 'networkidle' });
  await scanner.waitForTimeout(2000);
  await shot(scanner, 'datn-09-scanner');

  console.log(`Done. Images in ${OUT}`);
} finally {
  await browser.close();
}
