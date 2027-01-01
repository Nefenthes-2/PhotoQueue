import {useCallback,useEffect,useMemo,useRef,useState} from 'react'
import {ArrowLeft,ChartNoAxesCombined,ChevronRight,CloudUpload,Download,FileDown,FileImage,FlaskConical,GalleryHorizontalEnd,ListFilter,Pause,Play,Plus,RefreshCw,Search,Square} from 'lucide-react'
import {active,api,asset,date,demo,folderLabel,generateList,mb,message,method,navigate,notice,num,path,reasons,syncTransfer,terminal,time,upload} from './api'
import {Confirm,Gantt,Loading,Modal,Notice,Pager,Progress,Select,Spinner,Status} from './shared'
import type {Details,Manifest,Overview,Photo,Resource,Source} from './types'
import type {Draft} from './Studio'
import {fits,formats} from './settings'
import {backtest,previousBatch,reasonLabels,storedReadings,type Audit,type Reading} from './audit'
import {ExampleCompare,ExampleRepeat} from './Showcase'

async function batchFiles(b:Overview,signal:AbortSignal){
  const files:Photo[]=[]
  for(let page=0;page*200<b.total;page++){
    const part=await api<Details>(path(b.info.id)+'?size=200&page='+page,'GET',undefined,signal)
    files.push(...part.files)
  }
  return files
}

function useAudit(d?:Details){
  const [result,set]=useState<Audit>()
  const b=d?.summary
  useEffect(()=>{
    set(undefined)
    if(!b||!d||b.state!=='done'||!b.done||b.info.recovered)return
    const saved=b.info.settings.adaptive===true
    if(!saved&&(b.info.timingMode==='fixed'||b.info.seed!=null||b.info.training||b.info.settings.adaptive===false||b.done<4))return
    const controller=new AbortController(),signal=controller.signal
    async function read(batch:Overview,view:Details){
      const current=view.timeline.length===batch.done?view.timeline:await batchFiles(batch,signal)
      if(saved){
        if(!signal.aborted)set(storedReadings(current))
        return
      }
      const list=await api<Overview[]>('/batches','GET',undefined,signal)
      const previous=previousBatch(list,batch)
      const prior=previous?await batchFiles(previous,signal):[]
      const gap=previous?Date.parse(batch.info.created)-Date.parse(previous.info.created)-previous.elapsed:Infinity
      if(!signal.aborted)set(backtest(current,prior,gap))
    }
    void read(b,d).catch(()=>{})
    return ()=>controller.abort()
  },[b?.info.id,b?.state,b?.done])
  return result
}

function TimingComparison({report,live}:{report:Audit,live:boolean}){
  return <div className="timingSummary">
    <div><b>{live?'Прогноз до старта':'Проверка по журналу'}</b>
      <small>{live?'Для выбора снимка планировщик видел прогноз при допуске. После выбора сервер уточнял время перед запуском. Это уточнение не меняло ранг.':
        'В этой партии использовался начальный прогноз. Вторая оценка рассчитана позже, только по данным, доступным до старта каждого файла. Она не влияла на очередь.'}</small>
      <small>Файлов в расчёте — {num(report.count)}. Совпадений с прошлыми замерами — {num(report.hits)}. {report.first?((live?'Холодных стартов — ':'Первых заданий исполнителей — ')+report.first+'.'):''}</small>
    </div>
    <div className="timingError"><small>Средняя абсолютная ошибка</small>
      <b>{time(report.before)} → {time(report.mae)}</b><small>При допуске → {live?'перед стартом':'по журналу'}</small>
      {live&&<small>Ошибка начальной формулы — {time(report.baseError)}</small>}
    </div>
  </div>
}

