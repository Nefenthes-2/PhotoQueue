import {existsSync,mkdirSync,writeFileSync} from 'node:fs';
import {join,resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import assert from 'node:assert/strict';
import {inspect,mean,methods,modes,names,quantile,speedLimit} from './verify.mjs';

const draws=20000;
const unique=items=>Array.from(new Set(items));
const sum=items=>items.reduce((a,b)=>a+b,0);
const round=x=>Math.round(x*1e6)/1e6;
const pct=(x,y)=>(x/y-1)*100;
// In the paced experiment each group has 2 workers * 600 ms / 5 files.
// The classification uses complete, stable blocks only. Boundary cases
// whose eleven methods straddle 240 ms stay in the main and stable analyses.
const perFileBudget=2*600/5;
function classify(b){
  if(b.mode!=='paced'||!b.stable)return null;
  const service=b.trials.map(t=>t.service_ms);
  return Math.min(...service)>perFileBudget?'busy':Math.max(...service)<=perFileBudget?'free':'mixed';
}
function predictionStats(rows){
  const services=rows.map(x=>x.service_ms);
  const predicted=mean(rows,x=>x.prediction_ms);
  return {measurements:rows.length,mean_prediction_ms:predicted,mean_actual_ms:mean(services),
    mean_ratio:mean(services)/predicted,mae_ms:mean(rows,x=>Math.abs(x.service_ms-x.prediction_ms)),
    coverage_pct:mean(rows,x=>x.service_ms>=x.lower_ms&&x.service_ms<=x.upper_ms?100:0),
    min_ms:Math.min(...services),p10_ms:quantile(services,.1),p50_ms:quantile(services,.5),
    p90_ms:quantile(services,.9),max_ms:Math.max(...services)};
}
// A common speed shift can make absolute estimates poor even when they
// correctly rank files. Only compare jobs from the very same measured run.
export function ordering(rows,forecast=x=>x.prediction_ms,actual=x=>x.service_ms){
  let correct=0,ties=0,wrong=0;
  for(let i=0;i<rows.length;i++)for(let j=0;j<i;j++){
    const dp=forecast(rows[i])-forecast(rows[j]);
    const dt=actual(rows[i])-actual(rows[j]);
    if(dp===0||dt===0)ties++;
    else if((dp<0)===(dt<0))correct++;
    else wrong++;
  }
  const comparable=correct+wrong;
  assert.equal(comparable+ties,rows.length*(rows.length-1)/2);
  return {correct,wrong,ties,comparable,agreement_pct:comparable?100*correct/comparable:null};
}
function csv(data){
  const keys=Object.keys(data[0]);
  function cell(x){
    if(x===null||x===undefined)return '';
    if(typeof x==='number'){assert.ok(Number.isFinite(x));return String(round(x))}
    return '"'+String(x).replaceAll('"','""')+'"';
  }
  return '\ufeff'+keys.join(',')+'\r\n'+data.map(row=>keys.map(k=>cell(row[k])).join(',')).join('\r\n')+'\r\n';
}
function bootIndexes(n){
  // One common index array for every method. Each resampled unit contains a
  // whole seed with all its retained passes, never an individual file.
  let state=0x5911a34b;
  const matrix=new Uint8Array(draws*n);
  for(let i=0;i<matrix.length;i++){
    state^=state<<13;state^=state>>>17;state^=state<<5;
    matrix[i]=Math.floor((state>>>0)/4294967296*n);
  }
  return matrix;
}
function paired(rows,baseline,matrix){
  assert.equal(rows.length,baseline.length);
  const clusters=new Map();
  for(const [i,t] of rows.entries()){
    const ref=baseline[i];
    assert.equal(t.seed,ref.seed);
    assert.equal(t.pass,ref.pass);
    assert.equal(t.mode,ref.mode);
    if(!clusters.has(t.seed))clusters.set(t.seed,[0,0,0]);
    const item=clusters.get(t.seed);
    item[0]+=t.mean_ms;item[1]+=ref.mean_ms;item[2]++;
  }
  const bySeed=Array.from(clusters.values()),n=bySeed.length;
  const differences=bySeed.map(([m,r])=>pct(m,r)).sort((a,b)=>a-b);
  const median=differences.length%2?differences[(n-1)/2]:(differences[n/2-1]+differences[n/2])/2;
  const boot=new Float64Array(draws);
  for(let i=0;i<draws;i++){
    let m=0,r=0;
    for(let k=0;k<n;k++){
      const current=bySeed[matrix[i*n+k]];
      m+=current[0];r+=current[1];
    }
    boot[i]=pct(m,r);
  }
  boot.sort();
  return {vs:baseline[0].method,delta_ms:mean(rows,(x)=>x.mean_ms)-mean(baseline,x=>x.mean_ms),
    delta_pct:pct(mean(rows,x=>x.mean_ms),mean(baseline,x=>x.mean_ms)),median_seed_pct:median,
    bootstrap_low_pct:n>=5?boot[Math.ceil(draws*.025)-1]:null,
    bootstrap_high_pct:n>=5?boot[Math.ceil(draws*.975)-1]:null,
    seeds_faster:differences.filter(v=>v<0).length,
    blocks_faster:rows.filter((x,i)=>x.mean_ms<baseline[i].mean_ms).length,
    same_order_blocks:rows.filter((x,i)=>x.order_hash===baseline[i].order_hash).length};
}
function inScope(b,scope){
  return scope==='all'||scope==='stable'&&b.stable||scope===classify(b)||scope==='first'&&b.pass===1||scope==='reverse'&&b.pass===2;
}
function combine(blocks,scope,mode,pairs){
  const selected=blocks.filter(b=>b.mode===mode&&inScope(b,scope));
  if(!selected.length)return [];
  const groups=methods.map(m=>selected.map(b=>b.trials.find(t=>t.method===m)));
  const n=unique(selected.map(b=>b.seed)).length;
  const matrix=bootIndexes(n);
  return groups.map((group,i)=>{
    const method=methods[i];
    const timed=group.flatMap(r=>r.rows);
    const big=timed.filter(x=>x.large);
    const keys=['mean_ms','mean_wait_ms','small_mean_ms','large_mean_wait_ms','duration_ms','service_ms','mae_ms','avg_queue'];
    const average=Object.fromEntries(keys.map(k=>[k,mean(group,t=>t[k])]));
    const diff=paired(group,groups[0],matrix);
    for(let j=0;j<methods.length;j++)if(i!==j){
      pairs.push({scope,mode,method,seeds:n,blocks:group.length,...(j===0?diff:paired(group,groups[j],matrix))});
    }
    return {scope,mode,method,seeds:n,blocks:group.length,photos:timed.length,large:big.length,
      ...average,...diff,
      p95_wait_ms:quantile(timed.map(x=>x.wait_ms),.95),
      p99_large_wait_ms:quantile(big.map(x=>x.wait_ms),.99),
      mean_batch_p95_wait_ms:mean(group,t=>t.p95_wait_ms),
      mean_batch_p99_large_wait_ms:mean(group,t=>t.p99_large_wait_ms),
      max_wait_ms:Math.max(...timed.map(x=>x.wait_ms)),
      late_pct:mean(timed,x=>x.wait_ms>6000?100:0),large_late_pct:mean(big,x=>x.wait_ms>6000?100:0),
      large_delta_pct:pct(average.large_mean_wait_ms,mean(groups[0],t=>t.large_mean_wait_ms)),
      batch_delta_pct:pct(average.duration_ms,mean(groups[0],t=>t.duration_ms)),
      share_of_duration_pct:mean(group,t=>100*t.mean_ms/t.duration_ms),
      reorder_pct:mean(timed,x=>x.position>0?100:0),protection_pct:mean(timed,x=>x.group_size>0?100:0),
      coverage_pct:mean(timed,x=>x.lower_ms<=x.service_ms&&x.upper_ms>=x.service_ms?100:0),
      identical_to_spjf6:group.filter((t,k)=>t.order_hash===groups[methods.indexOf('SPJF@6000')][k].order_hash).length
    };
  });
}
export function analyze(first,second,output,partial=false){
  const original=inspect(first,1,partial);
  const reverse=second&&existsSync(join(second,'plan.json'))?inspect(second,2,partial):null;
  if(!partial)assert.ok(reverse);
  const {config,inputs}=original;
  if(reverse){
    assert.deepEqual(reverse.config.environment,config.environment);
    assert.deepEqual(reverse.config.settings,config.settings);
    for(const [seed,v] of reverse.inputs){
      assert.equal(v.initial,inputs.get(seed).initial);
      assert.deepEqual(v.meta,inputs.get(seed).meta);
    }
    for(const b of reverse.blocks){
      const reference=original.blocks.find(x=>x.seed===b.seed&&x.mode===b.mode);
      assert.equal(b.batch,reference.batch);
      assert.equal(b.inputs,reference.inputs);
      assert.deepEqual(b.trials.map(t=>t.method),reference.trials.map(t=>t.method).reverse());
    }
  }
  const blocks=[...original.blocks,...(reverse?.blocks??[])];
  if(!blocks.length)throw Error('No completed blocks');
  const runs=blocks.flatMap(b=>b.trials);
  for(const trial of runs)Object.assign(trial,ordering(trial.rows));
  const records=runs.flatMap(t=>t.rows.map(row=>({pass:t.pass,seed:t.seed,mode:t.mode,method:t.method,slot:t.slot,...row})));
  const allPhotos=Array.from(inputs).flatMap(([seed,{files}])=>files.map(p=>({seed,id:p.id,format:p.format,width:p.width,height:p.height,
    large:p.large,bytes:p.bytes,prediction_ms:p.prediction_ms,lower_ms:p.lower_ms,upper_ms:p.upper_ms,
    source_sha256:p.source_sha256,output_sha256:p.output_sha256})));
  const pairs=[];
  const summary=['all','stable','first','reverse','busy','free'].flatMap(scope=>modes.flatMap(mode=>combine(blocks,scope,mode,pairs)));
  const details=blocks.map(b=>{
    const speeds=b.trials.map(t=>t.service_ms);
    const compared=sum(b.trials.map(t=>t.comparable));
    const ordered=sum(b.trials.map(t=>t.correct));
    return {pass:b.pass,seed:b.seed,mode:b.mode,started_utc:b.started,verified_utc:b.verified,
      comparable:compared,correct:ordered,agreement_pct:compared?100*ordered/compared:null,
      service_ratio:b.ratio,stable:b.stable,capacity:classify(b),service_min_ms:Math.min(...speeds),service_max_ms:Math.max(...speeds),
      input_hash:b.inputs,method_order:b.trials.map(t=>t.method).join('|')};
  });
  const validation={complete:!partial,sets:inputs.size,methods:methods.length,passes:reverse?2:1,blocks:blocks.length,
    stableBlocks:blocks.filter(b=>b.stable).length,timingThreshold:speedLimit,independentScheduleChecks:records.length,
    originalFiles:allPhotos.length,distinctOriginalHashes:unique(allPhotos.map(f=>f.source_sha256)).length,
    originalBytes:sum(allPhotos.map(f=>f.bytes)),largeOriginals:allPhotos.filter(f=>f.large).length,
    formats:Object.fromEntries(['jpg','png','webp'].map(format=>[format,allPhotos.filter(f=>f.format===format).length])),
    runs:runs.length,outputsCompared:records.length*3,bootstrapDraws:draws,
    measuredSeconds:round(sum(runs.map(t=>t.duration_ms))/1000),source:'measured',environment:config.environment};
  if(!partial){
    assert.equal(validation.distinctOriginalHashes,550);
    assert.equal(validation.runs,484);
    assert.equal(validation.outputsCompared,72600);
    assert.equal(validation.independentScheduleChecks,24200);
    assert.equal(validation.originalFiles,550);
    assert.equal(validation.largeOriginals,110);
    for(const mode of modes)for(const m of methods){
      const selected=runs.filter(t=>t.mode===mode&&t.method===m);
      assert.equal(selected.length,22);
      for(let j=1;j<=11;j++)assert.equal(selected.filter(r=>r.slot===j).length,2);
    }
  }
  const byPhoto=new Map();
  for(const record of records){
    const key=record.seed+'/'+record.id;
    if(!byPhoto.has(key))byPhoto.set(key,[]);
    byPhoto.get(key).push(record);
  }
  const predictions=allPhotos.flatMap(({seed,id,format,width,height,source_sha256})=>{
    const rows=byPhoto.get(seed+'/'+id);
    if(partial&&!rows)return [];
    if(!partial)assert.equal(rows.length,44);
    assert.equal(unique(rows.map(r=>r.prediction_ms)).length,1);
    return [{seed,id,format,width,height,source_sha256,...predictionStats(rows)}];
  });
  const forecastGroups=['all','jpg','png','webp','small','large'].flatMap(group=>{
    const selected=records.filter(r=>group==='all'||(group==='small'||group==='large'?
      r.large===(group==='large'):inputs.get(r.seed).files[r.id-1].format===group));
    return selected.length?[{group,...predictionStats(selected)}]:[];
  });
  const agreement=summary.filter(x=>x.method==='FIFO').map(s=>{
    const scope=s.scope;
    const subset=blocks.filter(b=>b.mode===s.mode&&inScope(b,scope)).flatMap(b=>b.trials);
    assert.equal(subset.length,methods.length*s.blocks);
    const comparable=sum(subset.map(t=>t.comparable)),correct=sum(subset.map(t=>t.correct));
    return {scope,mode:s.mode,runs:subset.length,correct,wrong:comparable-correct,
      ties:sum(subset.map(t=>t.ties)),comparable,agreement_pct:comparable?100*correct/comparable:null};
  });
  mkdirSync(output,{recursive:true});
  const save=(file,data)=>writeFileSync(join(output,file),data);
  save('verification.json',JSON.stringify(validation,null,2)+'\n');
  save('summary.json',JSON.stringify(summary,null,2)+'\n');
  save('summary.csv',csv(summary));
  save('pairs.csv',csv(pairs));
  save('inputs.csv',csv(allPhotos));
  save('blocks.csv',csv(details));
  save('runs.csv',csv(runs.map(({rows,...rest})=>rest)));
  save('assignments.csv',csv(records));
  save('forecasts.csv',csv(predictions));
  save('forecast-groups.csv',csv(forecastGroups));
  save('forecast-order.csv',csv(agreement));
  const dashboard={validation,summary,methods,modes,names,details,
    comparisons:pairs.map(p=>[p.scope,p.mode,p.method,p.vs,p.delta_pct,p.bootstrap_low_pct,p.bootstrap_high_pct,p.same_order_blocks,p.blocks]),
    photos:Object.fromEntries(Array.from(inputs).map(([seed,{files}])=>[seed,files.map(p=>[
      p.width,p.format,p.prediction_ms,p.height,p.lower_ms,p.upper_ms])])),
    traces:runs.map(t=>({pass:t.pass,seed:t.seed,mode:t.mode,method:t.method,slot:t.slot,mean:t.mean_ms,large:t.large_mean_wait_ms,
      service:t.service_ms,duration:t.duration_ms,late:t.late,rows:t.rows.map(x=>[x.id,x.worker,x.ready_ms,x.start_ms,x.end_ms,x.position,x.reason])}))};
  return dashboard;
}
export function locations(args=process.argv.slice(2)){
  const partial=args.includes('--preview');
  const i=args.indexOf('--from');
  const deploy=i===-1&&!partial&&!args.includes('--offline');
  if(i>=0){
    if(args.length<i+4)throw Error('Use --from FIRST REVERSE OUTPUT');
    const [first,second,output]=args.slice(i+1,i+4).map(s=>resolve(s));
    if([first,second,resolve('study/results')].includes(output))throw Error('Choose a separate output directory.');
    return {first,second,output,partial,deploy};
  }
  const output=resolve(partial?'.local/analysis':'study/results');
  return {first:resolve('study/series'),second:resolve('study/reverse'),output,partial,deploy};
}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
  const {first,second,output,partial}=locations();
  const data=analyze(first,second,output,partial);
  console.log(data.validation);
  for(const mode of modes){
    const arr=data.summary.filter(x=>x.scope==='all'&&x.mode===mode).sort((a,b)=>a.mean_ms-b.mean_ms);
    console.log(mode,arr.map(x=>x.method+' '+Math.round(x.mean_ms)+' ms '+round(x.delta_pct).toFixed(1)+'%').join(', '));
  }
}
