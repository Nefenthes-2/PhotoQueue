export type Format = 'jpg' | 'png' | 'webp'
export type Version = { width:number, height:number, quality:number, format:Format }
export type Recipe = { name:string, versions:Version[], fit:'pad'|'cover'|'inside', background:string, transparent:boolean, watermark:string, prefix:string }
export type Settings = {recipe:Recipe, policy:string, workers:number, threads:number, parallel:number, smallFirst:boolean, collect:boolean, learn?:boolean,adaptive?:boolean}
export type SystemInfo = {free:number, memoryBudget:number, cpu:number, chunk:number, maxFiles:number, version:string, build?:string, adaptive?:boolean, sampleSet?:number|null, defense?:boolean, isolated?:boolean, policies:string[], storage:string}
export type Generated = {seed:number, pattern:'small'|'mixed'|'large', count:number}
export type Source = {name:string,bytes:number, file?:File, index?:number}
export type BatchInfo = {id:string, title:string, created:string, settings:Settings, seed:number|null, pattern:Generated['pattern'], recovered:boolean, paused:boolean, cancelled:boolean,
 referenceBatch?:string,warmupMs?:number,timingMode?:string,verifyReference?:boolean,sampleDigest?:string|null,
 training?:{batchId:string,fitCount:number,calibrationCount:number,factor:number}}
export type Overview = {info:BatchInfo, state:string, total:number, uploaded:number, done:number, failed:number, cancelled:number, running:number,queued:number, received:number,bytes:number,outputBytes:number,elapsed:number,cover:number[]}
export type Output = {version:number,name:string,bytes:number,width:number,height:number,sha256:string,format:Format}
export type Photo = {
 basePrediction?:number,dispatch?:import('./audit').Reading,admissionSource?:string,
 times?:{startupMs:number,decodeMs:number,previewMs:number,renderMs:number,verifyMs:number},
 id:number,name:string,bytes:number,state:string,error?:string,sha256?:string,received:number,ready:number|null,firstByte:number|null,lastByte:number|null,
 width:number,height:number,format:Format,prediction:number,calibrated:boolean,lower:number,upper:number,order:number,worker:number,start:number|null,end:number|null,rank:number|null,
 position:number,queue:number,candidate:number,reason:string,decisionUs:number,outputs:Output[]
}
export type Resource = {time:number, cpu:number, memory:number, threads:number, running:number,waiting:number, bytesPerSec:number}
export type Metrics = {mean:number,wait:number,p95:number,largeP99:number|null,largeWait:number|null,largeCount:number,late:number,largeLate:number|null,duration:number,maxWait:number,reordered:number,protected:number,avgQueue:number}
export type Details = {summary:Overview,matched:number,files:Photo[],active:Photo[],timeline:Photo[],monitor:Resource[],reserved:number,metrics:Metrics|null,version:number,
 forecast?:{meanAbsoluteError:number,coverage:number,applied:number,meanDecisionUs:number,meanService:number,meanAfterValidation:number}}
export type Manifest = Pick<Photo,'id'|'name'|'bytes'|'received'|'sha256'|'state'>
export type Scenario = {count:number,seed:number,workers:number,load:number,sigma:number,largeShare:number,burst:number,repeats:number,irregular:boolean,adjacent:boolean}
export type Plan = {scenario:Scenario,policies:string[],batchId?:string,label?:string,measure?:boolean,versions?:number,threads?:number,releaseEveryMs?:number,releaseGroup?:number,sampleDigest?:string|null,timingMode?:string|null,originalIds?:boolean}
export type Aggregate = Omit<Metrics,'largeCount'> & {method:string,difference:number,error95:number|null}
export type Report = {id:string,created:string,plan:Plan,state:string,completed:number,total:number,results:Aggregate[],error?:string}
export type Assignment = {order:number,id:number,worker:number,arrival:number,start:number,end:number,queue:number,position:number,reason:string,rank:number,prediction:number,lower:number,upper:number,large:boolean}
export type Trace = {trace:Assignment[], metrics:Metrics}
