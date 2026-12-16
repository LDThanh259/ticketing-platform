/** Illustrative data used only by the explicitly labeled local preview server. */
const permissions = ['catalog.events.read.admin','catalog.events.approve.global','identity.users.read.global','identity.users.manage.global','identity.roles.manage.global','identity.permissions.manage.global','identity.organizations.read.global','identity.organizations.manage.global','identity.roles.manage.org','identity.users.read.org','identity.audit.read.global','financial.payments.review.global','financial.payments.refund.global','financial.payments.confirm.manual.global','ticketing.tickets.issue.global','financial.fee-policies.manage.global','financial.payouts.manage.global','notification.templates.system.manage','notification.templates.event-defaults.manage','notification.templates.event.manage'];
const events = Array.from({ length: 15 }, (_, i) => ({ id:`event-${i}`,title:['Live Mộc & Bạn Mùa 2','Đêm Văn Nghệ Quê Hương','Đêm Nhạc Thính Phòng Mùa Đông','Ngày Hội AI Ứng Dụng'][i % 4], description:'<p>Nội dung sự kiện tiếng Việt để kiểm tra giao diện.</p>',categoryName:'Nhạc sống',categoryNames:['Nhạc sống'],organizerId:'org-1',organizerName:'Mộc Live Collective',startAt:'2026-12-08T12:00:00Z',endAt:'2026-12-08T15:00:00Z',currency:'VND',status:i<9?2:0,mode:0,createdAt:'2026-11-27T10:00:00Z',updatedAt:'2026-11-28T10:00:00Z',shows:[]}));
const users = Array.from({ length: 12 }, (_, i) => ({ id:`user-${i}`,email:`khach${i}@example.test`,displayName:i===0?'Khách minh họa':`Kiểm thử người mua ${i}`,status:'active',failedLoginCount:0,lastLoginAt:'2026-11-27T10:00:00Z',createdAt:'2026-11-20T10:00:00Z',rowVersion:1 }));
const roles = [{id:'role-admin',name:'admin',description:'Quản trị hệ thống',scope:'global',isSystem:true,rowVersion:1,permissionVersion:1},{id:'role-custom',name:'support_finance',description:'Hỗ trợ tài chính',scope:'global',isSystem:false,rowVersion:1,permissionVersion:1}];
const rights = permissions.map((key,i)=>({id:`permission-${i}`,key,module:key.split('.')[0],scope:'global',description:'Read and manage access',createdAt:'2026-11-01T10:00:00Z',isBuiltIn:i!==1}));
const organizations = [{id:'org-1',displayName:'Sân Khấu Mộc',legalName:'Công ty TNHH Sân Khấu Mộc',slug:'san-khau-moc',status:'active',version:1}];
const policies = [{id:'fee-1',version:1,status:1,effectiveFrom:'2026-11-27T05:17:00Z',effectiveTo:null,feeType:'FixedPerOrder',percentageRate:0,fixedPerOrderMinor:0,minimumFeeMinor:0,maximumFeeMinor:null,vatEnabled:false,vatRate:0,roundingMode:'HalfUp',supportedCurrencies:['VND','USD'],feeBearer:'Organizer',refundFeeRules:{OrganizerCancelled:true,SystemError:true,BuyerRequested:false},createdBy:'admin1',publishedBy:'admin1',changeNote:'Chính sách demo local. Đơn cũ giữ nguyên phiên bản phí.'},{id:'fee-0',version:0,status:2,effectiveFrom:'2026-11-01T05:17:00Z',supportedCurrencies:['VND'],refundFeeRules:{},feeBearer:'Organizer',feeType:'FixedPerOrder',fixedPerOrderMinor:0,minimumFeeMinor:0,maximumFeeMinor:null,percentageRate:0,vatEnabled:false,vatRate:0,changeNote:'Bản gốc'}];
const orders = Array.from({length:6},(_,i)=>({orderId:`order-${i}`,eventId:events[i].id,eventName:events[i].title,status:i===0?'Paid':'Expired',amountMinor:450000,currency:'VND',issuedTickets:i===0?1:0,ticketQuantity:1,paymentProvider:'PayPal',paymentStatus:i===0?'Paid':'Expired',hasPaymentAttempt:true,expiresAt:'2026-11-28T10:00:00Z'}));
const audits = Array.from({length:4},(_,i)=>({id:`audit-${i}`,actorUserId:'user-1',action:['password.reset','mfa.login','role.assign','user.lock'][i],targetType:'user',targetId:'user-2',metadataJson:'{}',createdAt:'2026-11-27T17:27:00Z'}));
const notificationKeys = [{key:'booking.succeeded',displayName:'Booking thành công',group:1,variables:['EventName','OrderCode']},{key:'ChangePasswordSuccess',displayName:'Đổi mật khẩu thành công',group:0,variables:['Username']}];
const draft = {enabled:true,language:'vi',pushEnabled:true,emailEnabled:true,smsEnabled:false,pushTitle:'Vé điện tử của bạn - {{EventName}}',pushContent:'Đơn {{OrderCode}} đã thanh toán thành công.',pushImageUrl:'',emailSubject:'Đặt vé thành công',emailHtmlContent:'<p>Xin chào {{Username}}</p>',emailInlineImageUrl:'',smsTextContent:'',version:1};

