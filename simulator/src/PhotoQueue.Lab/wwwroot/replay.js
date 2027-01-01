'use strict';
const names = {Fifo:'Порядок поступления', Aging:'Долгое ожидание', Head:'Минимум в начале очереди',
  Shortest:'Самый короткий прогноз', Separated:'Строгое разделение', Overlap:'Отказ в обгоне',
  Alternative:'Другой допустимый кандидат', GroupGain:'Сравнение со средним по группе',
  Launch:'Первый этап', Resume:'Продолжение работы', Commit:'До завершения снимка'};
const searches = {
  Alternative:'Другой кандидат', Overlap:'Отказ', pass:'Любой обгон', mistake:'Ошибка обгона',
  Aging:'Защита', cohortPass:'Обгон внутри защиты', Commit:'Близость порога T', pause:'После паузы', split:'Контрольная точка'
};
const isEvent = (d,event) => event==='pass'?d.passed>0:event==='mistake'?d.inversions>0:
  event==='cohortPass'?d.protectedRemaining>0 && d.passed>0:
  event==='pause'?d.resume && d.paused:event==='split'?d.finished===false:d.reason===event;
const jobName=id=>state.data.settings.example==='counter'?String.fromCharCode(64+id):'№'+id;

function activateStep(index) {
  state.step=index; state.inspected=null; drawReplay();
}

function drawTimeline(steps,jobs,active) {
  const count=state.data.settings.workers;
  const labels=Object.fromEntries(jobs.map(x=>[x.id,x]));
  const duration=steps.reduce((last,d)=>Math.max(last,d.end),0);
  const windowSize=$('full').checked || jobs.length<=15 ? duration :
    Math.min(duration,Math.max(3000,6*(active.end-active.at)));
  const start=Math.max(0,Math.min(duration-windowSize,active.at-windowSize*0.4));
  const end=start+windowSize;
  const x=t=>68+(t-start)/windowSize*730;
  const height=count*36+44;
  const grid=Array.from({length:6},(_,i)=>{
    const at=start+i*windowSize/5;
    return `<line x1="${x(at)}" y1="8" x2="${x(at)}" y2="${height-27}" stroke="#dbe4eb"/>
    <text text-anchor="middle" x="${x(at)}" y="${height-6}">${windowSize<100?fmt(at,1)+' мс':fmt(at/1000,windowSize<3000?2:1)+' с'}</text>`;
  }).join('');
  const lanes=Array.from({length:count},(_,i)=>`<text x="0" y="${28+i*36}">Исп. ${i+1}</text>
    <rect x="68" y="${10+i*36}" width="730" height="27" fill="#f3f6f9" rx="4"/>`).join('');
  const bars=[];
  steps.forEach((d,i)=>{
    if (d.at>=end || d.end<=start) return;
    const left=x(Math.max(start,d.at));
    const width=Math.max(0.65,x(Math.min(end,d.end))-left);
    const y=10+(d.w-1)*36;
    const color=i===state.step?'#007c6b':labels[d.id].large?'#977347':'#4975a4';
    const name=jobName(d.id)+(d.resume?' ↻':'');
    const tip=`${name} · ${integer(d.at)}–${integer(d.end)} мс · шаг ${i+1}`;
    bars.push(`<g role="button" aria-label="${tip}" data-step="${i}" tabindex="${i===state.step?0:-1}">
    <title>${tip}</title>
    <rect x="${left}" y="${y}" width="${Math.max(.5,width-1)}" height="27" rx="${Math.min(4,width/3)}" fill="${color}"/>
    ${width>name.length*8+9?`<text class="id" x="${left+width/2}" y="${y+18}" text-anchor="middle">${name}</text>`:''}</g>`);
  });
  const cursor=x(active.at);
  $('timeline').innerHTML=`<svg viewBox="0 0 835 ${height}" aria-label="Расписание исполнения, от ${integer(start)} до ${integer(end)} мс">
    ${lanes}${grid}${bars.join('')}<path stroke="#054b49" stroke-width="1.5" stroke-dasharray="3,3" d="M${cursor} 2V${height-28}"/>
    <path d="M${cursor-5} 0h10l-5 7z" fill="#054b49"/></svg>`;
}

