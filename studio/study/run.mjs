// Real end-to-end comparison, run from PhotoService. No changes to the user's database.
import { createRequire } from 'node:module';
import { spawn } from 'node:child_process';
import { randomInt, createHash } from 'node:crypto';
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, writeFileSync, readFileSync, mkdirSync, renameSync, realpathSync } from 'node:fs';
import { cpus, tmpdir, release, totalmem } from 'node:os';
import { join, resolve, dirname, basename } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { checkInputs,uploadBatch } from './fixtures.mjs';
const require = createRequire(resolve(process.env.PHOTOQUEUE_WEB ?? 'src/Web','package.json'));
const binary = resolve(process.argv[2] || 'app/PhotoQueue.Studio.exe');
const out = resolve(process.argv[3] || 'study/repeat');
// Optional second pass over an existing study-only database. Use the same
// original bytes, forecasts and reference outputs, even if Edge has since changed.
const archive=process.argv[4]==='--fixtures'?resolve(process.argv[5]):null;
const reference = !archive&&process.argv[4] && resolve(process.argv[4]);
const mirrored=!!reference;
if(['study/series','study/reverse','study/results'].some(folder=>resolve(folder).toLowerCase()===out.toLowerCase()))
  throw Error('Choose a new directory for the repeat experiment.');
if(archive)checkInputs(archive);
if(mirrored)assert.notEqual(reference,out);
const edge = process.env.PHOTOQUEUE_BROWSER || ((process.env['ProgramFiles(x86)']||process.env.ProgramFiles||'.')+'/Microsoft/Edge/Application/msedge.exe');
const methods = ['FIFO','Range','SPJF+T','Boost-2400@6000','Interval+T','Cutoff50+T',
  'SPJF','Step','Range+Cutoff50','Boost-5000@6000','SPJF@6000'];
const count = 50;
const seeds = Array.from({length:11},(_,i)=>361001+i);
const modes = {together:0, paced:600};
const size = 5;
const settings = JSON.parse(readFileSync('docs/demo/settings.json','utf8'));
const hash = (file)=>createHash('sha256').update(readFileSync(file)).digest('hex');
const hashInputs = (photos)=>createHash('sha256').update(photos.map(p=>p.sha256).join('\n')).digest('hex');
// Every method occupies each ordinal position once in each condition. The
// complementary reversed sequence balances the immediate predecessor overall.
function order(i, mode) {
  const seq=[0,1,10,2,9,3,8,4,7,5,6].map(k=>methods[(k+i*7)%11]);
  return mode==='together' ? seq : seq.reverse();
}
const plan = seeds.map((seed,i)=>({seed,runs:(i%2?['paced','together']:['together','paced'])
  .map(mode=>({mode,releaseEveryMs:modes[mode],releaseGroup:size,policies:order(i,mode)}))}));
