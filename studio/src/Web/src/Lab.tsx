import {useEffect,useState} from 'react'
import {ArrowLeft,ArrowRight,ChartNoAxesCombined,Check,ChevronRight,Download,FileDown,FlaskConical,History,Images,Play,Plus,Square,Trash2} from 'lucide-react'
import {api,date,demo,folderLabel,message,method,methods,navigate,num,percentChange,reasons,time} from './api'
import {Confirm,Counter,Gantt,Loading,MethodHelp,Notice,Progress,Select,Spinner,Toggle} from './shared'
import type {Overview,Plan,Report,Scenario,Trace} from './types'
import {MeasuredPair} from './Showcase'

const defaultScenario:Scenario={count:10000,seed:361001,workers:2,load:.97,sigma:.45,largeShare:.2,burst:10,repeats:1,irregular:false,adjacent:false}
const defaultMethods=['FIFO','SPJF+T','Boost-5000@6000','Range','Range+Cutoff50']
const all=['FIFO',...Object.keys(methods).filter(k=>k!=='FIFO')]
const sourceLabel=(report:Report)=>report.plan.batchId?(report.plan.measure?'Замер · ':'По журналу · ')+report.plan.label:'Модель · '+num(report.plan.scenario.count)+' заданий'
const base='/experiments'

