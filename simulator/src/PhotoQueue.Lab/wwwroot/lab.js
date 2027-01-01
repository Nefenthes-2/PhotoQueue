'use strict';
const $ = id => document.getElementById(id);
const all = selector => [...document.querySelectorAll(selector)];
const baseName = name => name.replace(/\+T$/, '');
const fmt = (x, places = 1) => x == null ? '—' : x.toLocaleString('ru-RU', {
  minimumFractionDigits: places, maximumFractionDigits: places
});
const integer = x => fmt(x, 0);
const percent = (part, total, digits=1) => total && part!=null ? fmt(100 * part / total,digits) + '%' : '—';
const mean = values => values.length ? values.reduce((a,b) => a+b, 0) / values.length : null;
const sign = x => (x>0?'+':'')+fmt(x,x && Math.abs(x)<.05?Math.min(6,1-Math.floor(Math.log10(Math.abs(x)))):1);
const resultColor = x => x > 0 ? 'good' : x < 0 ? 'bad' : '';
const state = { data: null, tab: 'compare', mode: 'normal', selected: 'MinGain', baseline: 'SPJF',
  step: 0, inspected: null, summaries: [], ticket: 0, pending: null };
const descriptions = {
  FIFO:'Первым запускается самое раннее задание. При одновременном поступлении решает номер.',
  SPJF:'Запускается задание с наименьшим прогнозом длительности. При равных прогнозах сохраняется порядок поступления.',
  SameTime:'До T действует SPJF. Если порог достигнут, кратчайший прогноз выбирается среди работ с самым ранним временем поступления.',
  Cutoff:'Действует SameTime. Когда ожидание самой ранней группы достигает 2T, её остаток назначается по FIFO. Это ограничение на перестановки, время старта может превысить 2T.',
  Cutoff50:'До T действует SPJF. Среди уже защищённых снимков фиксируем группу в пределах 50 мс от самого раннего приёма. Выбираем минимальный прогноз. Если старейший из оставшихся ждал не меньше 2T, запускаем его. Исполнитель не ждёт новых снимков.',
  Cutoff50LPT:'Группа формируется как у Cutoff50. Когда участников осталось не больше, чем исполнителей, выбираем наибольший прогноз даже при достижении 2T. В остальных случаях действует Cutoff50.',
  LastLPT:'В старейшей группе с ожиданием от T выбираем самый короткий прогноз. Когда осталось не больше снимков, чем исполнителей, выбираем самый длинный прогноз (LPT).',
  CutoffLPT:'Для старейшей группы после T действует Cutoff с возвратом к FIFO при 2T. Если в ней осталось не больше снимков, чем исполнителей, первым идёт наибольший прогноз, в том числе после 2T.',
  Cohort:'До T действует SPJF. В момент срабатывания защиты запоминаем всех, кто ждал не менее T. Назначаем их по наименьшему прогнозу. Новые участники присоединятся только к следующей группе.',
  CohortPrefix:'До T действует SPJF. Среди заданий, уже достигших T при формировании группы, выбираем кратчайший допустимый прогноз по правилу Prefix. Состав группы закрыт до назначения всех участников.',
  Interval:'Проверяем самый короткий прогноз. Верхняя граница должна быть строго ниже всех нижних границ впереди. При отказе выбираем голову очереди.',
  IntervalK:'Проверяем один минимальный прогноз. Требуемый разрыв учитывает число предшественников k и распределение калибровочных ошибок.',
  Prefix:'Если глобальный минимум заблокирован, ищем самый короткий из всех допустимых кандидатов. У каждого должна пройти проверка всех предшественников.',
  Adaptive:'Выбираем самого короткого допустимого кандидата. Для каждого k калибруем разрыв по максимуму разностей ошибок. При росте k проверка становится строже.',
  MinGain:'Проверяем каждого предшественника. Чем больше группа, тем меньше требуемая разница в расчёте на одну пару. Нижняя оценка суммарной экономии по прогнозам должна покрывать запас на одну пару.',
  Gain:'Умножаем прогноз кандидата на коэффициент для группы k и сравниваем со средним прогнозом впереди. Обгон более короткого задания при этом возможен.',
  Matched:'Постоянный разрыв подбирается на отдельных потоках к частоте обгонов Adaptive. Проверяем, даёт ли пользу зависимость от k.',
  MatchedGain:'Постоянный разрыв подбирается к частоте обгонов MinGain на отдельных потоках. Задержка при подборе не используется.',
  Checkpoint:'После одного кванта оставшаяся часть переходит в фоновую очередь. Новым заданиям даётся приоритет. Возобновлённое задание завершается без новых пауз.',
  Stages:'После каждого кванта работу можно отложить. Сначала обслуживаются новые задания, затем фоновые по наименьшему прогнозу остатка.',
  Residual:'После каждого этапа оцениваем оставшуюся длительность по калибровочным работам, которые продлились дольше уже выполненной части. Выгода немедленного продолжения растёт с ценой возобновления и загрузкой.',
  Posterior:'Уточняем средний остаток, учитывая и выполненную работу, и исходный прогноз. Наблюдения из калибровки получают больший вес, если при их длительности такой прогноз более вероятен.',
  Index:'Сравниваем, сколько в среднем нужно потратить рабочего времени на одно завершение за один или несколько квантов. Выбираем минимальную оценку с учётом цены паузы. Решение повторяется через один квант.',
  Window:'Задание выбирается как в Posterior. Если к концу следующего этапа хотя бы один сосед по очереди достигнет порога T, выбранный снимок обрабатывается до конца. Это уменьшает число вынужденных остановок, но может продлить чужое ожидание.'
};
const stageNames = ['Checkpoint','Stages','Residual','Posterior','Index','Window'];
const isStage = name => stageNames.includes(baseName(name));
const isArrivalWindow = name => ['Cutoff50','Cutoff50LPT'].includes(baseName(name));
const isTieBreak = name => isArrivalWindow(name) || ['Cutoff','LastLPT','CutoffLPT'].includes(baseName(name));
const isCohort = name => isTieBreak(name) || ['SameTime','Cohort','CohortPrefix'].includes(baseName(name));
const cohortContext = name => !isTieBreak(name) && (isCohort(name) || ['FIFO','SPJF','Interval','Prefix','MinGain'].includes(baseName(name)));
const tieContext = name => isTieBreak(name) || ['FIFO','SPJF','SameTime','Interval','Prefix','MinGain'].includes(baseName(name));
const isProtectedGroup = mode => mode==='cohorts'||mode==='ties';
const controls = ['workers','jobs','batchSize','batchStepMs','repetitions','load','largeShare','sigma','seed','coverage',
  'maxWaitMs','quantumMs','resumeCostMs','calibrationCount','matchStreams','matchFirstSeed'];
