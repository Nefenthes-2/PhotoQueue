import type {BatchInfo, Generated, Manifest, Overview, Photo, Source} from './types'

// Added by the password-protected demo gateway only. Access control is enforced on the server.
export const demoUntil=document.querySelector<HTMLMetaElement>('meta[name="photoqueue-demo"]')?.content
export const demo=!!demoUntil
export const maxThreads=demo?2:8
export const maxFiles=demo?60:2000
export const fileMB=demo?8:50
export const maxVersions=demo?3:5
export const maxEdge=demo?2400:4096

export class HttpError extends Error {
  constructor(public status:number, message:string,public retryAfterMs=0) { super(message) }
}
export async function api<T>(path:string,method='GET',body?:unknown,signal?:AbortSignal):Promise<T>{
  const binary=body instanceof Blob
  const response=await fetch('/api'+path,{method,signal,headers:{'X-PhotoQueue':'studio',
    ...(body!=null ? {'Content-Type':binary?'application/octet-stream':'application/json'}:{})},
    body:binary ? body : body===undefined ? undefined : JSON.stringify(body)})
  const text=await response.text()
  if(!response.ok){
    if(demo&&response.status===401)throw new HttpError(401,'Доступ к демо завершён. Обновите страницу для входа.')
    let error = 'Ошибка запроса ('+response.status+')'
    try{error=JSON.parse(text).error||error}catch{ /* HTTP status remains visible */ }
    const retry=Number(response.headers.get('Retry-After'))
    throw new HttpError(response.status,error,Number.isFinite(retry)&&retry>0?retry*1000:0)
  }
  return (text?JSON.parse(text):undefined) as T
}
export const message=(e:unknown)=>e instanceof HttpError?e.message:e instanceof TypeError?(demo?'Демо недоступно. Проверьте подключение и срок действия ссылки.':'Нет связи с локальным сервисом. Проверьте запуск PhotoQueue.'):e instanceof Error?e.message:'Произошла ошибка'
export const path=(id:string)=>'/batches/'+id
export const asset=(id:string,file:number,v:string|number='preview')=>'/api'+path(id)+'/files/'+file+'/'+v
export const terminal=(s:string)=>['done','cancelled','errors','failed'].includes(s)
export const wait=(ms:number)=>new Promise(resolve=>setTimeout(resolve,ms))
export const num=(n:number,d=0)=>n.toLocaleString('ru-RU',{maximumFractionDigits:d})
export const percentChange=(delta:number,base:number)=>{
  if(!(base>0))return '—'
  const pct=100*delta/base
  if(pct!==0&&Math.abs(pct)<.005)return '≈0%'
  return (pct>0?'+':'')+num(pct,2)+'%'
}
export const mb=(n:number)=>n<1024?num(n)+' Б':n<1048576?num(n/1024,1)+' КБ':n<1073741824?num(n/1048576,1)+' МБ':num(n/1073741824,2)+' ГБ'
export const time=(n:number|null|undefined)=>n==null?'—':n<1000?num(n,1)+' мс':n<60000?num(n/1000,2)+' с':Math.floor(n/60000)+' мин '+Math.floor(n%60000/1000)+' с'
export const date=(s:string)=>new Date(s).toLocaleString('ru-RU',{day:'numeric',month:'short',hour:'2-digit',minute:'2-digit'})
export const folderLabel=(n:number)=>num(n)+' '+(n%100>=11&&n%100<=14?'файлов':n%10===1?'файл':n%10>=2&&n%10<=4?'файла':'файлов')
export const names:Record<string,string>={'Range+Cutoff50':'Range + Cutoff50','Boost-5000@6000':'Boost 5000','Boost-2400@6000':'Boost 2400','SPJF@6000':'SPJF · 6 с'}
export const method=(p:string)=>names[p]??p
export const methods:Record<string,string>={
 'Range':'Минимальный ранг с поправкой на интервал прогноза. После 6 с приоритет получает старейший снимок.',
 'Range+Cutoff50':'До 3 с действует Range. Затем в закрытой группе первых 50 мс выбирается самый короткий прогноз. С 6 с первым идёт старейший.',
 'FIFO':'По порядку приёма, без обгонов.',
 'SPJF':'Первым идёт снимок с минимальным прогнозом длительности. Защита по времени отключена.',
 'SPJF+T':'Самый короткий прогноз. После 3 с ожидания приоритет получает старейший снимок.',
 'SPJF@6000':'Самый короткий прогноз с защитой старейшего после 6 с.',
 'Interval+T':'Короткий снимок обгоняет предыдущие только при строгом разделении интервалов. Защита через 3 с.',
 'Boost-5000@6000':'Экспоненциальный ранг с масштабом 5 000 мс и защитой через 6 с.',
 'Boost-2400@6000':'Экспоненциальный ранг с масштабом 2 400 мс и защитой через 6 с.',
 'Step':'Сдвиг ранга на 8 с для прогнозов до 250 мс включительно. Защита через 6 с.',
 'Cutoff50+T':'Кратчайший прогноз с защитой закрытой группы из окна в 50 мс после 3 с ожидания. С 6 с действует FIFO.'
}
export const reasons:Record<string,string>={fifo:'По порядку приёма',aging:'Защита старейшего',cohort:'Короткий прогноз в защищённой группе',rank:'Минимальный ранг',shortest:'Минимальный прогноз',overlap:'Интервалы пересекаются, выбран первый',separated:'Интервалы строго разделены'}
export const states:Record<string,string>={pending:'Ожидает загрузки',uploading:'Загрузка',running:'Обработка',queued:'В очереди',paused:'Пауза',stopping:'Останавливается',done:'Готово',cancelled:'Отменено',errors:'С ошибками',failed:'Ошибка'}
export const navigate=(loc:string)=>{window.location.hash=loc}
export const read=<T,>(key:string,fallback:T):T=>{
  try{return JSON.parse(localStorage.getItem('pq.'+key)??'null')??fallback}catch{return fallback}
}
export const write=(key:string,value:unknown)=>{
  // Storage can be disabled or over quota in a private browser. Persistence
  // of optional preferences must never strand a just-created batch.
  try{localStorage.setItem('pq.'+key,JSON.stringify(value))}catch{ /* session only */ }
}