function Setup({rows,previous,reports}:{rows:Overview[],previous?:Plan,reports:Report[]}){
  const [s,set]=useState<Scenario>(previous?.scenario??defaultScenario)
  const [selected,choose]=useState(previous?.policies??defaultMethods)
  const [source,pick]=useState(previous?.batchId??(location.hash.split('/')[2]==='replay'?location.hash.split('/')[3]??'':''))
  const [measure,setMeasure]=useState(previous?.measure??false)
  const [paced,pace]=useState(!!previous?.releaseEveryMs)
  const [period,periodSet]=useState(previous?.releaseEveryMs||600)
  const [group,groupSet]=useState(previous?.releaseGroup||5)
  const [busy,run]=useState(false)
  const [error,setError]=useState('')
  const available=rows.filter(b=>b.state==='done')
  const batch=available.find(b=>b.info.id===source)
  const staggered=!!source&&measure&&paced
  const lastArrival=group?Math.floor(((batch?.total??1)-1)/group)*period:0
  const maxPeriod=demo?2000:60000
  const scheduleOk=!staggered||(Number.isInteger(group)&&group>=1&&group<=2000&&
    Number.isInteger(period)&&period>=1&&period<=maxPeriod&&lastArrival<=600000)
  const patch=(changes:Partial<Scenario>)=>set({...s,...changes})
  function check(k:string){
    choose(selected.includes(k)?selected.filter(x=>x!==k):[...selected,k])
  }
  async function submit(){
    run(true);setError('')
    try{
      const data=await api<Report>(base,'POST',{scenario:s,policies:selected,batchId:source||null,measure:!!source&&measure,
        releaseEveryMs:staggered?period:0,releaseGroup:staggered?group:5})
      navigate('/lab/'+data.id)
    }catch(e){setError(message(e))}
    finally{run(false)}
  }
  const valid=source?!!batch:s.count>=1&&s.count<=100000&&s.repeats>=1&&s.repeats<=1000&&s.count*s.repeats<=(demo?20000:10000000)&&
    [s.count,s.repeats,s.seed,s.burst].every(Number.isInteger)&&s.seed>=0&&s.seed<=2e9&&s.burst>=1&&s.burst<=100
  return <>
    <div className="titleRow row spread wrap"><h1>Эксперименты</h1>
      {!demo&&document.querySelector('meta[name="photoqueue-study"]')?
        <a className="btn small" href="/comparison.html" target="_blank" rel="noopener"><ChartNoAxesCombined/>Архив 11 методов</a>:
        <span className="localHint row"><FlaskConical/>{source&&measure?'Повторная обработка оригиналов':'Без создания изображений'}</span>}
    </div>
    <div className="labGrid">
      <section className="panel labForm">
        <h2>Нагрузка</h2>
        <div className="seg">
          <button className={!source?'on':''} onClick={()=>pick('')}><ChartNoAxesCombined/>Модель</button>
          <button className={source?'on':''} onClick={()=>pick(source||available[0]?.info.id||'select')}><Images/>Своя партия</button>
        </div>
        {source?<>{available.length?<label>Готовая партия
          <Select label="Готовая партия" value={source} options={{...(!batch?{select:'Выберите партию'}:{}),...Object.fromEntries(available.map(b=>[b.info.id,b.info.title+' · '+date(b.info.created)]))}} onChange={pick}/>
        </label>:<div className="inset">Сначала <a href="#/studio">обработайте партию</a> без ошибок.</div>}
        {batch&&<p>{folderLabel(batch.total)} · исполнители — {batch.info.settings.workers} · {method(batch.info.settings.policy)}</p>}
        <Toggle label="Заново обработать файлы" checked={measure} change={setMeasure} description="Измерить работу libvips и проверить хеши всех версий."/>
        {measure?<><Toggle label="Подавать снимки группами" checked={paced} change={pace}
          description="Задать одинаковые моменты допуска к обработке для всех методов."/>
        {paced?<><div className="fields cols2">
          <label>Снимков в группе<input type="number" value={group||''} min={1} max={2000} onChange={e=>groupSet(+e.target.value)}/></label>
          <label>Шаг, мс<input type="number" value={period||''} min={1} max={maxPeriod} onChange={e=>periodSet(+e.target.value)}/></label>
        </div>
        {scheduleOk?<p>Первая группа доступна сразу. {lastArrival?'Последняя поступит через '+time(lastArrival)+'.':'Все снимки войдут в одну группу.'} Время ожидания отсчитывается с момента допуска группы.</p>:
          <Notice error={'Укажите 1–2 000 снимков и целый шаг от 1 до '+num(maxPeriod)+' мс. Последняя группа должна поступить за 10 минут.'}/>}</>:
          <p>Все исходники поступают в очередь одновременно. Каждый метод получит полную партию после прогрева процессов.</p>}
        <div className="inset">Будет выполнено {num((batch?.total??0)*selected.length)} заданий плюс прогрев. Запуск новых партий приостановится на время замера. Временные версии удалятся автоматически.</div></>:<>
        <p>Повторим времена приёма, прогнозы и измеренные длительности. В этой модели каждый файл занимает одинаковое время при любом методе. Повторного кодирования нет.</p>
        <div className="inset">Воспроизведение не моделирует конкуренцию за память и процессор, паузы и изменение скорости при другом порядке запуска.</div></>}</>:<>
          <div className="fields cols2">
            <label>Заданий на прогон<input type="number" value={s.count||''} min={1} max={100000} onChange={e=>patch({count:+e.target.value})}/></label>
            <label>Прогонов<input type="number" value={s.repeats||''} min={1} max={1000} onChange={e=>patch({repeats:+e.target.value})}/></label>
          </div>
          <div className="row spread"><span className="label">Исполнители</span><Counter label="исполнители" value={s.workers} onChange={workers=>patch({workers})}/></div>
          <label><span className="row spread">Нагрузка <b>{num(s.load*100,1)}%</b></span><input type="range" min={10} max={150} value={Math.round(s.load*100)} onChange={e=>patch({load:+e.target.value/100})}/></label>
          <label><span className="row spread">Ошибка прогноза σ <b>{num(s.sigma,2)}</b></span><input type="range" min={0} max={1.5} step={.05} value={s.sigma} onChange={e=>patch({sigma:+e.target.value})}/></label>
          <details><summary>Параметры потока</summary>
            <div className="fields cols2"><label>Начальное число<input type="number" value={s.seed} min={0} max={2e9} onChange={e=>patch({seed:+e.target.value})}/></label>
              <label>Размер группы<input type="number" value={s.burst} min={1} max={100} onChange={e=>patch({burst:+e.target.value})}/></label></div>
            <label><span className="row spread">Доля крупных <b>{num(s.largeShare*100)}%</b></span><input type="range" min={0} max={100} step={5} value={Math.round(s.largeShare*100)} onChange={e=>patch({largeShare:+e.target.value/100})}/></label>
            <Toggle checked={s.irregular} label="Случайные интервалы между группами" change={irregular=>patch({irregular})}/>
            <Toggle checked={s.adjacent} label="Смежные классы длительности" description={s.adjacent?'80–400 и 401–1 479 мс':'80–220 и 800–1 800 мс'} change={adjacent=>patch({adjacent})}/>
            <button className="link" onClick={()=>set(defaultScenario)}>Вернуть параметры PhotoQueue</button>
          </details>
          <div className="inset">Всего {num(s.count*s.repeats)} заданий на метод. В каждом прогоне методы получают одни и те же входные данные. Файлы на диске не создаются.</div>
          {!valid&&<Notice error={demo?'В демо до 20 000 заданий на метод за всю серию.':'До 100 000 заданий за прогон, 1 000 прогонов и 10 млн заданий за серию. Проверьте числа.'}/>}
        </>}
      </section>
      <section className="panel labMethods">
        <div className="row spread"><h2>Алгоритмы</h2><button className="link" onClick={()=>choose(selected.length===all.length?defaultMethods:all.slice())}>{selected.length===all.length?'Основные':'Выбрать все'}</button></div>
        <p>Выберите методы и укажите, с каким из них сравнивать результаты. Базовый метод запускается первым.</p>
        <div className="methodGrid">{all.map(k=><div key={k} className={'method'+(selected.includes(k)?' checked':'')}>
          <button onClick={()=>check(k)} aria-pressed={selected.includes(k)}><i>{selected.includes(k)&&<Check/>}</i>{method(k)}</button>
          <MethodHelp policy={k}/>
        </div>)}</div>
        {selected.length?<label className="baseChoice">Базовый метод
          <Select label="Базовый метод" value={selected[0]} options={Object.fromEntries(selected.map(k=>[k,method(k)]))}
            onChange={key=>choose([key,...selected.filter(k=>k!==key)])}/>
        </label>:<p>Выберите хотя бы один метод.</p>}
        <Notice error={error}/>
        <button className="primary large" onClick={submit} disabled={!valid||!scheduleOk||!selected.length||busy}>{busy?<Spinner/>:<Play/>}Запустить эксперимент</button>
      </section>
    </div>
    {reports.length>0&&<section className="panel prevReports">
      <h2 className="row"><History/>Последние эксперименты</h2>
      {reports.map(r=><a href={'#/lab/'+r.id} key={r.id} className="row spread">
        <span><b>{sourceLabel(r)}</b><small>{date(r.created)} · {r.plan.policies.length} методов</small></span>
        <span className="row">{r.state==='done'?'Готово':r.state==='running'?'В работе':r.state==='failed'?'Ошибка':'Остановлено'}<ChevronRight/></span>
      </a>)}
    </section>}
  </>
}