const manualConflict = '0 1000 1000\n0 150 150\n0 125 130\n160 190 185\n200 1400 1200\n230 90 110';
const manualPause = '0 1350 1400\n420 90 95\n850 120 135\n1280 110 120\n1710 120 140';
const manualGroup = '0 300 300\n10 1000 1000\n200 150 150\n230 50 50\n280 90 90';
const manualTies = '0 210 210\n0 240 240\n10 400 400\n10 80 80\n10 300 300\n20 5 5';

function foldSettings(compact) {
  $('form').classList.toggle('compact',compact);
  $('foldSettings').setAttribute('aria-expanded',String(!compact));
  $('foldSettings').querySelector('b').textContent=compact?'Изменить':'Свернуть';
}
$('foldSettings').onclick=()=>foldSettings(!$('form').classList.contains('compact'));
$('form').addEventListener('invalid',e=>{
  foldSettings(false);
  const group=e.target.closest('details');
  if(group) group.open=true;
},true);

function showTab(name) {
  state.tab = name;
  for (const btn of all('[data-tab]')) {
    const active = btn.dataset.tab === name;
    btn.setAttribute('aria-pressed',active);
    $(btn.dataset.tab).hidden = !active;
  }
  if (name==='replay' && state.data?.paths[state.selected]) drawReplay();
}

function showGroup(name) {
  if(isProtectedGroup(name) && !state.data?.settings.protect) name='normal';
  state.mode = name;
  for (const b of all('[data-mode]')) b.setAttribute('aria-pressed', b.dataset.mode===name);
  if (!state.data) return;
  const rows = visibleRows();
  if (!rows.some(x => x.method===state.selected) || (name==='stages' && !isStage(state.selected)))
    choose(name==='stages' ? 'Residual' : name==='cohorts' ? 'CohortPrefix' : name==='ties' ? 'Cutoff' : 'MinGain');
  if (!rows.some(x => x.method===state.baseline)) state.baseline = resolveMethod('SPJF');
  $('baseline').replaceChildren(...rows.map(x => new Option(x.method,x.method)));
  $('baseline').value = state.baseline;
  drawResults();
}

function visibleRows() {
  return state.summaries.filter(row => state.mode==='cohorts' ? cohortContext(row.method) :
    state.mode==='ties' ? tieContext(row.method) :
    state.mode==='normal' ? !row.stage && !isCohort(row.method) :
    (row.stage || ['FIFO','SPJF'].includes(baseName(row.method))));
}