const items=['Кроссовок','Наушники','Парфюм','Камера','Сумка','Лампа']
export function sample(index:number,g:Generated){
  let x=(g.seed ^ Math.imul(index+1,0x9e3779b1))>>>0
  const rnd=()=>{
    x=(x+0x6d2b79f5)>>>0
    let a=Math.imul(x^(x>>>15),1|x)
    a^=a+Math.imul(a^(a>>>7),61|a)
    return ((a^(a>>>14))>>>0)/4294967296
  }
  const tile=(index+g.seed)%6
  // Every complete group of five mixed photos has one input over 4 MP.
  const big=g.pattern==='large'||(g.pattern==='mixed'&&(index+g.seed)%5===0)
  const width=big?(g.pattern==='mixed'?2000+Math.floor(rnd()*400):1600+Math.floor(rnd()*800)):
    g.pattern==='small'?300+Math.floor(rnd()*250):600+Math.floor(rnd()*450)
  const format=index%11===8&&!big?'png':index%5===3?'webp':'jpg'
  return {tile,width,format,quality:.74+rnd()*.19,name:items[tile]+'_'+String(index+1).padStart(4,'0')+'.'+format}
}
export function generateList(g:Generated):Source[]{
  return Array.from({length:g.count},(_,index)=>({index,name:sample(index,g).name,bytes:0}))
}
let encoder:Worker|undefined
let stamp=0
const pending=new Map<number,{ok:(b:Blob)=>void, fail:()=>void}>()
export function generate(index:number,g:Generated):Promise<Blob>{
  if(typeof OffscreenCanvas==='undefined'||typeof Worker==='undefined')return fallback(index,g)
  if(!encoder){
    encoder=new Worker(new URL('./encode.worker.ts',import.meta.url),{type:'module'})
    encoder.onmessage=e=>{
      const {id,blob}=e.data
      const item=pending.get(id)
      pending.delete(id)
      if(blob)item?.ok(blob)
      else item?.fail()
    }
    encoder.onerror=()=>{
      encoder?.terminate()
      encoder=undefined
      for(const item of pending.values())item.fail()
      pending.clear()
    }
  }
  return new Promise<Blob>((ok,fail)=>{
    const id=++stamp
    pending.set(id,{ok,fail:()=>fallback(index,g).then(ok,fail)})
    encoder!.postMessage({id,index,...sample(index,g)})
  })
}
let sheet:Promise<HTMLImageElement>|null=null
async function fallback(index:number,g:Generated):Promise<Blob>{
  const {tile,width,format,quality}=sample(index,g)
  sheet??=new Promise<HTMLImageElement>((ok,fail)=>{
    const image=new Image()
    image.onload=()=>ok(image)
    image.onerror=()=>{sheet=null;fail(new Error('Не удалось загрузить тестовые фотографии.'))}
    image.src='/products.png'
  })
  const image=await sheet
  const canvas=document.createElement('canvas')
  canvas.width=canvas.height=width
  const ctx=canvas.getContext('2d')!
  ctx.imageSmoothingQuality='high'
  ctx.drawImage(image,tile%3*512,Math.floor(tile/3)*512,512,512,0,0,width,width)
  // Deterministic intensity variation makes even equal-size PNGs distinct.
  ctx.fillStyle='rgba('+((index*79)%255)+','+((index*29)%255)+','+((index*151)%255)+',0.035)'
  ctx.fillRect(0,0,width,width)
  const type=format==='jpg'?'image/jpeg':'image/'+format
  const blob=await new Promise<Blob>((ok,fail)=>canvas.toBlob(b=>b?ok(b):fail(new Error('Ошибка кодирования в браузере')),type,quality))
  canvas.width=canvas.height=0
  return blob
}