function queueAt(steps,jobs,active,index=state.step) {
  const seen=new Map();
  for(let i=0;i<index;i++){
    const d=steps[i];
    const prev=seen.get(d.id);
    seen.set(d.id,{end:d.end,finished:d.finished!==false,progress:(prev?.progress||0)+(d.work||0),
      cost:(prev?.cost||0)+(d.cost||0)});
  }
  return jobs.filter(j=>{
    if(j.arrival>active.at) return false;
    const prev=seen.get(j.id);
    return !prev || (!prev.finished && prev.end<=active.at);
  }).map(j=>{
    const prev=seen.get(j.id);
    return {...j,readyAt:prev?.end??j.arrival,progress:prev?.progress||0,
      wait:active.at-j.arrival-(prev?.progress||0)-(prev?.cost||0)};
  });
}

function explainMove(steps,d,queue) {
  const name=jobName(d.id);
  const title=`<strong>${names[d.reason]} · ${name}</strong>`;
  const item=queue.find(j=>j.id===d.id);
  let text='';
  switch(d.reason) {
    case 'Fifo': text='Выбрано самое раннее задание. Длительности не сравниваются.';break;
    case 'Head': text='У головы очереди уже минимальный прогноз. При равной оценке остаётся более раннее задание.';break;
    case 'Aging': {
      const t=state.data.settings.maxWaitMs;
      text=`Ожидание ${integer(item.wait)} мс достигло порога ${integer(t)} мс.`;
      if(!isCohort(state.selected)) {text+=' Задание получает приоритет.';break;}
      const n=d.protectedRemaining, mode=baseName(state.selected);
      const later=queue.slice(n).filter(j=>j.wait>=t).length;
      const current=queue.slice(0,Math.min(5,n)).map(j=>jobName(j.id)).join(', ');
      text+=` В группе ${n} (${current}${n>5?', …':''}).`;
      if(isArrivalWindow(mode)){
        let i=state.step;
        while(i>0 && steps[i-1].protectedRemaining===steps[i].protectedRemaining+1)i--;
        const opening=steps[i];
        const first=queueAt(steps,state.data.first.jobs,opening,i)[0].arrival;
        const cutoff=Math.min(first+50,opening.at-t);
        text+=` В ${integer(opening.at)} мс зафиксированы защищённые снимки с приёмом от ${integer(first)} до ${integer(cutoff)} мс включительно. Окно 50 мс не сдвигается. Старейший из оставшихся ждал ${integer(queue[0].wait)} мс.`;
      }else if(mode==='SameTime'||isTieBreak(mode)) text+=' Рассматриваем только самые ранние по поступлению задания.';
      if(mode==='CohortPrefix'){
        if(d.candidate!==d.id) text+=` Кратчайший ${jobName(d.candidate)} не прошёл строгую проверку.`;
        text+=d.passed?' Интервалы допускают обгон всех предшественников.':' Выбираем первое задание группы.';
      }else if(mode.endsWith('LPT') && n<=state.data.settings.workers){
        text+=` Осталось ${n}, исполнителей ${state.data.settings.workers}. Действует LPT, выбираем наибольший прогноз.`;
      }else if(mode.startsWith('Cutoff') && queue[0].wait>=2*t){
        text+=` Достигнут второй порог 2T = ${integer(2*t)} мс. Выбираем первое задание по FIFO.`;
      }else if(n>1) text+=' Выбран минимальный прогноз группы.';
      if(later) text+=` Порога также достигли ещё ${later}. Они ждут следующей группы.`;
      break;
    }
    case 'Commit': {
      const {quantumMs:q,maxWaitMs:t}=state.data.settings;
      const other=queue.find(j=>j.id!==d.id && j.wait+q+d.cost>=t);
      text=`Если ${jobName(other.id)} останется в очереди до конца кванта, ожидание достигнет ${integer(other.wait)} + ${d.cost} + ${q} = ${integer(other.wait+d.cost+q)} мс при T = ${integer(t)} мс. У ${name} больше не будет контрольных точек.`;
      break;
    }
    case 'Shortest': text=`Прогноз ${fmt(item.forecast)} мс — наименьший. Проверка интервалов не выполняется.`;break;
    case 'Separated': text='Верхняя граница выбранного задания строго ниже каждой из нижних границ впереди.';break;
    case 'Overlap': text=`Кандидат ${jobName(d.candidate)} не прошёл проверку. Выбрана голова очереди.`;break;
    case 'Alternative': text=`Самый короткий прогноз у ${jobName(d.candidate)}, но проверка не пройдена. ${name} обходит всю группу перед ним.`;break;
    case 'GroupGain': text='Верхняя граница ниже среднего нижних границ впереди. Отдельные пары могут пересекаться.';break;
    case 'Launch': text=`Впервые выделено ${integer(d.work)} мс работы. ${d.finished?'Фотография готова к концу этапа.':'Решение будет принято снова на границе этапа.'}`;break;
    case 'Resume': text=`До этого этапа выполнено ${integer(item.progress)} мс. ${d.paused?`После паузы на восстановление уходит ${d.cost} мс.`:'Работа продолжается сразу, без затрат на восстановление.'}`;break;
  }
  if(d.passed) text+=` По назначению обойдено ${d.passed}, по времени старта — ${d.earlier}.`;
  if($('reveal').checked && d.passed) text+=` Инверсий ${d.inversions}, равенств ${d.ties}.`;
  $('reason').innerHTML=title+text;
}

