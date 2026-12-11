// Local synthetic data only. Writes are simulated in memory, never forwarded.
const { chromium } = require(process.env.PLAYWRIGHT_MODULE_PATH || 'playwright');
const { fixture } = require('./admin-workspace-fixtures.cjs');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const origin = process.env.MEMBER_ACCESS_PREVIEW_URL || 'http://127.0.0.1:5178';
if (!/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(origin))
  throw new Error('Only local preview origins are supported.');
const out = path.resolve(__dirname, '../../../docs/reports/member-access-2026-12-11');
fs.mkdirSync(out, { recursive: true });
const roleNames = {
  org_admin: 'Quản trị tổ chức',
  organizer: 'Nhà tổ chức',
  org_owner: 'Chủ sở hữu',
  org_staff: 'Nhân viên',
  customer: 'Khách hàng',
};
const roles = Object.keys(roleNames).map((name) => ({ id: name, name, scope: 'org' }));
const rights = [
  { id: 'edit', key: 'catalog.events.update', description: 'Chỉnh sửa sự kiện', scope: 'org' },
  {
    id: 'reports',
    key: 'catalog.events.reports.read',
    description: 'Xem báo cáo sự kiện',
    scope: 'org',
  },
  {
    id: 'long',
    key: 'catalog.events.permissions.long_permission_key_for_organization_scope',
    description: 'Quyền có mô tả dài để kiểm tra bố cục trên màn hình nhỏ và khi phóng to chữ',
    scope: 'org',
  },
];
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const results = [];
  try {
    for (const width of [1440, 1024, 390, 320]) {
      const context = await browser.newContext({
        viewport: { width, height: 1000 },
        reducedMotion: 'reduce',
        serviceWorkers: 'block',
      });
      await context.addInitScript(() => localStorage.setItem('admin-theme', 'workspace'));
      const page = await context.newPage();
      const errors = [],
        writes = [];
      let assigned = roles
        .slice(0, 4)
        .map((role) => ({ roleId: role.id, roleName: role.name, orgId: 'org-1' }));
      let overrides = [];
      let failAssignments = false;
      await page.route('**/*', (route) => {
        const url = new URL(route.request().url());
        if (url.hostname === 'fonts.googleapis.com')
          return route.fulfill({ contentType: 'text/css', body: '' });
        if (url.origin !== origin && !url.pathname.startsWith('/api/')) return route.abort();
        if (!url.pathname.startsWith('/api/')) return route.continue();
        const request = route.request();
        const method = request.method();
        if (method !== 'GET')
          writes.push({ method, path: url.pathname, body: request.postDataJSON() });
        const base = '/api/v1/orgs/org-1/members/user-1';
        let data;
        if (url.pathname === '/api/v1/orgs/org-1/members')
          data = [
            {
              id: 'm1',
              orgId: 'org-1',
              userId: 'user-1',
              displayName: 'La Maritza Show',
              email: 'maritza@example.test',
              status: 'active',
              rowVersion: 1,
            },
          ];
        else if (url.pathname === '/api/v1/orgs/org-1/roles') data = roles;
        else if (url.pathname === '/api/v1/orgs/org-1/permissions') data = rights;
        else if (url.pathname.startsWith(`${base}/`)) {
          if (failAssignments)
            return route.fulfill({ status: 503, json: { title: 'Unavailable' } });
          if (url.pathname.endsWith('/roles')) {
            if (method === 'POST') {
              const role = roles.find((role) => role.id === request.postDataJSON().roleId);
              assigned.push({ roleId: role.id, roleName: role.name, orgId: 'org-1' });
            }
            data = assigned;
          } else if (url.pathname.endsWith('/permissions')) {
            if (method === 'POST') {
              const body = request.postDataJSON();
              overrides.push({
                permissionId: body.permissionId,
                permissionKey: rights.find((right) => right.id === body.permissionId).key,
                effect: body.effect,
              });
            }
            data = overrides;
          } else if (method === 'DELETE' && url.pathname.includes('/roles/')) {
            assigned = assigned.filter((role) => role.roleId !== url.pathname.split('/').pop());
            data = {};
          } else if (method === 'DELETE' && url.pathname.includes('/permissions/')) {
            overrides = overrides.filter(
              (right) => right.permissionId !== url.pathname.split('/').pop()
            );
            data = {};
          }
        } else data = fixture(url);
        if (data === undefined)
          return route.fulfill({ status: 501, json: { title: 'Fixture endpoint unavailable' } });
        return route.fulfill({
          json: { success: true, data },
          headers: { 'set-cookie': 'XSRF-TOKEN=local-fixture; Path=/; SameSite=Lax' },
        });
      });
      page.on('pageerror', (error) => errors.push(error.message));
      await page.goto(`${origin}/admin/orgs?orgId=org-1`);
      await page
        .getByRole('button', { name: 'Vai trò và quyền', exact: true })
        .waitFor({ timeout: 10000 })
        .catch(async (error) => {
          console.error(
            'Preview diagnostics:',
            page.url(),
            await page.locator('body').innerText(),
            errors
          );
          throw error;
        });
      await page.getByRole('button', { name: 'Vai trò và quyền', exact: true }).click();
      const panel = page.getByRole('region', { name: 'Quyền truy cập · La Maritza Show' });
      await panel.getByRole('button', { name: 'Gỡ vai trò Chủ sở hữu' }).waitFor();
      assert.equal(
        await panel.getByRole('list', { name: 'Vai trò đã gán' }).locator('li').count(),
        4
      );
      assert.equal(
        await panel.getByLabel('Vai trò tổ chức').locator('option').count(),
        2,
        'Assigned roles remain selectable'
      );
      assert.equal(await panel.getByRole('radio', { name: 'Cho phép' }).isChecked(), true);
      const checkLayout = async () => {
        const result = await panel.evaluate((element) => ({
          overflow: document.documentElement.scrollWidth > innerWidth,
          controls: [...element.querySelectorAll('button,select')].every((control) => {
            const r = control.getBoundingClientRect();
            return r.width >= 44 && r.left >= 0 && r.right <= innerWidth && r.height >= 44;
          }),
          columns: getComputedStyle(element.querySelector('.member-access-grid'))
            .gridTemplateColumns,
        }));
        assert(!result.overflow, 'Page overflows');
        assert(result.controls, 'Controls are clipped or too small');
        return result;
      };
      const layout = await checkLayout();
      await panel.screenshot({ path: path.join(out, `access-${width}.png`) });
      await panel.getByLabel('Vai trò tổ chức').selectOption('customer');
      assert.equal(writes.length, 0, 'Selecting a role submitted a write');
      await panel.getByRole('button', { name: 'Gán vai trò', exact: true }).click();
      await panel.getByRole('button', { name: 'Gỡ vai trò Khách hàng' }).waitFor();
      await panel.getByRole('radio', { name: 'Cho phép' }).focus();
      await page.keyboard.press('ArrowRight');
      assert(
        await panel.getByRole('radio', { name: 'Từ chối' }).isChecked(),
        'Radio keyboard navigation failed'
      );
      await page.keyboard.press('ArrowLeft');
      assert(
        await panel.getByRole('radio', { name: 'Cho phép' }).isChecked(),
        'Radio keyboard navigation failed'
      );
      await panel.getByLabel('Quyền tổ chức').selectOption('edit');
      await panel.getByRole('radio', { name: 'Từ chối' }).check();
      assert.equal(writes.length, 1, 'Changing the effect submitted a write');
      await panel.getByRole('button', { name: 'Gán quyền', exact: true }).click();
      await panel.getByRole('button', { name: 'Gỡ quyền catalog.events.update' }).waitFor();
      assert.deepEqual(writes[1].body, { permissionId: 'edit', effect: 'deny' });
      assert(
        await panel
          .getByRole('list', { name: 'Quyền riêng đã gán' })
          .getByText('Từ chối', { exact: true })
          .isVisible()
      );
      await panel.screenshot({ path: path.join(out, `access-assigned-${width}.png`) });
      await panel.getByRole('button', { name: 'Gỡ quyền catalog.events.update' }).click();
      await panel.getByText('Chưa có quyền riêng', { exact: true }).waitFor();
      await panel.getByRole('button', { name: 'Đóng phân quyền' }).click();
      assert(
        await page
          .getByRole('button', { name: 'Vai trò và quyền', exact: true })
          .evaluate((node) => node === document.activeElement),
        'Closing did not return focus'
      );
      failAssignments = true;
      await page.getByRole('button', { name: 'Vai trò và quyền', exact: true }).click();
      await panel.getByRole('button', { name: 'Thử tải lại quyền' }).waitFor();
      assert.equal(await panel.getByRole('form', { name: 'Gán vai trò', exact: true }).count(), 0);
      failAssignments = false;
      await panel.getByRole('button', { name: 'Thử tải lại quyền' }).click();
      await panel.getByRole('list', { name: 'Vai trò đã gán' }).waitFor();
      await panel.getByLabel('Quyền tổ chức').selectOption('long');
      await panel.getByRole('button', { name: 'Gán quyền', exact: true }).click();
      await panel.getByRole('button', { name: `Gỡ quyền ${rights[2].key}` }).waitFor();
      await checkLayout();
      if (width === 320) {
        for (const role of assigned.slice()) {
          const remove = panel.getByRole('button', {
            name: `Gỡ vai trò ${roleNames[role.roleName]}`,
            exact: true,
          });
          await remove.click();
          await remove.waitFor({ state: 'detached' });
        }
        await panel.getByText('Chưa được gán vai trò.', { exact: true }).waitFor();
        await checkLayout();
      }
      if (width === 1440) {
        await panel.evaluate((element) => {
          const nodes = [element, ...element.querySelectorAll('*')];
          const sizes = nodes.map((node) => getComputedStyle(node).fontSize);
          nodes.forEach(
            (node, index) => (node.style.fontSize = `${parseFloat(sizes[index]) * 2}px`)
          );
        });
        await checkLayout();
        await panel.screenshot({ path: path.join(out, 'access-text-200.png') });
      }
      assert.deepEqual(errors, []);
      results.push({ width, ...layout, interactionsPassed: true, errors });
      await context.close();
    }
    fs.writeFileSync(
      path.join(out, 'browser-verification.json'),
      JSON.stringify({ illustrativeData: true, browser: browser.version(), results }, null, 2)
    );
    console.log(JSON.stringify(results, null, 2));
  } finally {
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