type Transfer = {controller:AbortController,paused:boolean}
const sending=new Map<string,Transfer>()
const notices=new Map<string,string>()
export const active=(id:string)=>sending.has(id)
export const notice=(id:string)=>notices.get(id)
export function syncTransfer(info:BatchInfo){
  const job=sending.get(info.id)
  if(job){job.paused=info.paused;if(info.cancelled)job.controller.abort()}
}
function changed(){window.dispatchEvent(new Event('pqtransfer'))}
async function digest(blob:Blob){
  return Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',await blob.arrayBuffer())),b=>b.toString(16).padStart(2,'0')).join('')
}
export async function upload(info:BatchInfo,sources:Source[],resume?:Manifest[],cancel?:AbortSignal){
  const id=info.id
  if(sending.has(id))return
  const task:Transfer={controller:new AbortController(),paused:info.paused}
  const stop=()=>task.controller.abort()
  if(cancel?.aborted)return
  cancel?.addEventListener('abort',stop,{once:true})
  const {signal}=task.controller
  const list=sources.map((source,i)=>({source,number:i+1,status:resume?.[i]}))
    .filter(x=>!x.status||['pending','uploading'].includes(x.status.state))
  if(info.settings.smallFirst)list.sort((a,b)=>a.source.bytes-b.source.bytes)
  sending.set(id,task);notices.delete(id);changed()
  let cursor=0
  const ready=async()=>{
    while(task.paused&&!signal.aborted)await wait(250)
    signal.throwIfAborted()
  }
  async function lane(){
    while(cursor<list.length){
      await ready()
      const current=list[cursor++]
      if(!current)return
      const {source,number,status}=current
      const filePath=path(id)+'/files/'+number
      const blob=source.file??await generate(source.index!,{seed:info.seed!,pattern:info.pattern,count:sources.length})
      const hash=await digest(blob)
      if(status?.sha256&&status.sha256!==hash)throw new Error('Вместо «'+source.name+'» выбран другой файл.')
      let offset=status?.received??0
      let retries=0,backpressure=0
      while(offset<blob.size){
        await ready()
        const chunk=blob.slice(offset,offset+2097152)
        try{
          const answer=await api<Photo>(filePath+'?offset='+offset+'&size='+blob.size+'&sha256='+hash,'PUT',chunk,signal)
          if(answer.state==='failed'||answer.state==='cancelled')break
          offset=answer.received
          retries=0;backpressure=0
        }catch(e){
          signal.throwIfAborted()
          if(e instanceof HttpError && e.status===429){
            // Only check the server state after backpressure, never before
            // every chunk. A user pause does not consume the retry budget.
            await wait(Math.max(e.retryAfterMs,Math.min(5000,500*2**Math.min(backpressure,4))))
            const state=await api<{summary:Overview}>(path(id)+'?size=1','GET',undefined,signal)
            syncTransfer(state.summary.info)
            if(!task.paused&&++backpressure>48)throw new Error('Сервер занят. Когда очередь освободится, нажмите «Продолжить загрузку».')
            continue
          }
          if(e instanceof HttpError && e.status===400){
            await api(filePath+'/skip','POST');break
          }
          if(e instanceof HttpError&&[401,403,404].includes(e.status))throw e
          if(++retries>3)throw e
          await wait(350*retries)
          const status=await api<Photo>(filePath)
          if(terminal(status.state))break
          offset=status.received
        }
      }
    }
  }
  try{
    await Promise.all(Array.from({length:Math.min(info.settings.parallel,list.length)},lane))
  }catch(e){
    if(!signal.aborted){notices.set(id,message(e));task.controller.abort()}
  }finally{cancel?.removeEventListener('abort',stop);sending.delete(id);changed()}
}
window.addEventListener('beforeunload',event=>{
  if(sending.size>0){event.preventDefault();event.returnValue=true}
})
