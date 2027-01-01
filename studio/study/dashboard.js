'use strict';
(()=>{
const $=id=>document.getElementById(id);
const {methods,modes,names,summary,validation:v,details,traces,photos,calibration,comparisons}=JSON.parse($('data').textContent);
const label=m=>names[m]||m;
const n=(x,d=0)=>x.toLocaleString('ru-RU',{maximumFractionDigits:d,minimumFractionDigits:d});
const sec=x=>n(x/1000,2);
const time=x=>sec(x)+' с';
const signed=(x,d=1)=>(Math.abs(x)<.5/10**d?'':x>0?'+':'−')+n(Math.abs(x),d)+'%';
const tone=x=>Math.abs(x)<.05?'muted':x<0?'good':'bad';
const pct=(x,y)=>(x/y-1)*100;
const avg=a=>a.reduce((s,x)=>s+x,0)/a.length;
const distinct=a=>[...new Set(a)];
const cell=(id,txt)=>$(id).textContent=txt;
const fill=(id,items)=>{$(id).innerHTML=items.map(([a,b])=>`<option value="${a}">${b}</option>`).join('')};
const csv=(name,rows)=>{
  const headers=Object.keys(rows[0]);
  const enc=x=>x==null?'':typeof x==='number'?String(+x.toFixed(5)):'"'+String(x).replaceAll('"','""')+'"';
  const file=new Blob(['\ufeff'+headers.join(',')+'\r\n'+rows.map(row=>headers.map(k=>enc(row[k])).join(',')).join('\r\n')+'\r\n'],{type:'text/csv;charset=utf-8'});
  const el=document.createElement('a');
  el.href=URL.createObjectURL(file);el.download=name;el.click();
  setTimeout(()=>URL.revokeObjectURL(el.href),5000);
};
const metrics={
  mean_ms:['Время до готовности','Среднее по всем снимкам от допуска в очередь до записи последней версии.'],
  mean_wait_ms:['Среднее ожидание','Время между допуском и назначением исполнителя.'],
  large_mean_wait_ms:['Ожидание крупных','Среднее время в очереди снимков от 4 Мп.'],
  small_mean_ms:['Готовность небольших','Среднее время до готовности снимков меньше 4 Мп.'],
  p95_wait_ms:['P95 ожидания','У 95% всех снимков время в очереди не превысило указанного.'],
  p99_large_wait_ms:['P99 ожидания крупных','99-й процентиль по объединённым ожиданиям крупных снимков.'],
  late_pct:['Дольше 6 секунд','Доля снимков, ожидавших назначения строго больше 6 секунд.'],
  large_late_pct:['Крупные дольше 6 секунд','Доля крупных снимков, ожидавших назначения строго больше 6 секунд.'],
  duration_ms:['Вся партия','Среднее время от первого допуска до завершения партии.'],
  service_ms:['Обработка без очереди','Среднее время работы исполнителя. Влияют кодирование и текущая нагрузка на компьютер.']
};
const rules={
  FIFO:'Алгоритм назначает снимки по порядку допуска. Все изменения времени в таблице рассчитаны относительно FIFO.',
  SPJF:'Каждый раз выбирает минимальный прогноз. Порогов защиты от долгого ожидания нет.',
  'SPJF+T':'Выбирает самый короткий прогноз. После 3 секунд ожидания старейший снимок получает приоритет.',
  'SPJF@6000':'Выбирает самый короткий прогноз. После 6 секунд ожидания старейший снимок получает приоритет.',
  'Interval+T':'Разрешает обгон при строгом разделении интервалов. Защита старейшего действует с 3 секунд.',
  'Boost-5000@6000':'Сочетает время допуска и прогноз длительности с масштабом 5 секунд. Защита старейшего с 6 секунд.',
  'Boost-2400@6000':'Сочетает время допуска и прогноз длительности с масштабом 2,4 секунды. Защита старейшего с 6 секунд.',
  Step:'К прогнозам до 250 мс применяет фиксированную поправку ранга. Защита старейшего с 6 секунд.',
  Range:'Учитывает долю интервала прогноза до 250 мс при расчёте ранга. Защита старейшего с 6 секунд.',
  'Cutoff50+T':'До 3 секунд выбирает кратчайший прогноз, затем ищет его в закрытой группе первых 50 мс. С 6 секунд приоритет у старейшего.',
  'Range+Cutoff50':'До 3 секунд применяет Range, затем ищет кратчайший прогноз в закрытой группе первых 50 мс. С 6 секунд приоритет у старейшего.'
};
const reasons={fifo:'по порядку приёма',aging:'защита старейшего',rank:'минимальный ранг',shortest:'кратчайший прогноз',overlap:'пересечение интервалов',separated:'разделение интервалов',cohort:'выбор в защищённой группе'};
const sampleInfo='На каждом наборе 50 снимков, из них 10 крупных. Два исполнителя, по одному потоку libvips.';
const state={mode:modes[0],scope:'all',metric:'mean_ms',method:'Range',reference:'FIFO',seed:details[0].seed,pass:details[0].pass,photo:1};
const query=new URLSearchParams(location.search);
if(methods.includes(query.get('method')))state.method=query.get('method');
if(methods.includes(query.get('vs')))state.reference=query.get('vs');
if(state.reference===state.method)state.reference=state.method==='FIFO'?'Range':'FIFO';
if(modes.includes(query.get('mode')))state.mode=query.get('mode');
if(['all','stable','first','reverse','free','busy'].includes(query.get('scope')))state.scope=query.get('scope');
if(Object.hasOwn(metrics,query.get('metric')))state.metric=query.get('metric');
if(details.some(b=>b.seed===+query.get('seed')))state.seed=+query.get('seed');
if([1,2].includes(+query.get('pass')))state.pass=+query.get('pass');
if(Number.isInteger(+query.get('photo'))&&+query.get('photo')>=1&&+query.get('photo')<=50)state.photo=+query.get('photo');
const getBlock=(seed,pass)=>details.find(d=>d.mode===state.mode&&d.seed===seed&&d.pass===pass);
const getTrace=(method,seed=state.seed,pass=state.pass)=>traces.find(t=>t.mode===state.mode&&t.seed===seed&&t.pass===pass&&t.method===method);
const included=d=>d.mode===state.mode&&(state.scope==='all'||state.scope==='first'&&d.pass===1||
  state.scope==='reverse'&&d.pass===2||state.scope==='stable'&&d.stable||d.capacity===state.scope);
const data=()=>summary.filter(x=>x.scope===state.scope&&x.mode===state.mode);
const sorted=()=>data().sort((a,b)=>a[state.metric]-b[state.metric]);
const item=m=>data().find(x=>x.method===m);
const modeBlocks=()=>details.filter(d=>d.mode===state.mode);
const passName=p=>p===1?'Первый проход':'Обратный проход';
const flags=(b)=>b.stable?'стабильная скорость':'разброс выше 25%';
function selectMethod(m){
  if(m===state.reference)state.reference=state.method;
  state.method=m;
  draw();
}
function selectBlock(b,scroll){
  if(!included(b))state.scope='all';
  state.seed=b.seed;state.pass=b.pass;
  draw();
  if(scroll)$('schedule').scrollIntoView({block:'start',behavior:'smooth'});
}
function overview(){
  const raw=data();
  const best=raw.reduce((a,b)=>a.mean_ms<=b.mean_ms?a:b);
  const title=label(best.method);
  $('summary').innerHTML=`<article><small>Минимум по среднему времени</small><b>${title}</b><small>${time(best.mean_ms)} · ${signed(best.delta_pct)} к FIFO</small></article>
    <article><small>Ожидание крупных у ${title}</small><b>${time(best.large_mean_wait_ms)}</b><small class="${tone(best.large_delta_pct)}">${signed(best.large_delta_pct)} к FIFO</small></article>
    <article><small>Вся партия у ${title}</small><b>${time(best.duration_ms)}</b><small class="${tone(best.batch_delta_pct)}">${signed(best.batch_delta_pct)} к FIFO</small></article>`;
  const bad=details.filter(b=>included(b)&&!b.stable).length;
  const capacity=state.scope==='busy'?'У всех методов на файл уходило в среднем больше 240 мс.':
    state.scope==='free'?'У всех методов на файл уходило в среднем до 240 мс.':'';
  $('sampleSize').innerHTML=`Наборов — ${best.seeds}, прогонов на метод — ${best.blocks}. ${state.mode==='together'?'Все 50 снимков доступны одновременно.':'Последняя группа поступает через 5,4 с.'} ${capacity} ${bad?'В части прогонов скорость обработки менялась. <a href="#stabilityPanel">Проверить разброс</a>':'Разброс времени обработки в каждом блоке не превышает 25%.'} <a href="#forecastPanel">Прогноз и факт</a>`;
  $('quality').className=bad?'note warn':'note';
  cell('quality',bad?`В ${bad} из ${best.blocks} выбранных блоков средняя длительность обработки одного снимка различалась более чем на 25%. На разницу влияют скорость компьютера и фоновая нагрузка. Вверху можно выбрать «Стабильная скорость» и проверить устойчивость вывода.`:
    `Во всех выбранных блоках разброс среднего времени обработки не превысил 25%. Это относится к измерениям на данном компьютере. Близкие средние сами по себе не доказывают превосходства одного правила.`);
  const control=item('Interval+T');
  if(control.same_order_blocks===control.blocks){
    $('quality').append(` В качестве проверки сравните Interval+T и FIFO. Порядок выдачи совпал в каждом блоке, хотя среднее время отличалось на ${n(Math.abs(control.delta_pct),1)}%.`);
  }
}
function ranking(){
  const {metric,method}=state, collection=sorted(),max=Math.max(.001,...collection.map(x=>x[metric]));
  const base=item('FIFO')[metric];
  const percent=metric.endsWith('_pct');
  cell('chartNote',metrics[metric][1]+(percent?' Разница с FIFO в процентных пунктах.':' Справа изменение к FIFO. Меньше — лучше.'));
  $('chart').innerHTML=collection.map(x=>{
    const value=x[metric];
    const change=percent?value-base:pct(value,base);
    const difference=percent?signed(change).replace('%',' п. п.'):signed(change);
    return `<button type="button" class="bar ${x.method==='FIFO'?'fifo':''}" data-method="${x.method}" aria-pressed="${method===x.method}">
      <b>${label(x.method)}</b><span class="track"><i style="width:${100*value/max}%"></i></span>
      <strong>${percent?n(value,1)+'%':time(value)}</strong><span class="${tone(change)}">${x.method==='FIFO'?'База':difference}</span></button>`;
  }).join('');
}
function methodDetail(){
  const x=item(state.method);
  const paired=distinct(details.filter(included).map(b=>b.seed)).sort().map(seed=>{
    const passes=details.filter(b=>included(b)&&b.seed===seed).map(b=>b.pass);
    const getMean=m=>avg(passes.map(p=>getTrace(m,seed,p).mean));
    return {seed,pass:passes[0],diff:pct(getMean(x.method),getMean('FIFO'))};
  });
  const max=Math.max(1,...paired.map(p=>Math.abs(p.diff)));
  const pairBars=paired.map(p=>{
    const height=Math.max(2,46*Math.abs(p.diff)/max);
    const text='Набор '+p.seed+' · '+signed(p.diff)+' к FIFO';
    return `<button title="${text}" aria-label="${text}" data-seed="${p.seed}" data-pass="${p.pass}">
      <i class="${p.diff>0?'worse':p.diff===0?'same':''}" style="top:${p.diff<=0?50-height:50}%;height:${height}%"></i></button>`;
  }).join('');
  const ci=x.bootstrap_low_pct==null?'Для интервала нужно хотя бы пять наборов.':
    'Парный интервал 95% от '+signed(x.bootstrap_low_pct)+' до '+signed(x.bootstrap_high_pct)+'.';
  const same=x.same_order_blocks===x.blocks;
  $('detail').innerHTML=`<div class="row"><h2>${label(x.method)}</h2><span>Выбранный метод</span></div>
    <p class="rule">${rules[x.method]}</p>
    <div class="diff ${tone(x.delta_pct)}">${x.method==='FIFO'?time(x.mean_ms):signed(x.delta_pct)}</div>
    <small class="name">${x.method==='FIFO'?'Базовое время до готовности':'Время до готовности относительно FIFO'}</small>
    <div class="bounds">${x.method==='FIFO'?'Для каждой партии результаты остальных методов сопоставлены с теми же файлами в FIFO.':same?'Во всех выбранных блоках порядок совпал с FIFO. Разница во времени отражает разброс измерений.':ci+' Меньше на '+x.seeds_faster+' из '+x.seeds+' наборов.'}</div>
    <h3>Разница по наборам</h3><div class="pairs">${pairBars}</div>
    <div class="muted pairNote" id="pairNote">Зелёные столбцы — быстрее FIFO. Оранжевые — медленнее. Нажмите, чтобы открыть расписание.</div>
    <div class="detailStats"><div><small>До готовности</small><b>${time(x.mean_ms)}</b></div><div><small>Ожидание крупных</small><b>${time(x.large_mean_wait_ms)}</b></div>
    <div><small>Крупные дольше 6 с</small><b>${n(x.large_late_pct,1)}%</b></div><div><small>С обгоном</small><b>${n(x.reorder_pct,1)}%</b></div></div>`;
  $('detail').querySelectorAll('[data-seed]').forEach(button=>{
    button.onpointerenter=button.onfocus=()=>cell('pairNote',button.title);
    button.onclick=()=>selectBlock(getBlock(+button.dataset.seed,+button.dataset.pass),true);
  });
}
function table(){
  $('reportTable').innerHTML=`<thead><tr><th>Метод</th><th>Готовность</th><th>К FIFO</th><th>Очередь</th><th>P95</th><th>Крупные</th><th>P99 крупных</th><th>&gt; 6 с</th><th>Крупные &gt; 6 с</th><th>Партия</th></tr></thead>
  <tbody>${sorted().map(x=>`<tr class="${x.method===state.method?'chosen':''}"><td><button data-method="${x.method}">${label(x.method)}</button></td>
    <td>${sec(x.mean_ms)}</td><td class="${tone(x.delta_pct)}">${x.method==='FIFO'?'База':signed(x.delta_pct)}</td>
    <td>${sec(x.mean_wait_ms)}</td><td>${sec(x.p95_wait_ms)}</td><td>${sec(x.large_mean_wait_ms)}</td>
    <td>${sec(x.p99_large_wait_ms)}</td><td>${n(x.late_pct,1)}%</td><td>${n(x.large_late_pct,1)}%</td><td>${sec(x.duration_ms)}</td></tr>`).join('')}</tbody>`;
}
function stability(){
  const blocks=modeBlocks();
  cell('stableCount',`В пределах порога — ${blocks.filter(b=>b.stable).length} из ${blocks.length}`);
  $('stability').innerHTML=distinct(blocks.map(b=>b.seed)).sort().map(seed=>{
    const buttons=[1,2].map(pass=>{
      const b=getBlock(seed,pass);
      if(!b)return '<button disabled>—</button>';
      return `<button data-seed="${seed}" data-pass="${pass}" class="${b.stable?'':'unstable'}" aria-pressed="${state.seed===seed&&state.pass===pass}"
      title="${seed}, ${passName(pass)} · ${n(b.service_min_ms)}–${n(b.service_max_ms)} мс">${n(b.service_ratio,2)} ×</button>`;
    });
    return `<div class="block"><small>${seed}</small>${buttons.join('')}</div>`;
  }).join('');
  $('stability').querySelectorAll('[data-seed]').forEach(button=>{
    button.onclick=()=>selectBlock(getBlock(+button.dataset.seed,+button.dataset.pass),true);
  });
}
const pair=()=>[getTrace(state.reference),getTrace(state.method)];
function compareMethods(){
  const {method,reference,scope,mode}=state;
  const [,,,,diff,lo,hi,same,count]=comparisons.find(a=>a[0]===scope&&a[1]===mode&&a[2]===method&&a[3]===reference);
  const a=item(method),b=item(reference);
  const interval=lo==null?'':` Парный интервал 95% от ${signed(lo)} до ${signed(hi)}.`;
  const limits=same===count?'При одинаковом порядке разницу во времени нельзя приписать правилу выдачи.':
    lo!=null&&lo<=0&&hi>=0?'Интервал включает ноль.':'';
  cell('pairInfo',`По выбранным замерам у ${label(method)} среднее время до готовности ${time(a.mean_ms)}, у ${label(reference)} — ${time(b.mean_ms)}. Изменение ${signed(diff)}.${interval} Ожидание крупных изменилось на ${signed(pct(a.large_mean_wait_ms,b.large_mean_wait_ms))}. Порядок выдачи совпал в ${same} из ${count} блоков. ${limits}`);
}
function observations(){
  const {seed,photo:id,pass,mode}=state;
  const [width,format,prediction_ms,height,lower_ms,upper_ms]=photos[seed][id-1];
  return methods.map(method=>{
    const t=getTrace(method);
    const [,worker,ready_ms,start_ms,end_ms]=t.rows.find(r=>r[0]===id);
    const service_ms=end_ms-start_ms;
    return {seed,mode,pass,id,format,width,height,slot:t.slot,method,worker,
      prediction_ms,lower_ms,upper_ms,service_ms,ratio:service_ms/prediction_ms,
      in_interval:service_ms>=lower_ms&&service_ms<=upper_ms,wait_ms:start_ms-ready_ms,latency_ms:end_ms-ready_ms};
  }).sort((a,b)=>a.slot-b.slot);
}
function predictionChart(){
  const results=observations(),t=results[0];
  const values=results.map(x=>x.service_ms);
  const max=Math.max(...values),min=Math.min(...values),scale=Math.max(t.prediction_ms,max)*1.01;
  cell('fileStats',`Набор ${state.seed} · ${passName(t.pass).toLowerCase()} · ${t.width} × ${t.height} ${t.format.toUpperCase()}. Прогноз ${n(t.prediction_ms,1)} мс, интервал ${n(t.lower_ms,1)}–${n(t.upper_ms,1)} мс. Факт от ${n(min)} до ${n(max)} мс.`);
  cell('forecastRatio',`Среднее по 11 запускам этого файла — ${n(avg(values),1)} мс, отношение к прогнозу ${n(avg(values)/t.prediction_ms,2)} ×. В интервал попало ${results.filter(x=>x.in_interval).length} из 11 замеров.`);
  const b=getBlock(t.seed,t.pass);
  cell('agreement',b.comparable?`Для всех 50 файлов этого набора прогноз верно указал, какой из двух снимков обработается быстрее, в ${n(b.agreement_pct,1)}% пар. Сравнили ${n(b.comparable)} пар внутри 11 запусков, исключая равенства.`:'Нет пар без равенств.');
  const other=getBlock(t.seed,3-t.pass);
  const canCompare=other&&included(other);
  $('otherPass').hidden=$('passComparison').hidden=!canCompare;
  if(canCompare){
    const durations=[1,2].map(pass=>{
      const [, , ,start,end]=getTrace(state.method,t.seed,pass).rows.find(row=>row[0]===t.id);
      return n(end-start)+' мс';
    });
    cell('passComparison',`Тот же снимок и метод ${label(state.method)}. Первый проход — ${durations[0]}, обратный — ${durations[1]}.`);
    cell('otherPass',passName(other.pass));
    $('otherPass').onclick=()=>selectBlock(other,false);
  }
  $('trials').innerHTML=results.map(x=>`<button type="button" class="trialRow" data-trial="${x.method}" aria-pressed="${x.method===state.method}" title="${label(x.method)} · факт к прогнозу ${n(x.ratio,2)} ×">
    <small>${x.slot}</small><span>${label(x.method)}</span>
    <span class="trialTrack"><i class="${x.in_interval?'':'outside'}" style="width:${100*x.service_ms/scale}%"></i><em style="left:${100*x.prediction_ms/scale}%"></em></span>
    <strong>${n(x.service_ms)} мс</strong></button>`).join('');
  $('trials').querySelectorAll('button').forEach(button=>button.onclick=()=>{
    selectMethod(button.dataset.trial);
    $('trials').querySelector('[aria-pressed=true]').focus({preventScroll:true});
  });
}
function inspectFile(){
  const p=state.photo,[width,format,forecast,height]=photos[state.seed][p-1];
  $('photo').value=p;$('forecastFile').value=p;
  cell('photoInfo',`${width} × ${height} · ${format.toUpperCase()} · прогноз ${n(forecast,1)} мс`);
  predictionChart();
  $('inspect').innerHTML=pair().map(t=>{
    const idx=t.rows.findIndex(row=>row[0]===p);
    const [,worker,arrival,start,end,position,reason]=t.rows[idx];
    return `<div><b>${label(t.method)} · старт № ${idx+1}, исполнитель ${worker}</b>
      <p>Допуск ${time(arrival)} · ожидание ${time(start-arrival)} · обработка ${n(end-start)} мс</p>
      <p>До готовности ${time(end-arrival)} · ${reasons[reason]} · обойдено ${position}</p></div>`;
  }).join('');
  $('gantt').querySelectorAll('button').forEach(button=>button.classList.toggle('chosen',+button.dataset.file===p));
}
function schedule(){
  const blocks=details.filter(included);
  if(!blocks.some(b=>b.seed===state.seed))state.seed=blocks[0].seed;
  if(!blocks.some(b=>b.seed===state.seed&&b.pass===state.pass))state.pass=blocks.find(b=>b.seed===state.seed).pass;
  fill('seed',distinct(blocks.map(b=>b.seed)).sort().map(seed=>[seed,'Набор '+seed]));
  fill('pass',blocks.filter(b=>b.seed===state.seed).map(b=>[b.pass,passName(b.pass)]));
  $('seed').value=state.seed;$('pass').value=state.pass;
  $('algorithm').value=state.method;
  $('reference').value=state.reference;
  for(const opt of $('reference').options)opt.disabled=opt.value===state.method;
  compareMethods();
  const traces=pair(),last=Math.max(...traces.map(t=>t.duration));
  const b=getBlock(state.seed,state.pass);
  cell('scheduleNote',`Набор ${state.seed} · ${flags(b)}. Цвет показывает размер снимка, ширина — длительность обработки. Выберите один из сегментов.`);
  $('gantt').innerHTML=traces.map(t=>{
    const lanes=[1,2].map(w=>`<div class="lane">${t.rows.filter(row=>row[1]===w).map(([id,,ready,start,end])=>{
      const info=`${label(t.method)}, № ${id}, ожидание ${n(start-ready)} мс, обработка ${n(end-start)} мс`;
      const [width,,,height]=photos[state.seed][id-1];
      return `<button class="${width*height>=4000000?'big':''}" data-file="${id}" title="${info}" aria-label="${info}" style="left:${start*100/last}%;width:${(end-start)*100/last}%"></button>`;
    }).join('')}</div>`);
    return `<div class="lanes"><b>${label(t.method)}<br><small>Партия ${time(t.duration)}</small></b><div>${lanes.join('')}</div></div>`;
  }).join('')+`<div class="axis"><span>0 с</span><span>${time(last/2)}</span><span>${time(last)}</span></div>`;
  $('gantt').querySelectorAll('[data-file]').forEach(el=>{
    el.onclick=()=>{state.photo=+el.dataset.file;$('photo').value=state.photo;inspectFile()};
  });
  inspectFile();
}
function draw(){
  const choices=summary.filter(x=>x.mode===state.mode).map(x=>x.scope);
  for(const option of $('scope').options)option.hidden=option.disabled=!choices.includes(option.value);
  if(!choices.includes(state.scope))state.scope='all';
  $('scope').value=state.scope;
  document.querySelectorAll('[data-mode]').forEach(el=>el.setAttribute('aria-pressed',el.dataset.mode===state.mode?'true':'false'));
  overview();ranking();methodDetail();table();schedule();stability();
}
fill('metric',Object.entries(metrics).map(([k,a])=>[k,a[0]]));
$('metric').value=state.metric;
fill('algorithm',methods.map(m=>[m,label(m)]));
fill('reference',methods.map(m=>[m,label(m)]));
for(const id of ['photo','forecastFile']){
  fill(id,Array.from({length:50},(_,i)=>[i+1,'№ '+(i+1)]));
  $(id).onchange=e=>{state.photo=+e.target.value;inspectFile()};
}
$('calibrationStats').innerHTML=calibration.map(s=>`<div><span>${s.input.startsWith('files-')?'Выбор с диска':'Генератор'}${calibration.length>2?' · опыт '+s.run:''}</span><b>${n(s.old,1)} → ${n(s.adjusted,1)} мс</b></div>`).join('');
if(calibration.length>2)cell('calibrationCaption','Две партии по 46 снимков проверены дважды на тех же байтах, во время основной серии и после неё. Эти опыты не входят в сравнение 11 методов.');
cell('subtitle',`${v.complete?'':'Предварительные данные · '}${v.sets} наборов · ${n(v.originalFiles)} исходных снимков · ${n(v.runs)} реальных прогонов в libvips`);
cell('verified',`Совпали SHA-256 всех ${n(v.outputsCompared)} версий`);
$('home').hidden=!/^https?:$/.test(location.protocol);
document.querySelectorAll('[data-mode]').forEach(el=>el.onclick=()=>{state.mode=el.dataset.mode;draw()});
$('scope').onchange=e=>{state.scope=e.target.value;draw()};
$('metric').onchange=e=>{state.metric=e.target.value;draw()};
$('seed').onchange=e=>{state.seed=+e.target.value;schedule();stability()};
$('pass').onchange=e=>{state.pass=+e.target.value;schedule();stability()};
$('algorithm').onchange=e=>selectMethod(e.target.value);
$('reference').onchange=e=>{state.reference=e.target.value;schedule()};
$('downloadPredictions').onclick=()=>csv(`PhotoQueue-${state.seed}-${state.mode}-${state.pass}-file-${state.photo}.csv`,observations());
document.addEventListener('click',e=>{
  const button=e.target.closest('button[data-method]');
  if(!button)return;
  const parent=button.closest('#chart')?'chart':'reportTable';
  selectMethod(button.dataset.method);
  $(parent).querySelector('button[data-method="'+state.method+'"]').focus({preventScroll:true});
});
$('export').onclick=()=>csv('PhotoQueue-'+state.mode+'-'+state.scope+'.csv',sorted());
$('downloadTrace').onclick=()=>csv(`PhotoQueue-${state.seed}-${state.mode}-${state.pass}-${state.method}-vs-${state.reference}.csv`,pair().flatMap(t=>
  t.rows.map(([id,worker,ready,start,end,position,reason],index)=>({mode:t.mode,pass:t.pass,seed:t.seed,method:t.method,
    slot:t.slot,order:index+1,id,worker,ready_ms:ready,start_ms:start,end_ms:end,wait_ms:start-ready,service_ms:end-start,
    latency_ms:end-ready,forecast_ms:photos[t.seed][id-1][2],position,reason}))));
$('print').onclick=()=>window.print();
$('method').innerHTML=`<p>${sampleInfo} Из шести товарных примеров браузер создал JPEG, PNG и WebP. Отдельный крупный класс задан порогом 4 Мп. Наборы отличаются размерами, форматами и параметрами кодирования. Они не воспроизводят всё разнообразие коммерческой съёмки.</p>
<p>Применён профиль «Каталог магазина». Для каждого исходника создавались WebP до 300 и 1 200 пикселей и JPEG до 2 400 пикселей, качество 85, без увеличения. Кодирование выполнялось заново при каждом назначении. Размеры и SHA-256 выходных версий сравнивались с первой обработкой. Проверено ${n(v.independentScheduleChecks)} назначений по журналам.</p>
<p>Время загрузки, прогрев обработчиков и генерация исключены. Заданы две одинаковые для всех методов последовательности допуска. В первом режиме все снимки готовы сразу. Во втором каждые 600 мс становятся доступны пять новых. Это управляемый график, не измерение скорости интернета.</p>
<p>Порядок методов менялся по наборам. Во втором проходе предусмотрены те же файлы, начальные прогнозы и профиль в обратном порядке. Поправка по истории и отдельная калибровка отключены. Параметры каждого задания фиксировались до выбора планировщиком.</p>
<p>Средние рассчитаны по выбранным прогонам, каждый содержит по 50 снимков. P95 берётся по всем ожиданиям, P99 крупных — по всем ожиданиям крупных в выбранной группе прогонов. Применяется ближайший ранг. Разница — отношение средних минус единица, в процентах. Отрицательные значения означают меньшую длительность.</p>
<p>В интервалах повторно отбирались целые наборы со всеми их парными прогонами, ${n(v.bootstrapDraws)} повторений. Показаны процентили 2,5 и 97,5. На 11 наборах это ориентир разброса без поправки на множественные сравнения. Победитель по точечной оценке может поменяться при другой нагрузке.</p>
<p>Блок объединяет 11 прогонов на одном наборе в одном режиме и проходе. Проверка «Стабильная скорость» оставляет блоки, в которых отношение максимальной средней длительности обработки к минимальной не выше 1,25. Порог выбран после обнаружения перепадов. Это дополнительная проверка наряду с полной серией.</p>
<p>При подаче группами два исполнителя располагают 2 × 600 / 5 = 240 мс на снимок до поступления следующей группы. Дополнительные фильтры показывают стабильные блоки, где у всех методов среднее время работы с файлом выше этой границы или у всех не выше неё. Пограничные блоки остаются в общей выборке. Этот разрез выбран по результатам наблюдений.</p>`;
cell('foot',`PhotoQueue Studio · ${v.environment.processor} · ${v.environment.ramGiB} ГиБ · Windows ${v.environment.windows} · libvips 8.18.8`);
draw();
})();