if(mirrored){
  plan.reverse();
  for(const entry of plan)for(const run of entry.runs.reverse())run.policies.reverse();
}
const port=randomInt(20000,45000);
const root=mirrored?realpathSync.native(process.argv[5]):mkdtempSync(join(tmpdir(),'pq-measured-'));
assert.equal(realpathSync.native(tmpdir()),dirname(realpathSync.native(root)));
assert.match(basename(root),/^pq-measured-[a-zA-Z0-9]{6}$/);
if(mirrored)assert.ok(existsSync(join(root,'studio.db')));
const url='http://127.0.0.1:'+port;
const stamp=()=>new Date().toISOString();
const log=(...args)=>console.log(stamp(),...args);
function save(name,data){
  const file=join(out,name);
  mkdirSync(dirname(file),{recursive:true});
  writeFileSync(file+'.part',typeof data==='string'?data:JSON.stringify(data,null,2)+'\n');
  renameSync(file+'.part',file);
}
async function request(path,body,plain=false){
  const r=await fetch(url+'/api/'+path,{method:body?'POST':'GET',
    headers:{'X-PhotoQueue':'studio','Content-Type':'application/json'},
    body:body?JSON.stringify(body):undefined,signal:AbortSignal.timeout(15000)});
  if(!r.ok)throw Error(path+' '+r.status+' '+await r.text());
  return plain?r.text():r.json();
}
async function prepareBatch(seed){
  if(mirrored){
    const previous=JSON.parse(readFileSync(join(reference,'raw',String(seed),'inputs.json'),'utf8'));
    const reports=Object.keys(modes).map(mode=>JSON.parse(readFileSync(join(reference,'raw',String(seed),mode,'report.json'),'utf8')));
    const before=(await request('batches')).find(b=>b.info.seed===seed);
    assert.ok(before&&reports.every(r=>r.plan.batchId===before.info.id&&r.state==='done'&&r.digest===previous.digest));
    return inspectBatch(seed,previous.edge);
  }
  if(archive){
    const data=await uploadBatch(url,archive,seed);
    return inspectBatch(seed,data.edge);
  }
  const {chromium}=require('playwright-core');
  const browser=await chromium.launch({executablePath:edge,headless:true,
    args:['--disable-background-networking','--no-first-run','--disable-sync']});
  const errors=[];
  try{
    const page=await browser.newPage({viewport:{width:1366,height:840}});
    page.on('pageerror',err=>errors.push(err.message));
    page.setDefaultTimeout(30000);
    const click=name=>page.getByRole('button',{name,exact:true}).first().click();
    await page.goto(url,{waitUntil:'networkidle'});
    await page.getByRole('button',{name:/Тестовые файлы/}).click();
    await page.locator('#generated-count').fill(String(count));
    await page.locator('#seed').fill(String(seed));
    await page.getByRole('button',{name:/Добавить [0-9]+ файл/}).click();
    await click('Настроить профиль');
    await click('Каталог магазина');
    await click('Применить');
    await click('Дополнительные настройки');
    await page.getByText('Дождаться всех файлов',{exact:true}).click();
    await click('Применить');
    const adaptive=page.getByText('Автопрогноз',{exact:true});
    if(await adaptive.count()&&await page.getByRole('checkbox',{name:/Автопрогноз/}).isChecked())await adaptive.click();
    await click('Начать обработку');
    await page.getByText(count+' из '+count+' готово',{exact:true}).waitFor({timeout:240000});
    assert.deepEqual(errors,[]);
    return inspectBatch(seed,browser.version());
  }finally{await browser.close()}
}
async function inspectBatch(seed,edgeVersion){
    const b=(await request('batches')).find(b=>b.info.seed===seed);
    assert.equal(b.info.pattern,'mixed');
    assert.deepEqual(b.info.settings,settings);
    assert.equal(b.failed,0);
    assert.equal(b.done,count);
    const endpoint='batches/'+b.info.id;
    const {files}=await request(endpoint+'?size=200');
    assert.equal(files.length,count);
    assert.equal(new Set(files.map(x=>x.sha256)).size,count);
    assert.equal(files.filter(p=>p.width*p.height>=4000000).length,count/5);
    assert.equal(new Set(files.map(p=>p.ready)).size,1);
    assert.ok(files.every((p,i)=>p.id===i+1&&p.sequence===p.id&&!p.calibrated&&p.outputs.length===3));
    const checked=()=>{
      for (const p of files){
        const path=join(root,b.info.id,String(p.id));
        assert.equal(hash(join(path,'source')),p.sha256);
        for(const v of p.outputs)assert.equal(hash(join(path,'v'+v.version+'.'+v.format)),v.sha256);
      }
    };
    checked();
    const digest=hashInputs(files);
    const prefix='raw/'+seed+'/';
    const meta={seed,pattern:'mixed',digest,edge:edgeVersion,bytes:b.bytes,outputBytes:b.outputBytes};
    if(mirrored){
      assert.deepEqual(JSON.parse(readFileSync(join(reference,prefix+'inputs.json'),'utf8')),meta);
      assert.equal(readFileSync(join(reference,prefix+'photos.csv'),'utf8'),await request(endpoint+'/photos.csv',null,true));
    }
    if(existsSync(join(out,prefix+'inputs.json'))){
      assert.deepEqual(JSON.parse(readFileSync(join(out,prefix+'inputs.json'),'utf8')),meta);
      const saved=readFileSync(join(out,prefix+'photos.csv'),'utf8');
      for(const p of files)for(const v of p.outputs)assert.ok(saved.includes(v.sha256));
    }else{
      save(prefix+'photos.csv',await request(endpoint+'/photos.csv',null,true));
      save(prefix+'inputs.json',meta);
    }
    log('Ready',seed,b.bytes,'bytes,',digest);
    return {id:b.info.id,files,checked,digest,prefix};
}
async function compare(batch,run){
  const {id,files,digest,prefix}=batch;
  const {mode,policies,releaseEveryMs,releaseGroup}=run;
  const dest=prefix+mode+'/';
  if(existsSync(join(out,dest+'report.json')))return;
  const job=await request('experiments',{scenario:{},policies,measure:true,batchId:id,releaseEveryMs,releaseGroup});
  const endpoint='experiments/'+job.id;
  assert.equal(job.plan.releaseEveryMs,releaseEveryMs);
  assert.equal(job.plan.releaseGroup,releaseGroup);
  assert.equal(job.plan.measure,true);
  assert.equal(job.plan.versions,3);
  let step=-1;
  const stop=Date.now()+30*60000;
  for(;;){
    if(Date.now()>stop)throw new Error('Timed out: '+endpoint);
    const r=await request(endpoint);
    const now=Math.floor(r.completed/count);
    if(now!==step){step=now;log(prefix,mode,now+'/'+policies.length,policies[now]||'finished')}
    if(r.state==='running'){await delay(850);continue}
    assert.equal(r.state,'done',r.error);
    assert.equal(r.completed,count*policies.length);
    assert.deepEqual(r.results.map(x=>x.method),policies);
    const csv=await request(endpoint+'/comparison.csv',null,true);
    assert.equal(csv.match(/"measured"/g)?.length,policies.length);
    for (const m of policies){
      const path=endpoint+'/trace?method='+encodeURIComponent(m);
      const {trace,metrics}=await request(path);
      assert.equal(trace.length,count);
      assert.equal(new Set(trace.map(x=>x.id)).size,count);
      const last=[0,0];
      for(const [k,item] of trace.entries()){
        const p=files[item.id-1];
        assert.equal(item.order,k+1);
        assert.equal(item.arrival,Math.floor((item.id-1)/releaseGroup)*releaseEveryMs);
        assert.ok(item.start>=item.arrival && item.end>item.start && item.start>=last[item.worker-1]);
        last[item.worker-1]=item.end;
        assert.equal(item.large,p.width*p.height>=4000000);
        for(const key of ['prediction','lower','upper'])assert.equal(item[key],p[key]);
        if(m==='FIFO')assert.equal(item.order,item.id);
      }
      assert.equal(metrics.mean,trace.reduce((n,x)=>n+x.end-x.arrival,0)/count);
      assert.equal(metrics.duration,Math.max(...last));
      save(dest+m+'.csv',await request(endpoint+'/trace.csv?method='+encodeURIComponent(m),null,true));
    }
    batch.checked();
    save(dest+'comparison.csv',csv);
    save(dest+'report.json',{...r,digest,verifiedVersions:r.completed*r.plan.versions,verifiedAt:stamp()});
    log(mode,'ok',r.results.map(x=>x.method+' '+Math.round(x.mean)).join(', '));
    return;
  }
}
log('Isolated database',root);
const server=spawn(binary,[],{windowsHide:true,stdio:'inherit',
  env:{...process.env,PHOTOQUEUE_PORT:String(port),PHOTOQUEUE_DATA:root}});
