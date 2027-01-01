import {labels,names,sizes,validId,requireThat,sha,verifyBatch,checkActual,paired,firstDifference} from './queue.js?v=b2781b1c0bea';

const $=id=>document.getElementById(id);
const query=new URLSearchParams(location.search);
const num=(n,d=0)=>n.toLocaleString('ru-RU',{maximumFractionDigits:d});
const ms=n=>n==null?'—':num(n,2)+' мс';
const mode=step=>step?'по 5 каждые 600 мс':'все сразу';
const sleep=t=>new Promise(resolve=>setTimeout(resolve,t));
const orderText=methods=>methods.map(m=>labels[m]).join(' → ');
const selection=name=>document.querySelector('input[name="'+name+'"]:checked').value;
const probes=[...document.querySelectorAll('input[name="vs"]')];
const batchPath=id=>'/api/batches/'+id;
const experimentPath=id=>'/api/experiments/'+id;
const batchUrl=id=>'/#/batch/'+id;
const labUrl=id=>'/#/lab/'+id;
const endStates=['done','errors','cancelled','failed'];
let manifest,busy=false,cancelRequested=false,active=null,model=null;

function element(tag,text,cls=''){
  const el=document.createElement(tag);
  el.textContent=text;
  if(cls)el.className=cls;
  return el;
}
function link(target,text,url){
  const a=element('a',text);
  a.href=url;
  if(url.startsWith('/#/')){a.target='_blank';a.rel='noopener'}
  $(target).append(a);
}
function fail(message){
  $('error').textContent=message;
  $('error').hidden=!message;
}
function progress(text,completed,total){
  $('phase').textContent=text;
  $('bar').max=Math.max(1,total);
  $('bar').value=completed;
}
async function request(path,method='GET',body){
  const binary=body instanceof ArrayBuffer;
  const headers={'X-PhotoQueue':'studio'};
  if(body!==undefined)headers['Content-Type']=binary?'application/octet-stream':'application/json';
  const response=await fetch(path,{method,headers,cache:'no-store',signal:AbortSignal.timeout(60000),
    body:binary?body:JSON.stringify(body)});
  if(!response.ok){
    const reason=await response.json().catch(()=>({}));
    throw Error(reason.error||'Ошибка сервера '+response.status+'. Откройте страницу через PhotoQueue Studio.');
  }
  return response.status===204?null:response.json();
}

function options(){
  const n=Number(selection('n')),step=Number(selection('step'));
  const methods=[...probes.filter(x=>x.checked).map(x=>x.value),'Range'];
  if($('form').elements.namedItem('reverse').checked)methods.reverse();
  return {n,step,methods};
}
function refresh(){
  const {n,step,methods}=options();
  const check=manifest.checks[n];
  $('selection').textContent='№ 1–'+n+' · '+num(check.bytes/1048576,2)+' МиБ · крупных от 4 Мп — '+check.large;
  $('sequence').textContent=methods.length>1?orderText(methods):'Выберите хотя бы одного соперника.';
  $('work').textContent=methods.length>1?'Подготовка — '+n+' фото. Сравнение — '+n*methods.length+' заданий, '+n*methods.length*3+' версий.':'Для сравнения нужны два метода.';
  $('submit').disabled=methods.length<2;
  $('submit').textContent=active?'Новое сравнение · '+n+' фото':'Сравнить на '+n+' фото';
  $('form').dataset.step=step;
}
function cancelled(){
  if(cancelRequested)throw Error('Подготовка остановлена. Новый замер не запущен.');
}
async function inputFiles(n){
  const files=[];
  for(const item of manifest.assets.slice(0,n)){
    cancelled();
    requireThat(/^\d{4}\.(jpg|webp|png)$/.test(item.file),'Ошибка имени контрольного файла.');
    const res=await fetch('photos/'+item.file,{signal:AbortSignal.timeout(30000)});
    requireThat(res.ok,'Отсутствует контрольный файл '+item.file+'.');
    const data=await res.arrayBuffer();
    requireThat(data.byteLength===item.bytes&&await sha(data)===item.sha256,'Ошибка SHA-256 исходника '+item.file+'.');
    files.push({item,data});
    progress('Проверка оригиналов · '+files.length+' из '+n,files.length,n);
  }
  requireThat(files.length===n&&await sha(files.map(x=>x.item.sha256).join('\n'))===manifest.checks[n].sources,
    'Неверный состав контрольного набора.');
  return files;
}
async function prepare(n){
  const all=await request('/api/batches');
  requireThat(!all.some(x=>!endStates.includes(x.state)),'Завершите или отмените активные партии в истории студии.');
  const reports=await request('/api/experiments');
  requireThat(!reports.some(x=>x.state==='running'),'Дождитесь окончания предыдущего эксперимента.');
  const files=n===50?null:await inputFiles(n);
  cancelled();
  progress('Подготовка исходной партии…',0,n);
  const batch=files?await request('/api/batches','POST',{
    title:'Сравнение · 361001 · первые '+n,seed:manifest.seed,pattern:'mixed',
    settings:{...manifest.profile,adaptive:false},
    files:files.map(({item:{name,bytes}})=>({name,bytes}))
  }):await request('/api/showcase','POST');
  const id=batch.info.id;
  requireThat(validId(id),'Сервис вернул неверный номер партии.');
  const base=batchPath(id);
  link('links','Исходная партия ↗',batchUrl(id));
  let finished=false;
  try{
    if(files)for(const [i,{item,data}] of files.entries()){
      cancelled();
      const p=await request(base+'/files/'+(i+1)+'?offset=0&size='+item.bytes+'&sha256='+item.sha256,'PUT',data);
      requireThat(p.id===i+1&&p.received===item.bytes&&p.sha256===item.sha256&&p.state!=='failed',
        p.error||'Неверное подтверждение снимка № '+(i+1)+'.');
      progress('Передача локальных копий · '+(i+1)+' из '+n,i+1,n);
    }
    for(;;){
      cancelled();
      const view=await request(base+'?size=50');
      const b=view.summary;
      finished=endStates.includes(b.state);
      requireThat(!b.failed&&!b.info.cancelled,'Подготовка партии прервана. Проверьте журнал снимков.');
      progress((b.info.paused?'Пауза в студии':'Подготовка версий')+' · '+b.done+' из '+n,b.done,n);
      if(finished){
        const input=await verifyBatch(view,manifest,n);
        return {id,input};
      }
      await sleep(500);
    }
  }catch(e){
    // Cancel only the batch created here. Keep completed files and history.
    if(!finished)await request(base+'/control/cancel','POST').catch(()=>{});
    throw e;
  }
}

