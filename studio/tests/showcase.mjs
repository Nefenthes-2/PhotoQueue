// UI contract checks. The browser may submit ONE small numerical scenario.
// Physical POST requests never reach the server. No timings are injected.
import {createRequire} from 'node:module';
import {resolve,dirname,join} from 'node:path';
import {mkdirSync,readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {isolated} from './isolated.mjs';

const {chromium}=createRequire(resolve(process.env.PHOTOQUEUE_WEB??'src/Web','package.json'))('playwright-core');
const edge=process.env.PHOTOQUEUE_BROWSER||((process.env['ProgramFiles(x86)']||process.env.ProgramFiles||'.')+'/Microsoft/Edge/Application/msedge.exe');
const binary=resolve(process.argv[2]||'app/PhotoQueue.Studio.exe');
const out=process.argv[3]&&resolve(process.argv[3]);
if(out)mkdirSync(out,{recursive:true});
const studio=await isolated(binary);
const {endpoint,info}=studio;
let browser;
try{
  browser=await chromium.launch({executablePath:edge,headless:true,args:['--disable-background-networking','--no-first-run','--disable-sync']});
  const page=await browser.newPage({viewport:{width:1366,height:840},serviceWorkers:'block'});
  page.setDefaultTimeout(7500);
  const errors=[],requested=[];
  page.on('pageerror',err=>errors.push(err.message));
  // States exist only in this test page, and contain no measurements or images.
  const batch='b'.repeat(32);
  const settings=JSON.parse(readFileSync('docs/demo/settings.json','utf8'));
  const ready={summary:{info:{id:batch,seed:361001,title:'UI test',settings,created:new Date().toISOString(),
    sampleDigest:'ui-test-only',timingMode:'fixed'},state:'done',total:50,done:50,failed:0,cancelled:0,
    running:0,queued:0,elapsed:null,received:0},matched:0,files:[],active:[],timeline:[],monitor:[],reserved:0,metrics:null};
  let checkLink=false;
  await page.route('**/*',async route=>{
    const req=route.request(),url=new URL(req.url());
    if(url.origin!==endpoint){
      if(['blob:','data:'].includes(url.protocol))return route.continue();
      errors.push('Unexpected request '+url.origin);return route.abort();
    }
    if(req.method()!=='GET'){
      const path=url.pathname;
      const body=req.postData()?req.postDataJSON():null;
      requested.push([path,body]);
      if(path==='/api/experiments'&&body?.measure===false&&!body.batchId&&body.scenario?.count===30&&body.scenario.repeats===1)
        return route.continue();
      return route.fulfill({status:409,json:{error:'UI test — запрос перехвачен'}});
    }
    if(url.pathname==='/api/batches/'+batch)return route.fulfill({json:ready});
    if(url.pathname==='/api/batches/'+batch+'/events')return route.fulfill({status:204});
    if(checkLink&&url.pathname==='/api/system')return route.fulfill({json:{...info,defense:true}});
    return route.continue();
  });
  const button=(name)=>page.getByRole('button',{name,exact:true});
  async function checkLayout(name,widths){
    for(const width of widths){
      await page.setViewportSize({width,height:width<600?840:900});
      await page.evaluate(()=>document.fonts.ready);
      const issues=await page.evaluate(()=>{
        const issues=[];
        const root=document.documentElement;
        if(root.scrollWidth>innerWidth+1)issues.push(['body',root.scrollWidth-innerWidth]);
        const header=[...document.querySelectorAll('header.top .brand,header.top nav a,header.top .rightTop')].map(e=>e.getBoundingClientRect());
        for(let i=1;i<header.length;i++){
          const a=header[i-1],b=header[i];
          if(a.right>b.left+1&&a.bottom>b.top+1&&b.bottom>a.top+1)issues.push(['header',i]);
        }
        for(const e of document.querySelectorAll('.examplePanel,.examplePanel button,.sourceBatch,.baseChoice,.methodGrid,.results,.runSteps,.pairSummary,.inspectPanel')){
          if(e.clientWidth>0&&e.scrollWidth>e.clientWidth+2)issues.push([e.className,e.scrollWidth-e.clientWidth]);
        }
        return issues;
      });
      if(issues.length)errors.push([name,width,issues]);
      if(out&&(width===390||width===1366))await page.screenshot({path:join(out,name+'-'+width+'.png')});
    }
  }
  const widths=[320,360,390,490,620,740,900,901,960,1024,1131,1366];
  await page.goto(endpoint+'/#/studio');
  const example=button('Обработать 50 фото');
  await example.waitFor();
  assert.equal(await page.getByText('Локальное демо',{exact:true}).count(),1);
  assert.equal(await page.locator('a[href="/defense/index.html"]').count(),Number(info.defense));
  assert.deepEqual(requested,[]);
  await checkLayout('studio',widths);
  await example.click();
  await page.getByText('UI test — запрос перехвачен').waitFor();
  assert.deepEqual(requested,[['/api/showcase',null]]);
  const examples=['0001.jpg','0002.jpg','0003.jpg','0004.webp','0005.jpg','0006.jpg'];
  await page.locator('input[type="file"]').first().setInputFiles(examples.map(f=>join(dirname(binary),'Samples','361001',f)));
  await button('Очистить выбор').waitFor();
  assert.equal(await example.count(),0);
  assert.equal(await page.getByRole('checkbox',{name:/Автопрогноз/}).isChecked(),true);
  assert.equal(await page.getByRole('checkbox',{name:/Калибровка прогноза/}).isChecked(),false);
  await button('Очистить выбор').click();
  await example.waitFor();
  checkLink=!info.defense;
  await page.reload();
  await page.getByRole('link',{name:'Результаты ВКР'}).waitFor();
  assert.equal(await page.getByRole('link',{name:'Результаты ВКР'}).getAttribute('href'),'/defense/index.html');
  await checkLayout('link',widths);
  if(info.defense){
    await page.getByRole('link',{name:'Результаты ВКР'}).click();
    await page.locator('main[aria-busy="false"] #main').waitFor();
    assert.equal(await page.locator('#run').isEnabled(),true);
    assert.equal(await page.locator('#ref option').count(),7);
    assert.equal(await page.locator('#mode option').count(),7);
  }
  await page.goto(endpoint+'/#/batch/'+batch);
  const compare=button('Сравнить FIFO и Range');
  await compare.waitFor();
  assert.match(await page.locator('.exampleReady').innerText(),/Сохранённая партия/);
  assert.match(await page.locator('.stats').innerText(),/Локальная копия, без сетевой загрузки/);
  await checkLayout('ready',widths);
  assert.equal(requested.length,1);
  await compare.click();
  await page.getByText('UI test — запрос перехвачен').waitFor();
  assert.deepEqual(requested[1],['/api/experiments',{batchId:batch,scenario:{},policies:['FIFO','Range'],
    measure:true,releaseEveryMs:0,releaseGroup:5}]);
  await button('Все 11 методов').click();
  await button('Отмена').click();
  assert.equal(requested.length,2);
  await button('Все 11 методов').click();
  await button('Запустить замер').click();
  await page.getByText('UI test — запрос перехвачен').waitFor();
  assert.equal(requested[2][1].policies[0],'FIFO');
  assert.deepEqual([...requested[2][1].policies].sort(),[...info.policies].sort());
  assert.equal(requested[2][1].measure,true);
  await page.goto(endpoint+'/#/lab');
  await page.getByRole('link',{name:'Архив 11 методов'}).waitFor();
  await button('Выбрать все').click();
  await page.getByLabel('Базовый метод',{exact:true}).selectOption('Range');
  await page.getByLabel('Заданий на прогон').fill('30');
  await checkLayout('lab',widths);
  await button('Запустить эксперимент').click();
  await page.locator('.trace tbody tr').first().waitFor();
  assert.equal(requested.length,4);
  assert.equal(requested[3][1].measure,false);
  assert.equal(requested[3][1].policies[0],'Range');
  assert.equal(await page.locator('.barRow').count(),11);
  assert.equal(await page.locator('.trace tbody tr').count(),30);
  assert.equal(await page.locator('.pairSummary').count(),0);
  assert.match(await page.locator('.sourceBatch').innerText(),/Числовая модель/);
  assert.doesNotMatch(await page.locator('.trace thead').innerText(),/Факт/);
  await checkLayout('model',widths);
  await page.reload();
  await page.locator('.trace tbody tr').first().waitFor();
  assert.match(await page.locator('.sourceBatch').innerText(),/Сохранённый опыт/);
  assert.equal(requested.length,4);
  const reports=await fetch(endpoint+'/api/experiments').then(r=>r.json());
  assert.equal(reports.length,1);
  assert.equal(reports[0].plan.measure,false);
  assert.deepEqual(await fetch(endpoint+'/api/batches').then(r=>r.json()),[]);
  assert.deepEqual(errors,[]);
  console.log('Isolated UI: upload picker, protected POST contracts, 11-method numerical run, archive, navigation and',widths.length,'widths OK. Physical runs: 0.');
}finally{
  await browser?.close();
  await studio.close();
}