function intervals(queue,d) {
  const method=baseName(state.selected);
  const grouped=isCohort(method) && d.protectedRemaining>0;
  const strict=grouped && method==='CohortPrefix';
  const focus=state.inspected??(d.passed?d.id:d.candidate);
  const k=queue.findIndex(j=>j.id===focus);
  const inspected=queue[k];
  const excluded=grouped && k>=d.protectedRemaining;
  const usesBounds=!['FIFO','SPJF'].includes(method) && (!isCohort(method)||strict);
  const available=usesBounds && k>0 && !excluded;
  let ratio=null;
  if(available && !['Interval','Prefix','CohortPrefix'].includes(method)){
    const ratios=state.data.first.ratios;
    const fixed=state.data.matches[method];
    ratio=fixed?Math.exp(fixed.logGap):method==='MinGain'?1+(ratios[0]-1)/k:ratios[Math.ceil(Math.log2(k))];
  }
  const bounds=queue.map(j=>({
    ...j, L:ratio==null?j.low:j.forecast/Math.sqrt(ratio), U:ratio==null?j.high:j.forecast*Math.sqrt(ratio)
  }));
  let explanation='';
  if(available){
    const lower=bounds.slice(0,k).map(j=>j.L);
    const reference=method==='Gain'?mean(lower):Math.min(...lower);
    const high=bounds[k].U;
    const passed=ratio==null?high<reference:
      inspected.forecast*ratio < (method==='Gain'?mean(queue.slice(0,k).map(j=>j.forecast)):
        Math.min(...queue.slice(0,k).map(j=>j.forecast)));
    const ref=method==='Gain'?'среднее L':'минимум L';
    const digits=Math.abs(high-reference)<0.01 ? 5 : 2;
    explanation=`Проверка ${jobName(focus)}, k = ${k}. Верхняя граница ${fmt(high,digits)} мс,
      ${ref} впереди ${fmt(reference,digits)} мс. <b class="${passed?'good':'bad'}">${passed?'Условие выполнено.':'Условие не выполнено.'}</b>`;
    if(d.reason==='Aging'&&!strict) explanation+=' Сравнение справочное. Первым действует приоритет по ожиданию.';
    else if(focus!==d.candidate && ['Interval','IntervalK','Gain'].includes(method))
      explanation+=' Сравнение справочное. Метод проверяет только глобальный минимум прогноза.';
    else if(focus!==d.id && focus!==d.candidate) explanation+=' Это проверка выбранной вами строки.';
  } else explanation=excluded?'Этот снимок пока не входит в текущую защищённую группу.':
    !usesBounds?'В этом решении интервалы показаны справочно.':
    'У первого задания нет предшественников. Выберите строку, чтобы проверить возможность обгона.';
  const max=Math.max(...bounds.map(j=>j.U),1);
  const fact=$('reveal').checked;
  const showArrival=isArrivalWindow(method);
  $('tasks').innerHTML='<thead><tr><th>Задание</th>'+(showArrival?'<th>Приём, мс</th>':'')+'<th>Ждёт, мс</th><th>Прогноз</th><th>Границы, мс</th><th>Положение прогноза</th>'+
    (fact?'<th>Факт</th>':'')+'</tr></thead><tbody>'+bounds.map((j,i)=>{
    const label=j.id===d.id?'запуск':j.id===d.candidate?'мин. прогноз':!grouped?'':i<d.protectedRemaining?'в группе':
      j.wait>=state.data.settings.maxWaitMs?'след. группа':'ждёт';
    return `<tr data-id="${j.id}" class="${j.id===d.id?'selected':j.id===focus?'candidate':''}">
      <td><button>${jobName(j.id)}</button> <small class="badge">${label}</small></td>
      ${showArrival?'<td>'+integer(j.arrival)+'</td>':''}<td>${integer(j.wait)}</td><td>${fmt(j.forecast)}</td><td>${fmt(j.L)} – ${fmt(j.U)}</td>
      <td class="interval"><div class="band"><i style="left:${j.L/max*100}%;width:${(j.U-j.L)/max*100}%"></i>
        <span style="left:${j.forecast/max*100}%"></span></div></td>${fact?`<td>${integer(j.service)}</td>`:''}</tr>`;
  }).join('')+'</tbody>';
  $('queueExplain').innerHTML=explanation;
  $('queueNote').textContent='Нажмите на задание, чтобы проверить его в этой очереди. '+(ratio==null?'Показаны исходные границы.':
    `Для этой проверки ко всей группе применён коэффициент ${fmt(ratio,3)} между прогнозами.`)+
    ' Решение использует полную точность. Фактическое время планировщику неизвестно.';
}

