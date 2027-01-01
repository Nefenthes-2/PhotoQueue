// Numerical reproduction against the read-only PhotoQueue results. No photos.
import {spawn} from "node:child_process";
import {createHash} from "node:crypto";
import {mkdtempSync,readFileSync,writeFileSync,mkdirSync} from "node:fs";
import {tmpdir} from "node:os";
import {join,resolve} from "node:path";
import {setTimeout as delay} from "node:timers/promises";
import assert from "node:assert/strict";
const reference=resolve(process.argv[2]);
const runs=readFileSync(join(reference,"runs.csv"));
const config=JSON.parse(readFileSync(join(reference,"config.json"),'utf8'));
const expected=new Map(runs.toString().trim().split(/\r?\n/).slice(1).map(row=>{
  const [mode,seed,method,count,large,sum,p99,,max,duration]=row.split(',');
  return [mode+'/'+seed+'/'+method,[+count,+large,+sum,+p99,+max,+duration]];
}));
const data=mkdtempSync(join(tmpdir(),"pq-control-"));
const port=20000+Math.floor(Math.random()*20000);
const url="http://127.0.0.1:"+port+"/api";
const bin=resolve(process.argv[3]||"src/Studio/bin/Release/net10.0/PhotoQueue.Studio.dll");
const server=spawn(bin.endsWith(".dll")?"dotnet":bin,bin.endsWith(".dll")?[bin]:[],{
  stdio:"inherit",windowsHide:true,env:{...process.env,PHOTOQUEUE_PORT:String(port),PHOTOQUEUE_DATA:data}
});
const summary=[];
try{
  for(let i=0;i<120;i++){
    if(await fetch(url+"/system").then(r=>r.ok,()=>false))break;
    await delay(200);
  }
  for(const [index,mode] of config.modes.entries()){
    const scenario={count:config.jobs,seed:config.seeds[index],repeats:config.counts[index],
      workers:mode==='four'?4:2,load:mode==='moderate'?.85:.97,sigma:mode==='exact'?0:mode==='noisy'?.9:.45,
      irregular:mode==='bursts'||mode==='adjacent',adjacent:mode==='adjacent'};
    let r=await (await fetch(url+"/experiments",{method:"POST",headers:{"X-PhotoQueue":"studio","Content-Type":"application/json"},
      body:JSON.stringify({scenario,policies:config.names})})).json();
    while(r.state==='running'){
      await delay(250);
      r=await (await fetch(url+"/experiments/"+r.id)).json();
    }
    assert.equal(r.state,"done",r.error);
    const rows=(await (await fetch(url+"/experiments/"+r.id+"/comparison.csv")).text()).trim().split(/\r?\n/).slice(1);
    assert.equal(rows.length,config.names.length*scenario.repeats);
    for(const row of rows){
      const [method,,seed,,count,mean,,,p99,,large,,,duration,max]=row.split(',');
      const key=mode+'/'+seed+'/'+method.replaceAll('"','');
      assert.deepEqual([+count,+large,Math.round(mean*count),+p99,+max,+duration],expected.get(key),key);
      expected.delete(key);
    }
    summary.push({mode,compared:rows.length,scenario,results:r.results});
    console.log(mode,rows.length,"rows matched");
  }
  assert.equal(expected.size,0);
  assert.equal((await (await fetch(url+"/batches")).json()).length,0);
  mkdirSync("docs",{recursive:true});
  writeFileSync("docs/control.json",JSON.stringify({referenceSha256:createHash('sha256').update(runs).digest('hex'),
    fields:["jobs","large","sum_ms","p99_ms","max_ms","party_ms"],summary},null,2)+"\n");
}finally{server.kill()}
