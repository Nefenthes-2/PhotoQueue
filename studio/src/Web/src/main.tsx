import {useEffect,useState,useCallback} from 'react'
import {createRoot} from 'react-dom/client'
import {Beaker,ChevronRight,CircleHelp,Clock3,GraduationCap,History,Images,Layers3,Plus,Presentation,Search,Trash2} from 'lucide-react'
import {api,asset,date,demo,demoUntil,folderLabel,mb,message,method,navigate,path,terminal,time} from './api'
import {Confirm,Modal,Notice,Pager,Select,Status} from './shared'
import {Studio,emptyDraft} from './Studio'
import {BatchPage} from './BatchPage'
import {Lab} from './Lab'
import type {Overview,SystemInfo} from './types'
import '@fontsource-variable/onest'
import './styles.css'
import './views.css'
import './mobile.css'
import './showcase.css'

function HistoryPage({rows,refresh}:{rows:Overview[],refresh:()=>void}){
  const [query,search]=useState('')
  const [filter,set]=useState('all')
  const [page,go]=useState(0)
  const [removing,remove]=useState<Overview>()
  const [error,setError]=useState('')
  const filtered=rows.filter(b=>(b.info.title+' '+method(b.info.settings.policy)).toLowerCase().includes(query.toLowerCase())&&
    (filter==='all'||(filter==='active'?!terminal(b.state):filter===b.state)))
  const size=12
  const p=Math.min(page,Math.max(0,Math.ceil(filtered.length/size)-1))
  const erase=async(b:Overview)=>{
    try{await api(path(b.info.id),'DELETE');refresh()}catch(e){setError(message(e))}
  }
  return <>
    <div className="titleRow row spread"><h1>История партий</h1><a href="#/studio" className="btn primary"><Plus/>Новая партия</a></div>
    <Notice error={error} clear={()=>setError('')}/>
    {!rows.length?<div className="panel empty"><History/><h2>Здесь появятся ваши партии</h2><p>Загрузите свои фотографии или попробуйте тестовый набор.</p><a href="#/studio" className="btn primary">В студию</a></div>:
      <div className="panel history">
        <div className="toolbar row spread">
          <div className="search"><Search/><input placeholder="Название или метод" aria-label="Поиск по истории" value={query} onChange={e=>{search(e.target.value);go(0)}}/></div>
          <Select label="Статус" options={{all:'Все статусы',active:'В работе',done:'Готовые',errors:'С ошибками',cancelled:'Отменённые'}} value={filter} onChange={s=>{set(s);go(0)}}/>
        </div>
        {!filtered.length?<p className="empty smallEmpty">Совпадений нет.</p>:filtered.slice(p*size,(p+1)*size).map(b=>
          <div key={b.info.id} className="historyItem">
            <a href={'#/batch/'+b.info.id} className="historyLink">
              <div className="previewStack">{b.cover.length?b.cover.map((x,i)=><img src={asset(b.info.id,x)} alt="" key={x} style={{zIndex:4-i}}/>):<Images/>}</div>
              <div className="ellipsis"><b>{b.info.title}</b><small>{date(b.info.created)} · {folderLabel(b.total)}</small></div>
              <div className="historyMore"><b>{method(b.info.settings.policy)}</b><small>{b.info.settings.recipe.name}</small></div>
              <div className="historyMore"><b>{b.done} из {b.total}</b><small>{time(b.elapsed)}</small></div>
              <Status state={b.state}/><ChevronRight/>
            </a>
            {terminal(b.state)&&<button className="ghost icon" aria-label="Удалить партию" onClick={()=>remove(b)}><Trash2/></button>}
          </div>)}
        <Pager page={p} total={filtered.length} size={size} change={go}/>
      </div>}
    {removing&&<Confirm title="Удалить партию?" description={'Сервис удалит свою копию «'+removing.info.title+'», готовые версии и журнал. Исходные файлы в ваших папках сохранятся.'} ok="Удалить" close={()=>remove(undefined)} action={()=>erase(removing)}/>}
  </>
}

