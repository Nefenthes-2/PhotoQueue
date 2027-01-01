// Check the study input contract on the real HTTP handler without dispatch.
// Collect=true plus one deliberately unsubmitted entry keeps every barrier
// closed. Each isolated batch is cancelled after its forecast is inspected.
import assert from 'node:assert/strict';
import {resolve} from 'node:path';
import {json} from '../study/verify.mjs';
import {sourceBatch,seeds} from '../study/fixtures.mjs';
import {isolated} from './isolated.mjs';

const settings=json('docs/demo/settings.json');
assert.equal(settings.collect,true);
assert.equal(settings.learn,false);
assert.ok(!settings.adaptive);
const inputs=resolve(process.argv[3]||'PhotoQueue-inputs');
const studio=await isolated(process.argv[2]||'app/PhotoQueue.Studio.exe');
const {endpoint}=studio;
async function request(path,method='GET',body,status=200){
  const binary=Buffer.isBuffer(body);
  const r=await fetch(endpoint+'/api/'+path,{method,signal:AbortSignal.timeout(20000),
    headers:{'X-PhotoQueue':'studio','Content-Type':binary?'application/octet-stream':'application/json'},
    body:binary?body:JSON.stringify(body)});
  const text=await r.text();
  assert.equal(r.status,status,path+' '+text.slice(0,200));
  if(status===429)assert.equal(r.headers.get('retry-after'),'1');
  return text?JSON.parse(text):null;
}
let checked=0;
try{
  for(const seed of seeds){
    const {items}=sourceBatch(inputs,seed);
    const files=items.map(x=>({name:x.name,bytes:x.bytes}));
    files.push({name:'barrier.jpg',bytes:1});
    const b=await request('batches','POST',{settings,seed,pattern:'mixed',title:'Admission check',files,
      sampleDigest:'client-supplied marker must be ignored'});
    assert.deepEqual(b.info.settings,settings);
    assert.equal(b.info.timingMode,'fixed');
    assert.equal(b.info.sampleDigest,null);
    assert.equal(b.total,51);
    const prefix='batches/'+b.info.id;
    if(seed===seeds[0]){
      assert.match((await request('showcase','POST',undefined,409)).error,/активную партию/);
      await request(prefix+'/control/pause','POST');
      const first=items[0];
      await request(prefix+'/files/1?offset=0&size='+first.bytes+'&sha256='+first.sha,'PUT',first.input,429);
      await request(prefix+'/control/resume','POST');
    }
    for(const {input,sha,bytes,reference:f} of items){
      let response;
      for(let offset=0;offset<bytes;offset+=2097152){
        const path=prefix+'/files/'+f.id+'?offset='+offset+'&size='+bytes+'&sha256='+sha;
        const chunk=input.subarray(offset,offset+2097152);
        response=await request(path,'PUT',chunk);
        if(f.id===1)assert.deepEqual(await request(path,'PUT',chunk),response);
      }
      const p=response;
      assert.deepEqual([p.id,p.sha256,p.width,p.height,p.format,p.prediction,p.lower,p.upper,p.calibrated],
        [f.id,f.source_sha256,f.width,f.height,f.format,f.prediction_ms,f.lower_ms,f.upper_ms,false]);
      assert.equal(p.state,'queued');
      assert.deepEqual([p.ready,p.start,p.end,p.dispatch,p.rank,p.outputs],[null,null,null,null,null,[]]);
      checked++;
    }
    const {summary,timeline}=await request(prefix+'?size=200');
    assert.deepEqual([summary.queued,summary.done,summary.failed,summary.running,summary.outputBytes,timeline],[50,0,0,0,0,[]]);
    await request(prefix+'/control/cancel','POST');
    await request(prefix,'DELETE');
  }
  assert.equal(checked,550);
  assert.deepEqual(await request('batches'),[]);
  assert.deepEqual(await request('experiments'),[]);
  console.log('Checked',checked,'HTTP uploads, hashes, source headers, frozen forecasts, bounds and retry handling. No dispatch or measurements.');
}finally{await studio.close()}
