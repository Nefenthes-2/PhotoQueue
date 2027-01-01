import {useState} from 'react'
import {ArrowRight, Box,ChevronDown,ChevronRight,Copy,Cpu,Layers3,Network,Plus,Settings2,SlidersHorizontal,Trash2,Workflow} from 'lucide-react'
import {maxEdge,maxThreads,maxVersions,method,methods,num,read,write} from './api'
import {Choice,Counter,MethodHelp,Modal,Notice,Select,Spinner,Toggle} from './shared'
import type {Format,Recipe,Settings,Version} from './types'

const version=(width:number,format:Format,height=width):Version=>({width,height,format,quality:85})
const product:Recipe={name:'Карточка товара',versions:[version(1200,'jpg')],fit:'pad',background:'#ffffff',transparent:false,watermark:'',prefix:''}
export const presets:Recipe[]=[
  product,
  {...product,name:'Каталог магазина',fit:'inside',versions:[version(300,'webp'),version(1200,'webp'),version(2400,'jpg')]},
  {...product,name:'Витрина 3:4',fit:'cover',versions:[version(900,'jpg',1200)]},
  {...product,name:'Миниатюра',fit:'cover',versions:[version(320,'webp')]},
  {...product,name:'Прозрачный PNG',fit:'inside',transparent:true,versions:[version(1600,'png')]}
]
export const initial:Settings={recipe:product,policy:'Range',workers:2,threads:1,parallel:3,smallFirst:true,collect:false}
export const formats={jpg:'JPEG',webp:'WebP',png:'PNG'}
export const fits={inside:'Вписать без увеличения',pad:'Добавить поля',cover:'Обрезать по центру'}
export const shortVersion=(v:Version)=>v.width+' × '+v.height+' · '+formats[v.format]+(v.format!=='png'?' · '+v.quality+'%':'')
const policies=Object.fromEntries(Object.keys(methods).map(p=>[p,method(p)]))

