'use strict';

// Одна точка может соответствовать нескольким совпадающим методам.
// Сортировка и проверка ограничения проводятся до округления для вывода.
function compareWaitLimits(rows, baseline, allowance) {
  if (typeof allowance !== 'number' || !(allowance>=0)) throw new RangeError('Допуск не может быть отрицательным.');
  const measured=rows.filter(r=>Number.isFinite(r.mean)&&Number.isFinite(r.p99));
  const base=measured.find(r=>r.method===baseline);
  if (!base) return null;
  const limit=base.p99+allowance;
  const points=[], frontier=[];
  let feasible=0, best=null;
  for (const r of measured.sort((a,b)=>a.p99-b.p99 || a.mean-b.mean)) {
    if(r.p99<=limit) feasible++;
    const previous=points.at(-1);
    if(previous && r.mean===previous.mean && r.p99===previous.p99){
      previous.methods.push(r.method);
      continue;
    }
    const p={mean:r.mean,p99:r.p99,methods:[r.method]};
    points.push(p);
    if(!frontier.length || p.mean<frontier.at(-1).mean){
      frontier.push(p);
      if(p.p99<=limit) best=p;
    }
  }
  const preferred=best.methods.includes(baseline) ? baseline : best.methods[0];
  return {points,frontier,limit,feasible,best,preferred};
}

function drawFrontier(rows,base,chosen){
  const selection=$('waitLimit').value;
  const custom=selection==='custom';
  $('extraWait').hidden=!custom;
  const field=$('customWait');
  const allowance=custom?field.valueAsNumber:selection==='any'?Infinity:Number(selection);
  const missing=base.p99==null;
  const invalid=custom && (!field.checkValidity()||!Number.isFinite(allowance));
  $('waitLimit').disabled=field.disabled=missing;
  $('waitMessage').textContent=missing?'В повторах нет крупных снимков. Оценить ограничение на P99 нельзя.':
    invalid?'Укажите допустимое увеличение P99 в миллисекундах от 0 до 1 000 000.':'';
  $('waitMessage').hidden=!(missing||invalid);
  $('tradeoffBody').hidden=missing||invalid;
  if(missing||invalid) return;

  const {points,frontier,limit,feasible,best,preferred}=compareWaitLimits(rows,base.method,allowance);
  const names=best.methods.join(' / ');
  const savings=base.mean-best.mean;
  const precision=custom?Math.min(6,Math.max(3,(field.value.split('.')[1]?.length||0)+1)):1;
  const budget=Number.isFinite(limit)?`P99 ≤ ${fmt(limit,precision)} мс`:'Без ограничения P99';
  $('waitTitle').textContent=names;
  $('waitNumbers').textContent=`${fmt(best.mean)} мс до готовности · P99 ${fmt(best.p99,precision)} мс`;
  $('waitOutcome').textContent=`${budget}. Подходят ${feasible} из ${rows.length}. `+
    (savings===0?'Улучшения средней задержки к базе нет.':`Выигрыш к ${base.method} составляет ${sign(savings)} мс.`);
  const chosenWins=best.methods.includes(chosen.method);
  $('useBest').disabled=chosenWins;
  $('useBest').textContent=chosenWins?'Уже выбран':`Выбрать ${preferred} ↑`;
  $('useBest').dataset.method=preferred;
  const n=base.trials.filter(r=>r.p99!=null).length;
  $('waitNote').textContent=`Сравниваются только методы из видимой таблицы. P99 усреднён по повторам с крупными работами (${n} из ${base.trials.length}). `+
    (state.mode==='stages'?'Паузы входят в ожидание. ':'')+
    'Сравниваем до округления. При равных средних выбираем меньший P99. Полное совпадение показателей даёт общую точку. '+
    'Это выбор по уже рассчитанным данным. Для нового потока результат нужно проверить отдельно.';
  $('waitPlot').innerHTML=waitPlot({points,frontier,limit,best},chosen.method);
  const s=state.data.settings;
  $('validationLink').hidden=$('validationHelp').hidden || state.mode!=='cohorts' || base.method!=='SPJF+T' ||
    s.example!=='stream' || s.workers!==2 || s.batchSize!==10 || s.load!==0.97 || s.sigma!==0.45 ||
    s.repetitions!==30 || s.jobs!==1000 || s.seed!==161001 || s.coverage!==0.9 || s.calibrationCount!==2000 ||
    s.maxWaitMs!==3000 || s.largeShare!==0.2 || s.irregularArrivals || s.adjacentSizes || s.batchStepMs>0;
}

function waitPlot({points,frontier,limit,best},selected){
  // По горизонтали допустимый P99. Ступени дают достижимый минимум
  // при каждом значении ограничения, без интерполяции между методами.
  const extent=key=>{
    const a=points.map(p=>p[key]);
    const lo=Math.min(...a), hi=Math.max(...a);
    if(lo===hi) return [Math.max(0,lo-1),lo+1];
    return [lo,hi];
  };
  const [x0,x1]=extent('p99'), [y0,y1]=extent('mean');
  const X=value=>94+(value-x0)/(x1-x0)*398;
  const Y=value=>182-(value-y0)/(y1-y0)*135;
  const lineX=X(Math.min(limit,x1));
  const ticks=([a,b])=>[a,a+(b-a)/2,b].map(n=>[n,fmt(n,b-a<3?2:b-a<30?1:0)]);
  const grid=ticks([y0,y1]).map(([v,label])=>`<path d="M94 ${Y(v)}H492"/>
    <text x="81" y="${Y(v)+5}" text-anchor="end">${label}</text>`).join('')+
    ticks([x0,x1]).map(([v,label])=>`<path d="M${X(v)} 47V182"/>
      <text x="${X(v)}" y="206" text-anchor="middle">${label}</text>`).join('');
  const steps=frontier.map((p,i)=>(i?'H':'M')+X(p.p99)+(i?'V':' ')+Y(p.mean)).join('')+'H492';
  const dot=p=>{
    const style=p===best?'best':p.p99<=limit?'eligible':'above';
    const title=`${p.methods.join(' / ')} · до готовности ${fmt(p.mean)} мс · P99 ${fmt(p.p99)} мс`;
    return `<circle class="${style}" cx="${X(p.p99)}" cy="${Y(p.mean)}" r="${p===best?7:5}"><title>${title}</title></circle>`;
  };
  const focus=points.find(p=>p.methods.includes(selected));
  return `<svg viewBox="0 0 568 239" role="img" aria-label="Минимальная средняя задержка при разных ограничениях на P99">
    <text class="axis" x="6" y="19">Средняя задержка, мс</text>
    <text class="axis" x="562" y="233" text-anchor="end">P99 ожидания крупных, мс</text>
    <rect x="94" y="47" width="${Math.max(0,lineX-94)}" height="135" fill="#eaf7f4"/>
    <g class="grid">${grid}</g>
    ${limit<=x1?`<path d="M${lineX} 34V188" stroke="#246054" stroke-dasharray="4 4"/>`:''}
    <path d="${steps}" stroke="#08796c" fill="none" stroke-width="2.5"/>
    ${points.filter(p=>p!==best).map(dot).join('')}${dot(best)}
    ${focus?`<circle cx="${X(focus.p99)}" cy="${Y(focus.mean)}" r="10.5" fill="none" stroke="#183754" stroke-width="2" pointer-events="none"/>`:''}
    </svg>`;
}

if(typeof module!=='undefined') module.exports={compareWaitLimits};
