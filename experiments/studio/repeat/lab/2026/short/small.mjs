// Small-prefix experiment. The only server contacted is the fresh child under a unique temporary root.
import {spawn} from 'node:child_process';
import {randomInt,createHash} from 'node:crypto';
import {tmpdir,cpus,totalmem,release} from 'node:os';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {join,resolve,dirname} from 'node:path';
import {mkdtempSync,mkdirSync,writeFileSync,readFileSync,realpathSync,existsSync,appendFileSync,renameSync} from 'node:fs';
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
assert.equal(common.workers,2);
assert.equal(common.threads,1);
assert(common.collect && !common.learn && !common.adaptive);
const sha=x=>createHash('sha256').update(x).digest('hex');
const digest=f=>sha(readFileSync(f));
const stamp=()=>new Date().toISOString();
const exeHash=digest(exe);
const expected=process.argv[5]==='--sha256' ? process.argv[6] : 'ba08145265a29aca5846ae356b0359d6f7e684623acd2e41c9759e1b5c057415';
assert.match(expected,/^[a-f0-9]{64}$/);
assert.equal(exeHash,expected);
const folder=mkdtempSync(join(tmpdir(),'pq-small-'));
const port=randomInt(21000,44000),url='http://127.0.0.1:'+port+'/api/';
const methods=['FIFO','Range','Boost-2400@6000','Boost-5000@6000'];
const first=[];
for(let i=0;i<seeds.length;++i){
  for(const size of (i%2===0?[20,10]:[10,20])){
    const position=i+(size===10?1:0);
    for(const mode of (position%2===0?['together','paced']:['paced','together'])){
      const policies=[0,1,3,2].map(x=>methods[(x+position+(mode==='paced'?2:0))%4]);
      first.push({pass:1,seed:seeds[i],size,mode,policies});
    }
  }
}
const second=first.slice().reverse().map(x=>({...x,pass:2,policies:x.policies.slice().reverse()}));
const plan=smoke?[first[0],first[2],second.at(-1)]:[...first,...second];
const config={start:stamp(),exe:exeHash,protocol:digest(join(here,'Протокол.md')),extra:digest(join(here,'Сравнение с Boost.md')),
  script:digest(fileURLToPath(import.meta.url)),settings:common,plan,smoke,node:process.version,
  cpu:cpus()[0].model,logicalProcessors:cpus().length,ramGiB:Math.round(totalmem()/2**30),windows:release()};
