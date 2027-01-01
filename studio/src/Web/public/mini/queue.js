// Read-only analysis for the four demo policies. All actual dispatches happen
// in the existing Studio process. Only these input fields can reach choose().
export const labels=Object.freeze({
  FIFO:'FIFO','Boost-5000@6000':'Boost 5000','Boost-2400@6000':'Boost 2400',Range:'Range'
});
export const names=Object.keys(labels);
export const sizes=[10,20,50];
export const validId=id=>typeof id==='string'&&/^[0-9a-f]{32}$/.test(id);
export function requireThat(value,why){if(!value)throw Error(why)}
export const avg=xs=>xs.reduce((a,b)=>a+b,0)/xs.length;
export const arrival=(id,step)=>Math.floor((id-1)/5)*step;
export async function sha(data){
  const bytes=typeof data==='string'?new TextEncoder().encode(data):data;
  return Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)),
    b=>b.toString(16).padStart(2,'0')).join('');
}

export function sameProfile(settings,profile){
  const recipe=settings?.recipe;
  return !!recipe && ['workers','threads','collect','policy','learn','smallFirst','parallel'].every(k=>settings[k]===profile[k])
    && !settings.adaptive && ['fit','background','transparent','watermark','prefix'].every(k=>recipe[k]===profile.recipe[k])
    && recipe.versions.length===profile.recipe.versions.length
    && recipe.versions.every((v,i)=>['width','height','quality','format'].every(k=>v[k]===profile.recipe.versions[i][k]));
}

// No past timings, predicted values or result images are supplied to Studio.
// A digest compares the server-produced contract including all three outputs.
export async function verifyBatch(view,manifest,n){
  const {summary:b,files}=view;
  const check=manifest.checks[n];
  requireThat(check&&b.state==='done'&&b.total===n&&b.done===n&&files.length===n&&b.info.seed===manifest.seed&&
    b.info.pattern==='mixed'&&b.info.timingMode==='fixed'&&!b.info.training&&sameProfile(b.info.settings,manifest.profile),
    'Нужна завершённая контрольная партия с фиксированными прогнозами.');
  requireThat(files.every((p,i)=>p.id===i+1&&p.sequence===p.id&&p.state==='done'&&p.ready!=null&&
    p.ready===files[0].ready&&!p.dispatch&&!p.calibrated&&p.outputs.length===3),
    'Нарушен порядок исходников, общий допуск или профиль обработки.');
  const rows=files.map(p=>[p.id,p.name,p.bytes,p.sha256,p.width,p.height,p.format,p.prediction,p.lower,p.upper,
    p.outputs.reduce((sum,o)=>sum+o.bytes,0),p.outputs.map(o=>o.sha256).join('|')]);
  requireThat(await sha(JSON.stringify(rows))===check.contract,
    'Исходники, прогнозы, границы или полученные версии отличаются от контрольных. Сравнение остановлено.');
  return files.map(({id,prediction,lower,upper,width,height})=>({id,prediction,lower,upper,large:width*height>=4000000}));
}

function rank(method,t){
  if(method==='FIFO')return t.arrival;
  const scale=method==='Boost-5000@6000'?5000:2400;
  const x=t.prediction/scale;
  const base=t.arrival+scale*(x<1e-7?Math.log(t.prediction)-Math.log(scale)-x/2:Math.log(1-Math.exp(-x)));
  if(method!=='Range')return base;
  const a=Math.log(t.lower),b=Math.log(t.upper);
  const fraction=t.upper<=250?1:t.lower>=250?0:b===a ? .5 : Math.min(1,Math.max(0,(Math.log(250)-a)/(b-a)));
  return base-8000*fraction;
}

function tickets(input,step,method){
  requireThat(names.includes(method)&&[0,600].includes(step),'Неизвестный метод или режим допуска.');
  return input.map(({id,prediction,lower,upper})=>{
    const t={id,prediction,lower,upper,arrival:arrival(id,step)};
    return {...t,rank:rank(method,t)};
  });
}
function choose(method,q,now){
  if(method==='FIFO')return [0,'fifo'];
  if(now-q[0].arrival>=6000)return [0,'aging'];
  let best=0;
  for(let i=1;i<q.length;i++)if(q[i].rank<q[best].rank)best=i;
  return [best,'rank'];
}