function workParts(queue,d) {
  const fact=$('reveal').checked;
  const {first,settings:s}=state.data;
  const rule=baseName(state.selected), conditioned=['Posterior','Index','Window'].includes(rule);
  const residual=rule==='Residual'||conditioned;
  const observed=first.jobs.filter(j=>j.arrival<=d.at);
  const latest=observed.at(-1).arrival, span=latest-observed[0].arrival;
  const rho=span ? observed.findIndex(j=>j.arrival===latest)*first.profileMean/span/s.workers : 0;
  const penalty=!s.resumeCostMs ? 0 : rho>=1 ? Infinity : s.resumeCostMs/(1-rho);
  const bonus=Number.isFinite(penalty) ? fmt(penalty)+' мс' : 'приоритет продолжения';
  const canKeep=queue.some(j=>j.progress>0 && j.readyAt===d.at);
  const context=residual?`Наблюдаемая нагрузка ${fmt(rho,3)}. ${canKeep?'Поправка за продолжение без паузы — '+bonus+'.':'Продолжение без паузы сейчас невозможно.'} Меньшая оценка даёт более высокий приоритет.`:descriptions[rule];
  $('queueExplain').textContent=d.reason==='Aging'?'Защита сработала раньше сравнения оценок. Задание будет закончено без дальнейших перерывов.':context;
  const indexCell=rule==='Index';
  $('tasks').innerHTML='<thead><tr><th>Задание</th><th>Ждёт, мс</th><th>Прогноз</th><th>Выполнено</th><th>Остаток</th>'+
    (indexCell?'<th>Индекс</th>':'')+'<th>Приоритет</th>'+
    (fact?'<th>Факт</th>':'')+'</tr></thead><tbody>'+queue.map(j=>{
      const ranks=j.ranks[j.progress/s.quantumMs], fallback=Math.max(1,j.forecast-j.progress);
      const estimate=conditioned ? ranks?.expected??fallback :
        !residual ? Math.max(0,j.forecast-j.progress) : !j.progress ? j.forecast :
        first.profileRemaining[j.progress/s.quantumMs]??Math.max(1,j.forecast-j.progress);
      const rank=indexCell ? ranks?.index??fallback : estimate;
      const keep=j.progress>0 && j.readyAt===d.at, score=rank-(keep?penalty:0);
      const priority=s.protect && j.wait>=s.maxWaitMs ? 'защита' :
        residual ? (Number.isFinite(score) ? fmt(score) : 'сразу') : (j.progress?'фон':'первый');
      return `<tr class="${j.id===d.id?'selected':''}"><td>${jobName(j.id)} ${keep?'<small>↻</small>':''}</td>
        <td>${integer(j.wait)}</td><td>${fmt(j.forecast)}</td><td>${integer(j.progress)}</td>
        <td>${fmt(estimate)}</td>${indexCell?`<td>${fmt(rank)}</td>`:''}<td>${priority}</td>${fact?`<td>${integer(j.service)}</td>`:''}</tr>`;
    }).join('')+'</tbody>';
  $('queueNote').textContent=`Время в мс. ↻ — можно продолжить немедленно. Квант ${s.quantumMs} мс, восстановление ${s.resumeCostMs} мс. `+
    (conditioned ? descriptions[rule]+` Разброс ошибки по калибровке ${fmt(first.errorRms,3)}.` :
      residual?'Остаток берётся по калибровке среди работ, длившихся дольше выполненной части. При её отсутствии используется оставшийся прогноз, минимум 1 мс.':'Внутри одного уровня выигрывает наименьший остаток.');
}

