import {createRequire} from 'node:module';
import {spawn} from 'node:child_process';
import assert from 'node:assert/strict';
import {mkdtempSync,writeFileSync,mkdirSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join,resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
const require=createRequire(resolve(process.env.PHOTOQUEUE_WEB??'src/Web','package.json'));
const {chromium}=require('playwright-core');
const data=mkdtempSync(join(tmpdir(),'pq-volume-'));
const port=20000+Math.floor(Math.random()*20000);
const url='http://127.0.0.1:'+port;
const bin=resolve(process.argv[2]||'src/Studio/bin/Release/net10.0/PhotoQueue.Studio.dll');
const server=spawn(bin.endsWith('.dll')?'dotnet':bin,bin.endsWith('.dll')?[bin]:[],{
  windowsHide:true,stdio:'inherit',env:{...process.env,PHOTOQUEUE_PORT:String(port),PHOTOQUEUE_DATA:data}
});
const edge=process.env.PHOTOQUEUE_BROWSER||((process.env['ProgramFiles(x86)']||process.env.ProgramFiles||'.')+'/Microsoft/Edge/Application/msedge.exe');
let browser,page;
try{
  for(let i=0;i<100;i++){
    if(await fetch(url+'/api/system').then(x=>x.ok,()=>false))break;
    await delay(150);
  }
  browser=await chromium.launch({executablePath:edge,headless:true,args:['--disable-background-networking','--no-first-run','--disable-sync']});
  page=await browser.newPage({viewport:{width:1366,height:768}});
  page.setDefaultTimeout(25000);
  const errors=[];
  page.on('pageerror',err=>errors.push(err.message));
  const click=name=>page.getByRole('button',{name,exact:true}).first().click();
  const link=name=>page.getByRole('link',{name,exact:true}).first().click();
  const summary=[];
  await page.goto(url,{waitUntil:'networkidle'});
  const seedOffset=Number(process.env.PHOTOQUEUE_SEED_OFFSET??0);
  for(const [count,seed] of [[120,24+seedOffset],[60,805+seedOffset]]){
    await page.getByRole('button',{name:/Тестовые файлы/}).click();
    await page.getByRole('button',{name:/Небольшие/}).click();
    await page.locator('#generated-count').fill(String(count));
    await page.locator('#seed').fill(String(seed));
    await page.getByRole('button',{name:/Добавить [0-9]+ файл/}).click();
    if(count===120){
      await click('Настроить профиль');
      await click('Миниатюра');
      await click('Применить');
    }else{
      await click('Дополнительные настройки');
      await page.getByText('Уточнять прогноз по истории',{exact:true}).click();
      await click('Применить');
    }
    await page.getByLabel('Алгоритм очереди').selectOption('Range+Cutoff50');
    await click('Начать обработку');
    if(count===120){
      await click('Пауза');
      await page.getByText('Пауза',{exact:true}).waitFor();
      await delay(700);
      await click('Продолжить');
    }
    await page.getByText(count+' из '+count+' готово',{exact:true}).waitFor({timeout:180000});
    const b=(await (await fetch(url+'/api/batches')).json())[0];
    const d=await (await fetch(url+'/api/batches/'+b.info.id+'?size=200')).json();
    assert.equal(b.failed,0);
    assert.equal(d.files.length,count);
    assert.equal(d.files.filter(x=>x.outputs.length===1).length,count);
    assert.equal(d.files.filter(x=>x.calibrated).length,count===120?0:60);
    assert.equal(new Set(d.files.map(x=>x.order)).size,count);
    assert.ok(d.files.every(p=>p.start>=p.ready&&p.end>=p.start));
    const unique=new Set(d.files.map(p=>p.sha256)).size;
    assert.equal(unique,count);
    const coverage=d.files.filter(p=>p.end-p.start>=p.lower&&p.end-p.start<=p.upper).length;
    const item={count,seed,unique,coverage,forecast:d.forecast,bytes:b.received,outputs:b.outputBytes,errors:b.failed,
      calibrated:d.files.filter(p=>p.calibrated).length,timing:d.metrics,elapsed:b.elapsed};
    console.log(item);
    summary.push(item);
    await link('Студия');
  }
  assert.deepEqual(errors,[]);
  mkdirSync('.local/checks',{recursive:true});
  writeFileSync('.local/checks/volume.json',JSON.stringify(summary,null,2));
}catch(e){
  if(page)await page.screenshot({path:resolve('.local/checks/volume-error.png')}).catch(()=>{});
  throw e;
}finally{await browser?.close();server.kill()}