function Spark({data,title,format}:{data:number[],title:string,format:(v:number)=>string}){
  const max=Math.max(1,...data)
  const points=data.map((y,i)=>i/Math.max(1,data.length-1)*240+','+(48-45*y/max)).join(' ')
  return <div className="spark"><small>{title}</small><b>{data.length?format(data.at(-1)!):'—'}</b>
    <svg viewBox="0 0 240 50" preserveAspectRatio="none" aria-label={title}>
      <polygon points={'0,50 '+points+' 240,50'} fill="currentColor" opacity=".09"/>
      <polyline points={points} fill="none" stroke="currentColor" strokeWidth="2" vectorEffect="non-scaling-stroke" />
    </svg>
    <small>Пик {data.length?format(Math.max(...data)):'—'}</small>
  </div>
}
function Monitor({data}:{data:Resource[]}){
  return <div className="sparks">
    <Spark data={data.map(p=>p.cpu)} title="CPU" format={x=>num(x,1)+'%'}/>
    <Spark data={data.map(p=>p.memory)} title="Память" format={mb}/>
    <Spark data={data.map(p=>p.bytesPerSec)} title="Загрузки всего сервера" format={x=>mb(x)+'/с'}/>
    <Spark data={data.map(p=>p.waiting)} title="В очереди" format={x=>num(x)}/>
  </div>
}
function Stages({photo:p}:{photo:Photo}){
  if(!p.times||p.state!=='done'||p.end==null||p.start==null)return null
  const {startupMs,decodeMs,previewMs,renderMs,verifyMs}=p.times
  const rest=Math.max(0,p.end-p.start-startupMs-decodeMs-previewMs-renderMs-verifyMs)
  return <><h3>Из чего сложилось время обработки</h3>
    <div className="detailList">
      {startupMs>0&&<div><span>Запуск процесса до готовности</span><b>{time(startupMs)}</b></div>}
      <div><span>Декодирование и цвет</span><b>{time(decodeMs)}</b></div>
      <div><span>Превью WebP</span><b>{time(previewMs)}</b></div>
      <div><span>Создание и запись версий</span><b>{time(renderMs)}</b></div>
      <div><span>Проверка и SHA-256</span><b>{time(verifyMs)}</b></div>
      <div><span>Обмен с процессом и прочие расходы</span><b>{time(rest)}</b></div>
    </div></>
}
function Inspect({photo,summary,close,reading}:{photo:Photo,summary:Overview,close:()=>void,reading?:Reading}){
  const deviation=(ms:number)=>(ms>0?'+':ms<0?'−':'')+time(Math.abs(ms))
  const [v,set]=useState(1)
  const [compare,toggle]=useState(true)
  const [slider,move]=useState(50)
  const id=summary.info.id
  const p=photo
  const chosen=p.outputs[v-1]
  return <Modal title={p.name} close={close} wide footer={<>
      <button onClick={close}>Закрыть</button>
      {chosen&&<a className="btn primary" href={asset(id,p.id,v)+'?download=true'}><Download/>Скачать {formats[chosen.format]}</a>}
    </>}>
    {chosen&&<>
      <div className="row spread wrap">
        <Select label="Выходная версия" value={String(v)} onChange={s=>set(+s)}
          options={Object.fromEntries(p.outputs.map(x=>[x.version,'№ '+x.version+' · '+x.width+' × '+x.height+' · '+formats[x.format]+' · '+mb(x.bytes)]))}/>
        <button className={'small'+(compare?' selected':'')} onClick={()=>toggle(!compare)}><GalleryHorizontalEnd/>{compare?'До и после':'Сравнить'}</button>
      </div>
      <div className="compare">
        <img src={asset(id,p.id,v)} alt="Готовая версия"/>
        {compare&&<>
          <div className="before" style={{clipPath:'inset(0 '+(100-slider)+'% 0 0)'}}><img src={asset(id,p.id,'source')} alt="Исходник"/></div>
          <div className="divider" style={{left:slider+'%'}}/>
          <b className="beforeName">До</b><b className="afterName">После</b>
          <input type="range" min={0} max={100} value={slider} onChange={e=>move(+e.target.value)} aria-label="Граница сравнения"/>
        </>}
      </div>
      <small>Исходник {p.width} × {p.height} · {mb(p.bytes)} · {fits[summary.info.settings.recipe.fit]}</small>
    </>}
    {p.error&&<Notice error={p.error}/>}
    <div className="row spread"><h3>Решение планировщика</h3><Status state={p.state}/></div>
    <div className="detailList">
      <div><span>Алгоритм</span><b>{method(summary.info.settings.policy)}</b></div>
      {p.reason&&<>
        <div><span>Причина выбора</span><b>{reasons[p.reason]}</b></div>
        <div><span>Назначение · исполнитель</span><b>№ {p.order} · № {p.worker}</b></div>
        <div><span>Позиция в очереди</span><b>{p.position+1} из {p.queue}</b></div>
        <div><span>Ключ выбора в очереди</span><b>{num(p.rank!,2)}</b></div>
        <div><span>Время выбора и удаления</span><b>{num(p.decisionUs,2)} мкс</b></div>
      </>}
      {p.ready!=null&&<>
        <div><span>Модель при допуске</span><b>{p.admissionSource?reasonLabels[p.admissionSource]:p.calibrated?'Регрессия по истории':'Начальная оценка'}</b></div>
        {p.basePrediction!=null&&<div><span>Начальная формула</span><b>{time(p.basePrediction)}</b></div>}
        <div><span>Прогноз для очереди и интервал</span><b>{time(p.prediction)} · от {num(p.lower,1)} до {num(p.upper,1)} мс</b></div>
        {reading&&<>
          <div><span>{p.dispatch?'Уточнение после выбора':'Проверка по журналу'}</span><b>{time(reading.ms)} · {reasonLabels[reading.source]}</b></div>
          <div><span>Недавних замеров до старта</span><b>{reading.observations}</b></div>
          {reading.source==='unconfirmed'&&<div><span>Начальная оценка</span><b>Ожидание трёх новых замеров</b></div>}
          {reading.source!=='unconfirmed'&&reading.scale!=null&&reading.scale!==1&&<div><span>Поправка к опорной оценке</span><b>{num(reading.scale,2)} ×</b></div>}
        </>}
        <div><span>Приём в очередь</span><b>{time(p.ready)}</b></div>
        {p.start!=null&&<div><span>Ожидание</span><b>{time(p.start-p.ready)}</b></div>}
        {p.start!=null&&p.end!=null&&<><div><span>Обработка</span><b>{time(p.end-p.start)}</b></div>
          {p.state==='done'&&<div><span>От допуска до готовности</span><b>{time(p.end-p.ready)}</b></div>}
          {p.state==='done'&&<div><span>Факт минус прогноз при допуске</span><b>{deviation(p.end-p.start-p.prediction)} · {num((p.end-p.start)/p.prediction,2)} ×</b></div>}
          {p.state==='done'&&reading&&<div><span>{p.dispatch?'Факт минус уточнение до старта':'Факт минус оценка по журналу'}</span><b>{deviation(p.end-p.start-reading.ms)}</b></div>}</>}
      </>}
    </div>
    <Stages photo={p}/>
    {chosen&&<details><summary>SHA-256 версии</summary><code>{chosen.sha256}</code></details>}
  </Modal>
}