function updateForm() {
  const example = $('example').value;
  const manual = ['manual','conflict','pause','group','ties'].includes(example);
  $('manualArea').hidden = !manual;
  $('manual').disabled = !manual;
  for (const selector of ['.stream','.noise']) {
    const hide = selector==='.stream' ? example!=='stream' : example==='counter';
    for (const area of all(selector)) {
      area.hidden = hide;
      for (const field of area.querySelectorAll('input')) field.disabled = hide;
    }
  }
  $('matchStreams').disabled=example!=='stream';
  $('matchFirstSeed').disabled=example!=='stream'||Number($('matchStreams').value)===0;
  $('matchByAcceptance').disabled=$('matchFirstSeed').disabled;
  $('acceptanceBox').hidden=$('matchFirstSeed').disabled;
  const span=Math.max(0,Math.min(+$('batchSize').value,+$('jobs').value)-1)*+$('batchStepMs').value;
  $('flowNote').textContent=(+$('batchSize').value===1?'Для одиночных снимков шаг не влияет на приём. ':
    span?`От первого до последнего снимка первой группы ${integer(span)} мс. `:'Снимки группы поступают одновременно. ')+
    ($('irregularArrivals').checked?'Интервалы между группами случайны. ':'Постоянный период групп. ')+
    ($('adjacentSizes').checked?'Диапазоны 80–400 и 401–1 479 мс.':'Диапазоны 80–220 и 800–1 800 мс.');
  $('ageBox').hidden = !$('protect').checked;
  $('maxWaitMs').disabled = !$('protect').checked;
  $('sigmaLabel').textContent = fmt(+$('sigma').value,2);
  $('preview').textContent=example==='stream'?
    `ρ ${fmt(+$('load').value,2)} · σ ${fmt(+$('sigma').value,2)} · ${$('protect').checked?'+T':'без T'}`:
    $('example').selectedOptions[0].textContent;
  const hints = {
    ties:'Два исполнителя, T = 100 мс. В 210 мс три снимка ждали ровно 2T. Сравните шаги 3 и 4.',
    group:'Порог T = 100 мс. Сравните второй и третий шаги у CohortPrefix и SPJF.',
    conflict:'Сравните Interval и Prefix на первом шаге. Перед №3 стоит задание с близким прогнозом.',
    pause:'Один исполнитель. Сравните SPJF и Residual. Увеличьте цену паузы и повторите расчёт.',
    counter:'Исходные условия примера — два исполнителя, точный прогноз, защита выключена.',
    manual:'Задания получают номера по строкам. Для ручных прогнозов σ меняет только ширину проверок.'
  };
  $('scenarioHint').hidden = !hints[example];
  $('scenarioHint').textContent = hints[example] || '';
}

async function preset(example) {
  $('form').reset();
  const budget=example==='tradeoff';
  const arrivals=example==='arrivals';
  const repeat=example==='study'||budget||arrivals;
  $('waitLimit').value='0';
  $('customWait').value=25;
  if(repeat) {
    example='stream';
    $('jobs').value=1000;
    $('repetitions').value=30;
    $('batchSize').value=budget||arrivals?10:1;
    if(budget||arrivals){
      $('workers').value=2;
      $('load').value=0.97;
      $('sigma').value=0.45;
      $('seed').value=arrivals?211001:161001;
      $('batchStepMs').value=arrivals?1:0;
      $('protect').checked=true;
      $('maxWaitMs').value=3000;
      $('largeShare').value=20;
      $('coverage').value=90;
      $('calibrationCount').value=2000;
    }
  }
  $('example').value=example;
  if (example!=='stream') {
    $('protect').checked=example==='group'||example==='ties';
    if($('protect').checked) $('maxWaitMs').value=100;
    if (example!=='counter') {
      $('workers').value=example==='ties'?2:1;
      $('manual').value=({pause:manualPause,group:manualGroup,ties:manualTies})[example]||manualConflict;
      $('sigma').value=example==='ties'?0:0.15;
    } else $('sigma').value=0;
  }
  const view={mode:example==='pause' ? 'stages' : example==='group'||budget ? 'cohorts' : example==='ties'||arrivals?'ties':'normal',
    selected:arrivals?'Cutoff50':budget?'CohortPrefix':({pause:'Residual',conflict:'Prefix',counter:'Interval',group:'CohortPrefix',ties:'CutoffLPT'})[example] || 'MinGain',
    baseline:['counter','conflict'].includes(example) ? 'FIFO' : 'SPJF',
    tab:example==='stream' ? 'compare' : 'replay'};
  $('stageOptions').open=example==='pause';
  $('flowOptions').open=arrivals;
  $('training').open=false;
  $('basis').value='assigned';
  updateForm();
  if(await run(view) && budget) $('toTradeoff').click();
}

function read() {
  const config=Object.fromEntries(controls.map(id=>[id, Number($(id).value)]));
  config.protect=$('protect').checked;
  config.coverage/=100;
  config.largeShare/=100;
  config.example=$('example').value;
  config.irregularArrivals=config.example==='stream' && $('irregularArrivals').checked;
  config.adjacentSizes=config.example==='stream' && $('adjacentSizes').checked;
  if (config.example!=='stream') {
    config.repetitions=1;
    config.jobs=7;
    config.batchSize=1;
    config.batchStepMs=0;
    config.matchStreams=0;
    config.matchFirstSeed=30001;
    config.load=0.85;
    config.largeShare=0.2;
    if (config.example!=='counter') {
      config.example='manual';
      config.items=$('manual').value.trim().split(/\r?\n/).map((line,i)=>{
        const values=line.trim().split(/[\s;]+/).map(t=>Number(t.replace(',','.')));
        const [arrival,service,forecast]=values;
        if (values.length!==3 || !values.every(Number.isFinite) || !Number.isInteger(arrival) || !Number.isInteger(service))
          throw new Error(`Проверьте строку ${i+1}. Нужны целые значения поступления и работы, затем прогноз.`);
        return {arrival,service,forecast};
      });
      config.jobs=config.items.length;
    } else Object.assign(config,{sigma:0,seed:71001,coverage:0.9,calibrationCount:2000});
  }
  if(!config.protect && !$('maxWaitMs').value) config.maxWaitMs=3000;
  if(!config.matchStreams) config.matchFirstSeed=30001;
  config.matchByAcceptance=!!config.matchStreams && $('matchByAcceptance').checked;
  return config;
}

