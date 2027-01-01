// Check the actual release executable's stdin/stdout protocol. Test sources
// only, no server, user data, measurement or elapsed-time assertions.
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {createInterface} from 'node:readline';
import assert from 'node:assert/strict';
import {resolve,dirname,join,basename} from 'node:path';
import {tmpdir} from 'node:os';
import {mkdtempSync,readFileSync,rmSync,realpathSync,statSync} from 'node:fs';
import {digest,parse,json} from '../study/verify.mjs';

const exe=resolve(process.argv[2]||'app/PhotoQueue.Studio.exe');
const rows=parse('study/series/raw/361001/photos.csv');
const {recipe}=json('docs/demo/settings.json');
const temp=realpathSync.native(tmpdir());
const folder=mkdtempSync(join(temp,'pq-pipe-check-'));
const proc=spawn(exe,['--worker','--prime'],{windowsHide:true,stdio:['pipe','pipe','pipe'],
  env:{...process.env,VIPS_CONCURRENCY:'1',PHOTOQUEUE_DATA:join(folder,'unused')}});
const closed=once(proc,'exit');
const lines=createInterface({input:proc.stdout,crlfDelay:Infinity})[Symbol.asyncIterator]();
const guard=setTimeout(()=>proc.kill(),45000);
proc.stderr.resume();
try{
  assert.equal((await lines.next()).value,'ready');
  async function submit(row,invalid=false){
    const {id,name,width,height,format}=row;
    const original=join(dirname(exe),'Samples','361001',String(id).padStart(4,'0')+'.'+format);
    assert.equal(digest(readFileSync(original)),row.source_sha256);
    const photo={id,name,width:invalid?width+1:width,height,format};
    proc.stdin.write(JSON.stringify({directory:folder,photo,recipe,threads:1,original})+'\n');
    const {files,error}=JSON.parse((await lines.next()).value);
    if(invalid){assert.match(error,/Размер/);assert.deepEqual(files,[]);return}
    assert.equal(error,null);
    assert.equal(files.length,3);
    assert.equal(files.map(f=>f.sha256).join('|'),row.output_sha256);
    assert.equal(files.reduce((sum,f)=>sum+f.bytes,0),row.output_bytes);
    for(const f of files){
      const file=join(folder,'v'+f.version+'.'+f.format);
      assert.equal(statSync(file).size,f.bytes);
      assert.equal(digest(readFileSync(file)),f.sha256);
      assert.ok(f.name.startsWith(name.split('.')[0]+'_'));
    }
  }
  await submit(rows[0],true);
  for(const format of ['jpg','webp','png']){
    const row=rows.filter(r=>r.format===format).sort((a,b)=>a.bytes-b.bytes)[0];
    await submit(row);
  }
  proc.stdin.end();
  assert.deepEqual(await closed,[0,null]);
  console.log('Worker IPC: invalid dimensions rejected, same process reused, all nine files match, clean EOF.');
}finally{
  clearTimeout(guard);
  if(proc.exitCode===null&&proc.signalCode===null)proc.kill();
  await closed;
  assert.equal(dirname(folder),temp);
  assert.match(basename(folder),/^pq-pipe-check-[a-zA-Z0-9]{6}$/);
  assert.equal(realpathSync.native(folder),folder);
  rmSync(folder,{recursive:true,maxRetries:5,retryDelay:200});
}