// Pairwise comparisons assess ranking independently of a common error in scale.
// Compare completed files only. The first job per worker may include startup.
function checkRanks(photos:Photo[]){
  const visited=new Set<number>()
  const warm=photos.filter(p=>{const seen=visited.has(p.worker);visited.add(p.worker);return seen})
  const durations=warm.map(p=>p.end!-p.start!)
  let correct=0,compared=0
  for(let i=1;i<warm.length;i++)for(let j=0;j<i;j++){
    const forecast=warm[i].prediction-warm[j].prediction
    const actual=durations[i]-durations[j]
    if(!forecast||!actual)continue
    if((forecast<0)===(actual<0))correct++
    compared++
  }
  return {warm,correct,compared}
}

function ForecastSummary({d}:{d:Details}){
  const [values,set]=useState<Photo[]>([])
  const b=d.summary
  const id=b.info.id
  const {warm,correct,compared}=useMemo(()=>checkRanks(values),[values])
  useEffect(()=>{
    const stop=new AbortController()
    async function read(){
      // The timeline already includes every assignment in most batches.
      const recent=d.timeline.filter(x=>x.state==='done')
      if(recent.length===b.done){set(recent.sort((a,b)=>a.order-b.order));return}
      const files:Photo[]=[]
      for(let page=0;page*200<b.total;page++){
        const view=await api<Details>(path(id)+'?size=200&page='+page,'GET',undefined,stop.signal)
        files.push(...view.files)
      }
      if(!stop.signal.aborted)set(files.filter(x=>x.state==='done').sort((a,b)=>a.order-b.order))
    }
    void read().catch(()=>{})
    return ()=>stop.abort()
  },[id,b.total,b.done])
  if(!values.length)return null
  const avg=(rows:Photo[],key:(p:Photo)=>number)=>rows.reduce((s,p)=>s+key(p),0)/rows.length
  const service=(p:Photo)=>p.end!-p.start!
  const estimate=(p:Photo)=>p.prediction
  const mean=avg(values,estimate),fact=avg(values,service)
  return <div className="inset">
    <b>В среднем прогноз {time(mean)}, факт {time(fact)}. Отношение {num(fact/mean,2)} ×.</b>
    {warm.length>0&&<div>Если исключить первое назначение каждого процесса ({warm.length} из {values.length} снимков), прогноз {time(avg(warm,estimate))}, факт {time(avg(warm,service))}.</div>}
    {compared>0&&<div>На этих снимках прогноз верно указал более быстрый файл в <b>{num(100*correct/compared,1)}% пар</b> ({num(correct)} из {num(compared)}). Пары с равными прогнозами или временами исключены.</div>}
    <div>Факт включает запись версий, проверку хешей и возможный запуск процесса. Передача файла и ожидание в очереди исключены.</div>
    {!!b.info.warmupMs&&<div>Подготовка процессов заняла {time(b.info.warmupMs)} с момента запуска прогрева. Она могла идти одновременно с приёмом файлов и входит в общее время партии.</div>}
    {!d.forecast?.applied&&!b.info.settings.adaptive&&<div>Чтобы измерить скорость перед следующей партией, после выбора файлов включите «Калибровка прогноза» в студии.</div>}
  </div>
}

