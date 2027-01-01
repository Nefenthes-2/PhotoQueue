import {useEffect,useRef,useState, type DragEvent} from 'react'
import {ArrowUpFromLine,ChevronRight,Dices,FileImage,FolderOpen,Images,Info,LockKeyhole,Pencil,Plus,RefreshCw,Trash2,Upload,X} from 'lucide-react'
import {api,demo,fileMB,folderLabel,generateList,maxFiles,mb,message,navigate,num,read,sample,upload,write} from './api'
import {Choice,Modal,Notice,Pager,Progress,Tile} from './shared'
import {calibrate,discard,examples,type Stage} from './calibration'
import {Controls,initial} from './settings'
import {ExampleStart} from './Showcase'
import {inspectPictures} from './pictures'
import type {Generated,Overview,Settings,Source} from './types'

export type Draft={title:string,sources:Source[],generated?:Generated,settings:Settings}
export const emptyDraft=():Draft=>({title:'',sources:[],settings:read('settings',initial)})
const sizes={small:'300–549 px',mixed:'600–2 399 px',large:'1 600–2 399 px'}
const patterns={small:'Небольшие',mixed:'Смешанные',large:'Крупные'}
const limits={small:maxFiles,mixed:Math.min(maxFiles,600),large:Math.min(maxFiles,120)}

function Generator({value,close,choose}:{value?:Generated,close:()=>void,choose:(g:Generated)=>void}){
  const [g,set]=useState<Generated>(value??{seed:42,pattern:'mixed',count:24})
  const mx=limits[g.pattern]
  const valid=Number.isInteger(g.seed)&&g.seed>=0&&g.seed<=2e9&&Number.isInteger(g.count)&&g.count>=1&&g.count<=mx
  const estimate=g.pattern==='small'?.04:g.pattern==='large'?.48:.14
  return <Modal title="Тестовые файлы" close={close} footer={<><button onClick={close}>Отмена</button>
    <button className="primary" disabled={!valid} onClick={()=>choose(g)}>Добавить {valid?folderLabel(g.count):'файлы'}</button></>}>
    <div className="strip">{[0,1,2,3,4,5].map(i=><Tile key={i} i={i}/>)}</div>
    <p>Браузер создаст настоящие файлы на основе шести примеров и передаст их по очереди после запуска. Сохранять их вручную не нужно.</p>
    <div className="group"><div className="row spread"><label htmlFor="generated-count">Количество файлов</label><small>До {num(mx)}</small></div>
      <div className="row tight quickCounts">
        {[12,24,100,500,1000,2000].filter(n=>n<=mx).map(n=><button key={n} className={g.count===n?'selected':''} onClick={()=>set({...g,count:n})}>{num(n)}</button>)}
        <input aria-label="Количество файлов" id="generated-count" type="number" value={g.count||''} min={1} max={mx} onChange={e=>set({...g,count:+e.target.value})}/>
      </div>
    </div>
    <div className="group"><span className="label">Размеры снимков</span>
      <div className="patternList">{(Object.keys(patterns) as Generated['pattern'][]).map(k=>
        <Choice key={k} current={g.pattern===k} select={()=>set({...g,pattern:k,count:Math.min(g.count,limits[k])})}>
          {patterns[k]}<small>{sizes[k]}</small>
        </Choice>)}</div>
    </div>
    <div className="row spread seed"><label htmlFor="seed">Начальное число<small>Одинаковое число повторяет набор.</small></label>
      <div className="row tight"><input id="seed" type="number" value={g.seed} min={0} max={2e9} onChange={e=>set({...g,seed:+e.target.value})}/>
        <button className="icon" aria-label="Случайное число" onClick={()=>set({...g,seed:Math.floor(Math.random()*1e6)})}><RefreshCw/></button></div>
    </div>
    {!valid?<Notice error={'Введите от 1 до '+num(mx)+' файлов и целое начальное число от 0 до 2 000 000 000.'}/>:<div className="inset">
      Ориентировочно {mb(g.count*estimate*1048576)} исходников. {demo?'До 60 файлов в демо.':'Лимит партии — 4 ГиБ.'} Для больших очередей есть <a href="#/lab">симулятор без файлов</a>.
    </div>}
  </Modal>
}

function Thumb({file}:{file:File}){
  const [src,set]=useState('')
  useEffect(()=>{
    const url=URL.createObjectURL(file)
    set(url)
    return ()=>URL.revokeObjectURL(url)
  },[file])
  return src?<img src={src} alt={file.name} loading="lazy"/>:<FileImage/>
}
const pageSize=12