function verifyPlan(r){
  const p=r.plan,methods=p.policies,n=p.scenario.count;
  requireThat(validId(r.id)&&validId(p.batchId)&&p.measure&&p.timingMode==='fixed'&&sizes.includes(n)&&
    p.scenario.workers===2&&p.threads===1&&p.versions===3&&p.releaseGroup===5&&[0,600].includes(p.releaseEveryMs)&&
    methods.includes('Range')&&methods.length>=2&&methods.every(m=>names.includes(m))&&new Set(methods).size===methods.length&&
    r.total===n*methods.length,'Выбранный опыт не относится к этому сравнению.');
  return {n,methods,step:p.releaseEveryMs};
}
async function follow(report,prepared){
  const {n,methods,step}=verifyPlan(report);
  const id=report.id,base=experimentPath(id);
  if(!prepared)link('links','Исходная партия ↗',batchUrl(report.plan.batchId));
  link('links','Эксперимент в студии ↗',labUrl(id));
  $('stop').hidden=true;
  while(report.state==='running'){
    const current=methods[Math.floor(report.completed/n)];
    const stage=report.completed===0?'Прогрев и первый метод':current?labels[current]:'Проверка результатов';
    progress(stage+' · '+report.completed+' из '+report.total,report.completed,report.total);
    await sleep(600);
    report=await request(base);
  }
  requireThat(report.state==='done'&&report.completed===report.total,report.error||'Сравнение прервано.');
  progress('Проверка журналов назначений…',report.completed,report.total);
  requireThat(!prepared||prepared.id===report.plan.batchId,'Номер исходной партии изменился.');
  const input=prepared?.input??await verifyBatch(await request(batchPath(report.plan.batchId)+'?size=50'),manifest,n);
  const traces={},vectors={};
  for(const m of methods){
    const data=await request(base+'/trace?iteration=0&method='+encodeURIComponent(m));
    traces[m]=data.trace;
    vectors[m]=checkActual(input,m,step,data.trace,report.results.find(x=>x.method===m));
  }
  active={id,n,methods,step,report,traces,vectors,input};
  showActual(!!prepared);
  calculate();
  $('help').hidden=true;$('result').hidden=false;
  $('actual').scrollIntoView({block:'start'});
}
async function launch(saved){
  if(busy)return;
  const selected=options();
  if(!saved&&selected.methods.length<2)return;
  busy=true;active=null;model=null;cancelRequested=false;
  $('choices').disabled=true;$('progress').hidden=false;$('stop').hidden=!!saved;
  $('stop').disabled=false;$('links').replaceChildren();$('result').hidden=true;
  $('help').hidden=true;
  progress(saved?'Открываем сохранённый опыт…':'Проверяем готовность сервиса…',0,1);
  fail('');
  try{
    if(saved){
      requireThat(validId(saved),'Неверный номер опыта.');
      const report=await request(experimentPath(saved));
      const config=verifyPlan(report);
      apply(config);
      await follow(report,null);
    }else{
      history.replaceState(null,'',location.pathname);
      const {n,methods,step}=selected;
      const prepared=await prepare(n);
      cancelled();
      $('stop').hidden=true;
      const report=await request('/api/experiments','POST',{
        batchId:prepared.id,scenario:{},policies:methods,measure:true,releaseGroup:5,releaseEveryMs:step
      });
      verifyPlan(report);
      history.replaceState(null,'','?run='+report.id);
      await follow(report,prepared);
    }
  }catch(e){
    fail(e.message+' В истории студии можно проверить состояние партии и опыта.');
    $('help').hidden=false;
  }finally{
    busy=false;$('progress').hidden=true;$('choices').disabled=false;refresh();
  }
}

