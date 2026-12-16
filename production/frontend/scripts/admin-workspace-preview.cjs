const http = require('node:http');
const net = require('node:net');
const { fixture } = require('./admin-workspace-fixtures.cjs');

const SCENARIOS = new Set(['data', 'design', 'review', 'empty', 'error', 'loading', 'readonly', 'limited', 'mfa']);
const target = new URL(process.env.WORKSPACE_VITE_URL || 'http://127.0.0.1:5173');
if (target.protocol !== 'http:' || !['127.0.0.1', 'localhost', '[::1]'].includes(target.hostname)) {
  throw new Error('WORKSPACE_VITE_URL must be a local HTTP Vite server.');
}
const port = Number(process.env.WORKSPACE_PREVIEW_PORT || 5174);
const blocked = [];
const unknown = new Set();
const cookieState = (req) => /(?:^|;\s*)workspace-preview-state=([^;]*)/.exec(req.headers.cookie || '')?.[1] || 'data';
function json(res, status, data) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'Set-Cookie': 'XSRF-TOKEN=workspace-preview-only; Path=/; SameSite=Strict' });
  res.end(JSON.stringify(data));
}
function inject(html, state) {
  const setup = `<script>try{localStorage.setItem('admin-theme','workspace')}catch{};navigator.serviceWorker?.getRegistrations().then(rs=>rs.forEach(r=>r.unregister()));const previewFetch=window.fetch.bind(window);window.fetch=(input,options)=>{const request=input instanceof Request?input:null;const url=new URL(request?request.url:String(input),location.href);if(url.pathname.startsWith('/api/')||url.pathname.startsWith('/health/')||url.pathname.startsWith('/auth/')){const local=location.origin+url.pathname+url.search;return previewFetch(request?new Request(local,request):local,options)}const method=String(options?.method||request?.method||'GET').toUpperCase();if(!['GET','HEAD','OPTIONS'].includes(method))return previewFetch('/__preview/rejected',{method:'POST'});return previewFetch(input,options)};</script>`;
  const label = `<div id="workspace-preview-banner" aria-label="Bản xem trước minh họa"><strong>Dữ liệu minh họa</strong><span> · Chỉ xem giao diện · Không ghi dữ liệu</span><details><summary>Trạng thái: ${state}</summary><nav aria-label="Trạng thái minh họa">${[...SCENARIOS].map(value=>`<a href="/__preview?state=${value}">${value}</a>`).join(' ')}</nav></details></div><style>#workspace-preview-banner{position:fixed;z-index:2147483647;inset:auto 8px 8px;max-width:max-content;margin:auto;padding:8px 12px;background:#fff5de;color:#654a12;border:1px solid #c9a85e;border-radius:8px;font:12px/1.4 Inter,system-ui,sans-serif;box-shadow:0 2px 8px #172d251a}#workspace-preview-banner details{display:inline-block;margin-left:12px}#workspace-preview-banner summary{min-height:24px;cursor:pointer;display:inline-block}#workspace-preview-banner nav{display:flex;flex-wrap:wrap;gap:12px;max-width:320px;padding-top:8px}#workspace-preview-banner a{color:#654a12;min-height:24px}@media(max-width:500px){#workspace-preview-banner{max-width:calc(100% - 16px);font-size:12px}#workspace-preview-banner>span{display:none}}</style><script>document.querySelectorAll('#workspace-preview-banner a').forEach(a=>a.href+='&next='+encodeURIComponent(location.pathname+location.search));</script>`;
  return html.replace('<head>', '<head>' + setup).replace('</body>', label + '</body>');
}
const server = http.createServer(async (req, res) => {
  const url = new URL(req.url || '/', `http://127.0.0.1:${port}`);
  let state = cookieState(req);
  if (SCENARIOS.has(url.searchParams.get('previewState'))) state = url.searchParams.get('previewState');
  if (!SCENARIOS.has(state)) state = 'data';
  if (url.pathname === '/__preview') {
    const nextState = SCENARIOS.has(url.searchParams.get('state')) ? url.searchParams.get('state') : 'data';
    const next = url.searchParams.get('next');
    const location = next?.startsWith('/admin') && !next.startsWith('//') ? next.replace(/[\r\n]/g, '') : '/admin/dashboard';
    res.writeHead(303, { Location: location, 'Set-Cookie': `workspace-preview-state=${nextState}; Path=/; SameSite=Strict`, 'Cache-Control':'no-store' });
    return res.end();
  }
  if (url.pathname === '/__preview/status') return json(res, 200, { illustrative:true, blocked, unknown:[...unknown] });
  if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/health/')) {
    if (!['GET','HEAD','OPTIONS'].includes(req.method)) {
      blocked.push({ method:req.method, path:url.pathname });
      return json(res, 405, { message:'Bản xem trước minh họa chỉ để xem. Thao tác ghi bị chặn và không gửi tới máy chủ thật.' });
    }
    if (url.pathname.startsWith('/health/')) return json(res,200,{status:'preview-only'});
    if (state === 'loading' && !['/api/v1/session','/api/v1/identity/my-organizations','/api/v1/account/profile'].includes(url.pathname)) await new Promise(resolve=>setTimeout(resolve,2500));
    if (state === 'error' && !['/api/v1/session','/api/v1/identity/my-organizations','/api/v1/account/profile'].includes(url.pathname)) return json(res,503,{message:'Lỗi API minh họa · Dữ liệu minh họa. Chọn data để xem lại.'});
    const data = fixture(url,state);
    if (data === undefined) { unknown.add(url.pathname); return json(res,501,{message:`Bản xem trước chưa có dữ liệu minh họa cho ${url.pathname}`}); }
    return json(res,200,data);
  }
  if (req.method !== 'GET' && req.method !== 'HEAD') return json(res,405,{message:'Bản xem trước không chuyển tiếp thao tác ghi.'});
  const headers = {...req.headers,host:target.host,'accept-encoding':'identity'};
  delete headers.cookie;
  const upstream = http.request({ hostname:target.hostname,port:target.port || 80,path:req.url,method:req.method,headers }, result=>{
    const chunks=[];
    result.on('data',chunk=>chunks.push(chunk));
    result.on('end',()=>{
      let body=Buffer.concat(chunks);
      const outputHeaders={...result.headers,'cache-control':'no-store'};
      delete outputHeaders['content-length'];
      delete outputHeaders['content-encoding'];
      delete outputHeaders['set-cookie'];
      if (String(result.headers['content-type']).includes('text/html')) {
        body=Buffer.from(inject(body.toString('utf8'),state),'utf8');
        outputHeaders['set-cookie']=`workspace-preview-state=${state}; Path=/; SameSite=Strict`;
      }
      res.writeHead(result.statusCode || 502,outputHeaders); res.end(body);
    });
  });
  upstream.on('error',()=>json(res,502,{message:'Chưa kết nối Vite local. Chạy npm run dev ở cổng 5173 trước.'}));
  req.pipe(upstream);
});
server.on('upgrade',(req,socket,head)=>{
  const upstream = net.connect(Number(target.port || 80),target.hostname,()=>{
    upstream.write(`${req.method} ${req.url} HTTP/${req.httpVersion}\r\n${Object.entries({...req.headers,host:target.host}).filter(([name])=>name!=='cookie').map(([name,value])=>`${name}: ${value}`).join('\r\n')}\r\n\r\n`);
    if (head.length) upstream.write(head);
    socket.pipe(upstream);upstream.pipe(socket);
  });
  upstream.on('error',()=>socket.destroy());socket.on('error',()=>upstream.destroy());
});
server.listen(port,'127.0.0.1',()=>console.log(`Workspace preview · Dữ liệu minh họa: http://127.0.0.1:${port}/admin/dashboard`));
