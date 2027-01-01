// Real files, real worker processes. Every estimate is checked against the
// server while the job is still running, whenever captured by the sampler.
import assert from 'node:assert/strict';
import {writeFileSync,mkdirSync} from 'node:fs';
import {resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {startStudio} from '../demo/local.mjs';
import {sourceBatch,seeds} from '../study/fixtures.mjs';

assert.ok(process.argv[2],'Supply the extracted PhotoQueue-inputs directory');
const root=resolve(process.argv[2]);
const settings={recipe:{name:'Карточка товара',versions:[{width:1200,height:1200,quality:85,format:'jpg'}],
  fit:'pad',background:'#ffffff',transparent:false,watermark:'',prefix:''},
  policy:'Range+Cutoff50',workers:2,threads:1,parallel:3,smallFirst:true,collect:false,learn:false,adaptive:true};
const extended=process.argv.includes('--full');
const list=extended?[...seeds,seeds.at(-1),seeds.at(-1)]:[seeds[0],seeds[1],seeds[1]];
const studio=await startStudio(process.argv[3]||'app/PhotoQueue.Studio.exe');
const rows=[],seen=new Set(),locked=new Map();
const avg=a=>a.reduce((s,n)=>s+n,0)/a.length;
const round=n=>+n.toFixed(2);
const elapsed=p=>p.end-p.start;
const predictions=p=>[p.basePrediction,p.prediction,p.dispatch.ms];
function scores(files){
  const errors=predictions(files[0]).map((_,i)=>files.map(p=>Math.abs(elapsed(p)-predictions(p)[i])).sort((a,b)=>a-b));
  const metric=f=>errors.map(x=>round(f(x)));
  return {count:files.length,meanMs:round(avg(files.map(elapsed))),maeMs:metric(avg),
    medianAbsMs:metric(x=>x[Math.floor(x.length/2)]),p95AbsMs:metric(x=>x[Math.ceil(x.length*.95)-1])};
}
async function request(path='',method='GET',body){
  const raw=Buffer.isBuffer(body);
  const r=await fetch(studio.endpoint+'/api/batches'+path,{method,signal:AbortSignal.timeout(60000),
    headers:{'X-PhotoQueue':'studio','Content-Type':raw?'application/octet-stream':'application/json'},
    body:raw?body:JSON.stringify(body)});
  const text=await r.text();
  if(!r.ok)throw Error(method+' '+path+' '+r.status+' '+text.slice(0,320));
  return path.endsWith('.csv')?text:text?JSON.parse(text):null;
}
const fixed=p=>[p.prediction,p.rank,p.order,p.start,p.dispatch];
let prior;
try{
  const fresh=new Set();
  for(const seed of list){
    const {items}=sourceBatch(root,seed);
    const repeat=fresh.has(seed);
    for(const x of items){assert.equal(seen.has(x.sha),repeat);seen.add(x.sha)}
    fresh.add(seed);
    const created=await request('','POST',{settings,title:'Проверка '+seed,files:items.map(x=>({name:x.name,bytes:x.bytes}))});
    assert.equal(created.info.timingMode,'adaptive');
    assert.equal(created.info.referenceBatch??null,prior??null);
    prior=created.info.id;
    const batch='/'+created.info.id;
    let next=0;
    async function upload(){
      while(next<items.length){
        const {input,bytes,sha,reference:r}=items[next++];
        for(let off=0;off<bytes;off+=2097152){
          await request(batch+'/files/'+r.id+'?offset='+off+'&size='+bytes+'&sha256='+sha,'PUT',input.subarray(off,off+2097152));
        }
      }
    }
    const sampled=new Map(),queued=new Map();
    const stop=Date.now()+240000;
    async function observe(){
      while(Date.now()<stop){
        const {summary,files}=await request(batch+'?size=200');
        assert.equal(summary.failed,0);
        for(const p of files){
          if(p.state==='queued')queued.set(p.id,p.prediction);
          if(p.state!=='running')continue;
          assert.equal(p.end??null,null);
          assert.ok(p.dispatch.ms>0);
          if(sampled.has(p.id))assert.deepEqual(fixed(p),sampled.get(p.id));
          sampled.set(p.id,fixed(p));
        }
        if(summary.done===items.length)return {files,summary};
        await delay(28);
      }
      throw Error('Adaptive run timed out');
    }
    const [{files,summary}]=await Promise.all([observe(),...Array.from({length:settings.parallel},upload)]);
    assert.ok(sampled.size>0);
    for(const [i,p] of files.entries()){
      assert.equal(p.sha256,items[i].sha);
      assert.equal(p.state,'done');
      assert.ok(p.dispatch.ms>0&&p.basePrediction>0&&p.prediction>0);
      assert.ok(p.dispatch.observations<=8);
      assert.ok(p.ready<=p.start&&p.start<=p.end);
      if(sampled.has(p.id))assert.deepEqual(fixed(p),sampled.get(p.id));
      if(queued.has(p.id))assert.equal(p.prediction,queued.get(p.id));
      const times=['startupMs','decodeMs','previewMs','renderMs','verifyMs'].map(k=>p.times[k]);
      assert.ok(times.every(x=>Number.isFinite(x)&&x>=0));
      assert.ok(times.reduce((s,n)=>s+n,0)<=elapsed(p)+2);
      assert.equal(p.outputs.length,1);
      const signature=[p.basePrediction,p.outputs[0].sha256];
      if(repeat)assert.deepEqual(signature,locked.get(p.sha256));
      locked.set(p.sha256,signature);
    }
    const csv=await request(batch+'/photos.csv');
    assert.match(csv,/dispatch_prediction_ms,dispatch_source,dispatch_observations/);
    assert.match(csv,/startup_ms,decode_ms,preview_ms,render_ms,verify_ms/);
    const hits=files.filter(p=>p.dispatch.repeat).length;
    if(repeat)assert.ok(hits>=48);
    else assert.equal(hits,0);
    const line={seed,kind:repeat?'repeat':rows.length?'unseen':'first',...scores(files),hits,sampled:sampled.size,
      startupMs:summary.info.warmupMs??0,stagesMs:Object.fromEntries(['startupMs','decodeMs','previewMs','renderMs','verifyMs']
        .map(k=>[k,round(avg(files.map(p=>p.times[k])))]))};
    rows.push(line);
    console.log(JSON.stringify(line));
  }
  mkdirSync('.local/checks',{recursive:true});
  writeFileSync('.local/checks/prospective.json',JSON.stringify({settings,columns:['base','admission','dispatch'],rows},null,2)+'\n');
}finally{await studio.close()}
