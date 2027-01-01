import { createRequire } from 'node:module';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join,resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import assert from 'node:assert/strict';
import { startStudio } from '../demo/local.mjs';
const require=createRequire(resolve(process.env.PHOTOQUEUE_WEB??'src/Web','package.json'));
const {chromium}=require('playwright-core');
const edge=process.env.PHOTOQUEUE_BROWSER||((process.env['ProgramFiles(x86)']||process.env.ProgramFiles||'.')+'/Microsoft/Edge/Application/msedge.exe');
const studio=await startStudio(process.argv[2]||'app/PhotoQueue.Studio.exe');
const url=studio.endpoint;
const read=async p=>{const r=await fetch(url+'/api/'+p);assert.equal(r.status,200);return r.json()};
const browser=await chromium.launch({executablePath:edge,headless:true,args:['--disable-background-networking','--no-first-run','--disable-sync']});
const page=await browser.newPage({viewport:{width:1366,height:840}});
const out=resolve('.local/checks');
mkdirSync(out,{recursive:true});
const errors=[];
page.on('pageerror',err=>errors.push(err.message));
page.setDefaultTimeout(30000);
const click=name=>page.getByRole('button',{name,exact:true}).first().click();
const see=text=>page.getByText(text,{exact:true}).first().waitFor({timeout:240000});
const select=async files=>{
  const chooser=page.waitForEvent('filechooser');
  await click('Выбрать файлы');
  const selected=await chooser;
  assert.equal(await selected.element().getAttribute('accept'),null);
  assert.equal(await selected.element().getAttribute('webkitdirectory'),null);
  await selected.setFiles(files);
};
const toStudio=async()=>{await page.getByRole('link',{name:'Студия',exact:true}).click();await see('Новая партия')};
const make=async(seed,n)=>{
  await page.getByRole('button',{name:/Тестовые файлы/}).click();
  await page.locator('#generated-count').fill(String(n));
  await page.locator('#seed').fill(String(seed));
  await page.getByRole('button',{name:/Добавить [0-9]+ файл/}).click();
};
const details=async()=>{
  const id=page.url().split('/').pop();
  return read('batches/'+id+'?size=200');
};
const avg=(rows,f)=>rows.reduce((s,x)=>s+f(x),0)/rows.length;
const measure=(input,rows)=>{
  const values=rows.map(p=>{
    const area=p.width*p.height;
    // Exactly the server-side uncalibrated formula for the 1200 x 1200 padded JPEG preset.
    const base=55+Math.min(area,90000)/1e6*150+area/1e6*({png:12,webp:16,jpg:6}[p.format])+p.bytes/1e6*2+
      3+1.44*10*(.65+85/180);
    return {id:p.id,input:p.sha256,base,calibrated:p.prediction,low:p.lower,high:p.upper,actual:p.end-p.start};
  });
  const summary={input,count:rows.length,measured:avg(values,x=>x.actual),base:avg(values,x=>x.base),
    calibrated:avg(values,x=>x.calibrated),oldMAE:avg(values,x=>Math.abs(x.base-x.actual)),
    newMAE:avg(values,x=>Math.abs(x.calibrated-x.actual)),
    oldCoverage:values.filter(x=>x.base/2.2<=x.actual&&x.actual<=x.base*2.2).length,
    newCoverage:values.filter(x=>x.low<=x.actual&&x.actual<=x.high).length};
  console.log(summary);
  return {summary,values};
};
async function calibrated(){
  await page.getByText('Калибровка прогноза',{exact:true}).click();
  await click('Начать обработку');
  await page.locator('dialog').waitFor();
  await see('46 из 46 готово');
  const d=await details();
  assert.equal(d.summary.failed,0);
  assert.ok(d.summary.info.training?.fitCount>=30);
  assert.equal(d.files.filter(x=>x.calibrated).length,46);
  assert.equal(new Set(d.files.map(x=>x.sha256)).size,46);
  await delay(800);
  assert.ok(!(await read('batches')).some(x=>x.info.id===d.summary.info.training.batchId));
  return d;
}
try{
  await page.goto(url,{waitUntil:'networkidle'});
  const binary=readFileSync('src/Web/public/products.png');
  await select([{name:'wrong.png',mimeType:'image/png',buffer:Buffer.from('abc')},
    {name:'correct.data',mimeType:'application/octet-stream',buffer:binary}]);
  await see('1 файл');
  await page.getByText(/wrong.png/).waitFor();
  await click('Очистить выбор');
  // Synthesize a paste event from a bundled example. The device clipboard is untouched.
  await page.evaluate(async()=>{
    const file=await (await fetch('/products.png')).blob();
    const data=new DataTransfer();
    data.items.add(new File([file],'example.png',{type:file.type}));
    window.dispatchEvent(new ClipboardEvent('paste',{clipboardData:data}));
  });
  await see('1 файл');
  await click('Очистить выбор');
  await make(721584,46);
  await page.getByText('Калибровка прогноза',{exact:true}).click();
  await click('Начать обработку');
  await click('Отменить запуск');
  await page.locator('dialog').waitFor({state:'hidden'});
  assert.equal((await read('batches')).length,0);
  await page.getByText('Калибровка прогноза',{exact:true}).click();
  await click('Начать обработку');
  await see('46 из 46 готово');
  const initial=await details();
  assert.equal(initial.summary.info.timingMode,'adaptive');
  assert.ok(initial.summary.info.warmupMs>0);
  assert.ok(initial.files.every(p=>p.dispatch?.ms>0&&p.times?.renderMs>0));
  await page.locator('.timingSummary').waitFor();
  assert.match(await page.locator('.timingSummary').innerText(),/Ошибка начальной формулы/);
  await page.locator('button.fileRow').first().click();
  await see('Декодирование и цвет');
  await see('Проверка и SHA-256');
  await page.screenshot({path:join(out,'stages.png')});
  await page.keyboard.press('Escape');
  await page.locator('dialog').waitFor({state:'hidden'});
  await page.setViewportSize({width:390,height:844});
  await page.locator('button.fileRow .mobileTiming').first().waitFor();
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth));
  await page.screenshot({path:join(out,'timing-mobile.png')});
  await page.setViewportSize({width:1366,height:840});
  const location=(await read('system')).storage;
  const input=initial.files.map(p=>({name:'sample_'+p.id+'.'+p.format,mimeType:p.format==='jpg'?'image/jpeg':'image/'+p.format,
    buffer:readFileSync(join(location,initial.summary.info.id,String(p.id),'source'))}));
  await toStudio();
  await select(input);
  await see('46 файлов');
  await page.screenshot({path:join(out,'calibration-choice.png'),fullPage:true});
  const fromDisk=await calibrated();
  const imported=measure('files-721584',fromDisk.files);
  for(const [i,p] of initial.files.entries()){
    assert.equal(p.sha256,imported.values[i].input);
    assert.ok(Math.abs((p.basePrediction??p.prediction)-imported.values[i].base)<1e-8);
    assert.deepEqual(p.outputs.map(x=>x.sha256),fromDisk.files[i].outputs.map(x=>x.sha256));
  }
  await page.screenshot({path:join(out,'prediction.png'),fullPage:true});
  await click('Планировщик');
  await page.getByText(/Если исключить первое/).waitFor();
  await page.getByText(/верно указал более быстрый файл/).waitFor();
  const warm=Object.values(fromDisk.files.reduce((a,p)=>{(a[p.worker]??=[]).push(p);return a},{}))
    .flatMap(files=>files.sort((a,b)=>a.order-b.order).slice(1));
  let right=0,compared=0;
  for(const [i,p] of warm.entries())for(const q of warm.slice(i+1)){
    const sign=(p.prediction-q.prediction)*((p.end-p.start)-(q.end-q.start));
    if(sign){compared++;right+=Number(sign>0)}
  }
  assert.ok(compared>0);
  const agreement=await page.getByText(/верно указал более быстрый файл/).innerText();
  assert.ok(agreement.replace(/\s/g,'').includes('('+right+'из'+compared+')'));
  await page.screenshot({path:join(out,'forecast.png'),fullPage:true});
  await toStudio();
  await make(823572,46);
  const generated=measure('generator-823572',(await calibrated()).files);
  await toStudio();
  await select(input.slice(0,6));
  const toggle=page.getByRole('checkbox',{name:/Автопрогноз/});
  assert.ok(await toggle.isChecked());
  await page.getByText('Автопрогноз',{exact:true}).click();
  assert.ok(!await toggle.isChecked());
  await click('Начать обработку');
  await see('6 из 6 готово');
  const fixed=await details();
  assert.equal(fixed.summary.info.timingMode,'fixed');
  assert.ok(fixed.files.every(p=>p.dispatch==null&&p.basePrediction==null));
  assert.equal(await page.locator('.timingSummary').count(),0);
  assert.deepEqual(errors,[]);
  writeFileSync(join(out,'calibration.json'),JSON.stringify([imported,generated],null,2));
  console.log('OK · real selection, signature checks, paste, cancellation, reference cleanup, two held-out batches');
}catch(error){
  console.log(errors);await page.screenshot({path:join(out,'calibration-error.png'),fullPage:true});
  throw error;
}finally{await browser.close();await studio.close()}
