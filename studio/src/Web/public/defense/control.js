'use strict';
const $=id=>document.getElementById(id);
const fmt=(n,d=2)=>Number(n).toLocaleString('ru-RU',{minimumFractionDigits:d,maximumFractionDigits:d});
const integer=n=>fmt(n,0);
const signed=(n,d=2)=>((n<0?'−':n>0?'+':'')+fmt(Math.abs(n),d));
const time=n=>fmt(n)+' мс';
const label=m=>({'Boost-5000@6000':'Boost 5000','Boost-2400@6000':'Boost 2400','SPJF@6000':'SPJF 6 с'}[m]||m);
const refName='Boost-5000@6000';
const archive=new Map();
const live=new Map();
let info,rows,selected,action=null,showFacts=false,exportUrl;
const pause=ms=>new Promise(r=>setTimeout(r,ms));
function message(s,kind=''){
  $('status').textContent=s;
  $('status').parentElement.parentElement.className='line source '+kind;
}
function make(tag,cls='',str=''){
  const el=document.createElement(tag);el.className=cls;el.textContent=str;return el;
}
function rankTable(){
  const winner=rows[0];
  const tie=rows.filter(x=>x.mean===winner.mean);
  $('winner').textContent=tie.map(x=>label(x.name)).join(' и ')+(tie.length===1?' занимает 1-е место из 8':' делят 1-е место');
  const r=$('ranking');
  r.replaceChildren();
  const max=Math.max(...rows.map(x=>x.mean));
  for (const [i,z] of rows.entries()){
    const current=z.name==='Range';
    const item=make(current?'div':'button','rank'+(current?' target':z.name===$('ref').value?' chosen':''));
    const name=make('span','methodName');
    name.append(make('span','place',String(rows.findIndex(x=>x.mean===z.mean)+1)),label(z.name));
    const rail=make('span','rail'), track=make('span','track'), bar=make('i');
    bar.style.width=100*z.mean/max+'%';
    track.append(bar);
    rail.append(track,make('span','value',fmt(z.mean)));
    item.append(name,rail,make('span','delta',current?'—':signed(z.delta)));
    if(!current){
      item.type='button';
      item.setAttribute('aria-pressed',String(z.name===$('ref').value));
      item.setAttribute('aria-label',label(z.name)+', '+time(z.mean)+'. Сравнить с Range');
      item.addEventListener('click',()=>{
        $('ref').value=z.name;
        compare();
      });
    }
    r.append(item);
  }
  const opponents=rows.filter(x=>x.name!=='Range'), streams=opponents[0].gains.length;
  const best=Array.from({length:streams},(_,i)=>Math.min(...opponents.map(x=>x.gains[i])));
  const first=best.filter(d=>d>0).length, ties=best.filter(d=>d===0).length;
  const sofar=ties ? 'Единоличных первых мест у Range '+integer(first)+', общих '+integer(ties)+' из '+integer(streams)+'.' :
      'Range опередил все семь правил в '+integer(first)+' из '+integer(streams)+' потоков.';
  $('runner').replaceChildren(make('b','',sofar), ' Для сравнения выберите строку.');
}
function drawExample(x){
  const example=x.example;
  const name=label(x.name),s=selected.scenario;
  $('step').textContent='Первый поток '+s.seed+(example?' · назначение '+example.step+' · '+integer(example.at)+' мс':'');
  $('reveal').hidden=!example;
  $('pair').replaceChildren();
  explainRange(example);
  if (!example) {
    $('change').textContent='У Range и '+name+' совпал порядок всех назначений';
    $('reason').textContent=s.sigma===0 && x.name==='Step'?'Когда прогноз точен, интервал сужается до точки. Для каждого задания добавка Range совпадает с добавкой Step.':'В первом потоке алгоритмы выдали одинаковое расписание.';
    return;
  }
  const [a,b]=example.choices;
  $('change').textContent='Первое различие. Range берёт № '+a.id+', '+name+' — № '+b.id;
  const table=make('table'), line=make('tr'), head=document.createElement('thead');
  for(const col of ['Выбор','Приём, мс','Прогноз, мс','Интервал, мс','Доля до 250 мс','Поправка, мс',...(showFacts?['Факт, мс']:[])]){
    const th=make('th','',col);th.scope='col';line.append(th);
  }
  head.append(line);table.append(head);
  const body=document.createElement('tbody');
  for(const [i,c] of example.choices.entries()){
    const tr=make('tr');
    const share=ControlAudit.share(c);
    for(const text of [(i?name:'Range')+' · № '+c.id,integer(c.arrived),fmt(c.prediction,1),
      integer(c.lower)+'–'+integer(c.upper),fmt(100*share,1)+' %',signed(-8000*share,0),...(showFacts?[integer(c.service)]:[])]){
      tr.append(make('td','',text));
    }
    body.append(tr);
  }
  table.append(body);
  $('pair').append(table);
  $('reveal').textContent=showFacts?'Скрыть факт':'Показать факт';
  const add=ControlAudit.share(a)-ControlAudit.share(b);
  const because=Math.abs(add)<1e-8?'У этих снимков одинаковая поправка Range. Разница объясняется другими условиями выбора.':
    'Поправка сильнее уменьшила ранг снимка № '+(add>0?a.id:b.id)+'. Разность поправок '+fmt(Math.abs(add)*8000,1)+' мс относится к приоритету задания.';
  $('reason').textContent=showFacts
    ? 'Фактические длительности стали известны после завершения. Сдвиг старта № '+a.id+' при Range относительно '+name+' составил '+signed(a.starts[0]-a.starts[1],0)+' мс. Для № '+b.id+' сдвиг составил '+signed(b.starts[0]-b.starts[1],0)+' мс. Итог по потоку зависит и от следующих решений.'
    : because+' В обоих случаях свободен обработчик № '+example.worker+'.';
}
function compare(){
  const ref=$('ref').value;
  document.querySelectorAll('button.rank').forEach((el,i)=>{
    const selected=rows.filter(x=>x.name!=='Range')[i].name===ref;
    el.setAttribute('aria-pressed',String(selected));el.classList.toggle('chosen',selected);
  });
  const a=rows.find(x=>x.name==='Range'),b=rows.find(x=>x.name===ref);
  const n=b.gains.length,method=label(ref),faster=b.delta>0;
  $('amount').replaceChildren(fmt(Math.abs(b.delta))+' ',make('small','','мс'));
  $('amount').classList.toggle('negative',b.delta<0);
  $('verdict').textContent=b.delta===0?'Методы равны по среднему':(faster?'меньше':'больше')+' на снимок у Range ('+fmt(Math.abs(b.pct),Math.abs(b.pct)<1?3:2)+' %)';
  $('ci').textContent='95%-й интервал разности «'+method+' − Range» от '+signed(b.ci[0])+' до '+signed(b.ci[1])+' мс';
  $('wins').replaceChildren('Выигрыш Range в потоках — ',make('b','',integer(b.wins)+' из '+integer(n)));
  $('scale').replaceChildren(...[b.wins,b.ties,b.losses].map(v=>{const el=make('span');el.style.width=100*v/n+'%';return el;}));
  $('faster').textContent='Range · '+integer(b.wins);
  $('ties').textContent='Поровну · '+integer(b.ties);
  $('slower').textContent=method+' · '+integer(b.losses);
  const ok=a.risk[1]<=50;
  $('risk').replaceChildren(make('b','',ok?'Range укладывается в допуск по P99':'Выполнение допуска по P99 не подтверждено'),
    'По сравнению с SPJF+T средний сдвиг P99 ожидания крупных снимков '+signed(a.gap)+' мс. Верхняя граница 95%-го интервала '+signed(a.risk[1])+' мс при допуске +50 мс.');
  $('risk').classList.toggle('bad',!ok);
  showFacts=false;drawExample(b);
}
function download(){
  if(exportUrl)URL.revokeObjectURL(exportUrl);
  const current=live.get($('mode').value);
  if(current){
    $('export').href=current.endpoint+'/comparison.csv';
    $('export').download='comparison.csv';
    $('export').textContent='CSV пересчёта';
  } else {
    const s=selected.scenario;
    const csv=['method,seed,count,sum_ms,p99_ms,party_ms,large,max_wait_ms'];
    for(const [name,item] of Object.entries(selected.methods)){
      for(const [j,row] of item.rows.entries())csv.push([name,s.seed+j,s.count,...row.slice(0,5)].join(','));
    }
    exportUrl=URL.createObjectURL(new Blob(['\uFEFF'+csv.join('\r\n')],{type:'text/csv;charset=utf-8'}));
    $('export').href=exportUrl;
    $('export').download='control-'+s.seed+'.csv';
    $('export').textContent='CSV контроля';
  }
  $('export').hidden=false;
}
function change(){
  const mode=$('mode').value;
  selected=info.scenarios[mode];
  const s=selected.scenario, result=live.get(mode);
  rows=result?result.rows:archive.get(mode);
  $('setup').textContent=integer(s.repeats)+' потоков по '+integer(s.count)+' снимков · '+s.workers+' обработчика · нагрузка '+integer(s.load*100)+' % · σ = '+fmt(s.sigma);
  if(result)message('Совпали все '+integer(s.repeats*rows.length)+' строк. Пересчитано в студии за '+fmt(result.secs,1)+' с.','good');
  else message('Сохранённый контроль. Начальные значения '+s.seed+'–'+(s.seed+s.repeats-1)+'.');
  rankTable();
  compare();
  download();
  $('conditions').replaceChildren(
    make('p','','В этом режиме '+integer(s.count*s.repeats)+' разных заданий. Группы по 10 заданий поступают '+(s.irregular?'через случайные интервалы':'с постоянным периодом')+', шаг внутри группы равен 1 мс. Вероятность крупного задания 20 %. '+(s.adjacent?'Длительности от 80 до 400 и от 401 до 1 479 мс.':'Длительности от 80 до 220 и от 800 до 1 800 мс.')+' Ошибка σ задаёт разброс в логарифме прогноза.'),
    make('p','','P99 — время ожидания старта, которого достаточно для 99 % крупных снимков в одном потоке. Среднее по потокам у Range составляет '+time(rows.find(a=>a.name==='Range').p99)+', у SPJF+T '+time(rows.find(a=>a.name==='SPJF+T').p99)+'.'));
}
async function api(url,method='GET',body,plain=false){
  const res=await fetch(url,{method,headers:{'X-PhotoQueue':'studio','Content-Type':'application/json'},
    body:body?JSON.stringify(body):undefined,signal:AbortSignal.timeout(60000),cache:'no-store'});
  if(!res.ok){
    let msg;try{msg=(await res.json()).error;}catch{}
    throw Error(msg||'Студия ответила кодом '+res.status);
  }
  return plain?res.text():res.status===204?null:res.json();
}
async function recalculate(){
  if(action){
    if(action.endpoint && !action.stopping){
      const job=action; job.stopping=true;
      $('run').disabled=true;
      try{await api(job.endpoint,'DELETE');}
      catch(e){if(action===job){message('Не удалось отменить. '+e.message,'failed');job.stopping=false;$('run').disabled=false;}}
    }
    return;
  }
  const mode=$('mode').value, start=performance.now();
  const running=action={endpoint:null,stopping:false};
  const progress=$('progress');
  $('mode').disabled=true; $('run').disabled=true;
  $('run').textContent='Запускаем…';
  progress.value=0;progress.hidden=false;
  message('Запускаем C#. Пока показана предыдущая сводка.');
  try{
    let report=await api('/api/experiments','POST',ControlAudit.plan(selected));
    if(!/^[a-f0-9]{32}$/.test(report.id))throw Error('Неизвестный номер опыта.');
    const endpoint=running.endpoint='/api/experiments/'+report.id;
    $('run').textContent='Остановить';$('run').disabled=false;
    while(report.state==='running'){
      const done=report.completed, total=report.total;
      progress.max=total;progress.value=done;
      message((running.stopping?'Остановка… ':'Пересчёт в студии. ')+integer(done)+' из '+integer(total)+' прогонов. Пока показана предыдущая сводка.');
      await pause(300);
      report=await api(endpoint);
    }
    $('run').disabled=true;
    if(report.state==='cancelled')return message('Расчёт остановлен. На экране '+(live.has(mode)?'последний проверенный пересчёт.':'сохранённый контроль.'));
    if(report.state!=='done')throw Error(report.error||'Расчёт не завершён.');
    message('Сверяем каждую строку с контрольной серией…');
    const csv=await api(endpoint+'/comparison.csv','GET',null,true);
    const current=ControlAudit.verify(selected,report,csv);
    live.set(mode,{endpoint,rows:current,secs:(performance.now()-start)/1000});
    change();
  }catch(e){message('Показана прежняя сводка. '+e.message,'failed');}
  finally{
    action=null;progress.hidden=true;$('mode').disabled=false;
    $('run').disabled=false;$('run').textContent='Повторить расчёт';
  }
}
async function init(){
  try{
    info=await payload('control.json');
    if(info.schema!==1 || Object.keys(info.scenarios).length!==7)throw Error('Неверная версия данных');
    for(const [id,item] of Object.entries(info.scenarios)){
      archive.set(id, ControlAudit.metrics(item));
    }
    const items=[refName,'Step','SPJF+T','FIFO','SPJF@6000','Boost-2400@6000','Interval+T'];
    for(const item of items)$('ref').append(new Option(label(item),item));
    $('mode').onchange=change;
    $('ref').onchange=compare;
    $('run').onclick=recalculate;
    $('reveal').onclick=()=>{showFacts=!showFacts;drawExample(rows.find(x=>x.name===$('ref').value));};
    $('mode').disabled=false;$('run').disabled=false;
    change();
    $('main').hidden=false;
    await supplements();
  }catch(e){$('setup').textContent='Не удалось прочитать данные.';message(e.message,'failed');}
  finally{document.querySelector('main').setAttribute('aria-busy','false');}
}
const savedData=document.getElementById('savedData');
const snapshot=savedData?JSON.parse(savedData.textContent):null;
async function payload(name){
  return snapshot ? snapshot[name] : api(name);
}
async function supplements(){
  const failures=[];
  try{mountPrice(await payload('price.json'));}
  catch(e){failures.push('Данные о расходах на выбор недоступны.');}
  try{await mountPhysical();}
  catch(e){failures.push('Данные о кодировании файлов недоступны.');}
  if(failures.length){
    const warn=make('p','unfavorable',failures.join(' '));
    warn.setAttribute('role','status');
    $('main').append(warn);
  }
  if(snapshot){
    $('run').hidden=true;
    $('launchInfo').textContent='Здесь показана сохранённая серия. Для нового расчёта запустите Demo.cmd и откройте «Результаты ВКР». Интервалы в модели рассчитаны парным бутстрэпом по потокам.';
    const a=$('jsonDownload');
    a.href=URL.createObjectURL(new Blob([JSON.stringify(info)],{type:'application/json'}));a.download='control.json';
    const file=$('physicalCsv');
    if(file)file.href=URL.createObjectURL(new Blob(['\uFEFF'+snapshot.csv],{type:'text/csv;charset=utf-8'}));
  }
  $('priceTab').hidden=$('mode').value!=='main'||$('cost').hidden;
  $('mode').addEventListener('change',()=>{$('priceTab').hidden=$('cost').hidden;});
  if(location.hash==='#cost' && !$('cost').hidden)$('cost').scrollIntoView();
}
function mountPrice(stat){
  const widget=$('cost');
  const times=stat.costs.find(x=>x.method==='Range');
  const points=stat.price.filter(x=>x.reference==='Step');
  if(!times || times.probes!==20000 || points.length!==5 || points[0].price_us!==0)throw Error('Не удалось проверить результаты измерения цены выбора');
  const row=make('div','line'),title=make('div'), measured=make('div','measured');
  title.append(make('div','over','Проверка устойчивости на основной выборке'),make('h2','','Сколько времени можно потратить на выбор'));
  measured.append(make('b','',fmt(times.probe_p99_us,1)+' мкс'),make('span','','P99 операций очереди Range'));
  row.append(title,measured);
  const controls=make('div','prices');
  controls.setAttribute('role','group');controls.setAttribute('aria-label','Дополнительная задержка только у Range');
  const show=make('div','outcome'), sketch=make('p','note');
  const pick=(k)=>{
    const x=points[k],delta=x.gain;
    const lead=stat.first.find(t=>t.price_us===x.price_us);
    for(const [i,el] of [...controls.children].entries())el.setAttribute('aria-pressed',String(i===k));
    const win=delta>0;
    const gain=win?'меньше':'больше';
    show.classList.toggle('loss',!win);
    show.replaceChildren(
      make('b','',x.place+'-е место из 8. У Range на '+time(Math.abs(delta))+' '+gain+' на снимок, чем у Step.'),
      make('span','','Первое место без ничьих в '+integer(lead.wins)+' из '+integer(lead.n)+' потоков. Среднее у Range '+time(x.mean)+', у Step '+time(x.ref)+'. Верхняя граница 95%-го интервала сдвига P99 относительно SPJF+T '+signed(x.price_us===0?info.scenarios.main.methods.Range.risk[1]:x.p99_high)+' мс при допуске +50 мс.'));
  };
  for (const [k,p] of points.entries()){
    const btn=make('button');
    btn.type='button';
    btn.append(make('b','',integer(p.price_us)+' мкс'),make('small','',p.place+'-е место'));
    btn.onclick=()=>pick(k);
    controls.append(btn);
  }
  sketch.textContent='В модели после каждого назначения добавим паузу только у Range. Выбранный процесс и диспетчер заняты на время паузы. У остальных семи правил цена выбора нулевая. Поменяйте паузу и сравните с ближайшим соперником основного опыта.';
  const caption=make('details');
  caption.append(make('summary','','Что вошло в замер'),
    make('p','','В отдельном тесте на 64 потоках измерены '+integer(times.probes)+' шагов. В каждый входят добавление всех поступивших заданий, выбор и удаление. Медиана '+fmt(times.probe_p50_us,1)+' мкс, 99-й процентиль '+fmt(times.probe_p99_us,1)+' мкс. Файлы, обмен между процессами и запись на диск в этом тесте не участвуют.'),
    make('p','','Расчёты выполнены на 1 000 потоках основного опыта. Для нулевой паузы приведён исходный интервал P99. Для добавочных пауз получены интервалы по 10 000 парных выборок. Искусственная пауза показывает чувствительность к расходам на выбор. Время подготовки реальных файлов измеряется отдельно.'));
  widget.append(row,sketch,controls,show,caption);
  pick(0);widget.hidden=$('mode').value!=='main';
  $('mode').addEventListener('change',()=>{widget.hidden=$('mode').value!=='main'});
}
// Separate physical series. This view never substitutes the physical data for a model run.
async function mountPhysical(){
  const src=await payload('physical.json');
  if(src.trials!==484||src.verified!==72600||src.nfiles!==550||src.version!=='1.2.0')throw Error('Не удалось проверить размеры серии');
  const box=$('photos'), nav=$('filetab');
  const line=make('div','line'), header=make('div'), labeler=make('label','','Допуск в очередь'), choice=make('select');
  const names={'together':'Все 50 сразу','paced':'По 5 каждые 600 мс'};
  for(const [key,name] of Object.entries(names)) choice.append(new Option(name,key));
  labeler.append(choice);
  header.append(make('div','over','Архив физических замеров · Студия '+src.version),make('h2','','Повторное кодирование 550 файлов'));
  line.append(header,labeler);
  const scope=make('p','note','11 наборов по 50 файлов из шести товарных сюжетов. Два процесса, один поток libvips на процесс. 484 прогона с записью результатов. Совпали размеры и контрольные суммы всех 72 600 версий.');
  const result=make('div','outcome'), note=make('p',''), chart=make('div','twrap');
  const link=make('a','','Сводка замеров в CSV');
  link.id='physicalCsv'; link.href='physical.csv'; link.download='studio-1.2.0.csv';
  function view(){
    const a=src.modes[choice.value], r=a.values.find(x=>x.method==='FIFO');
    if(a.values.length!==11||r.n!==11||a.slot!==a.names.indexOf('Range')+1)throw Error('Неверные строки архива');
    const words=r.gain>0?'меньше':'больше';
    result.classList.toggle('loss',r.gain<0);
    result.replaceChildren(make('b','','У Range на '+time(Math.abs(r.gain))+' '+words+' на снимок, чем у FIFO ('+fmt(Math.abs(r.pct))+' %).'),
      make('span','','95%-й интервал разности FIFO − Range от '+signed(r.low)+' до '+signed(r.high)+' мс. Range опережает FIFO в '+r.wins+' из 11 наборов.'));
    const t=make('table','times'),h=make('thead'),heading=make('tr'),body=make('tbody');
    for(const text of ['Место','Правило','Готовность, мс','P99 крупных, мс','Партия, мс','Тот же порядок¹']){
      const th=make('th','',text);th.scope='col'; heading.append(th);
    }
    h.append(heading);t.append(h);
    for(const [k,row] of a.values.entries()){
      const tr=make('tr',row.method==='Range'?'winner':row.method==='FIFO'?'reference':'');
      const place=1+a.values.filter(x=>x.ref<row.ref).length;
      for(const s of [place,label(row.method),fmt(row.ref),fmt(row.p99),fmt(row.span),row.method==='Range'?'—':row.same_order+' из 22'])tr.append(make('td','',String(s)));
      body.append(tr);
    }
    t.append(body);chart.replaceChildren(t);
    const takeaway=choice.value==='together'
        ? 'При общем допуске и общем относительном радиусе Range и Step упорядочивают прогнозы одинаково. Их физические времена могут различаться из-за колебаний скорости обработки.'
        : 'При поступлении группами учитывается возраст уже ожидающих снимков. Здесь у Range и Step могут различаться решения ещё до включения защиты.';
    note.textContent='¹ Совпадения полной последовательности запусков с Range в 11 наборах и двух проходах. '+takeaway;
  }
  choice.onchange=view;view();
  const expl=make('p','note','Время считается от назначенного допуска до готовности всех версий. Исходники уже на диске. Прогрев и загрузка исключены. У каждого правила два прохода в противоположном порядке. В каждом наборе усреднены оба прохода. P99 измеряет ожидание старта и при 10 крупных файлах равен их максимуму.');
  box.className='panel';box.append(line,scope,result,chart,note,expl,link);
  addWorkers(box,src);
  box.hidden=false;nav.hidden=false;
  if(location.hash==='#photos')box.scrollIntoView();
}
// The interval is plotted in log milliseconds. The line at 250 ms stays fixed.
function explainRange(example){
  const area=$('bands');
  area.replaceChildren();
  if(!example){area.hidden=true;return;}
  const points=example.choices;
  if(!points.every(x=>x.lower>0 && x.upper>=x.lower && x.prediction>0))throw Error('Неверные границы примера');
  const radius=Math.max(.65,...points.flatMap(x=>[Math.abs(Math.log(x.lower/250)),Math.abs(Math.log(x.upper/250))]))/.945;
  const pos=v=>50+50*Math.log(v/250)/radius;
  const labels=make('div','rangeHead');
  labels.append(make('b','','Снимок'),make('span','','250 мс'),make('b','','Ранг, мс'));
  area.append(labels);
  for(const x of points){
    const row=make('div','rangeBar'),scale=make('div','rangeScale');
    const before=make('i','early'), after=make('i','later'),forecast=make('i','pred');
    const L=pos(x.lower), U=pos(x.upper), M=Math.max(L,Math.min(U,50));
    before.style.left=L+'%';before.style.width=(M-L)+'%';
    after.style.left=M+'%';after.style.width=(U-M)+'%';
    forecast.style.left=pos(x.prediction)+'%';
    scale.append(before,after,forecast);
    const rank=x.arrived+2400*Math.log(-Math.expm1(-x.prediction/2400))-8000*ControlAudit.share(x);
    row.append(make('b','','№ '+integer(x.id)),scale,make('span','numeric',signed(rank,1)));
    area.append(row);
  }
  area.append(make('div','caption','На логарифмической шкале синим показана часть интервала до 250 мс. Точка отмечает прогноз. Чем меньше ранг, тем раньше старт до срабатывания защиты.'));
  area.hidden=false;
}