try{
  for(let i=0;i<150;i++){
    if(await fetch(url+'/api/system').then(x=>x.ok,()=>false))break;
    await delay(200);
  }
  const info=await request('system');
  assert.equal(resolve(info.storage),resolve(root));
  assert.deepEqual(info.policies.slice().sort(),methods.slice().sort());
  const config={count,settings,plan,environment:{exe:hash(binary),sheet:hash(join(dirname(binary),'wwwroot/products.png')),
    processor:cpus()[0].model,logicalProcessors:cpus().length,ramGiB:Math.round(totalmem()/2**30),windows:release(),node:process.version}};
  if(archive)config.inputs='archive';
  if(mirrored){
    const first=JSON.parse(readFileSync(join(reference,'plan.json'),'utf8'));
    assert.deepEqual(first.environment,config.environment);
    assert.deepEqual(first.settings,config.settings);
    for (const [i,pair] of first.plan.entries()) {
      const current=plan[plan.length-1-i];
      assert.equal(current.seed,pair.seed);
      for (const [j,run] of pair.runs.entries())
        assert.deepEqual({...run,policies:run.policies.slice().reverse()}, current.runs[pair.runs.length-1-j]);
    }
  }
  if(existsSync(join(out,'plan.json')))assert.deepEqual(JSON.parse(readFileSync(join(out,'plan.json'))),config);
  else save('plan.json',config);
  for(const entry of plan){
    if(entry.runs.every(r=>existsSync(join(out,'raw',String(entry.seed),r.mode,'report.json'))))continue;
    log(mirrored?'Reopening':archive?'Restoring':'Generating',entry.seed);
    const batch=await prepareBatch(entry.seed);
    for(const run of entry.runs)await compare(batch,run);
  }
  log('Complete',plan.length*2*methods.length,'measured runs');
}finally{
  server.kill();
}
