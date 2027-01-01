// Ordinary studio path. 11 original datasets x 4 configurations x 2 orders, after a separate warm-up.
import {spawn} from 'node:child_process';
import {randomInt,createHash} from 'node:crypto';
import {tmpdir} from 'node:os';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {join,resolve,dirname} from 'node:path';
import {mkdtempSync,mkdirSync,writeFileSync,readFileSync,realpathSync,existsSync,appendFileSync} from 'node:fs';
import {setTimeout as delay} from 'node:timers/promises';
import assert from 'node:assert/strict';
const here=dirname(fileURLToPath(import.meta.url));
const svc=resolve(here,'../../../PhotoService');
const [exe,input,out]=process.argv.slice(2,5).map(p=>resolve(p));
const smoke=process.argv[5]==='--smoke';
assert(exe && input && out && existsSync(exe) && existsSync(input) && !existsSync(out));
process.chdir(svc);
const {sourceBatch,seeds,checkInputs}=await import(pathToFileURL(join(svc,'study/fixtures.mjs')));
checkInputs(input);
const common=JSON.parse(readFileSync('docs/demo/settings.json','utf8'));
assert.equal(common.policy,'Range');
assert.equal(common.threads,1);
assert(!common.learn && !common.adaptive);
const sha=x=>createHash('sha256').update(x).digest('hex');
const folder=mkdtempSync(join(tmpdir(),'pq-factors-'));
const port=randomInt(21000,44000);
const url='http://127.0.0.1:'+port+'/api/';
const configs=['1-B','2-B','2-S','1-S'];
const order=[];
for(let i=0;i<seeds.length;++i){
  for(const k of [0,1,3,2]) order.push([seeds[i],configs[(k+i)%4]]);
}
const plan=smoke?order.slice(0,4):[...order,...[...order].reverse()];
const config={start:new Date().toISOString(),exe:sha(readFileSync(exe)),protocol:sha(readFileSync(join(here,"Протокол.md"))),
  common,plan,smoke,node:process.version};
mkdirSync(out,{recursive:true});
function save(name,data){
 writeFileSync(join(out,name+'.json'),JSON.stringify(data,null,1));
}
save('plan',config);
const server=spawn(exe,[],{windowsHide:true,stdio:['ignore','ignore','pipe'],
 env:{...process.env,PHOTOQUEUE_PORT:String(port),PHOTOQUEUE_DATA:folder}});
server.stderr.on('data',b=>appendFileSync(join(out,'stderr.log'),b));
async function api(path,method='GET',data){
  const binary=Buffer.isBuffer(data);
  const r=await fetch(url+path,{method,headers:{'X-PhotoQueue':'studio','Content-Type':binary?'application/octet-stream':'application/json'},
    body:data?(binary?data:JSON.stringify(data)):undefined,signal:AbortSignal.timeout(60000)});
  const text=await r.text();
  if(!r.ok)throw Error(r.status+' '+text.slice(0,200));
  return text?JSON.parse(text):null;
}
async function run(k,seed,policy){
  const workers=+policy[0],collect=policy.endsWith('B');
  const batch=sourceBatch(input,seed),items=batch.items;
  const settings={...common,workers,collect,parallel:1,smallFirst:false,adaptive:false};
  const started=new Date().toISOString();
  const b=await api('batches','POST',{settings,seed,pattern:'mixed',title:'Проверка '+k+' / '+seed+' / '+policy,
      files:items.map(x=>({name:x.name,bytes:x.bytes}))});
  assert.equal(b.info.settings.workers,workers);
  assert.equal(b.info.settings.collect,collect);
  const path='batches/'+b.info.id;
  for(const item of items){
    const {bytes,input,sha,reference:r}=item;
    for(let offset=0;offset<bytes;offset+=2097152){
      await api(path+'/files/'+r.id+'?offset='+offset+'&size='+bytes+'&sha256='+sha,'PUT',input.subarray(offset,offset+2097152));
    }
  }
  const until=Date.now()+240000;
  let record;
  while(Date.now()<until){
    const brief=await api(path+'?size=1');
    assert.equal(brief.summary.failed+brief.summary.cancelled,0);
    if(brief.summary.done===items.length){record=await api(path+'?size=200');break;}
    await delay(350);
  }
  assert(record,'Нет готового результата');
  const {summary,files,monitor}=record;
  assert.equal(files.length,items.length);
  assert.equal(summary.done,items.length);
  assert.equal(summary.elapsed,Math.max(...files.map(f=>f.end)));
  if(collect)assert.equal(new Set(files.map(x=>x.ready)).size,1);
  for(const [i,p] of files.entries()){
    const r=items[i].reference;
    assert.equal(p.id,r.id);
    assert.equal(p.sha256,r.source_sha256);
    assert.equal(p.transferred,p.bytes);
    assert.equal(p.bytes,items[i].bytes);
    assert.equal(p.worker>=1 && p.worker<=workers,true);
    assert(!p.calibrated && p.prediction===r.prediction_ms && p.lower===r.lower_ms && p.upper===r.upper_ms);
    assert(p.validated<=p.ready && p.ready<=p.start && p.start<=p.end);
    assert.equal(p.outputs.map(x=>x.sha256).join('|'),r.output_sha256);
    for(const f of p.outputs){
      assert.equal(sha(readFileSync(join(folder,b.info.id,String(p.id),'v'+f.version+'.'+f.format))),f.sha256);
    }
  }
  const last=Array(workers).fill(0);
  for(const p of [...files].sort((a,b)=>a.order-b.order)){
    assert(p.start>=last[p.worker-1]);last[p.worker-1]=p.end;
  }
  const fields=['id','bytes','transferred','firstByte','lastByte','validated','ready','start','end','worker','order','decisionUs','prediction','width','height','position','times'];
  const selected=files.map(p=>Object.fromEntries(fields.map(key=>[key,p[key]])));
  save(k<0?'warmup':String(k).padStart(3,'0'),{k,seed,policy,started,end:new Date().toISOString(),digest:batch.meta.digest,
    workers,collect,files:selected,monitor,versions:files.length*3,elapsed:summary.elapsed});
  console.log(k,seed,policy,summary.elapsed,'ms',monitor.length,'samples');
}
try{
   for(let i=0;i<150;i++){
     if(await api('system').then(()=>true,()=>false))break;
     await delay(200);
   }
   const info=await api('system');
   assert.equal(realpathSync.native(info.storage),realpathSync.native(folder));
   await run(-1,seeds[0],'2-B');
   for(const [k,pair] of plan.entries())await run(k,...pair);
   assert.equal(sha(readFileSync(exe)),config.exe);
   config.finish=new Date().toISOString();
   save('plan',config);
} finally {server.kill()}