function addWorkers(box,src){
  const pool=src.pool;
  if(!pool || pool.means.length!==4 || pool.versions!==13200)throw Error('Неполный контроль режимов');
  const more=make('details','pool');
  more.append(make('summary','','Один и два процесса. Как влияет начало обработки во время приёма'),
    make('p','','В отдельном опыте студия приняла 88 партий по 50 файлов с тем же профилем. В каждом режиме два прохода по 11 наборам. Для всех запусков использован Range. Время здесь отсчитывается от начала партии на сервере и включает приём.'));
  const tw=make('div','twrap');
  const t=make('table'),h=make('thead'),heading=make('tr'),body=make('tbody');
  for(const text of ['Допуск','Процессов','До готовности, мс','Партия, мс','Перекрытие¹','Начато до конца приёма²']){
    const th=make('th','',text);th.scope='col'; heading.append(th);
  }
  h.append(heading);t.append(h);
  for(const choice of ['1-B','2-B','1-S','2-S']){
    const x=pool.means.find(r=>r.label===choice);
    const tr=make('tr');
    for(const s of [choice[2]==='S'?'По одному':'Вся партия',choice[0],fmt(x.mean_end),fmt(x.span),fmt(x.overlap_pct,1)+' %',fmt(x.started_before,1)+' из 50'])tr.append(make('td','',s));
    body.append(tr);
  }
  t.append(body);tw.append(t);more.append(tw);
  more.append(make('p','note','¹ Доля времени партии, когда задания занимали сразу оба процесса. ² Среднее число запусков до проверки последнего файла. В режиме «По одному» снимок допускается сразу после своей проверки.'));
  const bullet=make('ul');
  for(const [a,b,t] of [['2-B','1-B','Второй процесс при общем допуске'],['2-S','2-B','Приём по одному при двух процессах']]){
    const x=pool.pairs.find(p=>p.candidate===a && p.reference===b && p.metric==='mean_end');
    const words=x.gain>0?'экономия':'потеря';
    bullet.append(make('li','',t+' — '+words+' '+time(Math.abs(x.gain))+' на снимок ('+fmt(Math.abs(x.pct))+' %). 95%-й интервал экономии от '+signed(x.low)+' до '+signed(x.high)+' мс.'));
  }
  more.append(bullet,make('p','note','Сравнение охватывает все изменения при смене режима, включая доступный состав очереди. По нему нельзя отдельно оценить стоимость самого механизма async/await.'));
  box.append(more);
}
init();