const paymentExceptions = [{ exceptionId:'exception-1',paymentAttemptId:'attempt-1',orderId:'order-1',type:'PaymentRequiresManualReview',status:'Pending',reason:'Cổng thanh toán chưa xác nhận kết quả',amountMinor:450000,actualAmountMinor:null,actualCurrency:null,provider:'VNPay',providerEventKey:'demo-event',currency:'VND',providerReference:'MINHHOA-001',providerRefundReference:null,requiresManualReview:true,paymentAttemptRequiresManualReview:true,paymentStatus:'UnknownPendingReconciliation',reconciliationAttempts:1,reconciliationNote:null,manualReviewAcknowledgedAt:null,manualReviewAcknowledgedBy:null,createdAt:'2026-12-07T01:00:00Z' }];
const notifications = [{id:'notification-1',title:'Vé điện tử đã sẵn sàng',content:'Đơn DH-MINHHOA đã được thanh toán. Mở ví vé để xem thông tin đầy đủ.',type:0,status:2,isRead:false,createdAt:'2026-12-07T01:00:00Z'}];
orders[1].paymentStatus = 'UnknownPendingReconciliation';
orders[1].issuedTickets = 0;
orders[2].hasPaymentAttempt = false;
orders[2].paymentStatus = null;
orders[3].paymentStatus = null;
orders[4].paymentStatus = 'FuturePaymentState';
orders[4].issuedTickets = 2;
orders[4].ticketQuantity = 2;
const tokens = [{id:'device-1',tokenHint:'FCM-minh-hoa…7890',deviceType:1,platform:'web',appVersion:'1.0.0',lastUsedAt:'2026-12-07T01:00:00Z'}];
const templates = [{id:'template-1',code:'BOOKING_PAID',name:'Đặt vé thành công',currentVersion:1,isActive:true,isPushEnabled:true,isEmailEnabled:true,isSmsEnabled:false}];

// Same-state comparison dataset read from the current .pen Admin frames.
// The data scenario above deliberately retains mixed/unknown states for regression checks.
const designEvents = events.map((event, index) => ({ ...event, status:index<9?2:index<11?0:index<14?3:4 }));
const designOrders = ['6c0f913a','eab6dbce','e0ae8920','b9544b19','a3c218db','d97006e2'].map((id,index)=>({
  orderId:id,eventId:'event-0',eventName:'Đêm Mộc: Giai Điệu Thành Phố',status:'Expired',
  amountMinor:450000,currency:'VND',issuedTickets:0,ticketQuantity:1,paymentProvider:null,
  paymentStatus:null,hasPaymentAttempt:index!==0,expiresAt:'2026-11-28T10:00:00Z',
}));