function Analysis({d}:{d:Details}){
  const {summary:b,metrics:m}=d
  return <div className="analysis">
    {m&&<>
      <div className="metrics">
        <div><small>До готовности в среднем</small><strong>{time(m.mean)}</strong></div>
        <div><small>Среднее ожидание</small><strong>{time(m.wait)}</strong></div>
        <div><small>P95 ожидания</small><strong>{time(m.p95)}</strong></div>
        <div><small>P99 крупных</small><strong>{time(m.largeP99)}</strong></div>
        <div><small>Выбраны с обгоном</small><strong>{m.reordered}</strong></div>
        <div><small>По защите</small><strong>{m.protected}</strong></div>
        <div><small>Ожидание более 6 с</small><strong>{m.late}</strong></div>
        <div><small>Крупные · среднее ожидание</small><strong>{time(m.largeWait)}</strong></div>
      </div>
      <small>По {b.done} готовым снимкам. Отсчёт от {b.info.settings.collect?'общего допуска партии в очередь':'проверки исходника'} до записи последней версии. Крупные — от 4 Мп ({m.largeCount}). Первые назначения могут включать запуск процессов.</small>
    </>}
    <div className="row spread wrap"><h3>Расписание исполнителей</h3><small>Последние {d.timeline.length} назначений</small></div>
    <Gantt items={d.timeline} workers={b.info.settings.workers} clock={b.elapsed}/>
    {d.forecast&&<>
      <h3>Точность прогноза при допуске</h3>
      <ForecastSummary d={d}/>
      <div className="metrics">
        <div><small>Средняя обработка</small><strong>{time(d.forecast.meanService)}</strong></div>
        <div><small>Средняя абсолютная ошибка</small><strong>{time(d.forecast.meanAbsoluteError)}</strong></div>
        <div><small>Внутри интервала</small><strong>{num(d.forecast.coverage,1)}%</strong></div>
        <div><small>Выбор и удаление</small><strong>{num(d.forecast.meanDecisionUs,2)} мкс</strong></div>
      </div>
      <small>Поправка по регрессии применена для {d.forecast.applied} из {b.done} файлов. {b.info.settings.collect&&('С учётом ожидания общей очереди от проверки файла до готовности в среднем прошло '+time(d.forecast.meanAfterValidation)+'.')}</small>
    </>}
    <h3>Ресурсы сервиса</h3>
    {d.monitor.length?<><Monitor data={d.monitor}/><small>Сервер и его исполнители за последние {num(d.monitor.length/2,1)} с наблюдения. Поток загрузок учитывает прочитанные фрагменты всех партий на сервере. Резерв буферов сейчас — {mb(d.reserved)}.</small></>:<small>Пока нет замеров. Интервал опроса — 0,5 с.</small>}
    <details><summary>Настройки и границы измерений</summary><div className="detailList">
      <div><span>Профиль</span><b>{b.info.settings.recipe.name}</b></div>
      <div><span>Обработка</span><b>{fits[b.info.settings.recipe.fit]}</b></div>
      <div><span>Исполнители × потоки</span><b>{b.info.settings.workers} × {b.info.settings.threads}</b></div>
      <div><span>Параллельные загрузки</span><b>{b.info.settings.parallel}</b></div>
      <div><span>Начало обработки</span><b>{b.info.settings.collect?'После приёма всей партии':'По готовности файла'}</b></div>
      <div><span>Готовые версии</span><b>{mb(b.outputBytes)}</b></div>
      {b.info.seed!=null&&<div><span>Начальное число</span><b>{b.info.seed}</b></div>}
    </div>
    <p>Прогноз учитывает число пикселей, объём файла, кодек и выходные версии. Начальные границы — прогноз, поделённый и умноженный на 2,2. Паузы и простой при перезапуске входят в ожидание.</p>
    {b.info.training?<p>Поправка по истории. Обучение — {b.info.training.fitCount} снимков, калибровка — {b.info.training.calibrationCount}, множитель интервала — {num(b.info.training.factor,3)}. Для совпадений SHA-256 с этими наборами применяется начальная оценка.</p>:
      b.info.settings.learn&&<p>Для регрессии не хватило подходящих замеров. {b.info.settings.adaptive?'Включён автопрогноз.':'Использована начальная оценка.'}</p>}
    {b.info.settings.adaptive&&<p>Автопрогноз опирается на {b.info.referenceBatch?'прошлую совместимую партию и ':''}уже завершённые задания. Оценка перед стартом сохраняется отдельно для каждого снимка.</p>}
    {b.info.verifyReference&&<p>После простоя или перезапуска скорость проверяется заново. Замеры прошлой партии используются после завершения трёх разных файлов текущей партии.</p>}
    </details>
  </div>
}

