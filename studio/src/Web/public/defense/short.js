'use strict';
const by=id=>document.getElementById(id);
const fmt=(x,d=2)=>Number(x).toLocaleString('ru-RU',{minimumFractionDigits:d,maximumFractionDigits:d});
const whole=x=>fmt(x,0);
const diff=(x,d=2)=>(x>0?'+':x<0?'−':'')+fmt(Math.abs(x),d);
const nameOf=m=>({'Boost-5000@6000':'Boost 5000','Boost-2400@6000':'Boost 2400','SPJF@6000':'SPJF 6 с'}[m]||m);
const make=(tag,cls='',label='')=>{const el=document.createElement(tag);el.className=cls;el.textContent=label;return el};
const all=selector=>[...document.querySelectorAll(selector)];
const go=async(url,params={})=>{
  const resp=await fetch(url,{headers:{'X-PhotoQueue':'studio','Content-Type':'application/json'},cache:'no-store',signal:AbortSignal.timeout(60000),...params});
  if(!resp.ok){let msg;try{msg=(await resp.json()).error;}catch{}throw Error(msg||'Ответ сервера '+resp.status)}
  return resp.status===204?null:url.endsWith('.csv')?resp.text():resp.json();
};
const current=()=>by('competitor').value;
const local=by('snapshot')?JSON.parse(by('snapshot').textContent):null;
const verified=new Map();
let info,files,tab='',scene=2,n=500,count=20,task,download;
function press(selector,key,value){for(const x of all(selector))x.setAttribute('aria-pressed',String(x.dataset[key]===String(value)))}
function table(container,headers,rows,active=[]){
  const t=make('table'),h=make('thead'),r=make('tr'),b=make('tbody');
  for(const name of headers){const th=make('th','',name);th.scope='col';r.append(th)}
  h.append(r);t.append(h);
  rows.forEach((row,i)=>{
    const line=make('tr',active[i]||'');
    row.forEach(value=>line.append(make('td','',value)));
    b.append(line);
  });
  t.append(b);container.replaceChildren(t);
}
function fact(text,value,note=''){
  const group=make('div','fact');
  group.append(make('span','note',text),make('strong','',value));
  if(note)group.append(make('span','note',note));
  return group;
}
function timeline(){
  const m=current(),title=nameOf(m),x=info.example;
  const [ours,other]=['Range',m].map(k=>x.modes.find(y=>y.method===k));
  const get=(mode,id)=>mode.steps.find(a=>a.id===id);
  const a=3+4*scene,b=a+1,begin=x.jobs[b-1].arrived,end=[1500,3500,5380][scene];
  const finish=l=>Math.max(...l.steps.map(a=>a.end));
  const total=Math.round((other.mean-ours.mean)*14),tail=finish(other)-finish(ours);
  const choose=(rule)=>get(rule,a).start<get(rule,b).start?a:b;
  const op=choose(ours),alt=choose(other);
  const idEnd=scene===2?14:b;
  const effect=x.jobs.slice(a-1,idEnd).reduce((d,job)=>d+get(other,job.id).end-get(ours,job.id).end,0);
  press('[data-scene]','scene',scene);
  by('demoTitle').textContent=tail>0?'Почему снимок № 14 готов на '+whole(tail)+' мс раньше':'Как две перестановки экономят '+whole(total)+' мс в сумме';
  by('demoIntro').textContent='В '+whole(begin)+' мс освободился процесс. Снимок № '+a+' ждёт уже 1 000 мс, его прогноз '+whole(x.jobs[a-1].prediction)+' мс. Только что поступил № '+b+' с прогнозом '+whole(x.jobs[b-1].prediction)+' мс.';
  const plot=by('schedule');plot.replaceChildren();
  const axis=make('div','axis');
  const times=scene===2?[5100,5180,5260,5380]:[begin,begin+100,begin+200,begin+300,end];
  for(const time of times){
    const l=make('span','',''+whole(time)+(time===end?' мс':''));
    l.style.left=100*(time-begin)/(end-begin)+'%';axis.append(l);
  }
  plot.append(axis);
  for (const mode of [ours,other]){
    const block=make('div','lineup');
    const side=make('div','key');
    side.append(make('strong','',nameOf(mode.method)),make('span','','Сначала № '+choose(mode)));
    block.append(side);
    const track=make('div','work');
    for(let i=1;i<=2;i++){
      const lane=make('div','lane');lane.setAttribute('aria-label','Процесс '+i);lane.setAttribute('role','group');
      for(const item of mode.steps){
        if(item.worker!==i||item.end<=begin||item.start>=end)continue;
        const id=item.id,start=Math.max(begin,item.start),stop=Math.min(end,item.end);
        const part=make('span','block '+(id===a?'first':id===b?'second':id===14?'last':'background'),'№ '+id);
        part.style.left=100*(start-begin)/(end-begin)+'%';
        part.style.width=100*(stop-start)/(end-begin)+'%';
        part.title='№ '+id+' · процесс '+i+' · '+whole(item.start)+'–'+whole(item.end)+' мс';
        part.setAttribute('aria-label',part.title);
        lane.append(part);
      }
      track.append(lane);
    }
    block.append(track);plot.append(block);
  }
  by('localReason').textContent=op===alt
    ? 'Здесь оба правила выбирают № '+op+'. Переключите момент выбора, чтобы увидеть расхождение.'
    : scene===2
      ? 'Range первым запускает № 11. К приходу № 14 второй процесс уже свободен. У '+title+' оба процесса заняты до 5 300 мс. Снимок № 14 ждёт '+whole(effect)+' мс.'
      : 'Range первым запускает более короткое задание № '+op+'. К моменту '+whole(get(ours,a).end)+' мс готовы оба снимка. Суммарное время до готовности пары уменьшается на '+whole(effect)+' мс.';
  by('score').replaceChildren(
    fact('Снимок в среднем у Range',fmt(ours.mean,3)+' мс'),
    fact('У '+title,fmt(other.mean,3)+' мс'),
    fact('Экономия на снимок',fmt(total/14,3)+' мс'),
    fact('По сумме всех 14 заданий',whole(total)+' мс'),
    fact('Вся партия у Range',whole(finish(ours))+' мс','У '+title+' '+whole(finish(other))+' мс'));
  table(by('jobs'),['№','Приём, мс','Прогноз и факт, мс','Интервал, мс','Range, старт','Старт '+title,'Выигрыш, мс'],
   x.jobs.map(j=>[j.id,whole(j.arrived),whole(j.service),whole(j.lower)+'–'+whole(j.upper),
    whole(get(ours,j.id).start),whole(get(other,j.id).start),diff(get(other,j.id).start-get(ours,j.id).start,0)]),
    x.jobs.map(j=>j.id>=a&&j.id<=idEnd?'marked':''));
}