function fixture(url, scenario = 'data') {
  const p = url.pathname;
  const empty = scenario === 'empty';
  const design = scenario === 'design';
  const list = (value) => empty ? [] : value;
  if (p === '/api/v1/session') return { authenticated:true,authStrength:'oidc',isMfa:scenario !== 'mfa',privilegedMfaRequired:scenario === 'mfa',subject:'user-admin',userName:'admin1',email:'admin1@example.test',roles:scenario === 'limited' ? [] : ['admin'],permissions:scenario === 'limited' ? ['identity.users.read.global'] : permissions,expiresAt:'2035-01-01T00:00:00Z' };
  if (p === '/api/v1/account/profile') return {displayName:'admin1',email:'admin1@example.test',rowVersion:1};
  if (p === '/api/v1/identity/my-organizations') return [];
  if (p === '/api/catalog/events/admin') {
    if (scenario === 'review') return events.map((event, index) => ({
      ...event,
      title: `${event.title} · ${index + 1}`,
      organizerId: index < 8 ? 'organizer-moc' : 'organizer-ai',
      organizerName: index < 8 ? 'Mộc Live Collective' : 'Cộng đồng AI Việt',
      status: index < 12 ? 1 : index === 12 ? 0 : 2,
    }));
    return list(design?designEvents:events);
  }
  if (p === '/api/catalog/imports/dashboard') {
    const checkedAt = '2026-12-15T02:30:00Z';
    const all = list(events).map((event,i) => ({
      eventId:event.id, title:event.title, organizerName:event.organizerName, sourceId:String(27000+i),
      datasetId:i<7?'1b2c9f5be577a1f9':'90ef7026ae3db5ab', importedAt:event.createdAt, updatedAt:checkedAt,
      sourceStatus:i===10?'partial':i>11?'unverified':'complete', eventStatus:event.status, shows:1, ticketTypes:1,
    }));
    const batches = [...new Set(all.map(x=>x.datasetId))].map(datasetId=>({
      datasetId, lastImportedAt:checkedAt, count:all.filter(x=>x.datasetId===datasetId).length,
    }));
    const filter = url.searchParams.get('status'), dataset = url.searchParams.get('datasetId');
    const term = (url.searchParams.get('search') || '').toLowerCase();
    const selected = all.filter(x=>(!dataset||x.datasetId===dataset) &&
      (!filter||x.sourceStatus===filter||(filter==='published'&&x.eventStatus===2)) &&
      [x.title,x.organizerName,x.sourceId].some(t=>t.toLowerCase().includes(term)));
    const page = Math.min(Number(url.searchParams.get('page')||1),Math.max(1,Math.ceil(selected.length/10)));
    const items = selected.slice((page-1)*10,page*10);
    const inventory = items.filter(x=>x.eventStatus===2).map(x=>({
      eventId:x.eventId, sourceId:x.sourceId, showId:'show-'+x.eventId, ticketTypeId:'ticket-'+x.eventId,
      ticketName:'Vé tiêu chuẩn', showStartAt:'2026-12-26T12:00:00Z', layout:'Ga', capacity:120,
      bucketCapacity:x.eventId==='event-1'?null:120, unitCount:0, issues:x.eventId==='event-1'?['missing_bucket']:[],
    }));
    return {batches,items,inventory,checkedAt,page,pageSize:10,totals:{total:selected.length,
      published:selected.filter(x=>x.eventStatus===2).length,partial:selected.filter(x=>x.sourceStatus==='partial').length,
      unverified:selected.filter(x=>x.sourceStatus==='unverified').length}};
  }
  if (p === '/api/v1/identity/users/search') return {items:list(users),matched:empty?0:32,page:1,total:empty?0:32,active:empty?0:31,locked:0,banned:0};
  if (p === '/api/v1/identity/roles') return list(roles);
  if (/identity\/roles\/.+\/permissions/.test(p)) return empty?[]:[permissions[0]];
  if (p === '/api/v1/identity/permissions') return list(rights);
  if (p.endsWith('/owner-candidates')) return list(users);
  if (p === '/api/v1/identity/organizations') return list(organizations);
  if (/\/orgs\/.+\/members$/.test(p)) return list([{id:'member-1',orgId:'org-1',userId:'user-1',email:'owner@example.test',displayName:'Nguyễn Minh Anh',status:'active',rowVersion:1}]);
  if (/\/orgs\/.+\/members\/candidates$/.test(p)) return list(users);
  if (/\/orgs\/.+\/members\/.+\/(roles|permissions)$/.test(p)) return [];
  if (/\/orgs\/.+\/roles$/.test(p)) return list(roles.filter(role=>!role.isSystem).map(role=>({...role,scope:'org'})));
  if (/\/orgs\/.+\/permissions$/.test(p)) return list(rights.filter(right=>right.scope==='org'));
  if (/\/identity\/users\/.+\/(roles|permissions)$/.test(p)) return [];
  if (p === '/api/v1/identity/audit') return {items:list(audits),totalCount:empty?0:4,totalPages:1,pageNumber:1,pageSize:15};
  if (p === '/api/admin/orders') return {items:list(design?designOrders:orders),total:empty?0:6,page:1,pageSize:25};
  if (p === '/api/admin/payment-exceptions') {
    const rows=list(design?[]:paymentExceptions).filter(item=>(!url.searchParams.get('type')||item.type===url.searchParams.get('type'))&&(!url.searchParams.get('status')||item.status===url.searchParams.get('status')));
    return {items:rows,total:rows.length,page:1,pageSize:25};
  }
  if (p === '/api/admin/fee-policies') return list(policies);
  if (p === '/api/admin/financial/events') return {items:list(events.slice(0,10).map(event=>({eventId:event.id,title:event.title,startAt:event.startAt,currency:event.currency}))),total:empty?0:15,page:1,pageSize:10};
  if (/\/financial\/events\/.+\/payout$/.test(p)) return {eventId:'event-0',title:events[0].title,currency:'VND',totalOrders:0,outstandingAmountMinor:0,confirmedAmountMinor:0,unknownOrderCount:0,version:'1',groups:[],orders:{items:[],total:0,page:1,pageSize:25}};
  if (/\/financial\/orders\/.+\/payout$/.test(p)) return {orderId:'order-0',eventId:'event-0',currency:'VND',payoutStatus:'Pending',amountMinor:450000,version:1};
  if (p === '/api/admin/payments/refunds/daily') return {date:url.searchParams.get('date'),totalMinor:0,count:0,currency:'VND'};
  if (p === '/api/v1/outbox/backlog') return {backlog:empty?0:47};
  if (p === '/api/v1/outbox/quarantine') return {items:list([{id:'outbox-1',eventType:'identity.password_reset_requested',aggregateType:'identity.user',aggregateId:'user-1',attempts:8,quarantinedAt:'2026-12-07T01:00:00Z',quarantineReason:'Dịch vụ email tạm thời không phản hồi',lastError:null}])};
  if (/^\/api\/v1\/outbox\/quarantine\/[^/]+\/actions$/.test(p)) return {items:[]};
  if (p === '/api/notifications/query') return {items:list(notifications),totalCount:empty?0:notifications.length,totalPages:1};
  if (p === '/api/notifications/stats') return {totalNotifications:empty?0:1,unreadCount:empty?0:1,sentCount:empty?0:1,failedCount:0,byType:{},byStatus:{}};
  if (p === '/api/notification-templates') return list(templates);
  if (p === '/api/notification-templates/template-1') return {...templates[0],versions:[{variables:['EventName','OrderCode']}]};
  if (p === '/api/preferences') return list([0,1,2,3,4].map(notificationType=>({notificationType,enableApp:true,enableWeb:true,enableEmail:true})));
  if (p === '/api/device-tokens') return list(tokens);
  if (p === '/api/notification-config/keys') return {groups:[{group:'event',keys:notificationKeys.filter(key=>key.group===1)},{group:'system',keys:notificationKeys.filter(key=>key.group===0)}],capabilities:{canManageSystem:true,canManageEventDefaults:true,canManageEvent:true}};
  if (p === '/api/notification-config/events') return events.map(event=>({eventId:event.id,title:event.title}));
  if (p === '/api/notification-config/config') {
    const key=notificationKeys.find(key=>key.key===url.searchParams.get('key'))??notificationKeys[0];
    return {key:key.key,displayName:key.displayName,group:key.group,scope:Number(url.searchParams.get('scope')??1),eventId:url.searchParams.get('eventId'),canManage:scenario!=='readonly',variables:key.variables,config:key.group===0?{...draft,pushTitle:'Đổi mật khẩu thành công',pushContent:'Xin chào {{Username}}',emailHtmlContent:'<p>Xin chào {{Username}}</p>'}:{...draft,emailHtmlContent:'<p>Vé của {{EventName}}</p>'},effectiveSource:key.group===0?'system':'eventDefault',inheritedFrom:null,effectiveSuppressed:false,preview:{pushTitle:'Vé điện tử của bạn',pushContent:'Đặt vé thành công · cấu hình đã lưu',emailBody:'<p>Xin chào khách minh họa</p>'}};
  }
  return undefined;
}
module.exports={fixture};