export function BatchPage({id,refresh,repeat}:{id:string,refresh:()=>void,repeat:(d:Draft)=>void}){
  const [view,setView]=useState<Details>()
  const [error,setError]=useState('')
  const [page,go]=useState(0)
  const [filter,set]=useState('')
  const [ordered,sort]=useState(false)
  const [query,search]=useState('')
  const [tab,open]=useState('files')
  const [inspect,select]=useState<Photo>()
  const [confirm,show]=useState(false)
  const [sending,tell]=useState(active(id))
  const picker=useRef<HTMLInputElement>(null)
  const observed=useRef(false)
  const requestId=useRef(0)
  const base=path(id)
  const size=24
  const load=useCallback(async()=>{
    const number=++requestId.current
    try{
      const data=await api<Details>(base+'?'+new URLSearchParams({page:String(page),size:String(size),state:filter,search:query,ordered:String(ordered)}))
      if(requestId.current!==number)return
      if(data.matched<=page*size&&page>0){go(Math.max(0,Math.ceil(data.matched/size)-1));return}
      if(!terminal(data.summary.state))observed.current=true
      setView(data)
      syncTransfer(data.summary.info)
      tell(active(id))
    }catch(e){if(requestId.current===number)setError(message(e))}
  },[base,page,query,filter,ordered,id])
  const finished=!!view&&terminal(view.summary.state)
  const audit=useAudit(view)
  useEffect(()=>{
    void load()
    if(finished)return
    const events=demo?null:new EventSource('/api'+base+'/events')
    if(events)events.onmessage=()=>void load()
    // Quick Tunnels do not forward SSE. Wait for the previous HTTP response
    // before scheduling the next poll, even on slow mobile connections.
    let active=true,timer:number
    const poll=async()=>{
      if(events?.readyState!==EventSource.OPEN)await load()
      if(active)timer=window.setTimeout(poll,demo?1050:2200)
    }
    timer=window.setTimeout(poll,demo?1050:2200)
    window.addEventListener('pqtransfer',load)
    return ()=>{active=false;events?.close();clearTimeout(timer);window.removeEventListener('pqtransfer',load)}
  },[base,load,finished])
  useEffect(()=>{if(finished)refresh()},[finished,refresh])
  if(!view)return <Loading error={error}/>
  const b=view.summary
  const info=b.info
  const live=info.settings.adaptive===true
  const extra=live||!!audit?.count
  const estimateTitle=live?'До старта':'По журналу'
  const readyShare=b.done/b.total
  const pending=b.total-b.done-b.failed-b.cancelled-b.queued-b.running
  async function act(action:string){
    try{
      const result=await api<Overview>(base+'/control/'+action,'POST')
      syncTransfer(result.info)
      setError('')
      await load();refresh()
    }catch(e){setError(message(e))}
  }
  async function resume(files?:FileList|null){
    try{
      const list=await api<Manifest[]>(base+'/manifest')
      let sources:Source[]
      if(info.seed!=null)sources=generateList({seed:info.seed,count:b.total,pattern:info.pattern})
      else{
        const chosen=Array.from(files??[])
        sources=list.map(item=>{
          const i=chosen.findIndex(f=>f.name===item.name&&f.size===item.bytes)
          if(i<0&&['pending','uploading'].includes(item.state))throw new Error('В выборе не найден «'+item.name+'». Выберите все исходники партии.')
          return {name:item.name,bytes:item.bytes,file:i<0?undefined:chosen.splice(i,1)[0]}
        })
      }
      if(info.paused)await act('resume')
      setError('')
      void upload({...info,paused:false},sources,list)
    }catch(e){setError(message(e))}
  }
  function rerun(){
    const generated=info.seed!=null?{seed:info.seed,count:b.total,pattern:info.pattern}:undefined
    const settings=info.timingMode==='fixed'?{...info.settings,adaptive:false}:info.settings
    repeat({settings,title:info.title.slice(0,87)+' · повтор',generated,sources:generated?generateList(generated):[]})
  }
  return <>
    <a className="back" href="#/history"><ArrowLeft/>История партий</a>
    <div className="row spread wrap titleRow detailTitle">
      <div className="titleGroup"><h1>{info.title}</h1><p>{date(info.created)} · {folderLabel(b.total)} · {method(info.settings.policy)} · {info.settings.recipe.name}</p></div>
      <div className="row wrap tight">
        {!finished?<><button disabled={info.cancelled} onClick={()=>act(info.paused?'resume':'pause')}>{info.paused?<><Play/>Продолжить</>:<><Pause/>Пауза</>}</button>
          <button className="icon" disabled={info.cancelled} title="Отменить партию" aria-label="Отменить партию" onClick={()=>show(true)}><Square/></button></>:
          <>{info.sampleDigest?<ExampleRepeat/>:<button onClick={rerun}><RefreshCw/>{info.seed!=null?'Повторить':'Взять настройки'}</button>}
          <a className="btn" href="#/studio"><Plus/>Новая партия</a></>}
        {b.done>0&&<a className="btn primary" href={'/api'+base+'/results.zip'}><Download/>Скачать ZIP{!finished?' ('+b.done+')':''}</a>}
      </div>
    </div>
    <Notice error={error||notice(id)} clear={error?()=>setError(''):undefined}/>
    {info.sampleDigest&&<ExampleCompare batch={b} observed={observed.current}/>}
    {info.sampleDigest&&!finished&&<p className="inset" role="status">Новая обработка набора № {info.seed}. Все 50 исходников проверены по SHA-256. После подготовки версий появятся кнопки сравнения.</p>}
    {info.recovered&&!finished&&<p className="inset">Состояние восстановлено после перезапуска. Готовые версии сохранены.</p>}
    {!finished&&!sending&&pending>0&&!info.cancelled&&<div className="inset row spread wrap resumeBar">
      <span>Осталось передать {folderLabel(pending)}. {info.seed==null?'Повторно выберите исходники.':''}</span>
      <input ref={picker} hidden multiple type="file" onChange={e=>{void resume(e.target.files);e.target.value=''}}/>
      <button onClick={()=>info.seed!=null?resume():picker.current?.click()}><CloudUpload/>Продолжить загрузку</button>
    </div>}
    <section className="panel stats">
      <div className="row spread wrap">
        <div className="row wrap"><Status state={b.state}/><b>{b.done} из {b.total} готово</b>
          {b.cancelled>0&&<span>Отменено — {b.cancelled}</span>}
        </div>
        <b>Доля готовых — {num(100*readyShare,2)}%</b>
      </div>
      <Progress label="Доля готовых снимков" value={readyShare}/>
      <div className="metrics summaryMetrics">
        <div><small>{info.sampleDigest?'Объём исходников':'Подтверждено'}</small><strong>{mb(b.received)}</strong></div>
        <div><small>В очереди</small><strong>{num(b.queued)}</strong></div>
        <div><small>В работе</small><strong>{b.running} <small>/ {info.settings.workers}</small></strong></div>
        <div><small>Ошибки</small><strong className={b.failed?'red':''}>{b.failed}</strong></div>
        <div><small>Время партии</small><strong>{time(b.elapsed)}</strong></div>
      </div>
      {info.sampleDigest&&<small>Локальная копия, без сетевой загрузки.</small>}
      {!!view.active.length&&<div className="workers">{view.active.map(p=><span key={p.worker}><Spinner/>№ {p.worker} · {p.name}</span>)}</div>}
    </section>
    <section className="panel inspectPanel">
      <div className="row spread wrap tabsHead">
        <div className="tabs">
          <button className={tab==='files'?'on':''} onClick={()=>open('files')}><FileImage/>Файлы</button>
          <button className={tab==='stats'?'on':''} onClick={()=>open('stats')}><ChartNoAxesCombined/>Планировщик</button>
        </div>
        <div className="row tight">
          {b.state==='done'&&<button className="small" onClick={()=>navigate('/lab/replay/'+id)}><FlaskConical/>Сравнить методы</button>}
          <a className="btn small" href={'/api'+base+'/photos.csv'}><FileDown/>CSV</a>
        </div>
      </div>
      {!!audit?.count&&<TimingComparison report={audit} live={live}/>}
      {tab==='stats'?<Analysis d={view}/>:<>
        <div className="toolbar row spread wrap">
          <div className="search"><Search/><input placeholder="Найти файл" aria-label="Найти файл" value={query} onChange={e=>{search(e.target.value);go(0)}}/></div>
          <div className="row tight"><Select label="Статус" value={filter} options={{'':'Все статусы',pending:'Загрузка',queued:'В очереди',running:'В работе',done:'Готовые',failed:'Ошибки',cancelled:'Отменённые'}} onChange={v=>{set(v);go(0)}}/>
            <button className={ordered?'selected':''} aria-label="По порядку запуска" aria-pressed={ordered} onClick={()=>{sort(!ordered);go(0)}}><ListFilter/><span className="hideMobile">По старту</span></button>
          </div>
        </div>
        <small className="timingNote">{live?'Оценка при допуске доступна планировщику. Уточнение «До старта» вычисляется после выбора файла.':info.training?'Прогноз для очереди уточнён по истории.':'Для очереди использована начальная формула. Уточнение после выбора отключено.'} Факт включает обработку, запись и проверку версий. Загрузка и ожидание в очереди исключены.</small>
        <div className={'filesTable'+(extra?' withTimings':'')}>
          <div className="fileHead fileRow"><span>Фотография</span><span>Статус</span><span>Старт</span><span>{extra?'При допуске':'Прогноз очереди'}</span>{extra&&<span className="revised">{estimateTitle}</span>}<span>Факт</span><span/></div>
          {view.files.map(p=>{
            const r=p.dispatch??audit?.values.get(p.id)
            return <button key={p.id} className="fileRow" onClick={()=>select(p)}>
            <span className="row">{p.state==='done'?<img src={asset(id,p.id)} loading="lazy" alt=""/>:<span className="iconBox">{p.state==='running'?<Spinner/>:<FileImage/>}</span>}
              <span className="ellipsis"><b>{p.name}</b><small>{p.error||(p.width?p.width+' × '+p.height+' · ':'')+(p.bytes?mb(p.bytes):'Генерация в браузере')}</small></span></span>
            <Status state={p.state}/><span>{p.order?'№ '+p.order:'—'}</span>
            <span>{p.prediction?<>{time(p.prediction)}<small>{num(p.lower)}–{num(p.upper)} мс</small></>:'—'}</span>
            {extra&&<span className="revised">{r?<>{time(r.ms)}<small>{reasonLabels[r.source]}</small></>:'—'}</span>}
            <span>{p.end!=null&&p.start!=null?<>{time(p.end-p.start)}
              {p.state==='done'&&(r?<small>Δ {time(Math.abs(p.end-p.start-r.ms))}</small>:<small className={p.end-p.start<p.lower||p.end-p.start>p.upper?'outside':''}>{num((p.end-p.start)/p.prediction,2)} ×</small>)}</>:'—'}</span>
            {extra&&<span className="mobileTiming">Допуск {p.prediction?time(p.prediction):'—'} · {estimateTitle} {time(r?.ms)} · Факт {p.end!=null&&p.start!=null?time(p.end-p.start):'—'}</span>}
            <ChevronRight/>
          </button>})}
          {!view.files.length&&<p className="empty smallEmpty">Подходящих файлов нет.</p>}
        </div>
        <Pager page={page} total={view.matched} size={size} change={go}/>
      </>}
    </section>
    {inspect&&<Inspect summary={b} photo={view.files.find(p=>p.id===inspect.id)??inspect} reading={view.files.find(p=>p.id===inspect.id)?.dispatch??audit?.values.get(inspect.id)} close={()=>select(undefined)}/>}
    {confirm&&<Confirm title="Отменить партию?" description="Передача и обработка остановятся. Готовые файлы останутся в истории." ok="Отменить партию" close={()=>show(false)} action={()=>act('cancel')}/>}
  </>
}
