// Builds a single standalone HTML and a CSP-compatible copy for the local web app.
import {readFileSync,writeFileSync,mkdirSync,readdirSync,existsSync} from 'node:fs';
import {resolve,join} from 'node:path';
import assert from 'node:assert/strict';
import {analyze,locations} from './analysis.mjs';
const {first,second,output:out,partial:preview,deploy}=locations();
const root=resolve('study');
const data=analyze(first,second,out,preview);
// The two controls measure forecast errors against the same observed service
// time per file. Never pool these controls with the 11 scheduling methods.
const readControls=file=>JSON.parse(readFileSync('docs/'+file,'utf8'));
const original=readControls('calibration.json');
const controlGroups=[original];
if(existsSync('docs/calibration-repeat.json'))controlGroups.push(readControls('calibration-repeat.json'));
data.calibration=controlGroups.flatMap((controls,run)=>{
  assert.equal(controls.length,2);
  const seen=new Set();
  return controls.map(({values,summary},group)=>{
    assert.equal(values.length,46);
    assert.equal(summary.input,original[group].summary.input);
    for(const [i,v] of values.entries()){
      const saved=original[group].values[i];
      assert.deepEqual([v.input,v.base],[saved.input,saved.base]);
      assert.ok(v.actual>0&&v.base>0&&v.low<=v.calibrated&&v.calibrated<=v.high);
      assert.ok(!seen.has(v.input));
      seen.add(v.input);
    }
    const error=k=>values.reduce((a,v)=>a+Math.abs(v.actual-v[k]),0)/values.length;
    const old=error('base'),adjusted=error('calibrated');
    assert.ok(Math.abs(old-summary.oldMAE)<1e-8&&Math.abs(adjusted-summary.newMAE)<1e-8);
    assert.equal(values.filter(v=>v.low<=v.actual&&v.actual<=v.high).length,summary.newCoverage);
    return {input:summary.input,old,adjusted,run:run+1};
  });
});
const site=join(out,'web');
const assets=resolve('app/wwwroot/assets');
const encoded=JSON.stringify(data).replaceAll('<','\\u003c');
const js=readFileSync(join(root,'dashboard.js'),'utf8');
const mark=readFileSync('src/Web/public/mark.svg','utf8');
const source=readFileSync(join(root,'template.html'),'utf8').replace('<!--MARK-->',()=>mark)
  .replace('<!--DATA-->',()=>encoded);
function html(standalone){
  const faces=[['cyrillic','U+0400-052F,U+2116'],['latin','U+0000-03FF,U+2000-206F,U+20AC,U+2190-21FF,U+2212']].map(([subset,range])=>{
    const f=readdirSync(assets).find(n=>n.startsWith('onest-'+subset+'-wght-normal-')&&n.endsWith('.woff2'));
    const url=standalone?'data:font/woff2;base64,'+readFileSync(join(assets,f)).toString('base64'):'/assets/'+f;
    return `@font-face{font-family:Onest;font-weight:100 900;font-display:swap;src:url('${url}') format('woff2');unicode-range:${range}}`;
  }).join('\n');
  return source.replace('/*FACES*/',()=>faces).replace('<!--SCRIPT-->',()=>standalone?'<script>'+js+'</script>':'<script src="/queue-report.js"></script>');
}
mkdirSync(site,{recursive:true});
writeFileSync(join(out,'PhotoQueue.html'),html(true));
writeFileSync(join(site,'queue-report.js'),js);
writeFileSync(join(site,'comparison.html'),html(false));
if(deploy){
  writeFileSync('app/wwwroot/queue-report.js',js);
  writeFileSync('app/wwwroot/comparison.html',html(false));
  const index='app/wwwroot/index.html';
  const content=readFileSync(index,'utf8');
  if(!content.includes('name="photoqueue-study"'))
    writeFileSync(index,content.replace('</head>','<meta name="photoqueue-study" content="available"></head>'));
}
console.log(out,data.validation.runs+' runs, '+data.validation.independentScheduleChecks+' verified decisions. Preview: '+preview);
