const fs=require('node:fs'), path=require('node:path');
const {chromium}=require(process.env.PLAYWRIGHT_MODULE_PATH||'playwright');
const origin='http://127.0.0.1:5174';
const out=path.resolve(__dirname,'../../../docs/reports/admin-workspace-2026-12-07');
(async()=>{
  const browser=await chromium.launch({channel:'chrome',headless:true});
  const results=[];
  for(const width of [1440,390]) {
    const page=await browser.newPage({viewport:{width,height:1000}});
    await page.goto(`${origin}/admin/notifications?previewState=data`,{waitUntil:'networkidle'});
    await page.getByRole('button',{name:'Soạn thông báo',exact:true}).click();
    const compose=page.getByRole('dialog',{name:'Soạn và gửi thông báo',exact:true});
    await compose.waitFor();
    await page.screenshot({path:path.join(out,'screenshots',`${width}-notification-compose.png`),fullPage:true});
    await page.keyboard.press('Escape');
    results.push({width,name:'compose-native-dialog-escape',pass:await compose.count()===0});
    await page.getByRole('button',{name:'Chi tiết',exact:true}).first().click();
    const detail=page.getByRole('dialog',{name:'Vé điện tử đã sẵn sàng',exact:true});
    await detail.waitFor();
    await page.screenshot({path:path.join(out,'screenshots',`${width}-notification-detail.png`),fullPage:true});
    await page.keyboard.press('Escape');
    results.push({width,name:'detail-native-dialog-escape',pass:await detail.count()===0});
    await page.goto(`${origin}/admin/device-tokens?previewState=data`,{waitUntil:'networkidle'});
    await page.locator('.admin-layout').waitFor();
    await page.screenshot({path:path.join(out,'screenshots',`${width}-device-before-register.png`),fullPage:true});
    const register=page.getByRole('button',{name:'Đăng ký thiết bị',exact:true});
    await register.click();
    const device=page.getByRole('dialog',{name:'Đăng ký thiết bị mới',exact:true});
    await device.waitFor();
    await page.screenshot({path:path.join(out,'screenshots',`${width}-device-register.png`),fullPage:true});
    await page.keyboard.press('Escape');
    results.push({width,name:'device-register-escape-focus',pass:await register.evaluate(element=>element===document.activeElement)});
    await page.goto(`${origin}/admin/notification-config?previewState=data`,{waitUntil:'networkidle'});
    await page.evaluate(()=>{
      const elements=[...document.querySelectorAll('.admin-layout *')].filter(element=>element instanceof HTMLElement && (element.matches('input,textarea,select') || element.childNodes.length && [...element.childNodes].some(node=>node.nodeType===3&&node.textContent.trim())));
      const sizes=elements.map(element=>[element,getComputedStyle(element).fontSize]);
      for(const [element,size] of sizes)element.style.fontSize=`${parseFloat(size)*2}px`;
    });
    await page.screenshot({path:path.join(out,'screenshots',`${width}-notification-config-text-200.png`),fullPage:true});
    const zoom=await page.evaluate(()=>({width:innerWidth,bodyWidth:document.documentElement.scrollWidth}));
    results.push({width,name:'config-text-200-layout',pass:zoom.bodyWidth<=zoom.width,...zoom});
    await page.close();
  }
  fs.writeFileSync(path.join(out,'browser-overlays-results.json'),JSON.stringify({illustrativeData:true,results},null,2));
  console.log(JSON.stringify(results,null,2));await browser.close();
  if(results.some(result=>!result.pass))process.exitCode=1;
})().catch(error=>{console.error(error);process.exit(1);});