export function metrics(trace){
  const large=trace.filter(x=>x.large);
  return {mean:avg(trace.map(x=>x.end-x.arrival)),duration:Math.max(...trace.map(x=>x.end)),
    largeWait:large.length?avg(large.map(x=>x.start-x.arrival)):null};
}

// Validate the real choices at the recorded start instants. Do not substitute
// a simulated start time, since machine load can change the protection branch.
export function checkActual(input,method,step,trace,summary){
  const jobs=tickets(input,step,method),q=[],free=[0,0],service=[];
  requireThat(trace.length===input.length&&summary?.method===method,'Неполный журнал фактических назначений.');
  let next=0;
  for(const [i,x] of trace.entries()){
    while(next<jobs.length&&jobs[next].arrival<=x.start)q.push(jobs[next++]);
    const bad='Расхождение с журналом '+labels[method]+' на назначении № '+(i+1)+'.';
    requireThat(q.length&&x.order===i+1&&x.queue===q.length&&[1,2].includes(x.worker)&&
      Number.isSafeInteger(x.start)&&Number.isSafeInteger(x.end)&&x.end>=x.start&&x.start>=free[x.worker-1]&&
      (!i||x.start>=trace[i-1].start),bad);
    const [pos,reason]=choose(method,q,x.start);
    const [t]=q.splice(pos,1);
    requireThat(t.id===x.id&&pos===x.position&&reason===x.reason&&t.arrival===x.arrival&&
      t.prediction===x.prediction&&t.lower===x.lower&&t.upper===x.upper&&input[x.id-1].large===x.large&&
      Math.abs(t.rank-x.rank)<1e-6,bad);
    service[x.id-1]=x.end-x.start;
    free[x.worker-1]=x.end;
  }
  const m=metrics(trace);
  requireThat(m.mean===summary.mean&&m.duration===summary.duration&&m.largeWait===summary.largeWait,
    'Сводка и журнал расходятся для '+labels[method]+'.');
  return service;
}

// Same event and worker tie order as Scheduling.Experiment.Run. Only after
// committing a choice can its observed service duration affect the simulation.
export function replay(input,service,method,step){
  const jobs=tickets(input,step,method),q=[],free=[0,0],trace=[];
  let next=0;
  while(trace.length<jobs.length){
    let now=Math.min(...free);
    if(!q.length)now=Math.max(now,jobs[next].arrival);
    while(next<jobs.length&&jobs[next].arrival<=now)q.push(jobs[next++]);
    for(let w=0;w<2&&q.length;w++){
      if(free[w]>now)continue;
      const [position,reason]=choose(method,q,now);
      const [t]=q.splice(position,1);
      const ms=service[t.id-1];
      requireThat(Number.isSafeInteger(ms)&&ms>=0,'В журнале отсутствует длительность снимка.');
      free[w]=now+ms;
      trace.push({...t,order:trace.length+1,worker:w+1,queue:q.length+1,position,reason,
        large:input[t.id-1].large,start:now,end:free[w]});
    }
  }
  return {trace,...metrics(trace)};
}
export function firstDifference(left,right){
  return left.findIndex((x,i)=>x.id!==right[i].id)+1;
}
export function paired(input,vectors,methods,step){
  // Equal weight per source vector. Each method sees every recorded vector.
  const runs=Object.entries(vectors).map(([source,service])=>({source,
    rows:Object.fromEntries(methods.map(m=>[m,replay(input,service,m,step)]))}));
  const summary=methods.map(method=>({
    method,mean:avg(runs.map(r=>r.rows[method].mean)),duration:avg(runs.map(r=>r.rows[method].duration)),
    largeWait:avg(runs.map(r=>r.rows[method].largeWait)),
    equal:runs.filter(r=>!firstDifference(r.rows.Range.trace,r.rows[method].trace)).length
  }));
  return {step,runs,summary};
}
