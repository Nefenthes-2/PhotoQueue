import {createRequire} from 'node:module';
import {resolve,join} from 'node:path';
import {pathToFileURL} from 'node:url';
import {mkdirSync,readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {isolated} from './isolated.mjs';
const {chromium}=createRequire(resolve(process.env.PHOTOQUEUE_WEB??'src/Web','package.json'))('playwright-core');
const edge=process.env.PHOTOQUEUE_BROWSER||((process.env['ProgramFiles(x86)']||process.env.ProgramFiles||'.')+'/Microsoft/Edge/Application/msedge.exe');
const out=resolve(process.env.PHOTOQUEUE_CHECKS||'.local/checks');
mkdirSync(out,{recursive:true});
const preview=process.argv.includes('--preview');
const file=resolve(preview?'.local/analysis/PhotoQueue.html':'study/results/PhotoQueue.html');
const index=process.argv.indexOf('--app');
const studio=index>=0?await isolated(process.argv[index+1]):null;
const origin=studio?.endpoint||process.env.PHOTOQUEUE_REPORT_BASE||'http://127.0.0.1:5184';
assert.match(origin,/^http:\/\/127\.0\.0\.1:\d{4,5}$/);
const browser=await chromium.launch({executablePath:edge,headless:true,args:['--disable-background-networking','--no-first-run','--disable-sync']})
  .catch(async e=>{await studio?.close();throw e});
const page=await browser.newPage({viewport:{width:1440,height:960},acceptDownloads:true});
const issues=[];
page.on('pageerror',err=>issues.push(err.message));
page.on('response',resp=>{if(resp.status()>=400)issues.push([resp.url(),resp.status()])});
page.on('request',req=>{if(!/^(?:file:|data:|blob:)/.test(req.url())&&!req.url().startsWith(origin+'/'))issues.push(['Unexpected request',req.url()])});
page.setDefaultTimeout(9000);
async function shot(name,width,height){
  await page.setViewportSize({width,height});
  await page.evaluate(()=>document.fonts.ready);
  const problems=await page.evaluate(()=>{
    const overflow=[...document.querySelectorAll('.bar b,.bar strong,.bar span:last-child,.summary article,.block button,.trialRow,.trialRow strong,.trialRow span')]
      .filter(el=>el.scrollWidth>el.clientWidth+2).map(el=>[el.innerText,el.scrollWidth,el.clientWidth]);
    return [document.documentElement.scrollWidth-innerWidth,overflow];
  });
  if(problems[0]>1||problems[1].length)issues.push([name,...problems]);
  await page.screenshot({path:join(out,name+'.png'),fullPage:false});
}
async function download(id,count){
  const done=page.waitForEvent('download');
  await page.locator('#'+id).click();
  const file=await done;
  assert.equal(await file.failure(),null);
  const text=readFileSync(await file.path(),'utf8').trim().split('\n');
  assert.equal(text.length,count+1);
}
try{
  const urls=[pathToFileURL(file).href];
  if(!preview)urls.push(origin+'/comparison.html');
  for(const url of urls){
    await page.goto(url,{waitUntil:'load'});
    if(studio&&url.startsWith(origin))assert.match(await page.getByRole('note').first().innerText(),/Архив исследования/);
    await page.locator('.bar').first().waitFor();
    assert.equal(await page.locator('.bar').count(),11);
    assert.equal(await page.locator('.lane button').count(),100);
    assert.equal(await page.locator('.inspect>div').count(),2);
    assert.equal(await page.locator('.trialRow').count(),11);
    assert.ok([2,4].includes(await page.locator('#calibrationStats b').count()));
    assert.match(await page.locator('#agreement').innerText(),/пар/);
    if(!preview)assert.match(await page.locator('#subtitle').innerText(),/484/);
    await shot('ranking',1440,960);
    await shot('ranking-mobile',390,844);
    await page.locator('[data-mode="paced"]').click();
    await page.locator('[data-method="SPJF@6000"]').first().click();
    assert.equal(await page.locator('#detail h2').innerText(),'SPJF · 6 с');
    await page.locator('#metric').selectOption('large_late_pct');
    await shot('ranking-small',360,800);
    await page.locator('#forecastFile').selectOption('9');
    assert.equal(await page.locator('#photo').inputValue(),'9');
    await page.locator('[data-trial="Interval+T"]').click();
    assert.equal(await page.locator('#detail h2').innerText(),'Interval+T');
    await page.locator('#forecastPanel').evaluate(el=>el.scrollIntoView());
    await shot('forecast-mobile',360,800);
    await page.locator('#metric').selectOption('service_ms');
    for (const value of ['busy','free']){
      const option=page.locator('#scope option[value="'+value+'"]');
      if(!await option.isDisabled()){
        await page.locator('#scope').selectOption(value);
        assert.match(await page.locator('#sampleSize').innerText(),/240 мс/);
        assert.equal(await page.locator('.trialRow').count(),11);
      }
    }
    await page.locator('#metric').selectOption('mean_ms');
    await page.locator('#scope').selectOption('stable');
    await page.setViewportSize({width:1366,height:840});
    await page.locator('#algorithm').selectOption('Range+Cutoff50');
    await page.locator('#reference').selectOption('SPJF+T');
    assert.match(await page.locator('#pairInfo').innerText(),/SPJF\+T/);
    assert.match(await page.locator('.lanes>b').first().innerText(),/SPJF\+T/);
    assert.equal(await page.locator('#reference option[value="Range+Cutoff50"]').isDisabled(),true);
    await page.locator('#photo').selectOption('15');
    assert.equal(await page.locator('#forecastFile').inputValue(),'15');
    assert.equal(await page.locator('.lane button.chosen').count(),2);
    await page.locator('#schedule').evaluate(el=>el.scrollIntoView());
    await shot('timelines',1366,840);
    await page.locator('#forecastPanel').evaluate(el=>el.scrollIntoView());
    await shot('forecast-study',1366,840);
    await page.locator('.lane button').first().click();
    assert.equal(await page.locator('.lane button.chosen').count(),2);
    await page.locator('#scope').selectOption('all');
    if(!preview){
      await page.locator('#pass').selectOption('2');
      await page.locator('#seed').selectOption('361011');
      await page.locator('#scope').selectOption('reverse');
      await page.locator('#scope').selectOption('first');
      assert.equal(await page.locator('#otherPass').isVisible(),false);
      await page.goto(url+'?method=FIFO&vs=Interval%2BT&seed=361008&photo=1#forecastPanel',{waitUntil:'load'});
      assert.equal(await page.locator('#seed').inputValue(),'361008');
      assert.equal(await page.locator('#reference').inputValue(),'Interval+T');
      assert.equal(await page.locator('#algorithm').inputValue(),'FIFO');
      assert.match(await page.locator('#passComparison').innerText(),/Первый проход .*мс, обратный .*мс/);
      assert.equal(await page.locator('#pass').inputValue(),'1');
      await page.locator('#otherPass').click();
      assert.equal(await page.locator('#pass').inputValue(),'2');
      assert.equal(await page.locator('#photo').inputValue(),'1');
      await page.locator('#forecastPanel').evaluate(el=>el.scrollIntoView());
      await shot('forecast-compare',1366,840);
    }
    await download('export',11);
    await download('downloadTrace',100);
    await download('downloadPredictions',11);
    await page.locator('summary').click();
    await page.evaluate(()=>window.scrollTo(0,0));
    console.log(url,'Rendered and exercised');
  }
  if(!preview){
    await page.goto(origin+'/#/lab',{waitUntil:'domcontentloaded'});
    const report=page.getByRole('link',{name:'Архив 11 методов'});
    await report.waitFor();
    assert.equal(await report.getAttribute('href'),'/comparison.html');
    console.log('Report link present in the Studio experiments tab');
  }
  assert.deepEqual(issues,[]);
}finally{
  if(issues.length)console.error(issues);
  try{await browser.close()}finally{await studio?.close()}
}