function table(target,rows,comparison){
  const table=element('table',''),head=table.createTHead().insertRow();
  for(const text of ['Метод','До готовности, среднее','Range к методу','Вся партия','Ожидание крупных',comparison?'Совпал порядок':'Первое отличие от Range']){
    head.append(element('th',text));
  }
  const body=table.createTBody(),ref=rows.find(x=>x.method==='Range');
  for(const x of rows){
    const tr=body.insertRow(),m=x.method,range=m==='Range';
    if(range)tr.className='range';
    const delta=x.mean>0?100*(ref.mean/x.mean-1):null;
    const percent=range||delta===null?'—':delta===0?'0%':Math.abs(delta)<.005?'≈0%':(delta>0?'+':'')+num(delta,2)+'%';
    const first=comparison?0:firstDifference(active.traces.Range,active.traces[m]);
    const order=range?'—':comparison?x.equal+' из '+comparison:first?'№ '+first:'Совпадает';
    for(const text of [labels[m],ms(x.mean),percent,ms(x.duration),ms(x.largeWait),order])tr.insertCell().textContent=text;
    if(!range&&delta!==null)tr.cells[2].className=delta<0?'good':delta>0?'bad':'';
  }
  $(target).replaceChildren(table);
}
function showActual(fresh){
  const {report:r,n,id,methods,step}=active;
  $('origin').textContent=(fresh?'Новый запуск':'Сохранённый опыт')+' · '+new Date(r.created).toLocaleString('ru-RU');
  $('actualInfo').textContent='Снимки № 1–'+n+' · '+mode(step)+' · '+orderText(methods)+'. Сверены исходники, прогнозы и '+num(n*methods.length*3)+' выходных версий.';
  $('comparison').href=experimentPath(id)+'/comparison.csv';
  table('measuredTable',r.results,0);
  $('traceLinks').replaceChildren(element('strong','Журналы CSV'));
  link('traceLinks','Партия',batchPath(r.plan.batchId)+'/photos.csv');
  for(const m of methods)link('traceLinks',labels[m],experimentPath(id)+'/trace.csv?iteration=0&method='+encodeURIComponent(m));
  $('modelStep').value=String(step);
  $('source').replaceChildren(...methods.map(m=>new Option(labels[m],m)));
  $('against').replaceChildren(...methods.filter(m=>m!=='Range').map(m=>new Option(labels[m],m)));
}
function calculate(){
  const step=Number($('modelStep').value);
  model=paired(active.input,active.vectors,active.methods,step);
  const count=model.runs.length;
  $('modelInfo').textContent='Каждый метод получил по очереди длительности всех снимков из каждого фактического запуска. Внутри повтора они одинаковы для всех методов. В таблице — средние по '+count+' повторам.';
  $('modeHint').textContent=step===active.step?'Допуск как в фактическом запуске':'Изменён только расчётный допуск';
  table('modelTable',model.summary,count);
  const ties=model.summary.filter(x=>x.method!=='Range'&&x.equal===count).map(x=>labels[x.method]);
  $('orderNote').textContent=ties.length?'С Range во всех повторах совпал порядок у '+ties.join(', ')+'. Для этих методов расчётный эффект порядка равен нулю.':'Для каждого соперника порядок хотя бы в одном повторе отличался от Range. Знак и размер изменения зависят от набора.';
  inspect();
}
function inspect(){
  const source=$('source').value,other=$('against').value;
  const rows=model.runs.find(x=>x.source===source).rows;
  const first=firstDifference(rows.Range.trace,rows[other].trace);
  const diagram=$('diagram');diagram.replaceChildren();
  for(const m of ['Range',other]){
    const line=element('div',''),strip=element('div','');
    for(const x of rows[m].trace){
      const cell=element('span',x.id,x.order===first?'first':'');
      cell.title='Назначение № '+x.order+' · процесс '+x.worker+' · старт '+ms(x.start)+' · готовность '+ms(x.end);
      strip.append(cell);
    }
    line.append(element('b',labels[m]),strip);diagram.append(line);
  }
  $('difference').textContent=(first?'Первое различие на назначении № '+first+'. ':'Порядок совпал. ')+
    'До готовности в среднем у Range '+ms(rows.Range.mean)+', у '+labels[other]+' '+ms(rows[other].mean)+'.';
}

