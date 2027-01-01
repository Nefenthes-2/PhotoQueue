import type {Overview,Photo} from './types'

// Backtest for old, immutable batches. This never updates the stored queue
// prediction, its interval or the ordering used in an experiment.
export type Reading={ms:number,source:string,observations:number,first:boolean,repeat:boolean,scale?:number}
export type Audit={values:Map<number,Reading>,previous:boolean,mae:number,before:number,baseError:number,count:number,first:number,hits:number}
export const reasonLabels:Record<string,string>={
  cold:'Запуск процесса', initial:'Без истории', reference:'Тот же файл', unconfirmed:'Проверка скорости',
  similar:'Похожие файлы', live:'Текущая партия', learned:'Калибровка', corrected:'Поправка по скорости'
}
export function previousBatch(list:Overview[],b:Overview){
  const cfg=b.info.settings
  const created=Date.parse(b.info.created)
  return list.filter(a=>{
    const v=a.info.settings
    return a.info.id!==b.info.id&&a.state==='done'&&a.done>=v.workers+4&&!a.info.recovered&&
      Date.parse(a.info.created)+a.elapsed<created&&(a.info.seed==null)===(b.info.seed==null)&&
      v.workers===cfg.workers&&v.threads===cfg.threads&&v.recipe.fit===cfg.recipe.fit&&
      v.recipe.transparent===cfg.recipe.transparent&&v.recipe.watermark===cfg.recipe.watermark&&
      JSON.stringify(v.recipe.versions)===JSON.stringify(cfg.recipe.versions)
  }).sort((a,b)=>Date.parse(b.info.created)-Date.parse(a.info.created))[0]
}
const median=(values:number[])=>{
  const arr=values.slice().sort((a,b)=>a-b)
  return (arr[Math.floor(arr.length/2)]+arr[Math.floor((arr.length-1)/2)])/2
}
const bounded=(x:number,lo:number,hi:number)=>Math.max(lo,Math.min(x,hi))
const actual=(p:Photo)=>Math.max(1,p.end!-p.start!)
const fill=(p:Photo)=>Math.min(p.width,p.height)/Math.max(p.height,p.width)
const distance=(p:Photo,q:Photo)=>.65*Math.abs(Math.log(p.width*p.height/(q.width*q.height)))+
  Math.abs(Math.log((p.bytes+20000)/(q.bytes+20000)))+2*Math.abs(fill(p)-fill(q))+(p.format===q.format?0:1.75)
const initial=(p:Photo)=>p.basePrediction??p.prediction
function nearest(p:Photo,rows:Photo[]){
  if(!rows.length)return initial(p)
  const near=rows.map(q=>({q,d:distance(p,q)})).sort((a,b)=>a.d-b.d).slice(0,5)
  let sum=0,total=0
  for(const {q,d} of near){
    const w=1/(.25+d)**2
    sum+=w*actual(q)*bounded(initial(p)/initial(q),.6,1.8)
    total+=w
  }
  return sum/total
}
function workerFirst(rows:Photo[]){
  const seen=new Set<number>()
  return rows.filter(p=>{const first=!seen.has(p.worker);seen.add(p.worker);return first})
}
function summarize(files:Photo[],values:Map<number,Reading>,previous:boolean):Audit{
  let base=0,before=0,after=0,first=0,hits=0,count=0
  for(const p of files){
    const reading=values.get(p.id)
    if(!reading||p.state!=='done'||p.end==null||p.start==null)continue
    count++
    if(reading.first)first++
    if(reading.repeat)hits++
    const elapsed=p.end-p.start
    base+=Math.abs(initial(p)-elapsed)
    before+=Math.abs(p.prediction-elapsed)
    after+=Math.abs(reading.ms-elapsed)
  }
  return {values,previous,count,first,hits,baseError:base/Math.max(1,count),before:before/Math.max(1,count),mae:after/Math.max(1,count)}
}
export function storedReadings(files:Photo[]){
  const values=new Map<number,Reading>()
  for(const p of files)if(p.dispatch)values.set(p.id,p.dispatch)
  return summarize(files,values,false)
}
export function backtest(files:Photo[],previous:Photo[],gapMs:number){
  const ordered=(a:Photo,b:Photo)=>a.order-b.order
  const prior=previous.filter(p=>p.state==='done'&&p.end!=null&&p.start!=null).sort(ordered)
  const cold=workerFirst(prior)
  const history=prior.filter(p=>p.dispatch?!p.dispatch.first:!cold.includes(p))
  const possibleStartup=cold.filter(p=>p.dispatch?p.dispatch.first:history.length&&actual(p)>2*median(history.map(actual)))
  const shots=files.filter(p=>p.start!=null&&p.order>0).sort(ordered)
  const firsts=workerFirst(shots)
  const values=new Map<number,Reading>()
  // A completion in the same integer millisecond is deliberately ignored.
  const earlier:{p:Photo,reference:number}[]=[]
  for(const p of shots){
    const ready=earlier.filter(o=>o.p.end!<p.start!).sort((a,b)=>a.p.end!-b.p.end!).slice(-8)
    const first=firsts.includes(p)
    const same=history.filter(q=>q.sha256&&q.sha256===p.sha256)
    const startup=first&&gapMs>60000&&possibleStartup.length>0
    const reference=same.length?median(same.map(actual)):nearest(p,history.length?history:ready.map(o=>o.p))
    const speed=history.length&&ready.length>=2?bounded(median(ready.map(o=>actual(o.p)/o.reference)),.2,5):1
    const ms=startup?median(possibleStartup.map(actual)):reference*speed
    const source=startup?'cold':same.length?'reference':history.length?'similar':ready.length?'live':'initial'
    values.set(p.id,{ms,source,observations:ready.length,first,repeat:!startup&&same.length>0})
    // The target duration can affect only subsequent jobs and is unavailable
    // until its end time. The first assignments are excluded from adaptation.
    if(!first&&p.state==='done'&&p.end!=null)earlier.push({p,reference})
  }
  return summarize(files,values,history.length>0)
}
