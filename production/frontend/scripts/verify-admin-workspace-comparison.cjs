const fs=require('node:fs'),path=require('node:path');
const{chromium}=require(process.env.PLAYWRIGHT_MODULE_PATH||'playwright');
const origin='http://127.0.0.1:5174';
const out=path.resolve(__dirname,'../../../docs/reports/admin-workspace-2026-12-07');
(async()=>{
  const browser=await chromium.launch({channel:'chrome',headless:true});
  const results=[],errors=[];
  for(const width of[1440,390]){
    const page=await browser.newPage({viewport:{width,height:1000}});
    let current='';page.on('pageerror',error=>errors.push({width,route:current,message:error.message}));
    for(const route of['dashboard','orders','payment-review']){
      current=route;
      await page.goto(`${origin}/admin/${route}?previewState=design`,{waitUntil:'networkidle'});
      await page.locator('.admin-theme-workspace').waitFor();
      const state=await page.evaluate(()=>({headings:[...document.querySelectorAll('.admin-content h1')].filter(element=>element.getClientRects().length).map(element=>element.textContent),viewport:innerWidth,bodyWidth:document.documentElement.scrollWidth,text:document.querySelector('.admin-content').innerText}));
      results.push({route,width,...state});
      await page.screenshot({path:path.join(out,'screenshots',`comparison-${width}-${route}.png`),fullPage:true});
    }
    await page.close();
  }
  const events=await fetch(`${origin}/api/catalog/events/admin`,{headers:{Cookie:'workspace-preview-state=design'}}).then(response=>response.json());
  const orders=await fetch(`${origin}/api/admin/orders`,{headers:{Cookie:'workspace-preview-state=design'}}).then(response=>response.json());
  const queue=await fetch(`${origin}/api/admin/payment-exceptions`,{headers:{Cookie:'workspace-preview-state=design'}}).then(response=>response.json());
  const dataset={events:events.length,statusCounts:Object.fromEntries([0,1,2,3,4].map(status=>[status,events.filter(event=>event.status===status).length])),orders:orders.items,orderTotal:orders.total,orderPageSize:orders.pageSize,paymentQueueCount:queue.total};
  const differences=['Orders API page size25 places all6illustrative orders on onepage; .pen shows4rows and2pages.','Dashboard uses only existing API sources; user-count KPI in the design is omitted because no such aggregate is requested by thisroute.','Preview banner explicitly identifies illustrative data.'];
  fs.writeFileSync(path.join(out,'browser-comparison-results.json'),JSON.stringify({illustrativeData:true,scenario:'design',results,errors,dataset,differences},null,2));
  console.log(JSON.stringify({screens:results.length,errors,layoutFailures:results.filter(row=>row.bodyWidth>row.viewport||row.headings.length!==1),dataset:{events:dataset.events,statusCounts:dataset.statusCounts,orderTotal:dataset.orderTotal,orderPageSize:dataset.orderPageSize,paymentQueueCount:dataset.paymentQueueCount}},null,2));
  await browser.close();
})().catch(error=>{console.error(error);process.exit(1)});
