// Run with the path to the frozen results/confirm/trace.csv as the only argument.
// The fixture contains no images and is independent of the new scheduler.
import fs from 'node:fs';
import {createHash} from 'node:crypto';
const hashes = new Map();
for (const row of fs.readFileSync(process.argv[2], 'utf8').trim().split(/\r?\n/).slice(1)) {
  const [mode, policy, step, id, start, worker, position] = row.split(',');
  const key = mode + '/' + policy;
  if (!hashes.has(key)) hashes.set(key, createHash('sha256'));
  hashes.get(key).update([step, id, start, worker, position].join(',') + '\n');
}
if (hashes.size !== 56) throw Error('Expected 7 scenarios × 8 policies');
fs.writeFileSync(new URL('./trace.sha256', import.meta.url),
  Array.from(hashes, ([key, hash]) => key + ' ' + hash.digest('hex')).join('\n') + '\n');