function displayError(message) {
  if(message)foldSettings(false);
  $('error').hidden=!message;
  $('error').textContent=message;
}

async function run(view=null) {
  if (!$('form').reportValidity()) return;
  const ticket=++state.ticket;
  state.pending?.abort();
  state.pending=new AbortController();
  displayError('');
  $('calculate').disabled=true;
  $('busy').hidden=false;
  $('status').textContent='Идёт расчёт…';
  try {
    const settings=read();
    const response=await fetch('/api/simulate',{method:'POST',headers:{'Content-Type':'application/json'},
      body:JSON.stringify(settings),signal:state.pending.signal});
    if (ticket!==state.ticket) return;
    if (!response.ok) {
      const problem=await response.json().catch(()=>({}));
      throw new Error(problem.error || 'Проверьте значения полей и диапазоны.');
    }
    const result=await response.json();
    if (ticket!==state.ticket) return;
    if(view)Object.assign(state,view);
    state.data=result;
    $('tieMode').hidden=$('groupMode').hidden=!settings.protect;
    state.summaries=summarize(result.rows);
    state.baseline=resolveMethod(baseName(state.baseline));
    $('policy').replaceChildren(...Object.keys(result.paths).map(n=>new Option(n,n)));
    choose(baseName(state.selected));
    $('summary').textContent=`${integer(result.first.jobs.length)} фото · ${settings.workers} исп. · ${settings.repetitions} повт. · seed ${settings.seed}`+
      (settings.batchStepMs>0 && settings.batchSize>1?` · шаг ${integer(settings.batchStepMs)} мс`:'')+
      (settings.irregularArrivals?' · случайное поступление':'')+(settings.adjacentSizes?' · без разрыва':'');
    $('changed').hidden=true;
    $('status').textContent=`Выполнено прогонов · ${integer(result.rows.length)}`;
    showGroup(state.mode);
    if(view && $('example').value==='group') state.step=1;
    if(view && $('example').value==='ties') state.step=2;
    showTab(state.tab);
    if(settings.example!=='manual' || state.tab!=='replay') foldSettings(true);
    return true;
  } catch(e) {
    if (ticket===state.ticket) {
      $('status').textContent='Расчёт не выполнен';
      displayError(e.name==='TypeError'?'Нет связи с программой. Проверьте запуск PhotoQueue в терминале.':e.message);
      $('changed').hidden=!state.data;
    }
  } finally {
    if(ticket===state.ticket) { $('busy').hidden=true;$('calculate').disabled=false; state.pending=null; }
  }
}

function summarize(rows) {
  return [...new Set(rows.map(r=>r.method))].map(method=>{
    const trials=rows.filter(r=>r.method===method);
    const item={method,trials,stage:trials[0].stage};
    for (const field of ['mean','wait','p95','p99','firstP99','makespan','maxWait'])
      item[field]=mean(trials.map(r=>r[field]).filter(v=>v!=null));
    item.largestGroup=Math.max(...trials.map(r=>r.largestGroup||0));
    for (const field of ['attempts','overtakes','wrong','tied','startPasses','startWrong','alternatives','aging','pausedJobs','interruptions','totalResumeCostMs','committed','protectedPasses','protectedWrong'])
      item[field]=trials.reduce((sum,r)=>sum+(r[field]||0),0);
    return item;
  });
}
function resolveMethod(name) {
  if(isCohort(name) && !state.data.settings.protect) name='SPJF';
  if(name==='Window' && !state.data.settings.protect) name='Posterior';
  return Object.keys(state.data.paths).find(n=>baseName(n)===name) || 'FIFO';
}
function choose(name) {
  state.selected=resolveMethod(baseName(name));
  state.step=isArrivalWindow(state.selected) ?
    Math.max(0,state.data.paths[state.selected].findIndex(x=>x.protectedRemaining>0&&x.passed>0)) : 0;
  state.inspected=null;
  $('policy').value=state.selected;
}

function riskView() {
  const basis=$('basis').value;
  const offset={assigned:0,start:2,attempt:4,commonAttempt:6,common:8,commonPairs:10}[basis];
  const byAttempt=basis==='attempt'||basis==='commonAttempt';
  const common=basis.startsWith('common');
  const scope=common?'общая FIFO':basis==='start'?'по старту':'по назначению';
  const counts=row=>state.data.risk[row.method].reduce(([total,n],bin)=>[total+bin[offset],n+bin[offset+1]],[0,0]);
  return {offset,byAttempt,common,scope,counts};
}

