const { chromium } = require('playwright');
const fs = require('node:fs');
const path = require('node:path');
const out = path.resolve(__dirname, '../../../docs/reports/admin-workspace-2026-12-07');
fs.mkdirSync(path.join(out, 'screenshots'), { recursive: true });
const origin = 'http://127.0.0.1:5174';
const report = { illustrativeData: true, layouts: [], checks: [], errors: [] };
const onlyInteractions = process.env.IDENTITY_ONLY_INTERACTIONS === '1';
if (onlyInteractions) {
  const earlier = JSON.parse(fs.readFileSync(path.join(out,'identity-browser-results.json'),'utf8'));
  report.layouts = earlier.layouts;
  report.checks = earlier.checks.filter(check=>check.name.endsWith('-layout'));
}
function check(name, pass, detail) { report.checks.push({ name, pass, detail }); if (!pass) console.log('FAILED '+name, detail); }
(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const page = await browser.newPage({viewport: {width: 1440,height: 1000}});
  page.on('pageerror', e => report.errors.push(e.message));
  for (const width of onlyInteractions ? [] : [1440, 1024, 390, 320]) {
    await page.setViewportSize({width,height:1000});
    for (const route of ['users','roles','permissions','organizations','orgs?orgId=org-1']) {
      await page.goto(origin+'/admin/'+route, {waitUntil: 'domcontentloaded'});
      await page.locator('main h1').waitFor();
      await page.waitForTimeout(250);
      const layout = await page.evaluate(() => ({width: innerWidth, body: document.documentElement.scrollWidth, headings: document.querySelectorAll('main h1').length}));
      report.layouts.push({route,...layout});
      check(`${width}-${route}-layout`, layout.width===layout.body && layout.headings===1, layout);
      await page.screenshot({path:path.join(out,'screenshots',`identity-${width}-${route.split('?')[0]}.png`),fullPage:true});
    }
  }
  await page.setViewportSize({width:390,height:1000});
  await page.goto(origin+'/admin/users', {waitUntil:'domcontentloaded'});
  await page.getByRole('button',{name:/Xem chi tiết/}).first().waitFor();
  await page.getByRole('button',{name:/Xem chi tiết/}).first().click();
  const details=page.getByRole('dialog',{name:'Chi tiết người dùng',exact:true});
  check('mobile-user-details-keeps-secondary-data',await details.getByText('Đăng nhập lỗi',{exact:true}).isVisible()&&await details.getByText('Ngày tạo',{exact:true}).isVisible());
  await page.keyboard.press('Escape');
  const trigger = page.getByRole('button',{name:/Thao tác với/}).first();
  await trigger.click();
  check('users-menu-native-keyboard-start', await page.getByRole('menuitem',{name:'Sửa',exact:true}).evaluate(e=>e===document.activeElement));
  await page.keyboard.press('ArrowDown');
  check('users-menu-arrow-navigation', await page.getByRole('menuitem',{name:'Phân quyền',exact:true}).evaluate(e=>e===document.activeElement));
  await page.keyboard.press('Escape');
  check('users-menu-escape-return', await trigger.evaluate(e=>e===document.activeElement));
  await trigger.click();
  await page.getByRole('menuitem',{name:'Cấm',exact:true}).click();
  const modal=page.getByRole('dialog',{name:'Cấm tài khoản',exact:true});
  await modal.waitFor();
  check('dangerous-modal-safe-focus', await modal.getByRole('button',{name:'Hủy',exact:true}).evaluate(e=>e===document.activeElement));
  let trapped=true;
  for(let i=0;i<14;i++){await page.keyboard.press('Tab');trapped &&= await modal.evaluate(e=>document.activeElement===document.body||e.contains(document.activeElement));}
  for(let i=0;i<7;i++){await page.keyboard.press('Shift+Tab');trapped &&= await modal.evaluate(e=>document.activeElement===document.body||e.contains(document.activeElement));}
  await modal.getByRole('button',{name:'Hủy',exact:true}).focus();
  await trigger.evaluate(e=>e.focus());
  trapped &&= await modal.evaluate(e=>e.contains(document.activeElement));
  check('native-modal-tab-containment',trapped);
  await page.screenshot({path:path.join(out,'screenshots','identity-390-dangerous-modal.png'),fullPage:false});
  await page.keyboard.press('Escape');
  check('native-modal-escape-closed',await page.getByRole('dialog',{name:'Cấm tài khoản',exact:true}).count()===0);
  check('native-modal-restore-invoker',await trigger.evaluate(e=>e===document.activeElement));
  const openMenu=page.getByRole('button',{name:'Mở menu',exact:true});
  await openMenu.click();
  const drawer=page.getByRole('dialog',{name:'Điều hướng quản trị',exact:true});
  check('drawer-focus-close-control', await drawer.getByRole('button',{name:'Đóng menu',exact:true}).evaluate(e=>e===document.activeElement));
  const groups=await drawer.locator('details').evaluateAll(nodes=>nodes.map(e=>({group:e.querySelector('summary span').textContent,open:e.open})));
  check('drawer-active-group-only-default',groups.filter(g=>g.open).length===1&&groups.find(g=>g.open)?.group==='Danh tính',groups);
  const summaries=drawer.locator('details summary');
  await summaries.nth(0).click();
  await summaries.nth(1).click();
  check('drawer-independent-groups',await drawer.locator('details[open]').count()===3);
  const drawerBounds=await drawer.evaluate(e=>{const nav=e.querySelector('nav'),account=e.querySelector('.ws-account');return{navScroll:getComputedStyle(nav).overflowY,accountBottom:account.getBoundingClientRect().bottom,drawerBottom:e.getBoundingClientRect().bottom,body:document.documentElement.scrollWidth};});
  check('drawer-account-fixed-nav-scrolls',drawerBounds.navScroll==='auto'&&drawerBounds.accountBottom<=drawerBounds.drawerBottom,drawerBounds);
  let drawerTrap=true;
  for(let i=0;i<35;i++){await page.keyboard.press('Tab');drawerTrap&&=await drawer.evaluate(e=>document.activeElement===document.body||e.contains(document.activeElement));}
  await drawer.getByRole('button',{name:'Đóng menu',exact:true}).focus();
  await openMenu.evaluate(e=>e.focus());
  drawerTrap&&=await drawer.evaluate(e=>e.contains(document.activeElement));
  check('drawer-native-focus-containment',drawerTrap);
  await page.screenshot({path:path.join(out,'screenshots','identity-390-drawer-groups.png'),fullPage:false});
  await page.keyboard.press('Escape');
  check('drawer-escape-returns-trigger',await openMenu.evaluate(e=>e===document.activeElement));
  await page.goto(origin+'/admin/organizations',{waitUntil:'domcontentloaded'});
  await page.getByRole('button',{name:'Ngừng',exact:true}).first().waitFor();
  const create=page.getByRole('button',{name:'Tạo tổ chức',exact:true});
  await create.click();
  const orgDialog=page.getByRole('dialog',{name:'Tạo tổ chức',exact:true});
  check('org-form-initial-focus',await orgDialog.getByLabel('Tên pháp lý',{exact:true}).evaluate(e=>e===document.activeElement));
  await page.screenshot({path:path.join(out,'screenshots','identity-390-organization-modal.png'),fullPage:false});
  await page.keyboard.press('Escape');
  check('org-form-escape-return',await create.evaluate(e=>e===document.activeElement));
  const disable=page.getByRole('button',{name:'Ngừng',exact:true}).first();
  await disable.click();
  const confirm=page.getByRole('alertdialog',{name:'Vô hiệu hóa tổ chức?',exact:true});
  check('shared-confirm-workspace-style',await confirm.evaluate(e=>e.classList.contains('workspace-confirm-dialog')&&getComputedStyle(e).backgroundColor==='rgb(255, 255, 255)'));
  check('shared-confirm-safe-focus',await confirm.getByRole('button',{name:'Quay lại',exact:true}).evaluate(e=>e===document.activeElement));
  await page.screenshot({path:path.join(out,'screenshots','identity-390-shared-confirmation.png'),fullPage:false});
  await page.keyboard.press('Escape');
  check('shared-confirm-escape-return',await disable.evaluate(e=>e===document.activeElement));
  await page.setViewportSize({width:1440,height:1000});
  await page.goto(origin+'/admin/users',{waitUntil:'domcontentloaded'});
  await page.getByRole('button',{name:/Thao tác với/}).first().waitFor();
  await page.evaluate(()=>{const nodes=[...document.querySelectorAll('.admin-layout *')];const sizes=nodes.map(e=>parseFloat(getComputedStyle(e).fontSize));nodes.forEach((e,i)=>e.style.fontSize=`${sizes[i]*2}px`);});
  const enlarged=await page.evaluate(()=>({width:innerWidth,body:document.documentElement.scrollWidth}));
  check('identity-text-200-percent-reflow',enlarged.width===enlarged.body,enlarged);
  await page.screenshot({path:path.join(out,'screenshots','identity-1440-text-200-percent.png'),fullPage:true});
  fs.writeFileSync(path.join(out,'identity-browser-results.json'),JSON.stringify(report,null,2));
  console.log(JSON.stringify({layouts:report.layouts.length,checks:report.checks.length,failures:report.checks.filter(c=>!c.pass),errors:report.errors},null,2));
  await browser.close();
  if(report.checks.some(c=>!c.pass)||report.errors.length)process.exitCode=1;
})().catch(e=>{console.error(e);process.exit(1)});
