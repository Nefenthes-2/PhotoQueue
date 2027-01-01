import assert from 'node:assert/strict';
import {resolve} from 'node:path';
import {startStudio} from '../demo/local.mjs';
import {checkInputs,uploadBatch,seeds} from '../study/fixtures.mjs';

assert.ok(process.argv[2],'Use node tests/fixtures.mjs PATH_TO_PhotoQueue-inputs [binary]');
const dir=resolve(process.argv[2]);
assert.equal(checkInputs(dir),550);
const service=await startStudio(process.argv[3]??'app/PhotoQueue.Studio.exe');
try{
  let verified=0;
  for(const seed of seeds){
    const data=await uploadBatch(service.endpoint,dir,seed);
    verified+=data.verified;
    console.log(seed,'checked',data.verified,'reference versions');
  }
  assert.equal(verified,1650);
  console.log('The archived inputs reproduce all 550 initial forecasts and 1650 output hashes.');
}finally{
  await service.close();
}
