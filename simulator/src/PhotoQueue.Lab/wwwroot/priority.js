"use strict";
const $=id=>document.getElementById(id);
const fmt=(x,n=2)=>Number(x).toLocaleString("ru-RU",{minimumFractionDigits:n,maximumFractionDigits:n});
const int=x=>fmt(x,0);
const signed=x=>(x<-.005?"−":x>=.005?"+":"")+fmt(Math.abs(x));
const ms=x=>x==null?"—":signed(x)+" мс";
const total=(xs,fn)=>xs.reduce((a,x)=>a+fn(x),0);
const mean=(xs,fn)=>xs.length?total(xs,fn)/xs.length:null;
const basic={seed:361001,jobs:10000,repetitions:1,workers:2,batchSize:10,stepMs:1,load:.97,sigma:.45,largeShare:.2,windowMs:50,block:10,irregular:false,adjacent:false};
const sets={confirm:basic,long:{...basic,seed:281001},control:{...basic,seed:321001},filter:{...basic,seed:341001},short:{...basic,seed:271001,jobs:1000},four:{...basic,seed:371001,workers:4},
  noisy:{...basic,seed:401001,sigma:.9},exact:{...basic,seed:411001,sigma:0},gap:{...basic,seed:261001,jobs:1000,stepMs:51}};