function RecipeDialog({recipe,save,close}:{recipe:Recipe,save:(r:Recipe)=>void,close:()=>void}){
  const [custom,setCustom]=useState<Recipe[]>(()=>read('profiles',[]))
  const [r,set]=useState(recipe)
  const [error,setError]=useState('')
  const [remember,rememberSet]=useState(false)
  const change=(x:Partial<Recipe>)=>{set({...r,...x});setError('')}
  const edit=(index:number,patch:Partial<Version>)=>change({versions:r.versions.map((v,i)=>i===index?{...v,...patch}:v)})
  function apply(){
    if(!r.versions.every(v=>Number.isInteger(v.width)&&Number.isInteger(v.height)&&v.width>=32&&v.height>=32&&v.width<=maxEdge&&v.height<=maxEdge))
      return setError('Ширина и высота каждой версии должны быть от 32 до '+num(maxEdge)+' пикселей.')
    if(!r.name.trim())return setError('Введите название профиля.')
    if(!/^[\p{L}\p{Nd}_-]*$/u.test(r.prefix))return setError('В префиксе допустимы только буквы, цифры, дефис и подчёркивание.')
    if(remember){
      if(presets.some(x=>x.name===r.name))return setError('Для своего профиля укажите новое название.')
      write('profiles',[...custom.filter(x=>x.name!==r.name),r])
    }
    save(r)
  }
  return <Modal title="Профиль обработки" wide close={close} footer={<>
    <button onClick={close}>Отмена</button><button className="primary" onClick={apply}>Применить</button></>}>
    <div className="profiles">
      {[...presets,...custom].map((p,i)=><div key={i} className="row tight">
        <Choice select={()=>{set(p);setError('')}} current={r.name===p.name}>{p.name}</Choice>
        {i>=presets.length&&<button className="icon ghost" title="Удалить сохранённый профиль" onClick={()=>{
          const next=custom.filter(x=>x.name!==p.name);write('profiles',next);setCustom(next)
        }}><Trash2/></button>}
      </div>)}
    </div>
    <div className="row spread"><h3>Выходные версии</h3><button className="small" onClick={()=>change({versions:[...r.versions,version(800,'webp')]})} disabled={r.versions.length>=maxVersions}><Plus/>Добавить</button></div>
    {r.versions.map((v,i)=><div key={i} className="versionGrid">
      <label>Ширина, px<input type="number" min={32} max={maxEdge} value={v.width||''} onChange={e=>edit(i,{width:Number(e.target.value)})}/></label>
      <label>Высота, px<input type="number" min={32} max={maxEdge} value={v.height||''} onChange={e=>edit(i,{height:Number(e.target.value)})}/></label>
      <label>Формат<Select label="Формат" value={v.format} onChange={value=>edit(i,{format:value as Format})} options={formats}/></label>
      <label>Качество {v.format==='png'?'':v.quality+'%'}
        {v.format==='png'?<small>Без потерь</small>:<input type="range" min={1} max={100} value={v.quality} onChange={e=>edit(i,{quality:+e.target.value})}/>}</label>
      <button className="icon ghost" aria-label="Убрать версию" disabled={r.versions.length===1} onClick={()=>change({versions:r.versions.filter((_,k)=>i!==k)})}><Trash2/></button>
    </div>)}
    <div className="fields cols2">
      <label>Кадрирование<Select label="Кадрирование" value={r.fit} onChange={v=>change({fit:v as Recipe['fit']})} options={fits}/></label>
      <label>Цвет фона<div className="row colorField"><input type="color" value={r.background} onChange={e=>change({background:e.target.value})}/><span>{r.background.toUpperCase()}</span></div></label>
    </div>
    {r.versions.some(x=>x.format!=='jpg')&&<Toggle checked={r.transparent} label="Прозрачный фон для WebP и PNG" description="Сохранить прозрачность исходника и незаполненных полей." change={transparent=>change({transparent})}/>}
    <div className="fields cols2">
      <label>Водяной знак<input placeholder="Без подписи" maxLength={64} value={r.watermark} onChange={e=>change({watermark:e.target.value})}/></label>
      <label>Префикс файлов<input placeholder="Имя оригинала" maxLength={48} value={r.prefix} onChange={e=>change({prefix:e.target.value})}/></label>
    </div>
    <small>Ориентация по EXIF исправляется автоматически. Метаданные удаляются. Каждая версия получает номер и фактический размер.</small>
    <Toggle checked={remember} label="Сохранить как свой профиль" description="Хранится в этом браузере. Одноимённый пользовательский профиль обновится." change={rememberSet}/>
    {remember&&<label>Название профиля<input maxLength={64} value={r.name} onChange={e=>change({name:e.target.value})}/></label>}
    <Notice error={error}/>
  </Modal>
}

function Advanced({settings,close,save}:{settings:Settings,close:()=>void,save:(s:Settings)=>void}){
  const [s,set]=useState(settings)
  return <Modal title="Параллельная обработка" close={close} footer={<><button onClick={close}>Отмена</button>
    <button className="primary" onClick={()=>save(s)}>Применить</button></>}>
    <div className="row spread"><span className="row"><Cpu/>Исполнители</span><Counter label="исполнители" value={s.workers} max={maxThreads} onChange={workers=>set({...s,workers,threads:Math.min(s.threads,Math.floor(maxThreads/workers))})}/></div>
    <div className="row spread">Потоки libvips на процесс<Counter label="потоки libvips" value={s.threads} max={Math.floor(maxThreads/s.workers)} onChange={threads=>set({...s,threads})}/></div>
    <div className="inset">Расчётный бюджет — {s.workers} × {s.threads} = {s.workers*s.threads} из {maxThreads} потоков кодека. На декодирование и буферы выделяется до 1,5 ГиБ по оценке диспетчера.</div>
    <div className="row spread"><span className="row"><Network/>Одновременные загрузки</span><Counter label="передачи" value={s.parallel} max={6} onChange={parallel=>set({...s,parallel})}/></div>
    <Toggle label="Маленькие файлы первыми" description="Порядок отправки выбранных файлов. У генератора размер заранее неизвестен." checked={s.smallFirst} change={smallFirst=>set({...s,smallFirst})}/>
    <Toggle label="Дождаться всех файлов" description="Включите, чтобы показать выбор из полной очереди. По умолчанию обработка идёт одновременно с загрузкой." checked={s.collect} change={collect=>set({...s,collect})}/>
    <Toggle label="Уточнять прогноз по истории" description="Обучить регрессию на прошлой партии вместо поиска похожих снимков. Нужно 40 разных снимков после прогрева с теми же версиями и числом процессов. Тестовые и свои фотографии учитываются раздельно." checked={s.learn??false} change={learn=>set({...s,learn})}/>
  </Modal>
}

