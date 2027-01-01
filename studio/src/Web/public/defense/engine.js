// Identical validation in the browser and in the unattended cross-check.
'use strict';
globalThis.ControlAudit = (() => {
  const check = (v, msg) => { if (!v) throw Error(msg); };
  const average = a => a.reduce((x, y) => x + y, 0) / a.length;
  const target = 'Range', base = 'SPJF+T';
  function metrics(mode, rows) {
    const data = mode.methods, all = rows || Object.fromEntries(Object.entries(data).map(([m,z]) => [m,z.rows]));
    const out = Object.keys(data).map(name => {
      const r=all[name], gains=r.map(([sum],i)=>(sum-all[target][i][0])/mode.scenario.count);
      const duration=average(r.map(a=>a[2])), mean=average(r.map(a=>a[0]))/mode.scenario.count;
      const p99=average(r.map(a=>a[1]));
      const gap=average(r.map((a,i)=>a[1]-all[base][i][1]));
      const delta=average(gains), wins=gains.filter(x=>x>0).length, losses=gains.filter(x=>x<0).length;
      return {name, mean, duration, p99, gap, delta, wins, losses, ties:r.length-wins-losses, gains, pct:100*delta/mean,
        ci:data[name].ci,risk:data[name].risk,example:data[name].example};
    });
    return out.sort((a,b)=>a.mean-b.mean);
  }
  function verify(mode, report, csv) {
    check(report.state === 'done', 'Запуск ещё не завершён.');
    const {scenario:s,methods} = mode, names = Object.keys(methods);
    const plan = report.plan;
    check(plan && !plan.measure && !plan.batchId && Object.entries(s).every(([k,v])=>v===plan.scenario[k]),
          'Параметры запуска отличаются от протокола.');
    check(plan.policies.length===names.length && names.every(m=>plan.policies.includes(m)),
          'Набор методов отличается от протокола.');
    const total = s.repeats * names.length;
    check(report.completed===total && report.total===total,'Неполная серия расчётов.');
    const lines=csv.replace(/^\uFEFF/,'').trim().split(/\r?\n/);
    const columns=lines.shift().split(',');
    check(lines.length===total, 'В журнале есть пропуски или дубли.');
    const rows = Object.fromEntries(names.map(m=>[m,[]]));
    for (const line of lines) {
      // Only numeric fields and a fixed set of policy names without commas are allowed.
      const fields=line.split(',').map(x=>x.replace(/^"|"$/g,''));
      const read=k=>fields[columns.indexOf(k)];
      const num=k=>{const x=read(k);check(x && Number.isFinite(+x),'Нет поля '+k);return +x;};
      const name=read('method'), i=num('iteration')-1, label=name+' / '+(s.seed+i);
      check(names.includes(name) && Number.isInteger(i) && i>=0 && i<s.repeats && !rows[name][i] &&
        read('source')==='synthetic' && num('workers')===s.workers && num('seed')===s.seed+i &&
        num('count')===s.count, 'Неверная строка '+label);
      const got=[num('mean_ms')*s.count,num('p99_large_wait_ms'),num('duration_ms'),num('large'),num('max_wait_ms')];
      const ref=methods[name].rows[i];
      check(got.every((x,j)=>Math.abs(x-ref[j])<1e-6),'Расхождение в журнале '+label+'. Сравнивать с архивом пока нельзя.');
      rows[name][i]=got.map(Math.round);
    }
    const result = metrics(mode,rows);
    check(report.results?.length===names.length, 'Сводка не заполнена.');
    for (const item of result) {
      const r = report.results.find(z=>z.method===item.name);
      check(r && Math.abs(r.mean-item.mean)<1e-6 && Math.abs(r.largeP99-item.p99)<1e-6 &&
        Math.abs(r.duration-item.duration)<1e-6,'Расхождение в сводке '+item.name);
    }
    return result;
  }
  function share(c) {
    if (c.upper <= 250) return 1;
    if (c.lower >= 250) return 0;
    return (Math.log(250)-Math.log(c.lower))/(Math.log(c.upper)-Math.log(c.lower));
  }
  function plan(mode) {
    return {scenario:mode.scenario,policies:Object.keys(mode.methods),measure:false};
  }
  return {verify,metrics,plan,share};
})();
