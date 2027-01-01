// Start the published executable with the same isolation mode as Demo.cmd.
// Never open the default browser or use an existing port/database.
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import assert from 'node:assert/strict';
import {mkdtempSync,existsSync,realpathSync,rmSync,lstatSync} from 'node:fs';
import {join,resolve,dirname,basename} from 'node:path';
import {tmpdir} from 'node:os';
import {pathToFileURL} from 'node:url';
import {setTimeout as delay} from 'node:timers/promises';

export async function isolated(binary){
  const temp=realpathSync.native(tmpdir());
  const sandbox=mkdtempSync(join(temp,'pq-launch-test-'));
  const reserved=join(sandbox,'must-be-ignored');
  const app=spawn(resolve(binary),['--isolated'],{
    windowsHide:true,stdio:['ignore','pipe','pipe'],
    env:{...process.env,TMP:sandbox,TEMP:sandbox,PHOTOQUEUE_DATA:reserved,PHOTOQUEUE_PORT:'15002'}
  });
  const closed=once(app,'exit');
  let output='';
  app.stdout.on('data',t=>output+=t);
  app.stderr.on('data',t=>output+=t);
  let endpoint;
  async function close(){
    if(app.exitCode===null&&app.signalCode===null){
      if(endpoint){
        const res=await fetch(endpoint+'/api/shutdown',{method:'POST',headers:{'X-PhotoQueue':'studio'},
          signal:AbortSignal.timeout(4000)}).catch(()=>null);
        if(res?.ok)await Promise.race([closed,delay(5000,undefined,{ref:false})]);
      }
      if(app.exitCode===null&&app.signalCode===null)app.kill();
      await closed;
    }
    assert.equal(dirname(sandbox),temp);
    assert.match(basename(sandbox),/^pq-launch-test-[a-zA-Z0-9]{6}$/);
    assert.equal(realpathSync.native(sandbox),sandbox);
    assert.equal(lstatSync(sandbox).isSymbolicLink(),false);
    rmSync(sandbox,{recursive:true,maxRetries:5,retryDelay:200});
  }
  try{
    await once(app,'spawn');
    for(let i=0;i<200;i++){
      const local=output.match(/http:\/\/127\.0\.0\.1:\d+(?= [^\r\n]* Ctrl\+C)/)?.[0];
      if(local){
        assert.notEqual(new URL(local).port,'15002');
        const info=await fetch(local+'/api/system',{signal:AbortSignal.timeout(3000)}).then(r=>r.json());
        assert.equal(info.product,'PhotoQueue');
        assert.equal(info.build,'1.2.0');
        assert.equal(info.isolated,true);
        assert.equal(info.sampleSet,361001);
        assert.equal(info.policies.length,11);
        assert.equal(dirname(realpathSync.native(info.storage)),sandbox);
        assert.match(basename(info.storage),/^pq-showcase-[\w.-]+$/);
        assert.equal(existsSync(reserved),false);
        endpoint=local;
        for(const target of ['batches','experiments']){
          assert.deepEqual(await fetch(endpoint+'/api/'+target).then(r=>r.json()),[]);
        }
        return {endpoint,info,close};
      }
      if(app.exitCode!==null)break;
      await delay(100);
    }
    throw Error('Cannot start isolated demo. '+output.slice(-800));
  }catch(error){await close();throw error}
}

if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
  const studio=await isolated(process.argv[2]||'app/PhotoQueue.Studio.exe');
  try{
    const {endpoint,info}=studio;
    assert.equal((await fetch(endpoint+'/Samples/361001/0001.jpg')).status,404);
    assert.equal((await fetch(endpoint+'/api/showcase')).status,405);
    assert.equal((await fetch(endpoint+'/api/showcase',{method:'POST'})).status,403);
    assert.equal((await fetch(endpoint+'/defense/index.html')).status,info.defense?200:404);
    assert.match(await fetch(endpoint+'/comparison.html').then(r=>r.text()),/Архив исследования/);
    console.log('Isolated Studio',info.build,'empty storage, loopback and local-only controls OK. Defense:',info.defense);
  }finally{await studio.close()}
}