export function Controls({settings,set,ready,busy,start,probe,setProbe,canAdapt}:{settings:Settings,set:(s:Settings)=>void,ready:boolean,busy:boolean,start:()=>void,probe:boolean,setProbe:(v:boolean)=>void,canAdapt:boolean}){
  const [dialog,open]=useState('')
  const r=settings.recipe
  return <aside className="panel settings">
    <div className="row spread"><h2>Параметры партии</h2><SlidersHorizontal className="muted"/></div>
    <div className="group">
      <span className="label">Профиль обработки</span>
      <button className="profileBtn" onClick={()=>open('recipe')}>
        <span className="iconBox">{r.versions.length>1?<Layers3/>:<Box/>}</span>
        <span><b>{r.name}</b><small>{r.versions.length===1?shortVersion(r.versions[0]):r.versions.map(v=>v.width+' '+formats[v.format]).join(' · ')}</small></span><ChevronDown/>
      </button>
      <button className="link" onClick={()=>open('recipe')}><Settings2/>Настроить профиль</button>
    </div>
    <div className="group">
      <span className="label row tight">Алгоритм очереди <MethodHelp policy={settings.policy}/></span>
      <Select label="Алгоритм очереди" value={settings.policy} icon={<Workflow/>} options={policies} onChange={policy=>set({...settings,policy})}/>
      <small className="explain">{methods[settings.policy]}</small>
    </div>
    <div className="row spread"><span className="label row tight"><Copy/>Исполнители</span>
      <Counter label="исполнители" value={settings.workers} max={maxThreads} onChange={workers=>set({...settings,workers,threads:Math.min(settings.threads,Math.floor(maxThreads/workers))})}/>
    </div>
    <button className="ghost advanced" onClick={()=>open('advanced')}>Дополнительные настройки <ChevronRight/></button>
    {ready&&canAdapt&&<Toggle label="Автопрогноз" checked={settings.adaptive!==false} change={adaptive=>set({...settings,adaptive})}
      description={settings.adaptive!==false?'Прогреем обработчики на миниатюре во время загрузки. Уточним время по прошлым замерам перед стартом каждого снимка.':'Фиксированная оценка для сравнения методов. Без поправки перед стартом.'}/>}
    {ready&&<Toggle label="Калибровка прогноза" checked={probe} change={setProbe}
      description={probe?'Перед запуском обработаем 48 примеров и удалим их. Это займёт дополнительное время.':'Измерить скорость на 48 тестовых снимках перед этой партией.'}/>}
    <button className="primary large start" disabled={!ready||busy} onClick={start}>{busy?<Spinner/>:<>Начать обработку<ArrowRight/></>}</button>
    {dialog==='recipe'&&<RecipeDialog recipe={r} close={()=>open('')} save={recipe=>{set({...settings,recipe});open('')}}/>}
    {dialog==='advanced'&&<Advanced settings={settings} close={()=>open('')} save={s=>{set(s);open('')}}/>}
  </aside>
}