function drawResults() {
  if(!state.data)return;
  const rows=visibleRows();
  const base=rows.find(x=>x.method===state.baseline);
  const chosen=rows.find(x=>x.method===state.selected);
  const max=Math.max(...rows.map(x=>x.mean));
  const stages=state.mode==='stages';
  const gap=base.mean-chosen.mean;
  const {offset,byAttempt,common,scope,counts}=riskView();
  const [total,num]=stages?[0,0]:counts(chosen);
  const pairwise=offset===10;
  const card=byAttempt?'Разрешено попыток':pairwise?'Инверсии в парах':'Ошибочные обгоны';
  const empty=byAttempt?'Нет попыток':pairwise?'Нет пар':'Нет обгонов';
  const r=state.data.settings;
  $('metrics').innerHTML=`
    <div><small>${chosen.method} · задержка</small><strong>${fmt(chosen.mean)} <em>мс</em></strong>
      <small class="${resultColor(gap)}">${gap===0?'На уровне '+base.method:fmt(Math.abs(100*gap/base.mean))+'% '+(gap>0?'быстрее ':'медленнее ')+base.method}</small></div>
    <div><small>P99 ожидания крупных</small><strong>${fmt(chosen.p99,0)} <em>${chosen.p99==null?'':'мс'}</em></strong>
      <small>${chosen.p99==null?'Нет крупных заданий':chosen.stage?'Суммарно с паузами':'До начала загрузки'}</small></div>
    <div><small>${stages?'Работы с паузами':card}</small><strong>${stages?percent(chosen.pausedJobs,r.jobs*r.repetitions):percent(num,total,2)}</strong>
      <small>${stages?integer(chosen.interruptions)+' приостановок':total?integer(num)+' из '+integer(total)+' · '+scope:empty}</small></div>`;

  $('methods').innerHTML=`<thead><tr><th>Метод</th><th>Средняя, мс</th><th>Выигрыш, мс</th><th>P99, мс</th><th>${stages?'Пауз':byAttempt?'Разрешено':pairwise?'Инверсии':'Ошибки'}</th><th>Партия, с</th></tr></thead><tbody>`+
    rows.map(row=>{
      const delta=base.mean-row.mean;
      const [d,n]=stages?[0,0]:counts(row);
      return `<tr data-method="${row.method}" class="${chosen===row?'selected':''}">
      <td><button class="method" aria-pressed="${chosen===row}">${row.method}</button></td>
      <td><div class="barcell"><div class="bar"><b style="width:${100*row.mean/max}%"></b></div><span>${fmt(row.mean)}</span></div></td>
      <td class="${resultColor(delta)}">${row===base?'база':sign(delta)}</td>
      <td>${integer(row.p99)}</td><td title="${d?integer(n)+' из '+integer(d):''}">${stages?(row.stage?integer(row.interruptions):'—'):percent(n,d,2)}</td>
      <td>${fmt(row.makespan/1000,2)}</td></tr>`;
    }).join('')+'</tbody>';
  $('footnote').textContent=stages?
    `Квант ${r.quantumMs} мс, возобновление ${r.resumeCostMs} мс. P99 включает все паузы, число пауз суммируется по повторам. FIFO и SPJF выполняют снимок целиком.`:
    `Выигрыш = задержка ${base.method} минус задержка метода. ${byAttempt?'Доля разрешённых попыток':pairwise?'Инверсии среди пар':'Ошибки среди обгонов'} · ${scope}. ${common?'Показатели времени относятся к собственным расписаниям методов.':'Выберите строку для разбора.'}`;
  $('focusTitle').textContent=chosen.method;
  $('methodText').textContent=descriptions[baseName(chosen.method)];
  updateArrivalNote();
  const control=state.data.matches[baseName(chosen.method)];
  if(control){
    const target=baseName(chosen.method)==='Matched'?'Adaptive':'MinGain';
    const ref=rows.find(row=>baseName(row.method)===target);
    const actual=row=>percent(row.overtakes,r.matchByAcceptance?row.attempts:r.jobs*r.repetitions,2);
    const metric=r.matchByAcceptance?'Доля разрешённых попыток':'Частота обгонов на снимок';
    $('methodText').textContent+=control.targetRate==null?' На подборе не было попыток. Для контроля установлен нулевой разрыв.':
      ` ${metric} при настройке ${percent(control.matchedRate,1,2)} при цели ${percent(control.targetRate,1,2)}. В собственных расписаниях на проверке ${actual(chosen)} против ${actual(ref)} у ${ref.method}.`;
  }
  const diffs=chosen.trials.map((x,i)=>base.trials[i].mean-x.mean);
  const positive=diffs.filter(d=>d>0).length;
  const equal=diffs.filter(d=>d===0).length;
  const spread=Math.max(0.001,...diffs.map(Math.abs));
  const deltaTail=chosen.p99==null ? '' : ` Разница P99 к базе ${sign(chosen.p99-base.p99)} мс.`;
  const text=chosen===base?'Выберите другой базовый метод для сравнения.':
    (r.repetitions>1?`Относительно ${base.method} по повторам — быстрее ${positive}, поровну ${equal}, медленнее ${diffs.length-positive-equal}.`:
      `Выигрыш относительно ${base.method} на этом потоке ${sign(gap)} мс.`)+deltaTail;
  $('difference').innerHTML=text+
    (isProtectedGroup(state.mode)?` Среднее максимальное ожидание по повторам — ${fmt(chosen.maxWait)} мс. `+
      (chosen.aging?`Наибольшая группа — ${integer(chosen.largestGroup)}. Внутри защиты обгонов ${integer(chosen.protectedPasses)}, из них с инверсиями ${integer(chosen.protectedWrong)}.`:
      'Назначений по защите не было.'):'')+
    (chosen.method==='Window+T'?` Решений выполнить до конца из-за близости T — ${integer(chosen.committed)}.`:'')+
    (chosen.stage?` До первого запуска P99 составляет ${fmt(chosen.firstP99)}${chosen.firstP99==null?'':' мс'}.`:'')+
    (diffs.length>1&&chosen!==base?'<div>'+diffs.map((v,i)=>`<i title="seed ${r.seed+i}, ${sign(v)} мс" class="${v===0?'equal':v<0?'loss':'win'}" style="height:${Math.max(3,24*Math.abs(v)/spread)}px"></i>`).join('')+'</div>':'');
  drawFrontier(rows,base,chosen);
  $('stress').hidden=stages;
  if(!stages) {
    const bins=state.data.risk[chosen.method];
    $('basisTitle').textContent=`${chosen.method} · повторов ${r.repetitions} · ${byAttempt?'доля разрешённых попыток':pairwise?'инверсии среди пар':'ошибки среди обгонов'}`;
    $('riskInfo').textContent=(pairwise?'При обгоне k заданий образуется k пар. Инверсия возникает в паре, если выбранный снимок обрабатывается дольше обойдённого. ':
      byAttempt?'k — число заданий перед кандидатом выбранного правила. Выбор допустимой альтернативы тоже учитывается как обгон. ':
      'k — число обойдённых заданий. Ошибка засчитывается, если хотя бы одно из них оказалось короче. ')+
      (common?'Все методы получают одни и те же очереди из журнала FIFO. Пробы с +T учитывают только шаги до срабатывания защиты.':
        baseName(chosen.method).endsWith('LPT')?'При LPT выбирается наибольший прогноз. Обгон более короткой работы может быть намеренным.':
        isCohort(chosen.method)?'При защите выбор ограничен текущей группой. Обгоны в ней тоже учитываются.':'После каждого назначения очередь метода обновляется.');
    $('risk').innerHTML='<div class="riskgrid">'+['1','2–4','5–9','10+'].map((name,i)=>{
      const count=bins[i][offset], n=bins[i][offset+1];
      const other=offset===8?10:8;
      const compare=common && !byAttempt && count?`<small class="also">${pairwise?'По решениям':'По парам'} ${percent(bins[i][other+1],bins[i][other],2)}</small>`:'';
      return `<div>k = ${name}<b>${percent(n,count,2)}</b><small>${count?integer(n)+' из '+integer(count):empty}</small>${compare}</div>`;
    }).join('')+'</div>';
  }
}