function drawReplay() {
  const steps=state.data.paths[state.selected];
  const {jobs,seed}=state.data.first;
  const index=Math.min(steps.length-1,Math.max(0,state.step));
  state.step=index;
  const d=steps[index], staged=isStage(state.selected);
  if(staged){
    const last=new Map();
    for(const entry of steps){
      entry.paused=entry.resume&&last.get(entry.id)<entry.at;
      last.set(entry.id,entry.end);
    }
  }
  const queue=queueAt(steps,jobs,d);
  $('step').max=steps.length; $('step').value=index+1;
  $('prev').disabled=index===0; $('next').disabled=index===steps.length-1;
  $('stepTitle').textContent=`Шаг ${integer(index+1)} из ${integer(steps.length)}`;
  $('timeLabel').textContent=`seed ${seed} · ${integer(d.at)} мс · исполнитель ${d.w}`;
  $('queueTitle').textContent=`Очередь перед выбором · ${queue.length}`;
  $('policy').value=state.selected;
  const event=$('event').value;
  const options=Object.entries(searches).filter(([id])=>steps.some(x=>isEvent(x,id)));
  $('event').replaceChildren(...options.map(([id,text])=>new Option(text,id)));
  if(options.some(([id])=>id===event)) $('event').value=event;
  $('event').hidden=$('jump').hidden=!options.length;
  drawTimeline(steps,jobs,d);
  explainMove(steps,d,queue);
  if(staged) workParts(queue,d); else intervals(queue,d);
}

$('policy').onchange=()=>{
  const step=state.step, old=state.selected;
  choose($('policy').value);
  if(!isStage(old) && !isStage(state.selected)) state.step=step;
  if(isStage(state.selected)) showGroup('stages');
  else if(isTieBreak(state.selected)) showGroup('ties');
  else if(state.mode==='ties'&&tieContext(state.selected)) drawResults();
  else if(isCohort(state.selected)) showGroup('cohorts');
  else if(state.mode==='ties') showGroup('normal');
  else if(state.mode==='cohorts' && !cohortContext(state.selected)) showGroup('normal');
  else if(state.mode==='stages' && !['FIFO','SPJF'].includes(baseName(state.selected))) showGroup('normal');
  else drawResults();
  drawReplay();
};
$('step').oninput=()=>activateStep(+$('step').value-1);
$('next').onclick=()=>activateStep(state.step+1);
$('prev').onclick=()=>activateStep(state.step-1);
$('full').onchange=$('reveal').onchange=drawReplay;
$('jump').onclick=()=>{
  const steps=state.data.paths[state.selected];
  for(let offset=1;offset<=steps.length;offset++){
    const i=(state.step+offset)%steps.length;
    if(isEvent(steps[i],$('event').value)) {activateStep(i);return;}
  }
};
$('tasks').onclick=e=>{
  const tr=e.target.closest('tr[data-id]'); if(!tr) return;
  state.inspected=+tr.dataset.id;
  const scroller=$('tasks').parentElement, top=scroller.scrollTop;
  drawReplay();
  scroller.scrollTop=top;
  if(e.detail===0) $('tasks').querySelector(`[data-id="${state.inspected}"] button`).focus({preventScroll:true});
};
$('timeline').onclick=e=>{
  const bar=e.target.closest('[data-step]');
  if(bar) activateStep(+bar.dataset.step);
};
$('timeline').onkeydown=e=>{
  if(e.key==='ArrowRight'||e.key==='ArrowLeft'){
    activateStep(state.step+(e.key==='ArrowRight'?1:-1));
    $('timeline').querySelector('[tabindex="0"]')?.focus({preventScroll:true});
  }
};