function csvDownload(){
  if(download)URL.revokeObjectURL(download);
  const a=by('save'),run=verified.get(n);
  if(run){a.href=run.url+'/comparison.csv';a.download='studio-'+n+'.csv';a.textContent='CSV пересчёта';return;}
  const values=['method,seed,count,sum_ms,party_ms,large'];
  for(const [m,rows] of Object.entries(info.data[n].rows))
    rows.forEach((v,i)=>values.push([m,info.scenario.seed+i,n,...v].join(',')));
  download=URL.createObjectURL(new Blob(['\ufeff'+values.join('\r\n')],{type:'text/csv;charset=utf-8'}));
  a.href=download;a.download='prefix-'+n+'.csv';a.textContent='CSV проверки';
}
function lengths(){
  const m=current(),title=nameOf(m),run=verified.get(n);
  const data=run?.result||Prefixes.metrics(info,n);
  const our=data.find(x=>x.m==='Range'),ref=data.find(x=>x.m===m);
  const precision=Math.abs(ref.gain)<.01?5:Math.abs(ref.gain)<1?3:2;
  press('#sizes button','size',n);
  const p=1+data.filter(x=>x.mean<our.mean).length;
  const st=by('sampleStats'),gain=fact('Range к '+title,fmt(Math.abs(ref.gain),precision)+' мс',ref.gain>0?'меньше на снимок':ref.gain<0?'больше на снимок':'поровну');
  gain.classList.add(ref.gain>0?'better':'worse');
  st.replaceChildren(
    fact('У Range',fmt(our.mean,precision)+' мс',p+'-е место из восьми'),
    fact('У '+title,fmt(ref.mean,precision)+' мс','на снимок'),
    gain,
    fact('Выигрыши у '+title,whole(ref.wins)+' из 1 000','Совпадений по среднему · '+whole(ref.ties)));
  const all=Object.keys(info.data).map(k=>Prefixes.metrics(info,+k).find(x=>x.m===m));
  const top=Math.max(1,...all.map(x=>Math.abs(x.gain)));
  const plot=by('chart');
  plot.replaceChildren();
  for(const [i,d] of all.entries()){
    const num=Number(Object.keys(info.data)[i]),item=make('button','barChoice');
    const height=100*Math.abs(d.gain)/top;
    item.type='button';
    item.setAttribute('aria-pressed',String(n===num));
    const label=diff(d.gain,Math.abs(d.gain)<1?3:2);
    item.title=whole(num)+' заданий · разность '+label+' мс';
    item.setAttribute('aria-label',item.title);
    const bar=make('span','sizebar');
    if(d.gain<0)item.classList.add('minus');
    bar.style.height=Math.max(.5,height*.56)+'%';
    item.append(make('span','val',label),bar,make('span','barSize',whole(num)));
    item.onclick=()=>{n=num;lengths()};
    item.disabled=!!task;
    plot.append(item);
  }
  const rank=ref.gain>0?'Range быстрее':ref.gain<0?title+' быстрее':'времена равны';
  const ci=ref.ci?'95%-й интервал разности от '+diff(ref.ci[0],precision)+' до '+diff(ref.ci[1],precision)+' мс. ':'';
  by('chartLegend').textContent='Высота — абсолютная разность в мс на снимок. Синим показан выигрыш Range, оранжевым — выигрыш '+title+'.';
  const caution=ref.ci&&ref.ci[0]<=0&&ref.ci[1]>=0?' Интервал включает ноль. Порядок по среднему на такой длине может измениться.':'';
  by('conclusion').textContent=ci+'На длине '+whole(n)+' '+rank+' по среднему. Range обогнал сразу все семь правил в '+whole(info.data[n].sole)+' из 1 000 потоков.'+caution;
  table(by('eight'),['Место','Правило','До готовности, мс','Партия, мс','Разность к Range, мс'],data.map(x=>[1+data.filter(y=>y.mean<x.mean).length,nameOf(x.m),fmt(x.mean,precision),fmt(x.span),x.m==='Range'?'—':diff(x.gain,precision)]),
    data.map(x=>x.m==='Range'?'marked':''));
  if(!task){
    by('state').className=run?'verified':'';
    by('state').textContent=run?'Студия пересчитала все 8 000 строк за '+fmt(run.time,1)+' с. Все значения совпали.':'Сохранённая серия · '+whole(n*info.scenario.repeats)+' заданий на правило · те же начальные значения';
  }
  csvDownload();
}
async function repeat(){
  const button=by('runNow'),state=by('state');
  if(task){
    if(task.url&&!task.stopping){
      const job=task;job.stopping=true;button.disabled=true;
      try{await go(job.url,{method:'DELETE'});}
      catch(e){if(task===job){button.disabled=false;job.stopping=false;state.textContent='Остановка не удалась. '+e.message;}}
    }
    return;
  }
  const start=performance.now(),size=n;
  task={};button.disabled=true;state.className='';
  for(const el of all('#sizes button,#chart button,.switch button'))el.disabled=true;
  state.textContent='Запуск. Пока показаны сохранённые результаты.';
  try{
    let r=await go('/api/experiments',{method:'POST',body:JSON.stringify(Prefixes.plan(info,n))});
    if(!/^[a-f0-9]{32}$/.test(r.id))throw Error('Неверный номер запуска.');
    task.url='/api/experiments/'+r.id;
    button.textContent='Остановить';button.disabled=false;
    while(r.state==='running'){
      state.textContent=(task.stopping?'Остановка… ':'Пересчёт в C# · ')+whole(r.completed)+' из '+whole(r.total)+' строк. На экране прежние результаты.';
      await new Promise(resolve=>setTimeout(resolve,200));
      r=await go(task.url);
    }
    if(r.state==='cancelled'){state.textContent='Пересчёт остановлен. Сохранена прежняя сводка.';return;}
    if(r.state!=='done')throw Error(r.error||'Проверка не завершена.');
    const csv=await go(task.url+'/comparison.csv');
    const result=Prefixes.verify(info,size,r,csv);
    verified.set(size,{result,time:(performance.now()-start)/1000,url:task.url});
    task=null;lengths();
  }catch(e){state.className='error';state.textContent='Прежняя сводка. '+e.message;}
  finally{
    task=null;for(const el of all('#sizes button,#chart button,.switch button'))el.disabled=false;
    button.textContent='Пересчитать в C#';button.disabled=false;
  }
}