function updateArrivalNote(){
  const s=state.data.settings;
  $('arrivalNote').hidden=$('arrivalHelp').hidden || !isArrivalWindow(state.selected) ||
    s.example!=='stream'||s.seed!==211001||s.repetitions!==30||s.jobs!==1000||
    s.workers!==2||s.batchSize!==10||s.batchStepMs!==1||s.load!==.97||s.sigma!==.45||
    s.maxWaitMs!==3000||s.largeShare!==.2||s.irregularArrivals||s.adjacentSizes;
}

function download(name, text, type) {
  const url=URL.createObjectURL(new Blob([text],{type}));
  const link=document.createElement('a');
  link.href=url; link.download=name; link.click();
  setTimeout(()=>URL.revokeObjectURL(url),2000);
}

function exportRows() {
  if (!state.data) return;
  const {rows,settings:s}=state.data;
  const stream=s.example==='stream';
  const trials=rows.map(r=>({
    seed:r.seed, workers:s.workers, batch_size:stream?s.batchSize:null, batch_step_ms:stream?s.batchStepMs:null,
    arrival_window_ms:isArrivalWindow(r.method)?50:null, load:stream?s.load:null,
    sigma:s.sigma, jobs:s.jobs, large_share:stream?s.largeShare:null, coverage:s.coverage,
    adjacent_sizes:stream?Number(s.adjacentSizes):null, irregular_arrivals:stream?Number(s.irregularArrivals):null,
    calibration_count:s.calibrationCount, method:r.method, threshold_ms:r.method.endsWith('+T')?s.maxWaitMs:null,
    match_streams:s.matchStreams, match_first_seed:s.matchStreams?s.matchFirstSeed:null,
    match_by_acceptance:s.matchStreams?Number(s.matchByAcceptance):null,
    quantum_ms:r.stage?s.quantumMs:null, resume_cost_ms:r.stage?s.resumeCostMs:null,
    mean_latency_ms:r.mean, mean_total_wait_ms:r.wait, p95_large_total_wait_ms:r.p95,
    p99_large_total_wait_ms:r.p99, p99_large_wait_ms:r.firstP99, makespan_ms:r.makespan,
    attempts:r.attempts, overtakes:r.overtakes, wrong_overtakes:r.wrong, tied_overtakes:r.tied,
    earlier_overtakes:r.startPasses, earlier_wrong:r.startWrong, alternatives:r.alternatives,
    aging_dispatches:r.aging, paused_jobs:r.pausedJobs, interruptions:r.interruptions,
    max_wait_ms:r.maxWait, protected_overtakes:r.protectedPasses, protected_wrong:r.protectedWrong,
    largest_protected_group:r.largestGroup,
    total_resume_cost_ms:r.totalResumeCostMs, committed:r.committed
  }));
  const fields=Object.keys(trials[0]);
  const csv=[fields.join(','),...trials.map(r=>fields.map(k=>r[k]??'').join(','))].join('\r\n');
  download(`PhotoQueue-${s.seed}.csv`,csv+'\r\n','text/csv;charset=utf-8');
}

