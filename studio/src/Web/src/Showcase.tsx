import {useRef,useState} from 'react'
import {ArrowRight,CheckCircle2,FlaskConical,Images,Play,Presentation,RotateCcw} from 'lucide-react'
import {api,demo,folderLabel,message,method,methods,navigate,num,percentChange,time} from './api'
import {Modal,Notice,Spinner,Tile} from './shared'
import type {Overview, Report} from './types'

// Only an explicit click starts a job. Visiting, reloading or going back to
// either kind of report never creates a batch or a measurement.
function useLaunch(){
  const lock=useRef(false)
  const [busy,mark]=useState(false)
  const [error,fail]=useState('')
  async function launch(action:()=>Promise<string>){
    if(lock.current)return
    const here=location.hash
    lock.current=true
    mark(true);fail('')
    try{
      const target=await action()
      if(location.hash===here)navigate(target)
    }catch(e){fail(message(e))}
    finally{lock.current=false;mark(false)}
  }
  return {busy,error,launch}
}

async function newExample(){
  const b=await api<Overview>('/showcase','POST')
  return '/batch/'+b.info.id
}

export function ExampleStart({seed,disabled,results}:{seed:number,disabled:boolean,results:boolean}){
  const {busy,error,launch}=useLaunch()
  return <>
    <section className="panel examplePanel" aria-label="Демонстрация на тестовых фото">
      <div className="exampleTiles" aria-hidden="true">{[5,0,1,2,3,4].map(i=><Tile key={i} i={i}/>)}</div>
      <div>
        <span className="exampleLabel">Демонстрация · набор № {seed}</span>
        <h2>Сравните Range с FIFO и Boost на одних фотографиях</h2>
        <p>Для полной партии Range создаст 150 версий по профилю «Каталог магазина».</p>
        <div className="exampleLinks">
          <a href="/mini/index.html"><Images/>Сравнить на 10, 20 или 50 фото</a>
          {results&&<a href="/defense/short.html" aria-label="Короткий показ результатов"><Presentation/>Короткий показ</a>}
        </div>
      </div>
      <button className="primary" disabled={disabled||busy} onClick={()=>launch(newExample)}>
        {busy?<><Spinner/>Проверяем файлы…</>:<><Play/>Обработать 50 фото</>}
      </button>
    </section>
    <Notice error={error}/>
  </>
}

export function ExampleRepeat(){
  const {busy,error,launch}=useLaunch()
  return <><button disabled={busy} onClick={()=>launch(newExample)}>{busy?<Spinner/>:<RotateCcw/>}Новая обработка</button>
    <Notice error={error}/></>
}

const every=['FIFO',...Object.keys(methods).filter(m=>m!=='FIFO')]
export function ExampleCompare({batch:b,observed}:{batch:Overview,observed:boolean}){
  const {busy,error,launch}=useLaunch()
  const [dialog,open]=useState(false)
  const source=b.info
  const {recipe,workers,threads}=source.settings
  const count=b.total*recipe.versions.length
  function measure(policies:string[]){
    open(false)
    return launch(async()=>{
      const report=await api<Report>('/experiments','POST',{
        batchId:source.id,scenario:{},policies,measure:true,releaseEveryMs:0,releaseGroup:5
      })
      return '/lab/'+report.id
    })
  }
  if(demo||!source.sampleDigest||b.state!=='done')return null
  return <>
    <section className="panel examplePanel exampleReady" aria-label="Повторная обработка оригиналов">
      <CheckCircle2/>
      <div>
        <span className="exampleLabel">{observed?'Обработка завершена':'Сохранённая партия'} · набор № {source.seed}</span>
        <h2>Готово {num(count)} версий. Сравнить время до готовности?</h2>
        <p>После прогрева каждый метод заново обработает {folderLabel(b.total)}. Все файлы доступны сразу. Процессов — {workers}, потоков кодека в каждом — {threads}. Оба метода получают одинаковые прогнозы.</p>
      </div>
      <div className="exampleActions"><button className="primary" disabled={busy} onClick={()=>measure(['FIFO','Range'])}>
        {busy?<Spinner/>:<FlaskConical/>}Сравнить FIFO и Range
      </button><button className="link" disabled={busy} onClick={()=>open(true)}>Все 11 методов<ArrowRight/></button></div>
    </section>
    <Notice error={error}/>
    {dialog&&<Modal title="Сравнить все 11 методов" close={()=>open(false)} footer={<>
      <button onClick={()=>open(false)}>Отмена</button>
      <button className="primary" disabled={busy} onClick={()=>measure(every)}>Запустить замер</button>
    </>}>
      <p>Сервис выполнит {num(b.total*every.length)} заданий и проверит {num(count*every.length)} версий по SHA-256. Это один проход. На время замера новые партии будут недоступны.</p>
      <div className="inset">{every.map(method).join(' → ')}</div>
    </Modal>}
  </>
}

export function MeasuredPair({report:r}:{report:Report}){
  const fifo=r.results.find(x=>x.method==='FIFO')
  const range=r.results.find(x=>x.method==='Range')
  if(!r.plan.measure||!fifo||!range||r.plan.policies[0]!=='FIFO')return null
  return <div className="pairSummary">
    <div><small>FIFO · в среднем</small><strong>{time(fifo.mean)}</strong></div>
    <div><small>Range · в среднем</small><strong>{time(range.mean)}</strong></div>
    <div><small>Range к FIFO</small><strong className={range.mean<fifo.mean?'green':range.mean>fifo.mean?'red':''}>{percentChange(range.mean-fifo.mean,fifo.mean)}</strong></div>
    <div><small>Вся партия · FIFO → Range</small><strong>{time(fifo.duration)} → {time(range.duration)}</strong></div>
  </div>
}
