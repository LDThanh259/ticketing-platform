/** UI-only verification against the local labeled illustrative preview. */
const fs = require('node:fs');
const path = require('node:path');
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_MODULE_PATH || 'playwright')); }
catch { console.error('Playwright is required only for this verification script. Set PLAYWRIGHT_MODULE_PATH or NODE_PATH to the bundled runtime package path.'); process.exit(1); }
const origin = process.env.WORKSPACE_PREVIEW_URL || 'http://127.0.0.1:5174';
if (!/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(origin)) throw new Error('Verification only accepts a local preview origin.');
const out = path.resolve(__dirname, '../../../docs/reports/admin-workspace-2026-12-07');
fs.mkdirSync(path.join(out,'screenshots'), {recursive:true});
const routes = ['dashboard','event-review','imports','payment-review','fee-policies','orders','payouts','outbox','users','roles','permissions','organizations','orgs','audit','notifications','notification-config','notification-preferences','device-tokens','profile'];
const widths = (process.env.WORKSPACE_VERIFY_WIDTHS || '1440,1024,390,320').split(',').map(Number);
const wanted = process.env.WORKSPACE_VERIFY_ROUTES?.split(',') || routes;
(async()=>{
  const browser=await chromium.launch({channel:process.env.WORKSPACE_BROWSER_CHANNEL || 'chrome',headless:true});
  const results=[], errors=[], consoleErrors=[], failedRequests=[], interactions=[], states=[];
  for(const width of widths) {
    const page=await browser.newPage({viewport:{width,height:1000},deviceScaleFactor:1});
    let activeRoute='';
    page.on('pageerror',error=>errors.push({width,route:activeRoute,message:error.message}));
    page.on('console',message=>{if(message.type()==='error')consoleErrors.push({width,route:activeRoute,message:message.text()});});
    page.on('requestfailed',request=>{if(!request.failure()?.errorText.includes('ERR_ABORTED'))failedRequests.push({width,route:activeRoute,url:request.url(),message:request.failure()?.errorText});});
    await page.route('**/*', route=>{
      const requestUrl=new URL(route.request().url());
      if(requestUrl.pathname.startsWith('/api/') && requestUrl.origin!==origin) return route.abort('blockedbyclient');
      return route.continue();
    });
    for(const name of wanted) {
      activeRoute=name;
      await page.goto(`${origin}/admin/${name}${name==='orgs'?'?orgId=org-1':''}`,{waitUntil:'networkidle'});
      await page.locator('.admin-layout.admin-theme-workspace').waitFor();
      await page.waitForTimeout(150);
      const state=await page.evaluate(()=>({
        title:document.querySelector('.admin-content h1')?.textContent,
        headings:[...document.querySelectorAll('.admin-content h1')].filter(element=>element.getClientRects().length).map(element=>element.textContent),
        bodyWidth:document.documentElement.scrollWidth,viewport:innerWidth,
        font:getComputedStyle(document.querySelector('.admin-layout')).fontFamily,
        alerts:[...document.querySelectorAll('[role=alert]')].filter(element=>element.getClientRects().length).map(element=>element.textContent),
        overflow:[...document.querySelectorAll('.admin-content *')].filter(element=>{
          const bounds=element.getBoundingClientRect();
          return bounds.width>0&&(bounds.right>innerWidth+2||bounds.left < -2)&&getComputedStyle(element).position!=='fixed';
        }).slice(0,8).map(element=>({tag:element.tagName,class:String(element.className),right:element.getBoundingClientRect().right})),
      }));
      results.push({route:name,width,...state});
      await page.screenshot({path:path.join(out,'screenshots',`${width}-${name}.png`),fullPage:true});
    }
    console.log(`Captured ${wanted.length} routes at ${width}px`);
    if(width===390 && wanted.includes('notification-config')) {
      activeRoute='notification-config-interactions';
      await page.goto(`${origin}/admin/notification-config`,{waitUntil:'networkidle'});
      await page.getByLabel('Tiêu đề push',{exact:true}).fill('Bản nháp {{OrderCode}}');
      await page.getByRole('tab',{name:'Xem trước',exact:true}).click();
      const local=await page.locator('.ntfc-live-preview').innerText();
      await page.screenshot({path:path.join(out,'screenshots','390-notification-draft-preview.png'),fullPage:true});
      await page.getByRole('tab',{name:'Soạn thảo',exact:true}).click();
      interactions.push({name:'mobile-notification-draft',pass:(await page.getByLabel('Tiêu đề push',{exact:true}).inputValue())==='Bản nháp {{OrderCode}}'&&local.includes('DH-MINHHOA')});
      const open=page.getByRole('button',{name:/Mở.*điều hướng|Mở.*menu|Mở.*sidebar|Toggle sidebar/i});
      if(await open.count()) {
        await open.first().click();
        await page.screenshot({path:path.join(out,'screenshots','390-navigation-drawer.png'),fullPage:true});
        await page.keyboard.press('Escape');
        interactions.push({name:'drawer-escape-focus',pass:await open.first().evaluate(element=>element===document.activeElement)});
      }
    }
    await page.close();
  }

  if (!process.env.WORKSPACE_VERIFY_ROUTES) {
    const statePage=await browser.newPage({viewport:{width:390,height:1000}});
    for (const [scenario,name] of [['empty','orders'],['empty','payment-review'],['empty','notifications'],['empty','device-tokens'],['error','orders'],['error','payment-review'],['error','notification-config'],['loading','notification-config'],['readonly','notification-config'],['mfa','payment-review']]) {
      await statePage.goto(`${origin}/admin/${name}?previewState=${scenario}`,{waitUntil:scenario==='loading'?'domcontentloaded':'networkidle'});
      if (scenario==='loading') { await statePage.locator('.admin-layout').waitFor(); await statePage.waitForTimeout(100); }
      await statePage.screenshot({path:path.join(out,'screenshots',`390-${name}-${scenario}.png`),fullPage:true});
      const text=(await statePage.locator('main').innerText()).slice(0,2000);
      const pass=scenario==='empty'? /Chưa|trống|Không có/.test(text):scenario==='error'?text.includes('Lỗi API minh họa'):scenario==='loading'?text.includes('Đang tải'):scenario==='mfa'? /xác thực|MFA/i.test(text):true;
      states.push({scenario,route:name,pass,text});
      if(scenario==='readonly') {
        await statePage.getByRole('tab',{name:'Email',exact:true}).click();
        interactions.push({name:'readonly-channel-inspection',pass:await statePage.getByLabel('Tiêu đề email',{exact:true}).isDisabled()});
      }
    }
    await statePage.goto(`${origin}/admin/notification-config?previewState=data`,{waitUntil:'networkidle'});
    await statePage.getByLabel('Tiêu đề push',{exact:true}).fill('Bản nháp không gửi');
    await statePage.getByRole('button',{name:'Lưu cấu hình',exact:true}).click();
    const blockedSave=await statePage.getByRole('alert').innerText();
    interactions.push({name:'preview-rejects-save',pass:blockedSave.includes('bị chặn')&&(await statePage.getByLabel('Tiêu đề push',{exact:true}).inputValue())==='Bản nháp không gửi'});
    await statePage.screenshot({path:path.join(out,'screenshots','390-preview-rejected-save.png'),fullPage:true});
    await statePage.close();
  }
  const previewStatus=await fetch(`${origin}/__preview/status`).then(response=>response.json());
  const report={illustrativeData:true,generatedAt:new Date().toISOString(),results,errors,consoleErrors,failedRequests,interactions,states,previewStatus};
  fs.writeFileSync(path.join(out,process.env.WORKSPACE_REPORT_NAME || 'browser-results.json'),JSON.stringify(report,null,2));
  const failures=results.filter(result=>result.bodyWidth>result.viewport||result.headings.length!==1||result.alerts.length);
  console.log(JSON.stringify({screens:results.length,failures:failures.map(({route,width,bodyWidth,viewport,headings,alerts,overflow})=>({route,width,bodyWidth,viewport,headings,alerts,overflow})),errors,consoleErrors,failedRequests,interactions,previewStatus},null,2));
  await browser.close();
  if(failures.length||errors.length||consoleErrors.length||previewStatus.unknown.length||interactions.some(result=>!result.pass)||states.some(result=>!result.pass))process.exitCode=1;
})().catch(error=>{console.error(error);process.exit(1);});
