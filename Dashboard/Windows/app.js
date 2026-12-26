'use strict';
const $=id=>document.getElementById(id),all=s=>[...document.querySelectorAll(s)],put=(k,v)=>$(k).textContent=v;
const art={
pulse:'M2 14h5l4-11 3 18 3-11 2 4h3',
monitor:'M4 3h16q2 0 2 2v10q0 2-2 2H4q-2 0-2-2V5q0-2 2-2ZM12 17v4M8 21h8',
phone:'M7 2h10q2 0 2 2v16q0 2-2 2H7q-2 0-2-2V4q0-2 2-2ZM11 18h2',
shield:'M12 2 3.5 5.5V11q0 7 8.5 11 8.5-4 8.5-11V5.5ZM8.5 12l2.5 2.5 5-5',
ram:'M2 6h20v11H2ZM6 10v3m4-3v3m4-3v3m4-3v3M5 17v2m4-2v2m6-2v2m4-2v2',
network:'M2 8q10-9 20 0M5 12q7-6 14 0M8 16q4-3 8 0M12 20v-.5',
up:'M12 21V3M5 10l7-7 7 7',down:'M12 3v18m-7-7 7 7 7-7',
music:'M9 17V5l11-2v12M9 17a3.5 3 0 1 1-7 0 3.5 3 0 1 1 7 0M20 15a3.5 3 0 1 1-7 0 3.5 3 0 1 1 7 0',
play:'M7 4 20 12 7 20Z',pause:'M6 4h4v16H6zM14 4h4v16h-4z',
prev:'M19 5 8 12l11 7zM5 5h1v14H5Z',next:'M5 5l11 7-11 7zM18 5h1v14h-1Z',
audio:'M3 9h4l5-4v14l-5-4H3ZM16 9q3 3 0 6M19 6q6 6 0 12',
mute:'M3 9h4l5-4v14l-5-4H3ZM16 9l6 6m-6 0 6-6',
headphones:'M3 14v-2a9 9 0 0 1 18 0v2M3 14h4v7H5a2 2 0 0 1-2-2zM21 14h-4v7h2a2 2 0 0 0 2-2z',
right:'m9 6 6 6-6 6',sun:'M17 12a5 5 0 1 1-10 0 5 5 0 1 1 10 0M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1',
gauge:'M3 18a10 10 0 1 1 18 0ZM12 14l5-5M6 13h1m5-6v1',
tune:'M3 7h3m5 0h10M3 17h10m5 0h3M11 7a2.5 2.5 0 1 1-5 0 2.5 2.5 0 1 1 5 0M18 17a2.5 2.5 0 1 1-5 0 2.5 2.5 0 1 1 5 0',
connection:'M9 15l6-6M7 12l-2 2a4 4 0 0 0 6 6l3-3M10 7l3-3a4 4 0 0 1 6 6l-2 2',
x:'M5 5l14 14m0-14L5 19',yes:'m4 12 5 5 11-11'
};
function icon(k,cl=''){return '<svg class="i '+cl+'" viewBox="0 0 24 24" aria-hidden="true"><path d="'+art[k]+'" fill="'+(['prev','next','play','pause'].includes(k)?'currentColor':'none')+'"/></svg>'}
all('[data-i]').forEach(n=>n.outerHTML=icon(n.dataset.i,n.className));
let token='',last,tempMode=false,locked=false,online=false,polling=false,timeout,release=0,held=null,cover='';
const remote=location.protocol==='https:',urlKey='pc-dashboard.1';
put('route',remote?'Dev Tunnel · HTTPS':'Домашняя сеть');
put('pairtext',remote?'Через Microsoft Dev Tunnels · HTTPS':'Прямое соединение по HTTP. Используй только в доверенной домашней сети.');
try{token=localStorage.getItem(urlKey)||''}catch{}
function remember(key){token=key;try{if(key)localStorage.setItem(urlKey,key);else localStorage.removeItem(urlKey)}catch{}}
function message(s){clearTimeout(timeout);put('toast',s);$('toast').hidden=false;timeout=setTimeout(()=>$('toast').hidden=true,3200)}
function badge(s,b){put('badge',s);$('badge').classList.toggle('live',b)}
function login(msg=''){
 remember('');online=false;last=null;cover='';$('pair').hidden=false;$('pages').hidden=true;$('devices').close();
 $('pin').value='';put('err',msg);badge(remote?'Через интернет':'Локально',false)
}
async function request(path,data=''){
 const ctr=new AbortController(),timer=setTimeout(()=>ctr.abort(),7500);
 try{
 const r=await fetch('/'+path,{method:'POST',cache:'no-store',redirect:'error',headers:{'X-Desktop-Island':'1','X-Device-Key':token,'Content-Type':'text/plain'},body:data||'.',signal:ctr.signal});
 if(!r.ok)throw Object.assign(Error(),{status:r.status});
 return await r.json()
 }finally{clearTimeout(timer)}
}
$('enter').onsubmit=async e=>{
 e.preventDefault();$('submit').disabled=true;put('err','');
 try{const r=await request('pair',$('pin').value.trim());remember(r.token);$('pin').value='';await poll()}
 catch(e){put('err',e.status===403?'Неверный код. Проверь цифры на ПК.':e.status===429?'Код истёк или уже использован. Нажми «Новый код» на ПК.':'ПК не отвечает. Проверь соединение и обнови страницу.')}
 finally{$('submit').disabled=false}
};
function graph(d){
 const items=d.samples;if(!items.length)return;
 const end=items[items.length-1][0],limit=tempMode?Math.max(100,...items.flatMap(t=>t.slice(3))):100;
 let svg='';
 for(let i=0;i<2;i++){
  const color=i?'#bca2ff':'#c0fa80',idx=(tempMode?3:1)+i;
  const pts=items.filter(t=>t[idx]>=0&&t[0]>=end-60).map(t=>[+(316-312*(end-t[0])/60).toFixed(1),+(108-t[idx]*104/limit).toFixed(1)]);
  if(!pts.length)continue;
  const last=pts[pts.length-1],line='M'+pts.join(' L');
  svg+='<path d="'+line+' V110 H'+pts[0][0]+'Z" fill="url(#l'+(i+1)+')"/><path d="'+line+'" stroke="'+color+'" stroke-width="2.1" stroke-linejoin="round" fill="none" vector-effect="non-scaling-stroke"/><circle cx="'+last[0]+'" cy="'+last[1]+'" r="3" fill="'+color+'"/>'
 }
 $('lines').innerHTML=svg
}
function fmt(n){return n<0?'—':Number(n.toFixed(n>=100?0:n>=10?1:2)).toLocaleString('ru-RU')}
function clock(t){t=Math.max(0,Math.floor(t));return Math.floor(t/60)+':'+String(t%60).padStart(2,'0')}
function range(el,n){if(el===held||Date.now()<release)return;el.value=n;paint(el)}
function paint(el){el.style.setProperty('--val',100*(el.value-el.min)/(el.max-el.min)+'%')}
function paintState(d){
 last=d;graph(d);
 for(const k of ['cpu','gpu']){
  const t=d[k==='cpu'?'ct':'gt'],v=d[k],a=v<0?'—':v+'%',b=t<0?'—':t+'°C';
  put(k,tempMode?b:a);put(k==='cpu'?'ct':'gt',tempMode?a:b)
 }
 put('cn',d.cn.replace(/AMD |Intel\(R\) | \d+-Core Processor|@.*/g,'').trim());put('gn',d.gn.replace(/NVIDIA GeForce |AMD Radeon /g,''));
 put('fullcpu',d.cn);put('fullgpu',d.gn);put('ram',fmt(d.used));put('total','из '+fmt(d.total)+' ГБ');put('raminfo',d.ram+'% занято');$('ramBar').style.width=d.ram+'%';
 put('up',fmt(d.up));put('down',fmt(d.down));put('uptime','В работе '+Math.floor(d.uptime/3600)+' ч '+Math.floor(d.uptime/60)%60+' мин');
 all('.trackname').forEach(n=>n.textContent=d.title||'Медиаплеер');all('.artist').forEach(n=>n.textContent=d.artist||(d.playing?'Воспроизведение':'Нет активного трека'));
 if(d.cover!==cover){cover=d.cover;all('.cover').forEach(n=>{n.classList.toggle('art',!!cover);n.style.backgroundImage=cover?'url(data:image/jpeg;base64,'+cover+')':''})}
 all('.play').forEach(n=>{n.innerHTML=icon(d.playing?'pause':'play');n.disabled=!d.play});
 $('next').disabled=!d.next;$('prev').disabled=!d.prev;$('timeline').hidden=!d.length;$('seek').disabled=!d.seek;
 if(d.length){range($('seek'),100*d.pos/d.length);put('pos',clock(d.pos));put('duration',clock(d.length))}
 $('mute').innerHTML=icon(d.muted?'mute':'audio');$('mute').classList.toggle('hot',d.muted);$('mute').disabled=d.volume<0;
 put('soundstatus',d.muted?'Звук выключен':'Звук компьютера');put('device',d.device||'Нет аудиовыхода');$('soundOut').disabled=!d.outputs.length;
 all('.volume').forEach(el=>{el.disabled=d.volume<0;range(el,d.volume)});
 if(!held&&Date.now()>release)all('.voltext').forEach(n=>n.textContent=d.volume<0?'—':d.volume+'%');
 $('light').hidden=d.light<0;
 if(!held&&Date.now()>release&&!d.pending){put('brtext',d.light+'%');range($('brightness'),d.light)}
}