async function applyConfig(input) {
    const data={calibrationCount:2000,matchStreams:0,matchFirstSeed:30001,batchStepMs:0,...input};
    if(!data || typeof data!=='object') throw new Error('Проверьте структуру JSON.');
    if (data.workers instanceof Array && [data.workers,data.batchSizes,data.loads,data.sigmas,
      data.quantaMs||[220],data.resumeCostsMs||[5]].some(a=>!Array.isArray(a)||a.length!==1))
      throw new Error('В лабораторию можно загрузить один сценарий. Для сетки параметров используйте консольную серию.');
    const s=Array.isArray(data.workers)?{...data,example:'stream',workers:data.workers[0],load:data.loads[0],sigma:data.sigmas[0],
      batchSize:data.batchSizes[0],seed:data.firstSeed,largeShare:data.largeShare??0.2,protect:data.labProtect??$('protect').checked,
      quantumMs:data.quantaMs?.[0]??220,resumeCostMs:data.resumeCostsMs?.[0]??5}:data;
    if(!['stream','manual','counter'].includes(s.example) || controls.some(k=>!Number.isFinite(s[k])) ||
      (s.example==='manual' && !Array.isArray(s.items))) throw new Error('Не хватает параметров PhotoQueue.');
    if (s.sigma<0 || s.sigma>2 || Math.abs(s.sigma*20-Math.round(s.sigma*20))>1e-8 ||
        [s.coverage,s.largeShare].some(v=>Math.abs(v*100-Math.round(v*100))>1e-8))
      throw new Error('В лаборатории шаг σ равен 0,05, а доли задаются целыми процентами. Используйте консоль для других значений.');
    if(s.example==='manual' && s.items.some(t=>!t||![t.arrival,t.service,t.forecast].every(Number.isFinite)))
      throw new Error('Не удалось прочитать задания ручной очереди.');
    if(s.matchStreams>8 || s.calibrationCount>5000)
      throw new Error('В лаборатории доступны до 8 потоков подбора и 5 000 наблюдений. Для больших серий используйте консоль.');
    for (const id of controls) $(id).value=['coverage','largeShare'].includes(id)?Math.round(s[id]*100):s[id];
    $('example').value=s.example;
    $('protect').checked=!!s.protect;
    $('matchByAcceptance').checked=!!s.matchByAcceptance;
    $('irregularArrivals').checked=!!s.irregularArrivals;
    $('adjacentSizes').checked=!!s.adjacentSizes;
    $('flowOptions').open=!!(s.irregularArrivals||s.adjacentSizes||s.batchStepMs);
    if(s.example==='manual') $('manual').value=s.items.map(t=>[t.arrival,t.service,t.forecast].join(' ')).join('\n');
    $('training').open=s.matchStreams>0 || s.calibrationCount!==2000;
    updateForm();
    $('changed').hidden=!state.data;
    await run();
}

async function importConfig(file) {
  if (!file) return;
  try {
    if(file.size>65536) throw new Error('Слишком большой файл параметров.');
    await applyConfig(JSON.parse(await file.text()));
  } catch(e) {displayError(e.name==='SyntaxError'?'Не удалось прочитать JSON.':e.message);}
  finally {$('import').value='';}
}

for (const b of all('[data-tab]')) b.onclick=()=>{
  if(state.data && $('changed').hidden) foldSettings(true);
  showTab(b.dataset.tab);
};
for (const b of all('[data-mode]')) b.onclick=()=>{
  if(isProtectedGroup(b.dataset.mode) && state.mode!==b.dataset.mode && state.data) {
    choose(b.dataset.mode==='ties'?'Cutoff':'CohortPrefix'); state.baseline=resolveMethod('SPJF');
  }
  showGroup(b.dataset.mode);
};
for (const [mode,box] of [['normal','ordinaryHelp'],['stages','stageHelp']])
  $(box).innerHTML=Object.entries(descriptions).filter(([method])=>isStage(method)===(mode==='stages'))
    .map(([method,text])=>`<p><strong>${method}.</strong> ${text}</p>`).join('');
