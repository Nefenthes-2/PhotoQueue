// Independent reconstruction from exported CSV files. No scheduler imports.
import {readFileSync,existsSync} from 'node:fs';
import {join} from 'node:path';
import {createHash} from 'node:crypto';
import assert from 'node:assert/strict';
export const methods=['FIFO','SPJF','SPJF+T','SPJF@6000','Interval+T','Boost-5000@6000','Boost-2400@6000','Step','Range','Cutoff50+T','Range+Cutoff50'];
export const modes=['together','paced'];
export const speedLimit=1.25;
export const names={'SPJF@6000':'SPJF · 6 с','Boost-5000@6000':'Boost 5000','Boost-2400@6000':'Boost 2400','Range+Cutoff50':'Range + Cutoff50'};
export const mean=(rows,f=x=>x)=>rows.reduce((s,x)=>s+f(x),0)/rows.length;
export const quantile=(values,p)=>[...values].sort((a,b)=>a-b)[Math.ceil(p*values.length)-1];
export const digest=contents=>createHash('sha256').update(contents).digest('hex');
export const json=file=>JSON.parse(readFileSync(file,'utf8'));
const close=(a,b)=>assert.ok(Number.isFinite(a)&&Number.isFinite(b)&&Math.abs(a-b)<1e-7*Math.max(1,Math.abs(b)),a+' != '+b);
// The server forbids CR and LF in source names. The remaining fields in the
// measured study are single-line as well. Doubled quotes are decoded.
export function parse(file){
  const [header,...lines]=readFileSync(file,'utf8').trim().split(/\r?\n/);
  const keys=header.split(',');
  return lines.map(line=>{
    const row={},cells=[...(','+line).matchAll(/,(?:"((?:[^"]|"")*)"|([^,]*))/g)];
    assert.equal(cells.length,keys.length,file);
    for(let i=0;i<keys.length;i++){
      const [,quoted,literal]=cells[i];
      row[keys[i]]=quoted!==undefined?quoted.replaceAll('""','"'):literal===''?null:
        literal==='True'?true:literal==='False'?false:Number(literal);
      assert.ok(!Number.isNaN(row[keys[i]]),keys[i]);
    }
    return row;
  });
}
function rank(method,input){
  const {prediction_ms:p,lower_ms:l,upper_ms:u,ready_ms:a}=input;
  const boost=c=>a+c*Math.log(-Math.expm1(-p/c));
  if(method==='FIFO')return a;
  if(method==='Step')return boost(2400)-(p<=250?8000:0);
  if(method.startsWith('Boost'))return boost(method.includes('5000')?5000:2400);
  if(method.startsWith('Range')){
    const fraction=u<=250?1:l>=250?0:Math.log(250/l)/Math.log(u/l);
    return boost(2400)-8000*fraction;
  }
  return p;
}
function expected(queue,now,method,left){
  const age=now-queue[0].ready_ms;
  const threshold=['FIFO','SPJF'].includes(method)?Infinity:
    ['SPJF+T','Interval+T','Cutoff50+T','Range+Cutoff50'].includes(method)?3000:6000;
  const first=(reason,size=0,candidate=queue[0].id)=>[0,reason,size,candidate];
  const index=(n,key)=>{
    let winner=0;
    for(let i=1;i<n;i++)if(key(queue[i])<key(queue[winner]))winner=i;
    return winner;
  };
  if(method==='FIFO')return first('fifo');
  if(age>=threshold||left>0){
    if(!method.includes('Cutoff'))return first('aging',1);
    const n=left||queue.filter(p=>p.ready_ms-queue[0].ready_ms<=50).length;
    if(age>=6000)return first('aging',n);
    const k=index(n,x=>x.prediction_ms);
    return [k,'cohort',n,queue[k].id];
  }
  const k=index(queue.length,x=>x.rank);
  if(method==='Interval+T'&&k&&queue.slice(0,k).some(p=>p.lower_ms<=queue[k].upper_ms))
    return first('overlap',0,queue[k].id);
  const reason=method==='Interval+T'&&k?'separated':
    /^(SPJF|Cutoff|Interval)/.test(method)?'shortest':'rank';
  return [k,reason,0,queue[k].id];
}
function verifyRun(files,run,record,summary,rows){
  const method=record.method;
  assert.equal(record.source,'measured');
  assert.equal(record.workers,2);
  assert.equal(rows.length,files.length);
  assert.equal(new Set(rows.map(x=>x.id)).size,rows.length);
  const input=files.map((f,i)=>{
    const job={...f,ready_ms:Math.floor(i/run.releaseGroup)*run.releaseEveryMs};
    job.rank=rank(method,job);
    return job;
  });
  let arrived=0,left=0,last=0;
  const busy=[0,0],queue=[];
  for(const [i,x] of rows.entries()){
    assert.equal(x.step,i+1);
    assert.ok(x.worker===1||x.worker===2);
    assert.ok(x.start_ms>=busy[x.worker-1]&&x.start_ms>=last&&x.end_ms>x.start_ms);
    last=x.start_ms;
    busy[x.worker-1]=x.end_ms;
    while(arrived<input.length&&input[arrived].ready_ms<=last)queue.push(input[arrived++]);
    assert.equal(x.queue,queue.length);
    const check=expected(queue,last,method,left);
    assert.deepEqual([x.position,x.reason,x.group_size,x.candidate],check,method+' assignment '+x.step);
    const [job]=queue.splice(x.position,1);
    left=method.includes('Cutoff')?Math.max(0,x.group_size-1):0;
    for(const k of ['id','ready_ms','large','prediction_ms','lower_ms','upper_ms'])assert.equal(x[k],job[k]);
    close(x.rank,job.rank);
    assert.equal(x.end_ms-x.start_ms,x.service_ms);
    assert.equal(x.end_ms-x.ready_ms,x.latency_ms);
    assert.equal(x.start_ms-x.ready_ms,x.wait_ms);
  }
  assert.equal(queue.length,0);
  const big=rows.filter(x=>x.large);
  const small=rows.filter(x=>!x.large);
  assert.equal(big.length,10);
  const values={count:rows.length,large:big.length,mean_ms:mean(rows,x=>x.latency_ms),
    mean_wait_ms:mean(rows,x=>x.wait_ms),p95_wait_ms:quantile(rows.map(x=>x.wait_ms),.95),
    p99_large_wait_ms:quantile(big.map(x=>x.wait_ms),.99),large_mean_wait_ms:mean(big,x=>x.wait_ms),
    late:rows.filter(x=>x.wait_ms>6000).length,large_late:big.filter(x=>x.wait_ms>6000).length,
    duration_ms:Math.max(...busy),max_wait_ms:Math.max(...rows.map(x=>x.wait_ms)),
    reordered:rows.filter(x=>x.position>0).length,protected:rows.filter(x=>x.group_size>0).length,
    avg_queue:mean(rows,x=>x.queue)};
  for(const [key,value] of Object.entries(values))close(record[key],value);
  assert.equal(summary.method,method);
  for(const [key,value] of Object.entries({mean:values.mean_ms,wait:values.mean_wait_ms,p95:values.p95_wait_ms,
    largeWait:values.large_mean_wait_ms,largeP99:values.p99_large_wait_ms,duration:values.duration_ms,
    late:values.late*100/rows.length,largeLate:values.large_late*100/big.length,protected:values.protected,
    maxWait:values.max_wait_ms,reordered:values.reordered,avgQueue:values.avg_queue}))close(summary[key],value);
  return {...values,service_ms:mean(rows,x=>x.service_ms),small_mean_ms:mean(small,x=>x.latency_ms),
    mae_ms:mean(rows,x=>Math.abs(x.service_ms-x.prediction_ms)),
    covered:rows.filter(x=>x.lower_ms<=x.service_ms&&x.service_ms<=x.upper_ms).length,
    order_hash:digest(rows.map(x=>x.id).join(','))};
}

