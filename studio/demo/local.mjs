import { spawn } from 'node:child_process';
import { createServer } from 'node:http';
import { mkdtempSync, lstatSync, realpathSync, readdirSync, rmSync } from 'node:fs';
import { randomInt } from 'node:crypto';
import { join, basename, dirname, resolve } from 'node:path';
import { once } from 'node:events';
import { tmpdir } from 'node:os';
import { setTimeout as delay } from 'node:timers/promises';
export async function listen(handler,port=0){
  const server=createServer({maxHeaderSize:16384,requestTimeout:60000,headersTimeout:12000},handler);
  server.maxConnections=60;
  server.listen(port,'127.0.0.1');
  await once(server,'listening');
  return server;
}
export async function terminate(child){
  if(child?.pid&&child.exitCode===null&&child.signalCode===null){
    const closed=once(child,'exit');
    child.kill();
    await Promise.race([closed,delay(4000,undefined,{ref:false})]);
  }
}
function checkTree(path){
  if(lstatSync(path).isSymbolicLink()||realpathSync.native(path)!==path)throw Error('Unexpected temporary path.');
  for(const entry of readdirSync(path,{withFileTypes:true})){
    if(entry.isSymbolicLink())throw Error('Unexpected symbolic link.');
    if(entry.isDirectory())checkTree(join(path,entry.name));
  }
}
export async function startStudio(binary){
  const dir=realpathSync.native(tmpdir());
  const path=mkdtempSync(join(dir,'photoqueue-demo-'));
  const port=randomInt(21000,47000);
  const endpoint='http://127.0.0.1:'+port;
  const proc=spawn(resolve(binary),[],{windowsHide:true,stdio:'ignore',
    env:{...process.env,PHOTOQUEUE_DATA:path,PHOTOQUEUE_PORT:String(port)}});
  async function close(){
    await terminate(proc);
    if(dirname(path)!==dir||!/^photoqueue-demo-[a-zA-Z0-9]{6}$/.test(basename(path)))throw Error('Unexpected demo folder.');
    checkTree(path);
    rmSync(path,{recursive:true,maxRetries:10,retryDelay:300});
  }
  try{
    await once(proc,'spawn');
    for(let i=0;i<120;i++){
      if(proc.exitCode!==null)break;
      const response=await fetch(endpoint+'/api/system',{signal:AbortSignal.timeout(2000)}).catch(()=>null);
      if(response?.ok){
        const info=await response.json();
        if(info.product!=='PhotoQueue'||resolve(info.storage)!==path)throw Error('Unexpected studio instance.');
        return {proc,endpoint,close};
      }
      await delay(200);
    }
    throw Error('Cannot start the isolated PhotoQueue instance.');
  }catch(e){await close();throw e}
}