function App(){
  const [route,setRoute]=useState(location.hash||'#/studio')
  const [draft,setDraft]=useState(emptyDraft)
  const [system,setSystem]=useState<SystemInfo>()
  const [rows,setRows]=useState<Overview[]>([])
  const [help,show]=useState(false)
  const [error,fail]=useState('')
  const [,screen,id]=route.split('/')
  const refresh=useCallback(async()=>{
    try{
      const [info,history]=await Promise.all([api<SystemInfo>('/system'),api<Overview[]>('/batches')])
      setSystem(info);setRows(history);fail('')
    }catch(e){fail(message(e))}
  },[])
  useEffect(()=>{
    const onNav=()=>{setRoute(location.hash||'#/studio');window.scrollTo(0,0)}
    window.addEventListener('hashchange',onNav)
    return ()=>window.removeEventListener('hashchange',onNav)
  },[])
  useEffect(()=>{
    void refresh()
    const timer=setInterval(refresh,screen==='history'?2500:10000)
    return ()=>clearInterval(timer)
  },[route,refresh,screen])
  const active=rows.filter(x=>!terminal(x.state))
  const tab=screen==='batch'?'history':screen
  const examples=!demo&&system?.sampleSet===361001
  const results=!demo&&!!system?.defense
  return <>
    <header className="top"><div className="shell topIn">
      <a href="#/studio" className="brand"><img src="/mark.svg" alt=""/>PhotoQueue</a>
      <nav aria-label="Разделы студии" className={[results?'hasDefense':'',examples?'hasQuick':''].join(' ')}>
        <a href="#/studio" className={tab==='studio'?'on':''}><Layers3/>Студия</a>
        <a href="#/lab" className={tab==='lab'?'on':''}><Beaker/>Эксперименты</a>
        {examples&&<a href="/mini/index.html" title="Сравнить методы на 10, 20 или 50 фотографиях"><Images/>Сравнить фото</a>}
        {results&&<a href="/defense/short.html"><Presentation/>Короткий показ</a>}
        {results&&<a href="/defense/index.html" aria-label="Результаты ВКР" title="Результаты ВКР"><GraduationCap/><span><span className="defenseFull">Результаты </span>ВКР</span></a>}
        <a href="#/history" className={tab==='history'?'on':''}><Clock3/>История{active.length>0&&<em>{active.length}</em>}</a>
      </nav>
      <div className="rightTop row">
        <button className={'ghost server'+(error?' off':'')} onClick={()=>show(true)} title="Сведения о сервере"><i/>{error?'Нет связи':demo?'Демо':system?.isolated?'Локальное демо':'Локально'}</button>
        <button className="icon ghost" onClick={()=>show(true)} aria-label="Справка"><CircleHelp/></button>
      </div>
    </div></header>
    <main className="shell">
      {demoUntil&&<div className="demoBar row spread">
        <span><b>Демо до {new Date(demoUntil).toLocaleTimeString('ru-RU',{hour:'2-digit',minute:'2-digit'})}</b> · Только тестовые снимки. Файлы передаются через Cloudflare и доступны участникам этого демо.</span>
        <form action="/logout" method="post"><button className="link">Выйти</button></form>
      </div>}
      <Notice error={error}/>
      {screen==='history'?<HistoryPage rows={rows} refresh={refresh}/>:screen==='lab'?<Lab key={id} id={id} rows={rows}/>:
        screen==='batch'&&id?<BatchPage key={id} id={id} refresh={refresh} repeat={s=>{setDraft(s);navigate('/studio')}}/>:
        <><Studio draft={draft} update={setDraft} refresh={refresh}
          canAdapt={!!system?.adaptive||system?.version==='1.1'||system?.version==='1.2'}
          ready={!!system&&!error} sampleSet={demo?null:system?.sampleSet} results={results}/>
          {active.length>0&&<a className="activityLink row spread" href={'#/batch/'+active[0].info.id}>
            <span className="row"><Clock3/>{active[0].info.title}</span><Status state={active[0].state}/><ChevronRight/>
          </a>}</>}
    </main>
    {help&&<Modal title="PhotoQueue" close={()=>show(false)}>
      <h3>{demo?'Временный стенд для тестов':'Локальная фотостудия'}</h3>
      <p>Одна фотография — одно задание. Выберите профиль и алгоритм очереди, запустите обработку и скачайте отдельные версии или ZIP. Повторно открыть результат можно в истории.</p>
      <p>«Тестовые файлы» создают изображения в браузере и проверяют весь путь загрузки. В разделе «Эксперименты» можно сравнить методы на числовой модели без создания файлов.</p>
      {!demo&&system?.sampleSet&&<p>«Обработать 50 фото» заново создаёт версии из встроенных оригиналов. После обработки доступен запуск FIFO и Range на тех же файлах. Архив 11 методов открывает ранее сохранённое исследование.</p>}
      {demo?<p>В демо доступны 60 снимков до 8 МиБ каждый, до трёх версий с размером стороны до 2 400 пикселей и два потока кодека. Все участники с паролем видят общую историю демо. Рабочее хранилище изолировано. Скачайте результаты до конца сеанса.</p>:system&&<>
        <div className="detailList">
          <div><span>Адрес</span><b>{location.host}</b></div>
          <div><span>Версия PhotoQueue</span><b>{system.build??system.version}</b></div>
          <div><span>Свободно на диске</span><b>{mb(system.free)}</b></div>
          <div><span>Логические процессоры</span><b>{system.cpu}</b></div>
          <div><span>Бюджет буферов</span><b>{mb(system.memoryBudget)}</b></div>
        </div>
        <small>Оригиналы, результаты и база данных</small><code>{system.storage}</code>
        <p>{system.isolated?'Это отдельный сеанс во временном каталоге. При каждом запуске демо создаётся пустая база. Скачайте нужные версии до очистки временных файлов.':'До удаления партии файлы сохраняются локально.'} Чтобы завершить работу сервиса, нажмите Ctrl+C в окне запуска.</p>
      </>}
    </Modal>}
  </>
}
createRoot(document.getElementById('root')!).render(<App/>)
