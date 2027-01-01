import { randomBytes, timingSafeEqual } from 'node:crypto';
import { Readable } from 'node:stream';
import { pipeline } from 'node:stream/promises';

const MiB=1024**2;
const token=()=>randomBytes(32).toString('base64url');
const same=(a,b)=>{
  const first=Buffer.from(a), second=Buffer.from(b);
  return first.length===second.length&&timingSafeEqual(first,second);
};
const cookie='__Host-pqDemo';
const cookieFlags='; Path=/; Secure; HttpOnly; SameSite=Strict';
const id='[0-9a-f]{32}';
const batch='/api/batches/'+id;
const trial='/api/experiments/'+id;
const routes={
  GET:['/', '/mark\\.svg','/products\\.png','/assets/(?:encode\\.worker-)?[a-zA-Z0-9_-]+\\.(?:css|js|woff2?)',
    '/api/system','/api/batches','/api/experiments',batch,trial,
    batch+'/(?:manifest|photos\\.csv|results\\.zip|files/[0-9]{1,3}(?:/(?:preview|source|[123]))?)',
    trial+'/(?:trace|trace\\.csv|comparison\\.csv)'],
  POST:['/api/batches','/api/experiments',batch+'/control/(?:pause|resume|cancel)',batch+'/files/[0-9]{1,3}/skip'],
  DELETE:[batch,trial], PUT:[batch+'/files/[0-9]{1,3}']
};
const allowed=new Map(Object.entries(routes).map(([m,list])=>[m,new RegExp('^(?:'+list.join('|')+')$')]));
export function headers(res){
  res.setHeader('Cache-Control','private, no-store, max-age=0');
  res.setHeader('CDN-Cache-Control','no-store');
  res.setHeader('X-Robots-Tag','noindex, nofollow, noarchive');
  res.setHeader('Referrer-Policy','same-origin');
  res.setHeader('X-Content-Type-Options','nosniff');
  res.setHeader('X-Frame-Options','DENY');
  res.setHeader('Cross-Origin-Resource-Policy','same-origin');
  res.setHeader('Cross-Origin-Opener-Policy','same-origin');
  res.setHeader('Permissions-Policy','camera=(), microphone=(), geolocation=()');
  res.setHeader('Content-Security-Policy',"default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'");
}
function send(res,status,value,html=false){
  res.writeHead(status,{'Content-Type':html?'text/html; charset=utf-8':'application/json; charset=utf-8'});
  res.end(html?value:JSON.stringify(typeof value==='string'?{error:value}:value));
}
export function card(title,content){
  return `<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
  <title>${title} · PhotoQueue</title><link rel="icon" href="data:,">
  <style>*{box-sizing:border-box}body{margin:0;min-height:100svh;display:grid;place-items:center;padding:20px;
  background:#f4f6fb;color:#15203a;font:16px/1.5 system-ui,sans-serif}
  main{background:white;border:1px solid #dfe5f0;padding:clamp(22px,6vw,36px);width:min(100%,440px);min-width:0;border-radius:22px;box-shadow:0 12px 40px #223a7a0a}
  .brand{display:flex;align-items:center;gap:12px;font-size:21px;font-weight:720;letter-spacing:-.8px}
  svg{height:34px;width:34px}h1{font-size:24px;letter-spacing:-.75px;margin:26px 0 8px}p,small{font-size:14px;color:#58657e;margin:0 0 20px;display:block}
  label{font-size:14px;font-weight:570}input,button{font:inherit;background:white;width:100%;padding:12px 14px;border:1px solid #d4ddeb;border-radius:11px;color:inherit;margin:7px 0 16px}
  button{font-weight:550;cursor:pointer;background:#315bfa;border-color:#315bfa;color:white;margin:0}
  a{color:#234cd8;overflow-wrap:anywhere}.error{color:#ae2340;margin-bottom:12px}small{margin:20px 0 0}code{user-select:all;display:block;font:600 19px/1.5 monospace;padding:10px 0 16px}</style>
  </head><body><main><div class="brand"><svg viewBox="0 0 34 34" aria-hidden="true"><rect x="1" y="5" width="23" height="27" rx="6" fill="#9eb4ff" transform="rotate(-8 13 18)"/><rect x="6" y="1" width="27" height="29" rx="7" stroke="white" fill="#315bfa"/><circle cx="23" cy="10" r="2.4" fill="white"/><path d="M10 22l6-8 5 6 3-3 5 6H10Z" fill="white"/></svg>PhotoQueue</div>
  <h1>${title}</h1>${content}</main></body></html>`;
}
const signIn=(error='')=>card('Временное демо',`<p>Для входа нужен пароль владельца стенда.</p>
  ${error?'<p role="alert" class="error">'+error+'</p>':''}
  <form method="post" action="/session"><label for="key">Пароль демо</label>
  <input id="key" name="password" type="password" required autofocus maxlength="100" autocomplete="off">
  <button type="submit">Открыть студию</button></form>
  <small>Только для тестовых изображений. Участники с паролем видят общую историю. Соединение проходит через Cloudflare.</small>`);
