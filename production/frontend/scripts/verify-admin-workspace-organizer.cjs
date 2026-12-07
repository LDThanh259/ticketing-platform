const { chromium } = require('playwright');
const fs = require('node:fs');
const path = require('node:path');
const {fixture} = require('./admin-workspace-fixtures.cjs');
const out=path.resolve(__dirname,'../../../docs/reports/admin-workspace-2026-12-07');
const origin='http://127.0.0.1:5174';
const report={illustrativeData:true,checks:[],layouts:[],errors:[],unknown:[],writes:[],orderHeaders:[]};
const permissions=['catalog.events.read.own','catalog.events.create','catalog.events.update','catalog.events.cancel','catalog.events.reports.read','financial.payments.confirm.manual.org','ticketing.tickets.issue.org','financial.payments.review.org'];
const event={id:'organizer-demo-event',title:'Sự kiện minh họa của Organizer',description:'<p>Dữ liệu minh họa</p>',status:2,mode:0,startAt:'2026-12-08T12:00:00Z',endAt:'2026-12-08T15:00:00Z',createdAt:'2026-12-01T00:00:00Z',currency:'VND',organizerId:'org-1',shows:[]};
const orders=[{orderId:'organizer-demo-order-1',eventName:event.title,status:'Paid',amountMinor:450000,currency:'VND',issuedTickets:1,ticketQuantity:3,paymentProvider:'PayPal',paymentStatus:'Paid',hasPaymentAttempt:true,expiresAt:'2026-12-08T12:00:00Z'}, {orderId:'organizer-demo-order-2',eventName:event.title,status:'PendingPayment',amountMinor:300000,currency:'VND',issuedTickets:0,ticketQuantity:1,paymentProvider:null,paymentStatus:null,hasPaymentAttempt:false,expiresAt:'2026-12-08T12:00:00Z'}];
function check(name,pass,detail){report.checks.push({name,pass,detail});if(!pass)console.log('FAILED '+name,detail);}
(async()=>{
 const browser=await chromium.launch({channel:'chrome',headless:true});
 const page=await browser.newPage({viewport:{width:1440,height:1000}});
 page.on('pageerror',e=>report.errors.push(e.message));
 await page.addInitScript(()=>localStorage.setItem('ticketing.currentOrganizationId','org-1'));
 await page.route('**/api/**',async route=>{
  const req=route.request(),url=new URL(req.url()),p=url.pathname;
  if(req.method()!=='GET'){report.writes.push({path:p,method:req.method()});return route.fulfill({status:405,json:{message:'Verification is read-only'}});}
  let data;
  if(p==='/api/v1/session')data={authenticated:true,authStrength:'oidc',isMfa:true,privilegedMfaRequired:false,subject:'organizer-demo',userName:'organizer-demo',email:'organizer@example.test',roles:['organizer'],permissions,expiresAt:'2035-01-01T00:00:00Z'};
  else if(p==='/api/v1/account/profile')data={displayName:'Organizer minh họa',email:'organizer@example.test',rowVersion:1};
  else if(p==='/api/v1/identity/my-organizations')data=[{id:'org-1',displayName:'Tổ chức minh họa',status:'active'}];
  else if((p==='/api/catalog/events/mine/orders'||p==='/api/catalog/events/mine/organizer-demo-event/orders')){data={items:orders,total:2,page:1,pageSize:25};report.orderHeaders.push(req.headers()['x-organization-id']);}
  else if(p==='/api/catalog/events/mine')data={items:[event],totalCount:1,pageNumber:1,pageSize:5,totalPages:1,hasNext:false,hasPrevious:false};
  else data=fixture(url);
  if(data===undefined){report.unknown.push(p);data=[];}
  return route.fulfill({status:200,json:data});
 });
 for(const width of [1440,1024,390,320]){
  await page.setViewportSize({width,height:1000});
  await page.goto(origin+'/org/org-1/events/organizer-demo-event/orders',{waitUntil:'domcontentloaded'});
  await page.getByText('organizer-demo-order-1',{exact:false}).first().waitFor();
  const state=await page.evaluate(()=>{const main=document.querySelector('main');return{width:innerWidth,body:document.documentElement.scrollWidth,workspaceRoots:document.querySelectorAll('.admin-theme-workspace').length,tBg:getComputedStyle(main).getPropertyValue('--t-bg').trim(),surface:getComputedStyle(main).getPropertyValue('--tbx-surface').trim(),mainBg:getComputedStyle(main.parentElement.parentElement).backgroundColor};});
  report.layouts.push(state);
  check(`organizer-${width}-theme-isolation`,state.workspaceRoots===0&&state.tBg==='#0d0f10'&&state.surface==='#1a1c1e',state);
  check(`organizer-${width}-no-horizontal-overflow`,state.width===state.body,state);
  check(`organizer-${width}-cards-and-operations`,await page.getByRole('table').count()===0&&await page.getByRole('button',{name:'Phát hành vé còn thiếu',exact:true}).isVisible()&&await page.getByRole('button',{name:'Xác nhận tiền đã nhận',exact:true}).isVisible());
  await page.screenshot({path:path.join(out,'screenshots',`organizer-${width}-orders.png`),fullPage:true});
 }
 check('organizer-order-requests-keep-organization-header',report.orderHeaders.length>0&&report.orderHeaders.every(value=>value==='org-1'),report.orderHeaders);
 await page.goto(origin+'/my-events',{waitUntil:'domcontentloaded'});
 await page.getByRole('button',{name:'Hủy sự kiện',exact:true}).first().click();
 const dialog=page.getByRole('alertdialog',{name:'Hủy sự kiện?',exact:true});
 const confirmation=await dialog.evaluate(e=>({workspace:e.classList.contains('workspace-confirm-dialog'),background:getComputedStyle(e).backgroundColor,tBg:getComputedStyle(e).getPropertyValue('--t-bg').trim()}));
 check('organizer-confirmation-stays-dark',!confirmation.workspace&&confirmation.background==='rgb(26, 28, 30)',confirmation);
 check('organizer-confirm-safe-focus',await dialog.getByRole('button',{name:'Quay lại',exact:true}).evaluate(e=>e===document.activeElement));
 await page.screenshot({path:path.join(out,'screenshots','organizer-320-confirmation.png'),fullPage:false});
 await page.keyboard.press('Escape');
 check('organizer-confirm-escape-cancels',await page.getByRole('alertdialog').count()===0);
 check('organizer-no-business-writes',report.writes.length===0,report.writes);
 fs.writeFileSync(path.join(out,'organizer-browser-results.json'),JSON.stringify(report,null,2));
 console.log(JSON.stringify({checks:report.checks.length,failures:report.checks.filter(c=>!c.pass),errors:report.errors,unknown:report.unknown,writes:report.writes},null,2));
 await browser.close();
 if(report.checks.some(c=>!c.pass)||report.errors.length||report.unknown.length||report.writes.length)process.exitCode=1;
})().catch(e=>{console.error(e);process.exit(1)});