mkdirSync(out,{recursive:true});
function save(name,data){
 const file=join(out,name+'.json');
 writeFileSync(file+'.part',JSON.stringify(data,null,1)+'\n');
 renameSync(file+'.part',file);
}
save('plan',config);
const log=(...args)=>{const line=[stamp(),...args].join(' ');appendFileSync(join(out,'run.log'),line+'\n');console.log(line)};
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
const batches=new Map();
async function prepare(seed,size){
  const key=seed+'-'+size;
  if(batches.has(key))return batches.get(key);
  const items=sourceBatch(input,seed).items.slice(0,size);
  const b=await api('batches','POST',{settings:common,seed,pattern:'mixed',title:'Проверка '+key,
      files:items.map(x=>({name:x.name,bytes:x.bytes}))});
  assert.deepEqual(b.info.settings,common);
  const id=b.info.id,path='batches/'+id;
  assert.match(id,/^[a-f0-9]{32}$/);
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
  assert(record,'Партия не завершилась');
  const {summary,files}=record;
  assert.equal(files.length,items.length);
  assert.equal(summary.done,items.length);
  assert.equal(new Set(files.map(x=>x.ready)).size,1);
  for(const [i,p] of files.entries()){
    const r=items[i].reference;
    assert.equal(p.sequence,i+1);
    assert.deepEqual([p.id,p.sha256,p.width,p.height,p.format,p.prediction,p.lower,p.upper,p.calibrated],
       [r.id,r.source_sha256,r.width,r.height,r.format,r.prediction_ms,r.lower_ms,r.upper_ms,false]);
    assert.equal(p.outputs.map(x=>x.sha256).join('|'),r.output_sha256);
    assert.equal(p.outputs.length,3);
  }
  const check=()=>{
    for(const p of files){
      const base=join(folder,id,String(p.id));
      assert.equal(digest(join(base,'source')),p.sha256);
      for(const f of p.outputs)assert.equal(digest(join(base,'v'+f.version+'.'+f.format)),f.sha256);
    }
  };
  check();
  const inputs=files.map(p=>({id:p.id,input:p.sha256,bytes:p.bytes,width:p.width,height:p.height,
   prediction:p.prediction,lower:p.lower,upper:p.upper,outputs:p.outputs.map(x=>x.sha256)}));
  const signature=sha(files.map(p=>p.sha256).join('\n'));
  save('inputs-'+key,{seed,size,id,signature,inputs});
  const prepared={id,files,signature,check};
  batches.set(key,prepared);
  log('ready',key,files.filter(p=>p.width*p.height>=4000000).length,'large');
  return prepared;
}
async function compare(k,choice){
 const {mode,pass,policies,seed,size}=choice;
 const {id,files,signature,check}=await prepare(seed,size);
 const releaseEveryMs=mode==='together'?0:600,releaseGroup=5;
 const started=stamp();
 const job=await api('experiments','POST',{scenario:{},policies,measure:true,batchId:id,releaseEveryMs,releaseGroup});
 const endpoint='experiments/'+job.id;
 assert.equal(job.plan.releaseEveryMs,releaseEveryMs);
 assert.equal(job.plan.releaseGroup,releaseGroup);
 assert.equal(job.plan.measure,true);
 assert.equal(job.plan.versions,3);
 assert.equal(job.plan.batchId,id);
 const until=Date.now()+600000;
 let r;
 do{
   if(Date.now()>until)throw new Error('Время ожидания превышено');
   await delay(800);r=await api(endpoint);
 }while(r.state==='running');
 assert.equal(r.state,'done',r.error);
 assert.equal(r.completed,size*policies.length);
 assert.deepEqual(r.results.map(x=>x.method),policies);
 const data={};
 for (const m of policies){
    const {trace,metrics}=await api(endpoint+'/trace?method='+encodeURIComponent(m));
    assert.equal(trace.length,size);
    assert.equal(new Set(trace.map(x=>x.id)).size,size);
    const last=[0,0];
    for(const [j,item] of trace.entries()){
       const p=files[item.id-1];
       assert.equal(item.order,j+1);
       assert.equal(item.arrival,Math.floor((item.id-1)/releaseGroup)*releaseEveryMs);
       assert([1,2].includes(item.worker));
       assert(item.start>=item.arrival && item.end>item.start && item.start>=last[item.worker-1]);
       last[item.worker-1]=item.end;
       assert.equal(item.large,p.width*p.height>=4000000);
       for(const key of ['prediction','lower','upper'])assert.equal(item[key],p[key]);
       if(m==='FIFO')assert.equal(item.order,item.id);
    }
    assert.equal(metrics.mean,trace.reduce((n,x)=>n+x.end-x.arrival,0)/size);
    assert.equal(metrics.duration,Math.max(...last));
    data[m]={metrics,trace};
 }
 check();
 save(String(k).padStart(3,'0'),{started,finished:stamp(),k,...choice,signature,report:r,data,verifiedVersions:r.completed*r.plan.versions});
 log(k+1,'/',plan.length,seed,size,pass,mode,...policies.map(m=>m+'='+data[m].metrics.mean.toFixed(2)));
}
try{
   for(let i=0;i<150;i++){
     if(await api('system').then(()=>true,()=>false))break;
     await delay(200);
   }
   const info=await api('system');
   assert.equal(realpathSync.native(info.storage),realpathSync.native(folder));
   for(const [k,choice] of plan.entries())await compare(k,choice);
   assert.equal(digest(exe),config.exe);
   config.finish=stamp();
   config.runs=plan.length*methods.length;
   config.versions=plan.reduce((sum,z)=>sum+z.size*3*methods.length,0);
   save('plan',config);
   log('done',config.runs,'runs',config.versions,'outputs');
} finally {server.kill()}
