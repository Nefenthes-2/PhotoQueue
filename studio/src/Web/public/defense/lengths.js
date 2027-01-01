'use strict';
globalThis.Prefixes=(()=>{
 const ensure=(ok,why)=>{if(!ok)throw new Error(why)};
 function plan(series,n){
   ensure(Object.hasOwn(series.data,n),'Размер не предусмотрен в проверке.');
   return {scenario:{...series.scenario,count:n},policies:series.names,measure:false};
 }
 function metrics(series,n,actual){
   const rec=series.data[n],input=actual||rec.rows;
   const totals=series.names.map(m=>{
     const block=input[m],gains=block.map((r,k)=>r[0]-input.Range[k][0]);
     const mean=block.reduce((a,x)=>a+x[0],0)/block.length/n;
     const span=block.reduce((a,x)=>a+x[1],0)/block.length;
     return {m,mean,span,gain:gains.reduce((a,b)=>a+b)/block.length/n,
        wins:gains.filter(d=>d>0).length,ties:gains.filter(d=>d===0).length,ci:rec.ci[m]};
   });
   return totals.sort((a,b)=>a.mean-b.mean);
 }
 function verify(series,n,r,csv){
   const settings=plan(series,n),ref=series.data[n].rows;
   const rows=Object.fromEntries(series.names.map(m=>[m,[]]));
   const s=settings.scenario, names=series.names,count=s.repeats*names.length;
   ensure(r.state==='done'&&r.completed===count&&r.total===count,'Серия незавершена.');
   ensure(!r.plan.measure&&!r.plan.batchId&&Object.entries(s).every(([k,v])=>v===r.plan.scenario[k]),'Условия отличаются.');
   ensure(r.results.length===names.length&&r.plan.policies.join('|')===names.join('|'),'Другой состав методов.');
   const lines=csv.replace(/^\uFEFF/,'').trim().split(/\r?\n/);
   const fields=lines.shift().split(',');
   ensure(lines.length===count,'Неверное число строк.');
   for(const line of lines){
     const columns=line.split(',').map(t=>t.replace(/^"|"$/g,''));
     const get=k=>columns[fields.indexOf(k)];
     const num=k=>{let v=get(k);ensure(v&&Number.isFinite(+v),'Пропуск в столбце '+k);return +v};
     const m=get('method'),i=num('iteration')-1;
     ensure(names.includes(m)&&Number.isInteger(i)&&i>=0&&i<s.repeats&&!rows[m][i]&&num('seed')===s.seed+i&&
       num('count')===n&&num('workers')===s.workers&&get('source')==='synthetic','Ошибка в идентификаторах.');
     const row=[num('mean_ms')*n,num('duration_ms'),num('large')];
     ensure(row.every((x,j)=>Math.abs(x-ref[m][i][j])<1e-6),'Расхождение на потоке '+(s.seed+i)+' у '+m+'.');
     rows[m][i]=row.map(Math.round);
   }
   const result=metrics(series,n,rows);
   for(const item of result){
     const from=r.results.find(x=>x.method===item.m);
     ensure(from&&Math.abs(from.mean-item.mean)<1e-6&&Math.abs(from.duration-item.span)<1e-6,'Расхождение в итогах.');
   }
   return result;
 }
 return {metrics,plan,verify};
})();
