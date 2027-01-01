import {useEffect,useRef,useState, type ReactNode} from 'react'
import {AlertCircle,ArrowLeft,ChevronDown,ChevronLeft,ChevronRight,Check,LoaderCircle,Minus,Plus,X,Info} from 'lucide-react'
import {method,methods,num,states,time} from './api'
import type {Assignment,Photo} from './types'

export function Modal({title,children,close,wide=false,footer}:{title:string,children:ReactNode,close:()=>void,wide?:boolean,footer?:ReactNode}){
  const ref=useRef<HTMLDialogElement>(null)
  useEffect(()=>{
    const dialog=ref.current!
    dialog.showModal()
    return ()=>dialog.close()
  },[])
  return <dialog ref={ref} className={wide?'wide':''} onCancel={e=>{e.preventDefault();close()}}
    onClick={e=>{if(e.target===ref.current)close()}} aria-label={title}>
    <div className="dialogBody">
      <div className="row spread modalHead"><h2>{title}</h2><button className="icon ghost" aria-label="Закрыть" onClick={close}><X/></button></div>
      <div className="modalContent">{children}</div>
      {footer&&<div className="modalFoot row">{footer}</div>}
    </div>
  </dialog>
}
export function Confirm({title,description,ok,close,action}:{title:string,description:string,ok:string,close:()=>void,action:()=>void}){
  return <Modal title={title} close={close} footer={<><button onClick={close}>Назад</button><button className="danger" onClick={()=>{close();action()}}>{ok}</button></>}>
    <p>{description}</p>
  </Modal>
}
export function Notice({error,clear}:{error?:string|null,clear?:()=>void}){
  return error?<div className="notice row" role="alert"><AlertCircle/><span>{error}</span>{clear&&<button className="ghost icon" aria-label="Скрыть ошибку" onClick={clear}><X/></button>}</div>:null
}
export function Spinner(){return <LoaderCircle className="spin"/>}
export function Loading({error}:{error?:string}){
  return <div className="panel loading">{error?<><Notice error={error}/><a href="#/history" className="btn"><ArrowLeft/>К истории</a></>:<><Spinner/>Загрузка…</>}</div>
}
export function Tile({i}:{i:number}){
  return <span className="tile" style={{backgroundPosition:(i%3*50)+'% '+(Math.floor(i/3)*100)+'%'}}/>
}
export function Status({state}:{state:string}){
  return <span className={'status '+state}><i/>{states[state]??state}</span>
}
export function Counter({value,min=1,max=8,onChange,label}:{value:number,min?:number,max?:number,onChange:(n:number)=>void,label:string}){
  return <div className="counter row">
    <button className="icon ghost" onClick={()=>onChange(value-1)} aria-label={'Уменьшить — '+label} disabled={value<=min}><Minus/></button>
    <strong>{value}</strong>
    <button className="icon ghost" onClick={()=>onChange(value+1)} aria-label={'Увеличить — '+label} disabled={value>=max}><Plus/></button>
  </div>
}
export function Toggle({label,description,checked,change}:{label:string,description?:string,checked:boolean,change:(value:boolean)=>void}){
  return <label className="toggle row spread">
    <span><b>{label}</b>{description&&<small>{description}</small>}</span>
    <input type="checkbox" checked={checked} onChange={e=>change(e.target.checked)}/><span className="switch"/>
  </label>
}
export function Select({value,onChange,label,options,icon}:{value:string,onChange:(s:string)=>void,label:string,options:Record<string,string>,icon?:ReactNode}){
  return <div className={'selectWrap'+(icon?' withIcon':'')}>{icon}
    <select value={value} onChange={e=>onChange(e.target.value)} aria-label={label}>{Object.entries(options).map(([v,n])=><option key={v} value={v}>{n}</option>)}</select><ChevronDown/>
  </div>
}
export function Pager({page,total,size,change}:{page:number,total:number,size:number,change:(n:number)=>void}){
  return total>size?<div className="pager row spread">
    <small>{num(page*size+1)}–{num(Math.min(total,(page+1)*size))} из {num(total)}</small>
    <div className="row tight"><button className="icon" aria-label="Назад" disabled={page===0} onClick={()=>change(page-1)}><ChevronLeft/></button>
      <button className="icon" aria-label="Вперёд" disabled={(page+1)*size>=total} onClick={()=>change(page+1)}><ChevronRight/></button></div>
  </div>:null
}
export function MethodHelp({policy}:{policy:string}){
  const [open,setOpen]=useState(false)
  return <>
    <button className="ghost info" title="О методе" aria-label="О методе" onClick={()=>setOpen(true)}><Info/></button>
    {open&&<Modal title={method(policy)} close={()=>setOpen(false)}>
      <p>{methods[policy]}</p>
      {policy.startsWith('Range')&&<>
        <div className="formula">R = a + 2400 ln(1 − exp(−p̂ / 2400)) − 8000s</div>
        <p>Здесь a — время приёма в очередь, p̂ — прогноз длительности в миллисекундах, s — доля логарифмического интервала прогноза до 250 мс.</p>
        <p>Чем меньше ранг, тем раньше старт. При равенстве решает порядок приёма. Возрастная защита срабатывает при следующем свободном исполнителе.</p>
      </>}
      <p>Ожидание начинается после проверки исходника или после допуска всей партии, если выбрана общая очередь. В симуляторе отсчёт начинается с модельного поступления.</p>
    </Modal>}
  </>
}
export function Progress({value,label='Ход выполнения'}:{value:number,label?:string}){
  const percent=Math.max(0,Math.min(100,value*100))
  return <div className="progress" role="progressbar" aria-label={label} aria-valuenow={Number(percent.toFixed(2))} aria-valuemin={0} aria-valuemax={100}>
    <div style={{width:percent+'%'}}/>
  </div>
}
export function Choice({current,children,select}:{current:boolean,children:ReactNode,select:()=>void}){
  return <button aria-pressed={current} className={'choice'+(current?' selected':'')} onClick={select}>
    <span>{children}</span>{current&&<Check/>}
  </button>
}
export function Gantt({items,workers,clock}:{items:(Photo|Assignment)[],workers:number,clock:number}){
  const available=items.filter(x=>x.start!=null&&x.worker)
  if(!available.length)return <p className="empty smallEmpty">После первого назначения здесь появится расписание.</p>
  const start=Math.min(...available.map(x=>x.start!))
  const end=Math.max(start+1,...available.map(x=>x.end??clock))
  return <div className="gantt">
    {Array.from({length:workers},(_,i)=><div className="ganttRow" key={i}>
      <span>№ {i+1}</span><div className="lanes">{available.filter(x=>x.worker===i+1).map(x=>{
        const duration=(x.end??clock)-x.start!
        const size=Math.max(.15,duration/(end-start)*100)
        const title=('#'+x.id)+('name' in x?' · '+x.name:'')+' · '+time(duration)+' · старт '+time(x.start)
        return <span key={x.id} title={title} aria-label={title}
          style={{left:(x.start!-start)/(end-start)*100+'%',width:size+'%'}} className={'block b'+((x.worker-1)%4)+(x.end==null?' busy':'')}>
          {size>7?'#'+x.id:''}</span>
      })}</div>
    </div>)}
    <div className="axis row spread"><span>{time(start)}</span><span>{time((start+end)/2)}</span><span>{time(end)}</span></div>
  </div>
}