$('methods').onclick=e=>{
  const tr=e.target.closest('tr[data-method]');
  if(!tr) return;
  choose(tr.dataset.method);
  drawResults();
  if(e.detail===0) $('methods').querySelector('.selected button').focus();
};
$('baseline').onchange=()=>{state.baseline=$('baseline').value;drawResults();};
$('toTradeoff').onclick=()=>{
  $('tradeoff').scrollIntoView({block:'start'});
  $('waitLimit').focus({preventScroll:true});
};
function refreshFrontier(){
  if(!state.data)return;
  const rows=visibleRows();
  drawFrontier(rows,rows.find(r=>r.method===state.baseline),rows.find(r=>r.method===state.selected));
}
$('waitLimit').onchange=refreshFrontier;
$('customWait').oninput=refreshFrontier;
$('useBest').onclick=()=>{
  choose($('useBest').dataset.method);
  drawResults();
  const target=$('methods').querySelector('.selected button');
  target.scrollIntoView({block:'center'});
  target.focus({preventScroll:true});
};
$('basis').onchange=drawResults;
$('form').onsubmit=e=>{e.preventDefault();run();};
$('form').oninput=e=>{
  if(e.target.id==='example')return;
  if(state.pending) {
    state.pending.abort(); state.ticket++;
    state.pending=null; $('busy').hidden=true; $('calculate').disabled=false;
  }
  updateForm(); $('changed').hidden=!state.data;
  $('status').textContent='Нажмите «Рассчитать»';
};
$('resetFields').onclick=()=>preset('stream');
$('example').onchange=()=>preset($('example').value);
$('showCounter').onclick=()=>preset('counter');
$('repeatStudy').onclick=()=>preset('study');
$('showConflict').onclick=()=>preset('conflict');
$('showCohort').onclick=()=>preset('group');
$('showTies').onclick=()=>preset('ties');
$('showArrivals').onclick=()=>preset('arrivals');
$('showTradeoff').onclick=()=>preset('tradeoff');
$('inspect').onclick=()=>showTab('replay');
$('download').onclick=exportRows;
$('save').onclick=()=>{
  if (!state.data) return;
  const {config,settings}=state.data;
  download(`PhotoQueue-${settings.seed}.json`,JSON.stringify(config||settings,null,2),'application/json');
};
$('import').onchange=()=>importConfig($('import').files[0]);
document.querySelector('.file').onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();$('import').click();}};
async function loadReports() {
  const grid=$('archives');
  try {
    const response=await fetch('/api/reports');
    if(!response.ok) throw new Error();
    const entries=await response.json();
    $('validationHelp').hidden=!entries.some(r=>r.path==='/series/validation');
    $('orderHelp').hidden=!entries.some(r=>r.path==='/series/ordering');
    $('arrivalHelp').hidden=!entries.some(r=>r.path==='/series/arrivals');
    $('rivalsHelp').hidden=!entries.some(r=>r.path==='/series/rivals');
    $('ceilingHelp').hidden=!entries.some(r=>r.path==='/series/ceiling');
    $('guardHelp').hidden=!entries.some(r=>r.path==='/series/guard');
    $('boundHelp').hidden=!entries.some(r=>r.path==='/series/bounds');
    if(state.data) {refreshFrontier();updateArrivalNote();}
    for (const entry of entries) {
      const link=document.createElement('a');
      link.className='card report-link'; link.href=entry.path; link.target='_blank'; link.rel='noopener';
      link.dataset.group=entry.groupKey;
      link.dataset.key=String(entry.featured);
      for (const [tag,text] of [['small',entry.group],['b',entry.title],['span',entry.description],['strong','Открыть отчёт ↗']]) {
        const element=document.createElement(tag); element.textContent=text; link.append(element);
      }
      grid.append(link);
    }
    if(!entries.length) grid.textContent='Готовых отчётов пока нет. Список появится после создания отчётов в results и перезапуска лаборатории.';
    for (const opt of $('category').options) {
      if(opt.value==='all')continue;
      opt.disabled=!entries.some(r=>opt.value==='key'?r.featured:r.groupKey===opt.value);
    }
    if($('category').selectedOptions[0]?.disabled) $('category').value='all';
    filterReports();
  } catch {grid.textContent='Не удалось получить список серий. Проверьте запуск лаборатории.';}
}
function filterReports(){
  const group=$('category').value;
  for(const item of all('.report-link'))
    item.hidden=group==='key'?item.dataset.key!=='true':group!=='all' && item.dataset.group!==group;
}
$('category').onchange=filterReports;
window.addEventListener('DOMContentLoaded',async()=>{
  updateForm();
  loadReports();
  const repeat=new URLSearchParams(location.hash.slice(1)).get('repeat');
  if(!repeat){run();return;}
  try {
    const {settings,method,baseline,basis}=JSON.parse(repeat);
    if(!Object.hasOwn(descriptions,method)||!Object.hasOwn(descriptions,baseline)||settings?.example!=='stream')
      throw new Error();
    state.mode=isStage(method)?'stages':isTieBreak(method)?'ties':isCohort(method)?'cohorts':'normal';
    state.selected=method;
    state.baseline=baseline;
    $('basis').value=[...$('basis').options].some(o=>o.value===basis)?basis:'assigned';
    $('stageOptions').open=state.mode==='stages';
    await applyConfig(settings);
  } catch {
    preset('stream');displayError('Ссылка на сценарий некорректна. Открыты начальные параметры.');
  }
});