const form=$("settings");
const control=k=>form.elements.namedItem(k);
let result,stats=[],examples=[],busy=false;
const name=k=>{
  const w=result.settings.windowMs;
  return ({"Boost-1500@4000":"Boost 1500/4000","Boost-5000@6000":"Boost 5000/6000",
    BoostJob:"Boost + JobUpper",BoostNext:"Boost + NextUpper",Range:"Ранг по интервалу",RangeJob:"Ранг + JobUpper",
    "Boost-2400@6000":"Boost 2400/6000","SPJF@6000":"SPJF · 6 с",Step:"Порог по прогнозу",
    "SPJF+T":"SPJF + T","Cutoff50+T":`Cutoff${w} + T`,
    "Peak50-2T":`Peak${w} · 2T`})[k]||k;
};
function fill(settings){
  for(const [k,v] of Object.entries(settings)){
    if(typeof v==="boolean")control(k).checked=v;
    else control(k).value=String(v);
  }
  $("sample").value=Object.keys(sets).find(key=>Object.entries(sets[key]).every(([k,v])=>v===settings[k]))||"custom";
}
function current(){
  return Object.fromEntries(Object.keys(basic).map(k=>[k,typeof basic[k]==="boolean"?control(k).checked:control(k).valueAsNumber]));
}
function dirty(){
  $("sample").value="custom";
  $("status").textContent="Настройки изменились. Нажмите «Рассчитать».";
}
function remember(){
  if(!result)return;
  const query=new URLSearchParams({...result.settings,method:$("method").value,other:$("other").value});
  history.replaceState(null,"","?"+query);
}
function render(){
  const m=$("method").value,o=$("other").value;
  const a=stats.find(x=>x.key===m),b=stats.find(x=>x.key===o),s=result.settings;
  const gains=a.rows.map((r,i)=>(b.rows[i].sumMs-r.sumMs)/s.jobs);
  const win=b.mean-a.mean,shift=a.p99==null?null:a.p99-b.p99;
  $("gain").textContent=ms(win);$("gain").className=win>0?"good":win<0?"bad":"";
  $("times").textContent=`${fmt(a.mean)} против ${fmt(b.mean)} мс`;
  $("p99").textContent=ms(shift);$("p99").className=shift==null?"":shift>0?"bad":shift<0?"good":"";
  $("p99abs").textContent=a.p99==null?"Крупных снимков нет":`${fmt(a.p99)} против ${fmt(b.p99)} мс · потоков с крупными ${a.valid}`;
  $("late").textContent=int(a.late);$("lateOther").textContent=`${int(b.late)} у соперника · всего ${int(s.jobs*s.repetitions)} снимков`;
  const wins=gains.filter(x=>x>0).length,ties=gains.filter(x=>x===0).length;
  const outcome=gains.length===1 ? (ties?"Средняя задержка у обоих правил совпала.":
    `На этом потоке средняя задержка у правила «${name(win>0?m:o)}» меньше на ${fmt(Math.abs(win))} мс.`):
    `Для правила «${name(m)}» из ${gains.length} сравнений выиграно ${wins}, проиграно ${gains.length-wins-ties}, ничьих ${ties}.`;
  $("interpret").textContent=m===o?"Выбрано одно правило с обеих сторон. Для сравнения выберите другого соперника.":
    `${outcome} Изменение времени партии ${ms(a.party-b.party)}. Эти числа относятся к вашему расчёту.`;
  $("interpret").className="note"+(win<0?" warn":"");
  $("risk").textContent=m==="SPJF"?"У обычного SPJF защиты от долгого ожидания нет. Выберите Peak или одно из правил проверки, чтобы разделить причины опозданий.":
    `Уже ждали дольше 6 с при первом выборе в голове очереди — ${int(total(a.rows,r=>r.firstLate))}. Пересекли срок после обгона головы — ${int(total(a.rows,r=>r.crossings))} из ${int(total(a.rows,r=>r.deferred))} обойдённых голов.`;
  const tests=total(a.rows,r=>r.tests||0);
  if(tests)$("risk").textContent+=` Проверок ${int(tests)}, отказов от обгона ${int(total(a.rows,r=>r.refusals))}.`;
  remember();
  examples=result.examples.filter(e=>e.method===m);
  $("inspect").hidden=!examples.length;
  $("example").replaceChildren();
  examples.forEach((v,i)=>{
    const text=!v.allowed?"Отказ":v.actualMs+v.ageMs>6000?"Выход за 6 с":"Разрешён обгон";
    $("example").append(new Option(`${text} · ${v.seed} · шаг ${v.step}`,String(i)));
  });
  if(examples.length) explain();
  const max=Math.max(...stats.map(r=>r.mean));
  $("rows").innerHTML=stats.map(r=>`<tr class="${r.key===m?"active":r.key===o?"other":""}"><td><button type="button" data-method="${r.key}">${name(r.key)}</button></td><td>${fmt(r.mean)}<span class="scale"><i style="width:${r.mean*100/max}%"></i></span></td><td>${r.p99==null?"—":fmt(r.p99)}</td><td>${fmt(r.party)}</td><td>${int(r.late)}</td></tr>`).join("");
  for(const el of $("rows").querySelectorAll("button"))el.onclick=()=>{
    $("method").value=el.dataset.method;render();$("right").scrollIntoView({block:"start"});$("method").focus({preventScroll:true});
  };
}
function explain(){
  const e=examples[+$("example").value];
  const margin=6000-e.ageMs,late=e.allowed&&e.actualMs>margin;
  const boxes=[["До 6 с осталось",int(margin)+" мс"],["Оценка до старта",fmt(e.delayMs)+" мс"],["Решение",e.allowed?"Обгон":"Голова"]];
  $("timeline").innerHTML=boxes.map(([x,v])=>`<div><span>${x}</span><strong>${v}</strong></div>`).join("");
  $("explain").className="note"+(late?" warn":"");
  $("explain").textContent=e.allowed?
    `Кандидат №${e.candidate} запущен. Следующее назначение состоялось через ${int(e.actualMs)} мс. Старейший к этому моменту ждал ${int(e.actualMs+e.ageMs)} мс. ${late?"Превышение из-за ошибки оценки — "+int(e.actualMs-margin)+" мс.":"На этом шаге срок не превышен."}`:
    `Предложен №${e.candidate}, но оценка больше запаса. Сразу запущен старейший, ожидавший ${int(e.ageMs)} мс.`;
}
async function run(showResults=false){
  if(busy||!form.reportValidity())return;
  busy=true;
  const settings=current();
  $("status").textContent="Расчёт на C#…";
  for(const el of form.elements)el.disabled=true;
  try{
    const reply=await fetch("/api/priority",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(settings)});
    const data=await reply.json();
    if(!reply.ok)throw Error(data.error||"Проверьте параметры расчёта.");
    result=data;
    const methods=[...new Set(data.rows.map(r=>r.method))];
    stats=methods.map(key=>{
      const rows=data.rows.filter(r=>r.method===key),withLarge=rows.filter(r=>r.p99Ms!=null);
      return {key,rows,valid:withLarge.length,mean:mean(rows,r=>r.sumMs/r.jobs),party:mean(rows,r=>r.partyMs),
        p99:mean(withLarge,r=>r.p99Ms),late:total(rows,r=>r.late)};
    }).sort((a,b)=>a.mean-b.mean);
    for(const id of ["method","other"]){
      const requested=$(id).value||params.get(id);
      const selected=methods.includes(requested)?requested:(id==="method"?"Range":"Boost-5000@6000");
      $(id).replaceChildren(...methods.map(k=>new Option(name(k),k)));
      $(id).value=selected;
    }
    $("conditions").textContent=`${settings.repetitions>1?"Потоки":"Поток"} ${settings.seed}${settings.repetitions>1?"–"+(settings.seed+settings.repetitions-1):""} · по ${int(settings.jobs)} фото · исполнителей ${settings.workers} · ρ = ${fmt(settings.load)} · σ = ${fmt(settings.sigma)} · доля крупных ${fmt(settings.largeShare*100,0)}% · группа ${settings.batchSize} · шаг ${settings.stepMs} мс · окно ${settings.windowMs} мс · среднее по ${settings.block}${settings.irregular?" · случайные периоды":""}${settings.adjacent?" · близкие размеры":""}`;
    render();
    $("download").disabled=false;
    $("status").textContent=`Готово · правил ${methods.length} · повторов ${settings.repetitions}. Параметры сохранены в адресе страницы.`;
    if(showResults&&matchMedia("(max-width:900px)").matches)$("right").scrollIntoView({block:"start"});
  }catch(e){$("status").textContent="Расчёт не завершён. "+e.message;}
  finally{busy=false;for(const el of form.elements)el.disabled=false;}
}
function download(){
  const cfg={...result.settings};delete cfg.seed;
  const rows=result.rows.map(r=>({...cfg,...r,method:r.method.replace(/^(Cutoff|Peak)50/,(_,k)=>k+cfg.windowMs),meanMs:r.sumMs/r.jobs}));
  const keys=Object.keys(rows[0]);
  const text=[keys.join(","),...rows.map(r=>keys.map(k=>r[k]??"").join(","))].join("\r\n");
  const url=URL.createObjectURL(new Blob([text],{type:"text/csv;charset=utf-8"}));
  const a=document.createElement("a");a.href=url;a.download="PhotoQueue-priority-"+result.settings.seed+".csv";
  a.click();setTimeout(()=>URL.revokeObjectURL(url),2000);
}
$("download").onclick=download;
$("method").onchange=$("other").onchange=render;
$("example").onchange=explain;
form.onsubmit=e=>{e.preventDefault();run(true);};
for(const k of Object.keys(basic))control(k).oninput=dirty;
$("sample").onchange=()=>{
  const key=$("sample").value;
  if(!sets[key])return;
  fill(sets[key]);
  $("method").value=key==="filter"?"BoostJob":key==="long"?"NextUpper":["short","control"].includes(key)?"JobUpper":"Range";
  $("other").value=key==="short"?"Boost-1500@4000":"Boost-5000@6000";
  run();
};
$("reset").onclick=()=>{fill(basic);$("method").value="Range";$("other").value="Boost-5000@6000";run();};
async function links(){
  const items=await (await fetch("/api/reports")).json();
  for(const [route,title] of [["confirm","1 000 потоков"],["horizon","Подбор"],["benefit","Цена опозданий"],["guard","Обгоны"]]){
    if(!items.some(x=>x.path==="/series/"+route))continue;
    const a=document.createElement("a");a.href="/series/"+route;a.target="_blank";a.rel="noopener";
    a.textContent=title+" ↗";$("reports").append(a);$("reports").hidden=false;
  }
}
const initial={...basic},params=new URLSearchParams(location.search);
for(const [k,v] of Object.entries(initial)){
  const value=params.get(k);
  if(value===null)continue;
  if(typeof v==="boolean") initial[k]=value==="true";
  else if(value.trim()!==""&&Number.isFinite(+value))initial[k]=+value;
}
fill(initial);
run();
links().catch(()=>{});