function describeGain(value){
  if(Math.abs(value)<.00001)return 'Средние совпали';
  return 'Среднее Range на '+fmt(Math.abs(value),Math.abs(value)<.1?3:2)+' мс '+(value>0?'меньше':'больше');
}
function photos(){
  const m=current(),title=nameOf(m),single=by('scope').value==='one',mode=by('release').value;
  const chosen=r=>r.mode===mode && r.size===count;
  const groups=(single?files.files:files.pairs).filter(chosen);
  const own=groups.find(r=>r.method==='Range'),other=groups.find(r=>r.method===m);
  const av=single?other.mean:other.ref,delta=av-own.mean;
  const paired=info.shared[+single].filter(x=>x.mode===mode&&x.n===count);
  const ref=paired.find(x=>x.method===m),base=paired.find(x=>x.method==='Range');
  const box=by('fileCards');box.replaceChildren();
  press('[data-count]','count',count);
  const scope=single?'Встроенный набор 361001 · два прохода':'11 наборов · по два прохода на каждом';
  const main=make('section','panel resultCard'),replay=make('section','panel resultCard');
  main.append(make('div','over','Повторное кодирование · архив'),make('h2','',describeGain(delta)),make('p','note',scope));
  replay.append(make('div','over','Расчёт на общих длительностях'),make('h2','',describeGain(ref.range_gain_ms)),make('p','note','В каждом из '+whole(ref.vectors)+' журналов на 50 фото взято '+whole(count)+' первых снимков.'));
  const firstTable=make('div','scroll'),secondTable=make('div','scroll');
  const names=['Range',m,'FIFO','Boost-5000@6000','Boost-2400@6000'].filter((a,i,s)=>s.indexOf(a)===i);
  const active=names.map((name,i)=>i===0?'marked':i===1?'opponent':'');
  table(firstTable,['Правило','Среднее, мс','Партия, мс'],names.map(k=>{
    const v=groups.find(x=>x.method===k);
    return [nameOf(k),fmt(single?v.mean:v.ref),fmt(v.span)];
  }),active);
  table(secondTable,['Правило','Среднее, мс','Партия, мс'],names.map(k=>{
    const v=paired.find(x=>x.method===k);
    return [nameOf(k),fmt(v.mean_ms),fmt(v.mean_party_ms)];
  }),active);
  main.append(firstTable);
  replay.append(secondTable);
  const physicalText=single
    ? 'Разность «'+title+' − Range» в первом проходе '+diff(other.first-own.first)+' мс, во втором '+diff(other.second-own.second)+' мс.'
    : 'Побед Range на 11 наборах — '+other.wins+'. 95%-й интервал разности «'+title+' − Range» от '+diff(other.low)+' до '+diff(other.high)+' мс.';
  const replayText=ref.different_orders===0
    ? 'Во всех расчётных повторах порядок запусков одинаков. Колебания времени реального кодирования не показывают преимущества одного ранга перед другим.'
    : 'Порядок различается в '+whole(ref.different_orders)+' из '+whole(ref.vectors)+' повторов. Побед Range — '+whole(ref.range_wins_vectors)+', ничьих — '+whole(ref.ties_vectors)+'.';
  const tested=single?2:other.total_passes;
  const orderInfo='Порядок совпал в '+whole(other.same)+' из '+whole(tested)+' сравнений.';
  main.append(make('p','explain',orderInfo+' '+physicalText));
  replay.append(make('p','explain',replayText));
  box.append(main,replay);
  if(!local){
    const link=make('a','try','Запустить студию на '+count+' фото из набора 361001 ↗');
    link.href='/mini/index.html?n='+count+'&mode='+mode+'&vs='+(m==='FIFO'?'fifo':m===('Boost-2400@6000')?'boost2400':'boost5000');
    box.append(link);
  }
  box.append(make('p','fileNote','Время на снимок отсчитывается от допуска в очередь до готовности трёх версий. Для всей партии берётся время от первого допуска до последнего результата. Разность вычисляется до округления средних.'));
}
function show(next){
  if(task)return;
  tab=next;
  const step=by('competitor').querySelector('option[value="Step"]');
  step.disabled=tab==='files';
  if(step.disabled&&current()==='Step')by('competitor').value='Boost-5000@6000';
  for(const id of ['example','length','files'])by(id).hidden=id!==tab;
  press('[data-page]','page',tab);
  if(tab==='example')timeline();
  if(tab==='length')lengths();
  if(tab==='files')photos();
}
async function start(){
  try{
    [info,files]=local?[local.lengths,local.photos]:await Promise.all([go('lengths.json'),go('small.json')]);
    if(info.example.jobs.length!==14||info.scenario.repeats!==1000||files.sets!==11||files.verified!==15840||files.pairs.length!==24)throw Error('Неполные данные.');
    const ref=by('competitor');ref.disabled=false;
    const init=location.hash.replace(/^#(view-)?/,'');
    for(const x of all('[data-page]'))x.onclick=()=>{location.hash='view-'+x.dataset.page;show(x.dataset.page)};
    for(const x of all('[data-scene]'))x.onclick=()=>{scene=+x.dataset.scene;timeline()};
    for(const x of all('[data-count]'))x.onclick=()=>{count=+x.dataset.count;photos()};
    for(const size of Object.keys(info.data)){
      const btn=make('button','',whole(+size));
      btn.dataset.size=size;btn.onclick=()=>{n=+size;lengths()};
      by('sizes').append(btn);
    }
    by('release').onchange=by('scope').onchange=photos;
    ref.onchange=()=>{
      if(tab==='example')scene=['Step','FIFO','Boost-2400@6000'].includes(current())?0:2;
      if(tab==='length')lengths();else show(tab);
    };
    by('exampleDownload').href=URL.createObjectURL(new Blob([JSON.stringify(info.example,null,2)],{type:'application/json'}));
    by('runNow').hidden=!!local;by('runNow').onclick=repeat;
    by('notice').hidden=true;
    const key=x=>['example','length','files'].includes(x)?x:'example';
    window.onhashchange=()=>{if(tab!==key(location.hash.replace(/^#(view-)?/,'')))show(key(location.hash.replace(/^#(view-)?/,'')))};
    show(key(init));
  }catch(e){by('notice').textContent='Не удалось открыть демо. '+e.message;by('notice').hidden=false;}
}
start();