class Refuse extends Error {constructor(status,text){super(text);this.status=status}}
function check(test,reason='Проверьте параметры запроса.'){
  if(!test)throw new Refuse(400,reason);
}
async function body(req,limit){
  const chunks=[];
  let bytes=0;
  for await (const chunk of req){
    bytes+=chunk.length;
    if(bytes>limit)throw new Refuse(413,'Превышен размер запроса.');
    chunks.push(chunk);
  }
  return Buffer.concat(chunks);
}
// Reconstruct JSON contracts explicitly. No forwarded settings or differently
// cased duplicate fields can override the limits understood by the gateway.
function batchRequest(data){
  const {title,files,settings,seed,pattern}=data;
  check(Array.isArray(files)&&files.length>=1&&files.length<=60&&settings,'В демо до 60 файлов.');
  check(files.every(f=>f&&Number.isInteger(f.bytes)&&f.bytes>=0&&f.bytes<=8*MiB)
    &&files.reduce((s,f)=>s+f.bytes,0)<=128*MiB,'До 8 МиБ на файл и 128 МиБ на партию в демо.');
  const {recipe,policy,workers,threads,parallel,smallFirst,collect,learn,adaptive}=settings;
  check([workers,threads].every(x=>Number.isInteger(x)&&x>=1)&&workers*threads<=2,'В демо доступны два потока кодека.');
  const {name,versions,fit,background,transparent,watermark,prefix}=recipe??{};
  check(Array.isArray(versions)&&versions.length>0&&versions.length<=3&&versions.every(v=>
    v&&v.width<=2400&&v.height<=2400),'В демо до трёх версий, не более 2 400 пикселей по стороне.');
  return {title,files:files.map(({name,bytes})=>({name,bytes})),seed,pattern,
    settings:{policy,workers,threads,parallel,smallFirst,collect,learn,adaptive:adaptive===true,
      recipe:{name,fit,background,transparent,watermark,prefix,
        versions:versions.map(({width,height,format,quality})=>({width,height,format,quality}))}}};
}
function experimentRequest(data){
  const {policies,batchId,measure,releaseEveryMs=0,releaseGroup=5}=data;
  const {count=10000,seed,workers,load,sigma,largeShare,burst,repeats=1,irregular,adjacent}=data.scenario??{};
  check(Array.isArray(policies)&&policies.length>0&&policies.length<=11);
  check(batchId==null||/^[0-9a-f]{32}$/.test(batchId));
  check(batchId!=null||(Number.isInteger(count)&&Number.isInteger(repeats)&&count>0&&repeats>0&&count*repeats<=20000),
    'Для демо доступно до 20 000 модельных заданий на метод.');
  check(Number.isInteger(releaseEveryMs)&&releaseEveryMs>=0&&releaseEveryMs<=2000,'Для демо шаг до 2 000 мс.');
  return {batchId,policies,measure,releaseEveryMs,releaseGroup,
    scenario:{count,seed,workers,load,sigma,largeShare,burst,repeats,irregular,adjacent}};
}
export function gateway(backend,access){
  if(!/^http:\/\/127\.0\.0\.1:\d{4,5}$/.test(backend)||backend.endsWith(':5184'))throw Error('Use an isolated demo backend');
  const sessions=new Set();
  const attempts=[];
  let uploaded=0,objects=0,experiments=0;
  const declared=new Map();
  return async function handle(req,res){
    headers(res);
    try{
      const {origin,password,until}=access;
      if(!origin||Date.now()>=until)return send(res,410,'Сеанс завершён.');
      if(!password||req.headers.host!==origin.slice(8)||req.headers['x-forwarded-proto']!=='https')
        return send(res,403,'Доступ только по защищённой ссылке демо.');
      const verb=req.method;
      const write=verb!=='GET';
      if(write&&req.headers.origin!==origin)return send(res,403,'Проверьте адрес демо.');
      const path=req.url.split('?')[0];
      const key=(req.headers.cookie??'').split(';').map(s=>s.trim()).find(s=>s.startsWith(cookie+'='))?.slice(cookie.length+1);
      if(verb==='POST'&&path==='/session'){
        while(attempts.length&&attempts[0]<Date.now()-60000)attempts.shift();
        if(attempts.length>=12)return send(res,429,signIn('Слишком много попыток. Подождите минуту.'),true);
        attempts.push(Date.now());
        const form=new URLSearchParams((await body(req,1024)).toString());
        if(!same(form.get('password')?.trim()??'',password))return send(res,401,signIn('Неверный пароль.'),true);
        const session=token();
        if(sessions.size>=12)sessions.delete(sessions.values().next().value);
        sessions.add(session);
        res.writeHead(303,{'Set-Cookie':cookie+'='+session+cookieFlags,Location:'/'});
        return res.end();
      }
      if(verb==='POST'&&path==='/logout'){
        sessions.delete(key);
        res.writeHead(303,{'Set-Cookie':cookie+'=; Max-Age=0'+cookieFlags,Location:'/'});
        return res.end();
      }
      if(!sessions.has(key))return path==='/'&&!write?send(res,200,signIn(),true):send(res,401,'Войдите в демо.');
      if(!allowed.get(verb)?.test(path))return send(res,404,'Ресурс недоступен.');
      if(write&&req.headers['x-photoqueue']!=='studio')return send(res,403,'Недопустимый запрос.');
      const hdr={'X-PhotoQueue':'studio'};
      let payload;
      if(verb==='POST'&&(path==='/api/batches'||path==='/api/experiments')){
        const input=JSON.parse((await body(req,128*1024)).toString());
        check(input&&typeof input==='object');
        const data=path==='/api/batches'?batchRequest(input):experimentRequest(input);
        if(data.files){
          check(objects+data.files.length<=400,'Исчерпан лимит в 400 снимков за сеанс.');
          objects+=data.files.length;
        }else check(++experiments<=25,'Исчерпан лимит в 25 экспериментов за сеанс.');
        hdr['Content-Type']='application/json';
        payload=JSON.stringify(data);
      }else if(verb==='PUT'){
        const params=new URL(req.url,backend).searchParams;
        const size=Number(params.get('size'));
        const offset=Number(params.get('offset'));
        check(Number.isSafeInteger(size)&&size>0&&size<=8*MiB&&Number.isSafeInteger(offset)&&offset>=0&&offset<size,
          'До 8 МиБ на файл в демо.');
        const key=path.split('/').slice(0,4).join('/');
        const items=declared.get(key)??new Map();
        if(!items.has(path)){
          check([...items.values()].reduce((s,n)=>s+n,0)+size<=128*MiB&&declared.size<401&&items.size<60,'Лимит партии исчерпан.');
          items.set(path,size);
          declared.set(key,items);
        }
        check(items.get(path)===size);
        payload=await body(req,2*MiB);
        check(payload.length>0&&payload.length+offset<=size);
        uploaded+=payload.length;
        check(uploaded<=512*MiB,'Исчерпан лимит загрузки демо.');
        hdr['Content-Type']='application/octet-stream';
      }
      // Route is allowlisted. Forward only known query parameters, never cookies,
      // client Origin, X-Forwarded-*, Host or other proxy headers.
      const query=new URLSearchParams();
      for(const [k,v] of new URL(req.url,backend).searchParams){
        if(['size','offset','sha256','state','search','ordered','page','method','iteration','download'].includes(k))
          query.set(k,v);
      }
      const target=backend+path+(query.size?'?'+query:'');
      const abort=new AbortController();
      res.once('close',()=>abort.abort());
      const upstream=await fetch(target,{method:verb,headers:hdr,body:payload,redirect:'error',
        signal:AbortSignal.any([abort.signal,AbortSignal.timeout(90000)])});
      if(path==='/api/system'&&upstream.ok){
        const {product,version,policies,chunk}=await upstream.json();
        return send(res,200,{product,version,policies,chunk,maxFiles:60,fileLimit:8*MiB,batchLimit:128*MiB});
      }
      if(path==='/'&&upstream.ok){
        const markup=(await upstream.text()).replace('<head>','<head><meta name="photoqueue-demo" content="'+new Date(until).toISOString()+'">');
        return send(res,200,markup,true);
      }
      if(upstream.status>=500){await upstream.body?.cancel();return send(res,502,'Ошибка обработки на стенде.')}
      for(const k of ['content-type','content-disposition'])if(upstream.headers.has(k))res.setHeader(k,upstream.headers.get(k));
      res.writeHead(upstream.status);
      if(upstream.body)await pipeline(Readable.fromWeb(upstream.body),res);
      else res.end();
    }catch(error){
      if(res.headersSent||res.destroyed){res.destroy();return}
      if(error instanceof Refuse)return send(res,error.status,error.message);
      if(error instanceof SyntaxError)return send(res,400,'Некорректный запрос.');
      send(res,502,'Стенд временно недоступен.');
    }
  };
}
