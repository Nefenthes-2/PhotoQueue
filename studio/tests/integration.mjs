import assert from "node:assert/strict";
import {spawn} from "node:child_process";
import {createHash} from "node:crypto";
import {mkdtempSync,readFileSync} from "node:fs";
import {tmpdir} from "node:os";
import {join,resolve} from "node:path";
import {setTimeout as delay} from "node:timers/promises";

const data = mkdtempSync(join(tmpdir(),"photoqueue-check-"));
const port = 20000 + Math.floor(Math.random() * 20000);
const url = "http://127.0.0.1:" + port + "/api";
const hash = data => createHash('sha256').update(data).digest('hex');
const bin = resolve(process.argv[2] || "src/Studio/bin/Release/net10.0/PhotoQueue.Studio.dll");
let server;
const start = async () => {
  server = spawn(bin.endsWith(".dll") ? "dotnet" : bin, bin.endsWith(".dll") ? [bin] : [], {
    stdio: "inherit", windowsHide:true, env: {...process.env, PHOTOQUEUE_PORT:String(port), PHOTOQUEUE_DATA:data}
  });
  for(let i=0;i<120;i++){
    if(server.exitCode!==null) throw Error("Server failed");
    if(await fetch(url+"/system").then(r=>r.ok,()=>false)) return;
    await delay(250);
  }
  throw Error("No response from test server");
};
const stop = async () => {
  if(!server || server.exitCode !== null) return;
  const closed = new Promise(resolve => server.on("close",resolve));
  server.kill();
  await closed;
};
async function request(path, method="GET", body, expect=200) {
  const raw = Buffer.isBuffer(body);
  const resp = await fetch(url+path,{method,headers:{"X-PhotoQueue":"studio","Content-Type":raw?"application/octet-stream":"application/json"},
    body:raw?body:JSON.stringify(body)});
  const txt=await resp.text();
  assert.equal(resp.status,expect,path+" "+txt.slice(0,600));
  return txt ? JSON.parse(txt) : null;
}
const bytes=async path=>{
  const r=await fetch(url+path);
  assert.equal(r.status,200,path);
  return Buffer.from(await r.arrayBuffer());
};
const versions=[{format:"jpg",width:800,height:800,quality:84},{format:"png",width:400,height:320,quality:90},{format:"webp",width:300,height:200,quality:80}];
const spec=(files, settings={}, options={})=>({title:"Проверка",files:files.map((x,i)=>({name:"фото_"+i+".png",bytes:x.length})),
  settings:{recipe:{name:"Тест",versions,fit:"pad",watermark:"Тест & 123",...options},policy:"Range",workers:2,parallel:3,...settings}});
