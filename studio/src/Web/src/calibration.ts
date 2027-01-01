import {api,generate,notice,path,sample,terminal,upload,wait} from './api'
import type {Generated,Overview,Settings,Source} from './types'

export const examples=48
export type Stage={label:string,current:number,fraction:number}
type Progress=(progress:Stage)=>void

// Only delete a batch that was created by this request. The main batch keeps
// a serialized copy of the fitted coefficients and hash exclusions.
export async function discard(id:string){
  try{
    const root=path(id)
    for(let i=0;i<30;i++){
      const b=(await api<Overview[]>('/batches')).find(x=>x.info.id===id)
      if(!b)return
      if(terminal(b.state)){
        try{await api(root,'DELETE');return}catch{ /* upload may be finishing */ }
      }else if(!b.info.cancelled){
        try{await api(root+'/control/cancel','POST')}catch{ /* already stopped */ }
      }
      await wait(300)
    }
  }catch{ /* an interrupted calibration remains visible in History */ }
}

export async function calibrate(settings:Settings,g:Generated|undefined,progress:Progress,signal:AbortSignal){
  const controller=new AbortController()
  const stop=()=>controller.abort()
  signal.addEventListener('abort',stop,{once:true})
  const timeout=window.setTimeout(stop,300000)
  let created:string|undefined
  try{
    // Independent reference inputs only. For a manually selected collection
    // these synthetic images are ordinary imported blobs of declared length.
    // The test generator instead uses a separate seed in the same pattern.
    const seed=g?.seed===948367?948369:948367
    const sources:Source[]=[]
    for(let i=0;i<examples;i++){
      controller.signal.throwIfAborted()
      const pattern=g?.pattern??(i<18?'small':'mixed')
      const parameters={seed,pattern,count:examples}
      const blob=await generate(i,parameters)
      const name='Калибровка_'+sample(i,parameters).name
      const file=new File([blob],name,{type:blob.type})
      sources.push({file,name,bytes:file.size})
      progress({label:'Подготовка примеров',current:i+1,fraction:.3*(i+1)/examples})
    }
    controller.signal.throwIfAborted()
    const training=await api<Overview>('/batches','POST',{
      title:'Калибровка · 48 тестовых снимков',settings:{...settings,policy:'FIFO',collect:true,learn:false,adaptive:false,smallFirst:false},
      seed:g?seed:undefined,pattern:g?.pattern,files:sources.map(({name,bytes})=>({name,bytes}))
    })
    created=training.info.id
    progress({label:'Передача примеров',current:0,fraction:.3})
    const transfer=upload(training.info,sources,undefined,controller.signal)
    for(;;){
      controller.signal.throwIfAborted()
      const b=(await api<Overview[]>('/batches','GET',undefined,controller.signal)).find(x=>x.info.id===training.info.id)
      if(!b||b.cancelled||b.failed||b.info.cancelled)throw Error('Калибровка не завершена. Рабочие файлы не отправлены.')
      if(notice(b.info.id))throw Error(notice(b.info.id))
      progress(b.uploaded<examples?{label:'Передача примеров',current:b.uploaded,fraction:.3+.3*b.uploaded/examples}:
        {label:'Обработка примеров',current:b.done,fraction:.6+.4*b.done/examples})
      if(b.done===examples)break
      await wait(550)
    }
    await transfer
    controller.signal.throwIfAborted()
    return created
  }catch(e){
    controller.abort()
    if(created)await discard(created)
    throw e
  }finally{
    clearTimeout(timeout)
    signal.removeEventListener('abort',stop)
  }
}