function download(){
  const lines=['source,experiment,batch,count,release_group,release_every_ms,durations_from,method,step,id,worker,ready_ms,start_ms,end_ms,service_ms,wait_ms,latency_ms,prediction_ms,lower_ms,upper_ms,rank,queue,position,reason,large'];
  for(const run of model.runs)for(const method of active.methods)for(const x of run.rows[method].trace){
    lines.push(['paired_replay',active.id,active.report.plan.batchId,active.n,5,model.step,run.source,method,x.order,x.id,x.worker,
      x.arrival,x.start,x.end,x.end-x.start,x.start-x.arrival,x.end-x.arrival,x.prediction,x.lower,x.upper,x.rank,
      x.queue,x.position,x.reason,x.large].join(','));
  }
  const file=URL.createObjectURL(new Blob(['\uFEFF'+lines.join('\r\n')+'\r\n'],{type:'text/csv;charset=utf-8'}));
  const a=element('a','');a.href=file;a.download='paired-replay-361001-'+active.n+'-'+model.step+'-'+active.id+'.csv';
  a.click();setTimeout(()=>URL.revokeObjectURL(file),2000);
}

function apply({n,step,methods}){
  const form=$('form');
  form.elements.namedItem('n').value=String(n);
  form.elements.namedItem('step').value=String(step);
  probes.forEach(x=>x.checked=methods.includes(x.value));
  form.elements.namedItem('reverse').checked=methods[0]==='Range';
  refresh();
}
async function init(){
  requireThat(['127.0.0.1','localhost'].includes(location.hostname)&&window.isSecureContext,
    'Откройте страницу на локальном адресе PhotoQueue Studio.');
  const system=await request('/api/system');
  requireThat(system.product==='PhotoQueue'&&system.build==='1.2.0'&&system.sampleSet===361001&&
    names.every(k=>system.policies.includes(k)),'Требуется полная локальная сборка 1.2.0 с набором 361001.');
  $('short').hidden=$('defense').hidden=!system.defense;
  manifest=await request('inputs.json');
  requireThat(manifest.seed===361001&&manifest.assets.length===20&&manifest.assets.every(x=>x.bytes<=system.chunk),
    'Проверьте описание исходников 361001.');
  const n=Number(query.get('n')),step=query.get('mode')==='paced'?600:0;
  const method=({fifo:names[0],boost5000:names[1],boost2400:names[2]})[query.get('vs')];
  const methods=names.includes(method)?[method,'Range']:names.slice();
  if(query.get('order')==='reverse')methods.reverse();
  apply({n:sizes.includes(n)?n:10,step,methods});
  for(const item of manifest.assets.slice(0,6)){
    const img=new Image();img.src='photos/'+item.file;img.alt='';$('preview').append(img);
  }
  $('form').addEventListener('change',refresh);
  $('form').addEventListener('submit',e=>{e.preventDefault();void launch(null)});
  $('stop').onclick=()=>{cancelRequested=true;$('stop').disabled=true;progress('Останавливаем подготовку…',0,1)};
  $('modelStep').onchange=calculate;
  $('source').onchange=$('against').onchange=inspect;
  $('export').onclick=download;
  window.addEventListener('beforeunload',event=>{
    if(busy&&!$('stop').hidden){event.preventDefault();event.returnValue=true}
  });
  $('choices').disabled=false;
  if(query.has('run')){
    const saved=query.get('run');
    requireThat(validId(saved),'Неверный номер сохранённого опыта.');
    await launch(saved);
  }
}
init().catch(e=>fail(e.message));