function Results({report:r}:{report:Report}){
  const [m,select]=useState(r.plan.policies.includes('Range')?'Range':r.plan.policies[0])
  const [iteration,choose]=useState(0)
  const [trace,show]=useState<Trace>()
  const [error,fail]=useState('')
  const params='?method='+encodeURIComponent(m)+'&iteration='+iteration
  const root=base+'/'+r.id
  useEffect(()=>{
    let live=true
    show(undefined);fail('')
    api<Trace>(root+'/trace'+params).then(x=>{if(live)show(x)}).catch(e=>{if(live)fail(message(e))})
    return ()=>{live=false}
  },[params,root])
  const ordered=r.results.slice().sort((a,b)=>a.mean-b.mean)
  const maximum=Math.max(1,...ordered.map(x=>x.mean))
  const baseline=r.results[0]
  const s=r.plan.scenario
  return <>
    <section className="panel results">
      {r.plan.measure&&<div className="inset"><b>Повторная обработка в libvips.</b> Совпали размеры и SHA-256 всех {num(s.count*(r.plan.versions??1)*r.results.length)} выходных версий. Исполнители × потоки — {s.workers} × {r.plan.threads}. {r.plan.releaseEveryMs?'По '+folderLabel(r.plan.releaseGroup??5)+' с шагом '+num(r.plan.releaseEveryMs)+' мс.':'Снимки доступны одновременно.'} Передача и прогрев исключены. Один прогон на метод, в порядке выбора.</div>}
      <div className="row spread wrap"><h2>Время до готовности</h2>
        <a className="btn small" href={'/api'+root+'/comparison.csv'}><FileDown/>Все прогоны · CSV</a></div>
      <p>Среднее по снимкам от допуска в очередь до последней версии. Чем меньше, тем лучше. Разница к {method(baseline.method)}.</p>
      <MeasuredPair report={r}/>
      <div className="bars">
        {ordered.map(x=><button key={x.method} className={'barRow'+(x.method===m?' chosen':'')} onClick={()=>select(x.method)}>
          <b>{method(x.method)}</b><span className="bar"><span style={{width:x.mean/maximum*100+'%'}}/></span>
          <span>{num(x.mean,2)} мс</span>
          <span className={x.difference<0?'green':x.difference>0?'red':''}>{x.method===baseline.method?'База':percentChange(x.difference,baseline.mean)}</span>
        </button>)}
      </div>
      <h3>Ожидание и длительность партии</h3>
      <div className="scroll"><table><thead><tr><th>Метод</th><th>Среднее ожидание</th><th>P95 ожидания</th><th>P99 крупных</th><th>Ожидание крупных</th><th>Дольше 6 с</th><th>Вся партия</th></tr></thead>
        <tbody>{ordered.map(x=><tr key={x.method} className={m===x.method?'highlight':''}>
          <td>{method(x.method)}</td><td>{time(x.wait)}</td><td>{time(x.p95)}</td><td>{time(x.largeP99)}</td><td>{time(x.largeWait)}</td><td>{num(x.late,2)}%</td><td>{time(x.duration)}</td>
        </tr>)}</tbody>
      </table></div>
      <small>{r.plan.measure?'Время измерено на сервере обработки. Крупные — от 4 Мп.':r.plan.batchId?'Повтор по журналу с фиксированными длительностями. Крупные — от 4 Мп.':'Модель PhotoQueue. Крупные — класс длительности '+(s.adjacent?'401–1 479':'800–1 800')+' мс. Показаны средние по прогонам.'} Результат относится к выбранной нагрузке.</small>
      {s.repeats>=30&&<details><summary>Парные разности с приближёнными 95%-ми интервалами</summary>
        <p>Разность среднего времени до готовности за прогон в сравнении с {method(baseline.method)}. Нормальное приближение по независимым прогонам.</p>
        {ordered.filter(x=>x.method!==baseline.method).map(x=><div key={x.method} className="row spread"><b>{method(x.method)}</b><span>{num(x.difference,2)} ± {num(x.error95!,2)} мс</span></div>)}
      </details>}
    </section>
    <section className="panel results">
      <div className="row spread wrap"><h2>Порядок запуска</h2>
        <div className="row wrap tight">
          <Select label="Метод расписания" value={m} onChange={select} options={Object.fromEntries(r.plan.policies.map(k=>[k,method(k)]))}/>
          {s.repeats>1&&<Select label="Прогон" value={String(iteration)} onChange={v=>choose(+v)} options={Object.fromEntries(Array.from({length:s.repeats},(_,i)=>[i,'Прогон '+(i+1)]))}/>}
          <a className="btn small" href={'/api'+root+'/trace.csv'+params}><Download/>Журнал CSV</a>
        </div>
      </div>
      <Notice error={error}/>
      {!trace?<Spinner/>:<>
        <small>Первые {trace.trace.length} назначений. Полный журнал доступен в CSV.</small>
        <Gantt items={trace.trace} workers={s.workers} clock={0}/>
        <div className="scroll trace"><table><thead><tr><th>Старт №</th><th>{!r.plan.batchId?'Задание':r.plan.measure||r.plan.originalIds?'Снимок':'№ допуска'}</th><th>Процесс</th><th>Допуск</th><th>Ожидание</th><th>В очереди</th><th>Позиция</th><th>Прогноз очереди</th><th>Ключ выбора</th><th>{r.plan.measure?'Факт':r.plan.batchId?'По журналу':'Длительность'}</th><th>Выбор</th></tr></thead>
          <tbody>{trace.trace.map(x=><tr key={x.order}><td>{x.order}</td><td>#{x.id}</td><td>{x.worker}</td><td>{time(x.arrival)}</td><td>{time(x.start-x.arrival)}</td><td>{x.queue}</td><td>{x.position+1}</td><td>{time(x.prediction)}</td><td>{num(x.rank,2)}</td><td>{time(x.end-x.start)}</td><td>{reasons[x.reason]}</td></tr>)}</tbody>
        </table></div>
      </>}
    </section>
  </>
}

function Running({report:r}:{report:Report}){
  const {count}=r.plan.scenario
  const step=Math.floor(r.completed/count)
  return <section className="panel stats" aria-label="Ход эксперимента">
    <div className="row"><Spinner/>{r.plan.measure?(r.completed===0?'Прогрев и начало обработки':r.completed===r.total?'Сохранение результатов':'Обработка оригиналов'):'Расчёт'} · {num(r.completed)} из {num(r.total)}</div>
    <Progress value={r.completed/r.total}/>
    {r.plan.measure&&<div className="runSteps">{r.plan.policies.map((k,i)=>
      <span className={i<step?'done':i===step?'current':''} key={k}>
        {i<step&&<Check/>}{method(k)} · {Math.max(0,Math.min(count,r.completed-i*count))}/{count}
      </span>)}</div>}
  </section>
}

export function Lab({id,rows}:{id?:string,rows:Overview[]}){
  const [report,set]=useState<Report>()
  const [observed,observe]=useState(false)
  const [reports,list]=useState<Report[]>([])
  const [error,fail]=useState('')
  const [confirm,show]=useState(false)
  const [editing,edit]=useState(false)
  const setup=!id||id==='replay'
  useEffect(()=>{
    let live=true,timer:number,watching=false
    async function update(){
      try{
        if(setup){const r=await api<Report[]>(base);if(live)list(r);return}
        const r=await api<Report>(base+'/'+id)
        if(!live)return
        fail('');set(r)
        watching=r.state==='running'
        if(watching){observe(true);timer=window.setTimeout(update,450)}
      }catch(e){if(live){fail(message(e));if(watching)timer=window.setTimeout(update,2000)}}
    }
    void update()
    return ()=>{live=false;clearTimeout(timer)}
  },[id,setup])
  if(setup||editing)return <Setup previous={editing?report?.plan:undefined} rows={rows} reports={reports}/>
  if(!report)return <Loading error={error}/>
  const running=report.state==='running'
  const erase=async()=>{
    try{await api(base+'/'+id,'DELETE');navigate('/lab')}catch(e){fail(message(e))}
  }
  const s=report.plan.scenario
  return <>
    <a className="back" href="#/lab"><ArrowLeft/>Эксперименты</a>
    <div className="titleRow row spread wrap detailTitle">
      <div className="titleGroup"><h1>{sourceLabel(report)}</h1>
        <p>Исполнители — {s.workers} · прогонов — {s.repeats}{!report.plan.batchId?' · нагрузка '+num(s.load*100)+'% · σ '+num(s.sigma,2)+' · № '+s.seed:''}</p>
      </div>
      <div className="row tight wrap">{running?<button onClick={erase}><Square/>Остановить</button>:<>
        <button className="icon" aria-label="Удалить эксперимент" onClick={()=>show(true)}><Trash2/></button>
        <button onClick={()=>edit(true)}>Изменить параметры<ArrowRight/></button>
        <a className="btn primary" href="#/lab"><Plus/>Новый опыт</a></>}
      </div>
    </div>
    <div className="sourceBatch">
      <span>{running?'В работе':observed?'Текущий запуск':'Сохранённый опыт'} · {date(report.created)}</span>
      <span>{report.plan.measure?'Повторная обработка оригиналов':report.plan.batchId?'Расчёт по журналу без обработки файлов':'Числовая модель без обработки файлов'}</span>
      {report.plan.batchId&&rows.some(b=>b.info.id===report.plan.batchId)&&<a href={'#/batch/'+report.plan.batchId}>Исходная партия</a>}
    </div>
    <Notice error={error||report.error}/>
    {running?<Running report={report}/>:
      report.state==='done'?<Results report={report}/>:<div className="panel empty">Расчёт остановлен.</div>}
    {confirm&&<Confirm title="Удалить эксперимент?" description="Результаты этого расчёта исчезнут из истории экспериментов." ok="Удалить" action={erase} close={()=>show(false)}/>}
  </>
}