export function Studio({draft,update,refresh,canAdapt,ready,sampleSet,results}:{draft:Draft,update:(d:Draft)=>void,refresh:()=>void,canAdapt:boolean,ready:boolean,sampleSet?:number|null,results:boolean}){
  const [page,setPage]=useState(0)
  const [error,setError]=useState('')
  const [busy,setBusy]=useState(false)
  const [reading,readFiles]=useState(false)
  const [requestProbe,setProbe]=useState<boolean>()
  const [stage,advance]=useState<Stage>()
  const cancel=useRef<AbortController|null>(null)
  useEffect(()=>()=>cancel.current?.abort(),[])
  const [skipped,skip]=useState<string[]>([])
  const checking=useRef(false)
  const latest=useRef(draft)
  latest.current=draft
  const [drag,setDrag]=useState(false)
  const [editing,setEditing]=useState(false)
  const [generator,show]=useState(false)
  const file=useRef<HTMLInputElement>(null)
  const folder=useRef<HTMLInputElement>(null)
  const {sources,generated,settings,title}=draft
  const probe=requestProbe??false
  const total=sources.reduce((sum,s)=>sum+s.bytes,0)
  const has=sources.length>0
  useEffect(()=>{folder.current?.setAttribute('webkitdirectory','')},[])
  async function add(files:FileList|null){
    if(!files?.length||busy||checking.current)return
    setError('')
    skip([])
    if(generated)return setError('Сначала очистите тестовый набор, чтобы выбрать свои файлы.')
    const input=Array.from(files)
    checking.current=true
    readFiles(true)
    try{
      const {selected,rejected}=await inspectPictures(input)
      skip(rejected)
      if(!selected.length||latest.current.generated)return
      const list=[...latest.current.sources,...selected]
      if(list.length>maxFiles||list.reduce((s,f)=>s+f.bytes,0)>(demo?128*1048576:4294967296))return setError(demo?'До 60 файлов и 128 МиБ в демо.':'Разделите снимки на партии до 2 000 файлов и 4 ГиБ.')
      update({...latest.current,sources:list})
      setPage(Math.floor(latest.current.sources.length/pageSize))
    }catch{setError('Не удалось прочитать выбор. Перетащите снимки или вставьте их из буфера обмена.')}
    finally{checking.current=false;readFiles(false)}
  }
  useEffect(()=>{
    const paste=(event:ClipboardEvent)=>{
      if(event.target instanceof HTMLElement&&event.target.closest('input,textarea,[contenteditable="true"],[role="dialog"]'))return
      const files=event.clipboardData?.files
      if(!files?.length)return
      event.preventDefault()
      void add(files)
    }
    if(!generator&&!editing)window.addEventListener('paste',paste)
    return ()=>window.removeEventListener('paste',paste)
  })
  function drop(e:DragEvent){e.preventDefault();setDrag(false);add(e.dataTransfer.files)}
  async function start(){
    if(!sources.length||!ready||busy||checking.current)return
    setBusy(true);setError('')
    let ref:string|undefined
    const controller=new AbortController()
    cancel.current=controller
    try{
      if(probe){
        advance({label:'Подготовка примеров',current:0,fraction:0})
        ref=await calibrate(settings,generated,advance,controller.signal)
        controller.signal.throwIfAborted()
      }
      const actual={...settings,adaptive:canAdapt&&settings.adaptive!==false,learn:ref?true:settings.learn}
      const data=await api<Overview>('/batches','POST',{
        title:title.trim()||(generated?'Тестовая партия · '+folderLabel(sources.length):''),
        files:sources.map(({name,bytes})=>({name,bytes})),settings:actual,
        seed:generated?.seed,pattern:generated?.pattern
      })
      if(controller.signal.aborted||(ref&&data.info.training?.batchId!==ref)){
        await discard(data.info.id)
        throw Error('Для этой партии не получилось создать прогноз. Снимки не переданы. Повторите запуск без калибровки.')
      }
      write('settings',settings)
      void upload(data.info,sources)
      update(emptyDraft())
      refresh()
      navigate('/batch/'+data.info.id)
    }catch(e){if(!controller.signal.aborted)setError(message(e))}
    finally{
      cancel.current=null
      advance(undefined);setBusy(false)
      if(ref)void discard(ref).then(refresh)
    }
  }
  const route=()=>file.current?.click()
  function remove(i:number){
    const changed=sources.filter((_,k)=>k!==i)
    update({...draft,sources:changed})
    if(page>0&&changed.length<=page*pageSize)setPage(page-1)
  }
  return <>
    <div className="titleRow row spread">
      {editing?<input className="titleInput" autoFocus aria-label="Название партии" maxLength={96} value={title} placeholder="Новая партия"
        onChange={e=>update({...draft,title:e.target.value})} onBlur={()=>setEditing(false)} onKeyDown={e=>{if(['Enter','Escape'].includes(e.key))setEditing(false)}}/>:
        <button className="ghost titleEdit" onClick={()=>setEditing(true)} title="Назвать партию"><h1>{title||'Новая партия'}</h1><Pencil/></button>}
      <span className="localHint row tight"><LockKeyhole/>{demo?'Отдельное временное хранилище':'Файлы остаются на этом компьютере'}</span>
    </div>
    <Notice error={error} clear={()=>setError('')}/>
    {reading&&<p className="inset" role="status">Проверяем формат выбранных файлов…</p>}
    {skipped.length>0&&<div className="notice importIssues" role="alert">
      <div className="row spread"><b>Не добавлено файлов — {skipped.length}</b><button className="ghost icon" aria-label="Закрыть список" onClick={()=>skip([])}><X/></button></div>
      <div>{skipped[0]}</div>
      {skipped.length>1&&<details><summary>Остальные файлы и причины</summary>{skipped.slice(1).map((text,i)=><div key={i}>{text}</div>)}</details>}
    </div>}
    {sampleSet&&!has&&!reading&&<ExampleStart seed={sampleSet} disabled={!ready||busy} results={results}/>}
    <div className="studioGrid">
      <section className="studioLeft">
        <input type="file" ref={file} hidden multiple onChange={e=>{void add(e.target.files);e.target.value=''}}/>
        <input type="file" ref={folder} hidden multiple onChange={e=>{void add(e.target.files);e.target.value=''}}/>
        <div className={(has?'panel selection':'dropzone')+(drag?' dragging':'')}
          onDragOver={e=>{e.preventDefault();setDrag(true)}} onDragLeave={e=>{if(!e.currentTarget.contains(e.relatedTarget as Node|null))setDrag(false)}} onDrop={drop}>
          {!has?<div className="dropInner">
            <div className="fan" aria-hidden="true">
              <div className="print left"><Tile i={0}/></div>
              <div className="print right"><Tile i={2}/></div>
              <div className="print middle"><Tile i={1}/></div>
            </div>
            <h2>{drag?'Отпустите, чтобы добавить':'Перетащите фотографии сюда'}</h2>
            <p>JPEG, PNG или WebP · до {fileMB} МБ на файл</p>
            <div className="row uploadActions"><button className="primary" disabled={reading} onClick={route}><Upload/>Выбрать файлы</button>
              <button disabled={reading} onClick={()=>folder.current?.click()}><FolderOpen/>Выбрать папку</button></div>
            <small className="pasteHint">Можно вставить скопированную картинку через Ctrl + V</small>
          </div>:<>
            <div className="row spread selectionHead">
              <div className="row"><Images/><div><h2>{folderLabel(sources.length)}</h2>
                <small>{generated?'Тестовые · '+sizes[generated.pattern]+' · № '+generated.seed:mb(total)}</small></div></div>
              <div className="row tight">{!generated&&<button className="small" onClick={route}><Plus/>Добавить</button>}
                <button className="icon ghost" title="Очистить выбор" aria-label="Очистить выбор" onClick={()=>{update({...draft,sources:[],generated:undefined});setPage(0);setError('')}}><Trash2/></button>
              </div>
            </div>
            <div className="photoGrid">{sources.slice(page*pageSize,(page+1)*pageSize).map((s,k)=>{
              const demo=generated?sample(s.index!,generated):undefined
              return <div key={k+page*pageSize} className="thumb" title={s.name}>
                {s.file?<Thumb file={s.file}/>:<Tile i={demo!.tile}/>}
                {!generated&&<button className="icon" aria-label={'Убрать '+s.name} onClick={()=>remove(page*pageSize+k)}><X/></button>}
                <span>{demo?demo.width+' px · '+demo.format.toUpperCase():s.name}</span>
              </div>
            })}</div>
            <Pager page={page} total={sources.length} size={pageSize} change={setPage}/>
            {generated?<small className="row tight"><Info/>Файлы создаются в браузере по мере отправки.</small>:<button className="addMore" onClick={route}><ArrowUpFromLine/>Перетащите ещё или выберите файлы</button>}
          </>}
        </div>
        {(!has||generated)&&<button className="panel testEntry" disabled={reading} onClick={()=>show(true)}>
          <span className="diceBox"><Dices/></span>
          <span className="testText"><b>{generated?'Изменить тестовый набор':'Тестовые файлы'}</b>
            <small>{generated?folderLabel(generated.count)+' · '+patterns[generated.pattern]:'Создайте партию без своих фотографий'}</small></span>
          <span className="fakeAction">{generated?'Изменить':'Сгенерировать'}<ChevronRight/></span>
        </button>}
      </section>
      <Controls settings={settings} set={s=>update({...draft,settings:s})} ready={has&&!reading&&ready} busy={busy} start={start}
        probe={probe} setProbe={setProbe} canAdapt={canAdapt}/>
    </div>
    {stage&&<Modal title="Калибровка прогноза" close={()=>cancel.current?.abort()}
      footer={<button onClick={()=>cancel.current?.abort()}>Отменить запуск</button>}>
      <div className="row spread"><b>{stage.label}</b><span>{stage.current} из {examples}</span></div>
      <Progress value={stage.fraction}/>
      <p>Проверяем скорость на отдельных тестовых снимках с вашим профилем. Они не входят в статистику основной партии.</p>
      <small>После калибровки начнётся загрузка выбранных файлов. Дождитесь запуска, оставив эту вкладку открытой.</small>
    </Modal>}
    {generator&&<Generator value={generated} close={()=>show(false)} choose={g=>{
      update({...draft,sources:generateList(g),generated:g});setError('');skip([]);setPage(0);show(false)
    }}/>}
  </>
}