export function inspect(folder,pass,partial=false){
  const config=json(join(folder,'plan.json'));
  assert.equal(config.count,50);
  assert.equal(config.plan.length,11);
  assert.equal(config.settings.learn,false);
  assert.equal(config.settings.workers,2);
  assert.equal(config.settings.threads,1);
  assert.equal(config.settings.recipe.versions.length,3);
  const blocks=[],inputs=new Map();
  assert.deepEqual(config.plan.map(e=>e.seed).sort(),Array.from({length:11},(_,i)=>361001+i));
  for(const entry of config.plan){
    assert.deepEqual(entry.runs.map(r=>r.mode).sort(),[...modes].sort());
    for (const run of entry.runs) assert.deepEqual([...run.policies].sort(),[...methods].sort());
  }
  for(const mode of modes)for(const m of methods){
    const columns=config.plan.map(b=>b.runs.find(x=>x.mode===mode).policies.indexOf(m));
    assert.deepEqual(columns.sort((a,b)=>a-b),methods.map((_,i)=>i));
  }
  for(const entry of config.plan){
    const {seed}=entry;
    const root=join(folder,'raw',String(seed));
    if(partial&&!existsSync(join(root,'inputs.json')))continue;
    const meta=json(join(root,'inputs.json'));
    assert.equal(meta.seed,seed);
    assert.equal(meta.pattern,'mixed');
    const files=parse(join(root,'photos.csv'));
    assert.equal(files.length,config.count);
    assert.equal(digest(files.map(x=>x.source_sha256).join('\n')),meta.digest);
    assert.equal(new Set(files.map(x=>x.source_sha256)).size,config.count);
    assert.equal(files.reduce((sum,f)=>sum+f.bytes,0),meta.bytes);
    assert.equal(files.reduce((sum,f)=>sum+f.output_bytes,0),meta.outputBytes);
    files.forEach((f,i)=>{
      assert.equal(f.id,i+1);
      assert.equal(f.seq,f.id);
      assert.equal(f.ready_ms,files[0].ready_ms);
      assert.ok(f.width>0&&f.height>0&&f.prediction_ms>0);
      close(f.lower_ms,f.prediction_ms/2.2);
      close(f.upper_ms,f.prediction_ms*2.2);
      assert.equal(f.state,'done');
      assert.equal(f.calibrated,false);
      assert.equal(f.large,f.width*f.height>=4000000);
      assert.equal(f.bytes,f.accepted_bytes);
      assert.match(f.source_sha256,/^[a-f0-9]{64}$/);
      assert.match(f.output_sha256,/^[a-f0-9]{64}(\|[a-f0-9]{64}){2}$/);
    });
    inputs.set(seed,{files,meta,initial:digest(readFileSync(join(root,'photos.csv')))});
    for(const run of entry.runs){
      const dir=join(root,run.mode);
      if(partial&&!existsSync(join(dir,'report.json')))continue;
      const r=json(join(dir,'report.json'));
      assert.equal(r.state,'done');
      assert.equal(r.plan.measure,true);
      assert.equal(r.plan.threads,1);
      assert.equal(r.plan.versions,3);
      assert.equal(r.plan.releaseEveryMs,run.mode==='paced'?600:0);
      assert.equal(r.plan.releaseGroup,5);
      assert.equal(run.releaseEveryMs,r.plan.releaseEveryMs);
      assert.equal(run.releaseGroup,r.plan.releaseGroup);
      assert.equal(r.completed,550);
      assert.equal(r.verifiedVersions,1650);
      assert.equal(r.digest,meta.digest);
      assert.deepEqual(r.plan.policies,run.policies);
      assert.deepEqual([...run.policies].sort(),[...methods].sort());
      const records=parse(join(dir,'comparison.csv'));
      assert.deepEqual(records.map(x=>x.method),run.policies);
      const trials=records.map((rec,i)=>{
        const method=rec.method;
        const rows=parse(join(dir,method+'.csv'));
        const values=verifyRun(files,run,rec,r.results[i],rows);
        return {pass,seed,mode:run.mode,method,slot:i+1,...values,rows};
      });
      const speeds=trials.map(x=>x.service_ms);
      const ratio=Math.max(...speeds)/Math.min(...speeds);
      blocks.push({pass,seed,mode:run.mode,ratio,stable:ratio<=speedLimit,started:r.created,verified:r.verifiedAt,
        batch:r.plan.batchId,inputs:meta.digest,trials});
    }
  }
  if(!partial){assert.equal(inputs.size,11);assert.equal(blocks.length,22)}
  return {config,blocks,inputs};
}