let failures=0;
async function poll(){
 if(!token||polling||document.hidden)return;
 polling=true;const start=performance.now();
 try{
  const d=await request('status');if(!token)return;
  $('pair').hidden=true;$('pages').hidden=false;
  put('delay',Math.round(performance.now()-start)+' мс');put('time',new Date().toLocaleTimeString('ru-RU'));
  online=true;failures=0;badge('В сети',true);paintState(d);
 }catch(e){
  online=false;
  if(e.status===401){login('Сеанс завершён. Подключись заново.');return}
  failures++;badge('Нет связи',false);
  if(!last||failures===3)message('Нет связи с ПК. Проверь сеть или обнови страницу.')
 }finally{polling=false}
}
async function cmd(s){
 if(!online||locked){message(!online?'Нет связи с ПК':'Подожди завершения команды');return}
 locked=true;
 try{
  await request('command',s);setTimeout(poll,330)
 }catch(e){
  if(e.status===401)login('Нужен новый код подключения.');
  else message(e.status===409?'Команда недоступна на ПК':e.status===429?'Слишком часто. Повтори через секунду.':'Не удалось отправить команду')
 }finally{locked=false}
}
function selectPage(p){
 for(let el of all('#pages>section'))el.hidden=el.id!==p;
 all('[data-page]').forEach(n=>n.classList.toggle('on',n.dataset.page===p));
 window.scrollTo(0,0);poll()
}
all('[data-page]').forEach(b=>b.onclick=()=>selectPage(b.dataset.page));
for(const [k,v] of [['loadbtn',false],['tempbtn',true]])$(k).onclick=()=>{tempMode=v;$('loadbtn').classList.toggle('chosen',!v);$('tempbtn').classList.toggle('chosen',v);if(last)paintState(last)};
all('.play').forEach(n=>n.onclick=()=>cmd('play'));
for(let k of ['prev','next','mute'])$(k).onclick=()=>cmd(k);
all('input[type=range]').forEach(el=>{
 el.oninput=()=>{held=el;paint(el);
  if(el.id==='seek')put('pos',clock(last.length*el.value/100));
  else if(el.id==='brightness')put('brtext',el.value+'%');
  else all('.voltext').forEach(n=>n.textContent=el.value+'%')
 };
 el.onchange=()=>{held=null;release=Date.now()+950;cmd((el.id||'volume')+'='+el.value)};
 el.onpointercancel=el.onblur=()=>held=null;
});
$('soundOut').onclick=()=>{
 if(!last)return;$('choices').replaceChildren();
 for(const dev of last.outputs){
  let btn=document.createElement('button');btn.className='deviceItem'+(dev.active?' active':'');
  btn.innerHTML=icon('headphones')+'<span></span>'+(dev.active?icon('yes'):'');
  btn.querySelector('span').textContent=dev.label||'Аудиоустройство';
  btn.onclick=()=>{$('devices').close();if(!dev.active)cmd('device='+dev.key)};
  $('choices').append(btn)
 }
 $('devices').showModal()
};
$('close').onclick=()=>$('devices').close();
$('out').onclick=async()=>{if(confirm('Для следующего входа понадобится код с компьютера. Отключиться?')){try{await request('logout');login('Доступ отключён.')}catch{login('Ключ удалён из браузера. Для полного отключения отзови доступ на ПК.')}}};
if(token){$('pair').hidden=true;poll()}else login();
document.addEventListener('visibilitychange',()=>poll());setInterval(poll,remote?2200:1400)

if(location.protocol==='http:' && /Android/i.test(navigator.userAgent))
 document.querySelectorAll('.native').forEach(el=>{
  const a=document.createElement('a');a.textContent='Открыть в приложении';a.href='pcdashboard://connect?ip='+location.hostname;
  a.style.cssText='display:block;color:#c0fa80;text-align:center;padding:18px';el.appendChild(a);
 });
