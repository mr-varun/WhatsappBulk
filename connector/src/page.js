'use strict';
/* The connector's own small page (http://127.0.0.1:47800, this PC only). */
exports.html = () => `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>WhatsappBulk Connector</title><style>
*{box-sizing:border-box}body{margin:0;font:15px/1.5 'Segoe UI',system-ui,sans-serif;background:#f0f2f5;color:#111b21}
header{background:#075e54;color:#fff;padding:18px 24px;display:flex;align-items:center;gap:12px}header h1{font-size:19px;margin:0}header small{opacity:.8}
main{max-width:760px;margin:24px auto;padding:0 16px;display:grid;gap:16px}.card{background:#fff;border-radius:14px;padding:18px 20px;box-shadow:0 1px 3px rgba(0,0,0,.08)}
h2{font-size:16px;margin:0 0 10px}.row{display:flex;gap:10px;flex-wrap:wrap;align-items:center}
input{font:inherit;padding:10px 12px;border:1px solid #cfd6dc;border-radius:10px;min-width:0}input.code{font:700 26px ui-monospace,Consolas,monospace;letter-spacing:.3em;width:220px;text-align:center}
button{font:inherit;font-weight:600;border:0;border-radius:10px;padding:10px 16px;background:#25d366;color:#fff;cursor:pointer}button.light{background:#eef1f3;color:#111b21}button.danger{background:#fde8e8;color:#b42318}
.s{display:flex;gap:12px;align-items:center;padding:12px 0;border-top:1px solid #eef1f3}.s:first-of-type{border-top:0}
.dot{width:14px;height:14px;border-radius:50%;background:#94a3b8;flex-shrink:0}.connected{background:#16a34a}.qr{background:#f59e0b}.connecting{background:#3b82f6}.logged_out{background:#dc2626}
.muted{color:#667781;font-size:13px}.err{color:#b42318;font-size:13px}.msg{font-size:14px;margin-top:8px}
</style></head><body>
<header><svg width="30" height="30" viewBox="0 0 24 24" fill="#fff"><path d="M12 2a10 10 0 0 0-8.6 15.1L2 22l5-1.3A10 10 0 1 0 12 2Zm0 18.2a8.2 8.2 0 0 1-4.2-1.1l-.3-.2-3 .8.8-2.9-.2-.3A8.2 8.2 0 1 1 12 20.2Z"/></svg>
<div><h1>WhatsappBulk Connector</h1><small id="ver"></small></div></header>
<main>
<div class="card"><h2>Connections on this PC</h2><div id="list" class="muted">Loading…</div></div>
<div class="card"><h2>Add a connection</h2>
<p class="muted" style="margin-top:0">On the website open <b>Staff Tools → WhatsApp → Connect my WhatsApp</b>. Type the 6-digit code here, then scan the QR code shown on the website with the phone.</p>
<div class="row"><input id="code" class="code" maxlength="7" inputmode="numeric" placeholder="000000" autocomplete="off"><button id="add">Add</button></div><div id="addmsg" class="msg"></div></div>
<div class="card"><h2>Website</h2><div class="row"><input id="site" style="flex:1"><button class="light" id="saveSite">Save</button></div>
<p class="muted" id="info"></p></div>
</main>
<script>
const $=s=>document.querySelector(s);const post=(u,b)=>fetch(u,{method:'POST',headers:{'Content-Type':'application/json','X-WB':'1'},body:JSON.stringify(b)}).then(r=>r.json());
const esc=s=>String(s??'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const label={connected:'Connected',qr:'Scan the QR code on the website',connecting:'Connecting…',logged_out:'Logged out on the phone'};
async function load(){try{const s=await (await fetch('/state')).json();$('#ver').textContent='Version '+s.version+' · '+s.device;
if(document.activeElement!==$('#site'))$('#site').value=s.site;$('#info').innerHTML='Log file: '+esc(s.log);
$('#list').innerHTML=s.sessions.length?s.sessions.map(x=>'<div class="s"><span class="dot '+x.status+'"></span><div style="flex:1;min-width:0"><b>'+esc(x.owner)+'</b> <span class="muted">'+(x.phone?'+'+esc(x.phone):'')+'</span><div class="muted">'+esc(label[x.status]||x.status)+(x.lastSync?' · synced '+new Date(x.lastSync).toLocaleTimeString():'')+'</div>'+(x.syncError?'<div class="err">'+esc(x.syncError)+'</div>':'')+(x.error&&x.status!=='connected'?'<div class="err">'+esc(x.error)+'</div>':'')+'</div><button class="danger" data-rm="'+x.id+'">Remove</button></div>').join(''):'<span class="muted">No connections yet — add one below.</span>';}catch(e){$('#list').textContent='Connector not responding.';}}
document.addEventListener('click',async e=>{const b=e.target.closest('[data-rm]');if(!b)return;if(!confirm('Log this WhatsApp out and remove it from this PC? (Better: press Disconnect on the website.)'))return;await post('/remove',{id:+b.dataset.rm});load();});
$('#add').onclick=async()=>{const m=$('#addmsg');m.className='msg';m.textContent='Linking…';const r=await post('/add',{code:$('#code').value}).catch(()=>({ok:false,error:'Connector not responding'}));
if(r.ok){m.textContent='Linked to '+r.owner+'. Now scan the QR code on the website.';$('#code').value='';}else{m.className='msg err';m.textContent=r.error;}load();};
$('#code').addEventListener('keydown',e=>{if(e.key==='Enter')$('#add').click();});
$('#saveSite').onclick=async()=>{const r=await post('/site',{site:$('#site').value});alert(r.ok?'Saved. New connections use this website.':r.error);};
load();setInterval(load,2500);
</script></body></html>`;
