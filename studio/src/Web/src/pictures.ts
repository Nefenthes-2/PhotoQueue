import {fileMB} from './api'
import type {Source} from './types'

// Native file dialogs differ in how they combine MIME and extension filters.
// Check the signature after selection. Full decoding and validation stay on the server.
async function check(file:File):Promise<Source|string>{
  if(file.size===0)return 'файл пуст'
  if(file.size>fileMB*1048576)return 'размер превышает '+fileMB+' МиБ'
  if(file.name.length>240)return 'имя длиннее 240 символов'
  try{
    const bytes=new Uint8Array(await file.slice(0,32).arrayBuffer())
    const tag=(start:number,n=4)=>String.fromCharCode(...bytes.slice(start,start+n))
    const type=bytes[0]===255&&bytes[1]===216&&bytes[2]===255?'image/jpeg':
      tag(0,8)==='\x89PNG\r\n\x1a\n'?'image/png':
      tag(0)==='RIFF'&&tag(8)==='WEBP'?'image/webp':''
    if(!type){
      const format=tag(4)==='ftyp'?tag(8).toUpperCase():
        tag(0,3)==='GIF'?'GIF':tag(0,2)==='BM'?'BMP':file.name.split('.').at(-1)?.toUpperCase()
      return (format&&format.length<=8?format+' — ':'')+'нужен JPEG, PNG или WebP'
    }
    if(type==='image/webp'&&tag(12)==='VP8X'&&(bytes[20]&2))return 'анимированный WebP не поддерживается'
    const original=file.type===type?file:new File([file],file.name,{type,lastModified:file.lastModified})
    return {name:file.name,bytes:file.size,file:original}
  }catch{return 'браузер не смог открыть файл. Проверьте доступ и загрузку файла с облачного диска'}
}

export async function inspectPictures(files:File[]){
  const selected:Source[]=[], rejected:string[]=[]
  for(let offset=0;offset<files.length;offset+=12){
    const group=files.slice(offset,offset+12)
    const results=await Promise.all(group.map(check))
    for(const [i,result] of results.entries()){
      if(typeof result==='string')rejected.push(group[i].name+' — '+result)
      else selected.push(result)
    }
  }
  return {selected,rejected}
}
