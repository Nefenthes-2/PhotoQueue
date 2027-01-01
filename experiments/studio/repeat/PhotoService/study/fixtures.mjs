// Authoritative order, input and expected output hashes come from the original
// study. Only the enumerated synthetic files are read. There is no directory scan.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {join,resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import {setTimeout as delay} from 'node:timers/promises';
import {digest,parse,json} from './verify.mjs';

export const seeds=Array.from({length:11},(_,i)=>361001+i);
const settings=json('docs/demo/settings.json');
export function sourceBatch(dir,seed){
  assert.ok(seeds.includes(seed));
  const folder=join('study/series/raw',String(seed));
  const meta=json(join(folder,'inputs.json'));
  const manifest=parse(join(folder,'photos.csv'));
  assert.equal(manifest.length,50);
  const items=manifest.map((file,i)=>{
    const {id,format,source_sha256,bytes,name}=file;
    assert.equal(id,i+1);
    assert.ok(['jpg','webp','png'].includes(format));
    const input=readFileSync(join(dir,String(seed),String(id).padStart(4,'0')+'.'+format));
    assert.equal(input.length,bytes);
    assert.equal(digest(input),source_sha256,'Input mismatch at '+seed+'/'+id);
    return {input,name,bytes,sha:source_sha256,reference:file};
  });
  assert.equal(digest(items.map(x=>x.sha).join('\n')),meta.digest);
  return {meta,items};
}
export function checkInputs(dir){
  const hashes=new Set();
  for(const seed of seeds){
    const {items}=sourceBatch(dir,seed);
    for(const item of items)hashes.add(item.sha);
  }
  assert.equal(hashes.size,550);
  return hashes.size;
}
export async function uploadBatch(endpoint,dir,seed){
  assert.match(endpoint,/^http:\/\/127\.0\.0\.1:\d{4,5}$/);
  assert.notEqual(endpoint,'http://127.0.0.1:5184');
  const {meta,items}=sourceBatch(dir,seed);
  const root=endpoint+'/api/batches';
  async function send(path,method='GET',body){
    const resp=await fetch(root+path,{method,signal:AbortSignal.timeout(60000),
      headers:{'X-PhotoQueue':'studio','Content-Type':Buffer.isBuffer(body)?'application/octet-stream':'application/json'},
      body:Buffer.isBuffer(body)?body:JSON.stringify(body)});
    const result=await resp.text();
    if(!resp.ok)throw Error(method+' '+path+' '+resp.status+' '+result.slice(0,320));
    return result?JSON.parse(result):null;
  }
  const created=await send('','POST',{settings,seed,pattern:'mixed',title:'Контрольный набор '+seed,
    files:items.map(x=>({name:x.name,bytes:x.bytes}))});
  assert.match(created.info.id,/^[a-f0-9]{32}$/);
  const batch='/'+created.info.id;
  for(const item of items){
    const {bytes,input,sha,reference:r}=item;
    for(let offset=0;offset<bytes;offset+=2097152){
      await send(batch+'/files/'+r.id+'?offset='+offset+'&size='+bytes+'&sha256='+sha,'PUT',input.subarray(offset,offset+2097152));
    }
  }
  const stop=Date.now()+240000;
  while(Date.now()<stop){
    const {summary,files}=await send(batch+'?size=200');
    assert.equal(summary.failed,0);
    if(summary.done!==items.length){await delay(400);continue}
    assert.equal(files.length,items.length);
    for(const [i,p] of files.entries()){
      const r=items[i].reference;
      assert.deepEqual([p.id,p.sha256,p.width,p.height,p.format,p.prediction,p.lower,p.upper,p.calibrated],
        [r.id,r.source_sha256,r.width,r.height,r.format,r.prediction_ms,r.lower_ms,r.upper_ms,false]);
      assert.equal(p.outputs.map(x=>x.sha256).join('|'),r.output_sha256,'Reference outputs changed at '+seed+'/'+p.id);
    }
    return {batch:created.info.id,edge:meta.edge,verified:files.length*3};
  }
  throw Error('Timed out while preparing archived inputs');
}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
  assert.ok(process.argv[2],'The path to PhotoQueue-inputs is required');
  console.log('Verified exact input files:',checkInputs(resolve(process.argv[2])));
}
