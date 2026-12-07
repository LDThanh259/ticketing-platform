const { chromium } = require('playwright');
const fs = require('node:fs');
const path = require('node:path');
const { fixture } = require('./admin-workspace-fixtures.cjs');
const out = path.resolve(__dirname, '../../../docs/reports/admin-workspace-2026-12-07');
const origin = 'http://127.0.0.1:5174';
const report = { illustrativeData: true, generatedAt: new Date().toISOString(), fixtureOverrides: ['One pending event with show/ticket and rich text to exercise review and content states'], checks: [], dialogs: [], errors: [], writes: [], catalogReads: 0, auditReads: 0 };
fs.mkdirSync(path.join(out, 'screenshots'), { recursive: true });
function check(name, pass, detail) { report.checks.push({ name, pass, ...(detail === undefined ? {} : { detail }) }); if (!pass) console.log('FAIL ' + name, detail); }
async function inspectDialog(page, dialog, width, name) {
  await dialog.waitFor();
  const state = await dialog.evaluate(element => {
    const rect = element.getBoundingClientRect();
    return { tag: element.tagName, width: innerWidth, height: innerHeight, bodyWidth: document.documentElement.scrollWidth, x: rect.x, right: rect.right, top: rect.top, bottom: rect.bottom, scrollWidth: element.scrollWidth, clientWidth: element.clientWidth, focus: document.activeElement?.textContent.trim(), focusedInside: element.contains(document.activeElement), modal: element.matches(':modal') };
  });
  report.dialogs.push({ name, width, ...state });
  check(`${width}-${name}-native-and-contained`, state.tag === 'DIALOG' && state.modal && state.focusedInside);
  check(`${width}-${name}-no-overflow`, state.bodyWidth <= width && state.x >= 0 && state.right <= width && state.top >= 0 && state.bottom <= state.height && state.scrollWidth <= state.clientWidth + 1, state);
  await page.screenshot({ path: path.join(out, 'screenshots', `operations-${width}-${name}.png`), fullPage: false });
}
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  try {
    for (const width of [1440, 390, 320]) {
      const context = await browser.newContext({ viewport: { width, height: 1000 } });
      const page = await context.newPage();
      page.on('pageerror', error => report.errors.push({ width, message: error.message }));
      page.on('request', request => {
        const url = new URL(request.url());
        if (url.pathname === '/api/catalog/events/admin') report.catalogReads++;
        if (url.pathname === '/api/v1/identity/audit') report.auditReads++;
      });
      await page.route('**/api/**', async route => {
        const request = route.request();
        const url = new URL(request.url());
        if (!['GET', 'HEAD', 'OPTIONS'].includes(request.method())) {
          report.writes.push({ width, method: request.method(), path: url.pathname });
          return route.fulfill({ status: 405, json: { message: 'Browser verification is read-only' } });
        }
        if (url.pathname === '/api/catalog/events/admin') {
          const data = fixture(url).map((event, index) => index ? event : ({ ...event, status: 1,
            description: '<p>Nội dung minh họa <strong>Định dạng giữ nguyên</strong></p><script>window.__unsafeAdminHtml = true</script><img src="x" onerror="window.__unsafeAdminHtml=true">',
            shows: [{ id: 'show-browser', eventId: event.id, startAt: event.startAt, endAt: event.endAt, status: 0, ticketTypes: [{ id: 'ticket-browser', showId: 'show-browser', name: 'VIP minh họa', price: 450000, capacity: 120, minPerOrder: 1, maxPerOrder: 4, saleStartAt: event.createdAt, saleEndAt: event.startAt, status: 1 }] }],
          }));
          return route.fulfill({ status: 200, json: data });
        }
        return route.continue();
      });
      await page.goto(origin + '/admin/event-review?previewState=data', { waitUntil: 'networkidle' });
      await page.getByRole('button', { name: 'Chi tiết', exact: true }).first().waitFor();
      const beforeDetailReads = report.catalogReads;
      await page.getByRole('button', { name: 'Chi tiết', exact: true }).first().click();
      check(`${width}-event-info-tab`, await page.getByRole('heading', { name: 'Thông tin sự kiện', exact: true }).isVisible());
      await page.getByRole('tab', { name: 'Thông tin', exact: true }).focus();
      await page.keyboard.press('ArrowRight');
      check(`${width}-event-ticket-keyboard-tab`, await page.getByRole('tab', { name: 'Lịch & vé', exact: true }).evaluate(element => element === document.activeElement && element.getAttribute('aria-selected') === 'true') && await page.getByText('VIP minh họa', { exact: true }).isVisible());
      await page.keyboard.press('End');
      check(`${width}-event-content-keyboard-tab`, await page.getByRole('tab', { name: 'Nội dung & ảnh', exact: true }).evaluate(element => element === document.activeElement && element.getAttribute('aria-selected') === 'true') && await page.getByText('Định dạng giữ nguyên', { exact: true }).isVisible());
      check(`${width}-event-safe-rich-text`, await page.getByText('Định dạng giữ nguyên', { exact: true }).evaluate(element => element.tagName === 'STRONG') && await page.evaluate(() => !window.__unsafeAdminHtml && !document.querySelector('.ws-event-detail img[onerror],.ws-event-detail script')));
      check(`${width}-event-tabs-use-existing-record`, beforeDetailReads === report.catalogReads);
      await page.screenshot({ path: path.join(out, 'screenshots', `operations-${width}-event-content.png`), fullPage: false });
      const detailLayout = await page.evaluate(() => ({ width: innerWidth, bodyWidth: document.documentElement.scrollWidth, headings: document.querySelectorAll('main h1').length }));
      check(`${width}-event-detail-layout`, detailLayout.bodyWidth <= width && detailLayout.headings === 1, detailLayout);
      for (const action of ['Phê duyệt', 'Từ chối']) {
        const trigger = page.getByRole('button', { name: action, exact: true });
        await trigger.click();
        const dialog = page.getByRole('dialog', { name: action === 'Phê duyệt' ? 'Phê duyệt sự kiện' : 'Từ chối sự kiện', exact: true });
        await inspectDialog(page, dialog, width, action === 'Phê duyệt' ? 'event-approve' : 'event-reject');
        check(`${width}-${action}-safe-focus`, await dialog.getByRole('button', { name: 'Hủy', exact: true }).evaluate(element => element === document.activeElement));
        await page.keyboard.press('Escape');
        check(`${width}-${action}-escape-and-focus`, await dialog.count() === 0 && await trigger.evaluate(element => element === document.activeElement));
      }
      await page.goto(origin + '/admin/audit?previewState=data', { waitUntil: 'networkidle' });
      const auditTrigger = page.getByRole('button', { name: 'Chi tiết', exact: true }).first();
      await auditTrigger.waitFor(); const beforeAuditDetailReads = report.auditReads;
      await auditTrigger.click();
      const auditDialog = page.getByRole('dialog', { name: 'Chi tiết nhật ký', exact: true });
      await inspectDialog(page, auditDialog, width, 'audit-detail');
      check(`${width}-audit-detail-uses-row`, beforeAuditDetailReads === report.auditReads && await auditDialog.getByText('password.reset', { exact: true }).isVisible());
      await page.keyboard.press('Escape');
      check(`${width}-audit-escape-and-focus`, await auditDialog.count() === 0 && await auditTrigger.evaluate(element => element === document.activeElement));
      await page.goto(origin + '/admin/outbox?previewState=data', { waitUntil: 'networkidle' });
      for (const action of ['Xử lý lại', 'Bỏ qua có lý do']) {
        const trigger = page.getByRole('button', { name: action, exact: true });
        await trigger.click();
        const dialog = page.getByRole('dialog', { name: action === 'Xử lý lại' ? 'Xác nhận xử lý lại sự kiện' : 'Xác nhận bỏ qua sự kiện', exact: true });
        await inspectDialog(page, dialog, width, action === 'Xử lý lại' ? 'outbox-replay' : 'outbox-dismiss');
        check(`${width}-${action}-safe-focus`, await dialog.getByRole('button', { name: 'Hủy', exact: true }).evaluate(element => element === document.activeElement));
        await page.keyboard.press('Escape');
        check(`${width}-${action}-escape-and-focus`, await dialog.count() === 0 && await trigger.evaluate(element => element === document.activeElement));
      }
      await page.getByRole('button', { name: 'Lịch sử xử lý', exact: true }).click();
      const history = page.getByRole('dialog', { name: 'Lịch sử xử lý', exact: true });
      await inspectDialog(page, history, width, 'outbox-history');
      await page.keyboard.press('Escape');
      check(`${width}-outbox-history-escape`, await history.count() === 0);
      await context.close();
    }
  } finally {
    await browser.close();
    fs.writeFileSync(path.join(out, 'browser-operations-results.json'), JSON.stringify(report, null, 2));
  }
  console.log(JSON.stringify({ checks: report.checks.length, failures: report.checks.filter(check => !check.pass), errors: report.errors, writes: report.writes }, null, 2));
  if (report.checks.some(check => !check.pass) || report.errors.length || report.writes.length) process.exitCode = 1;
})().catch(error => { console.error(error); fs.writeFileSync(path.join(out, 'browser-operations-results.json'), JSON.stringify({ ...report, fatal: error.message }, null, 2)); process.exitCode = 1; });