async function send(path,id,buf,offset=0,end=buf.length,digest=hash(buf)){
  let result;
  while(offset<end){
    let last=Math.min(offset+1024*1024,end);
    result=await request(path+"/files/"+id+"?offset="+offset+"&size="+buf.length+"&sha256="+digest,"PUT",buf.subarray(offset,last));
    offset=last;
  }
  return result;
}
async function wait(path){
  for(let i=0;i<300;i++){
    const r=await request(path);
    if(["done","errors","cancelled","failed"].includes(r.summary?.state??r.state)) return r;
    await delay(100);
  }
  throw Error("Timeout "+path);
}
try {
  await start();
  const original=readFileSync("src/Web/public/products.png");
  const invalid=Buffer.from("not an image");
  const source=[original,original,invalid,original];
  assert.equal((await fetch(url+"/batches",{method:"POST"})).status,403);
  await request("/batches","POST",spec(source,{policy:"??"}),400);
  const batch=await request("/batches","POST",spec(source));
  const path="/batches/"+batch.info.id;
  const part=await send(path,1,original,0,50000);
  assert.equal(part.received,50000);
  assert.equal((await send(path,1,original,0,50000)).received,50000);
  await request(path+"/control/pause","POST");
  await request(path+"/files/2?offset=0&size="+original.length+"&sha256="+hash(original),"PUT",original.subarray(0,2048),429);
  await stop();
  await start();
  const recovered=await request(path);
  assert.equal(recovered.summary.state,"paused");
  assert.equal(recovered.files[0].received,50000);
  await request(path+"/control/resume","POST");
  await Promise.all([send(path,1,original,50000),send(path,2,original),send(path,3,invalid)]);
  await send(path,4,original,0,original.length,"0".repeat(64));
  let view=await wait(path);
  console.log(view.files.map(f=>[f.id,f.state,f.error,f.order,f.worker]));
  assert.equal(view.summary.done,2);
  assert.equal(view.summary.failed,2);
  assert.equal(view.files[0].outputs.length,3);
  assert.deepEqual(view.files[0].outputs.map(x=>x.sha256),view.files[1].outputs.map(x=>x.sha256));
  const outputs=[];
  for(const [i,o] of view.files[0].outputs.entries()){
    const data=await bytes(path+"/files/1/"+o.version);
    assert.equal(hash(data),o.sha256);
    assert.equal(o.width,versions[i].width);
    assert.equal(o.height,versions[i].height);
    outputs.push(data);
  }
  const zip=await bytes(path+"/results.zip");
  assert.equal(zip.subarray(0,2).toString(),"PK");
  assert.equal(zip.readUInt16LE(zip.length-12),6);
  assert.match((await bytes(path+"/photos.csv")).toString(),/ready_ms/);
  const second=await request("/batches","POST",spec(outputs,{collect:true},{fit:"cover",watermark:""}));
  const id2="/batches/"+second.info.id;
  for(let i=0;i<outputs.length;i++) await send(id2,i+1,outputs[i]);
  view=await wait(id2);
  assert.equal(view.summary.done,3);
  assert.deepEqual(view.files.map(p=>p.format),["jpg","png","webp"]);
  assert.equal(new Set(view.files.map(p=>p.ready)).size,1);
  assert.ok(view.files.every(p=>p.ready>=p.validated));
  const measured=await request("/experiments","POST",{batchId:second.info.id,measure:true,scenario:{},policies:["FIFO","Range"]});
  const measuredResult=await wait("/experiments/"+measured.id);
  assert.equal(measuredResult.state,"done",measuredResult.error);
  assert.equal(measuredResult.results.length,2);
  assert.equal(measuredResult.completed,6);
  const actualTrace=await request("/experiments/"+measured.id+"/trace?method=FIFO");
  assert.deepEqual(actualTrace.trace.map(row=>row.id),[1,2,3]);
  assert.match((await bytes("/experiments/"+measured.id+"/comparison.csv")).toString(),/measured/);
  const timed={batchId:second.info.id,measure:true,scenario:{},policies:["FIFO","Range"],releaseGroup:1,releaseEveryMs:300};
  for(const params of [{releaseGroup:0},{releaseGroup:-1},{releaseEveryMs:60001},{releaseEveryMs:-1},{measure:false}]){
    await request("/experiments","POST",{...timed,...params},400);
  }
  const stream=await request("/experiments","POST",timed);
  const report=await wait("/experiments/"+stream.id);
  assert.equal(report.state,"done",report.error);
  for(const method of timed.policies){
    const recorded=await request("/experiments/"+stream.id+"/trace?method="+method);
    for (const x of recorded.trace){
      assert.equal(x.arrival,(x.id-1)*300);
      assert.ok(x.start>=x.arrival&&x.end>x.start);
    }
    assert.equal(recorded.metrics.mean,recorded.trace.reduce((s,x)=>s+x.end-x.arrival,0)/3);
    assert.equal(recorded.metrics.wait,recorded.trace.reduce((s,x)=>s+x.start-x.arrival,0)/3);
  }
  const replay=await request("/experiments","POST",{batchId:second.info.id,scenario:{},policies:["FIFO","Range"]});
  assert.equal((await wait("/experiments/"+replay.id)).results.length,2);
  const experiment=await request("/experiments","POST",{scenario:{},policies:["FIFO","Range","Range+Cutoff50"]});
  const result=await wait("/experiments/"+experiment.id);
  assert.equal(result.results[1].mean,2414.568);
  const trace=await request("/experiments/"+experiment.id+"/trace?method=Range");
  assert.equal(trace.trace.length,150);
  const third=await request("/batches","POST",spec([original]));
  await request("/batches/"+third.info.id+"/control/cancel","POST");
  await request("/batches/"+third.info.id,"DELETE");
  await request(path,"DELETE");
  await stop();
  await start();
  assert.equal((await request("/batches")).length,1);
  assert.equal((await request("/experiments")).length,4);
  assert.equal((await request("/experiments/"+stream.id)).plan.releaseEveryMs,300);
  assert.deepEqual((await request("/experiments/"+measured.id+"/trace?method=FIFO")).trace,actualTrace.trace);
  assert.equal((await request(id2)).summary.done,3);
  console.log("OK · upload, restart & resume, 3 codecs, watermark, checksum, corrupt file, ZIP, CSV, replay, experiment, persistence");
} finally { await stop(); }
