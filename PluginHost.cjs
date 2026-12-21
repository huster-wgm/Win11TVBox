'use strict';
// Only the pinned MarcoMovie workers supply executable rules. No scripts from subscriptions.
const {Worker}=require('node:worker_threads'),path=require('node:path');
function bootstrap(name,extension=''){
 return new Promise((resolve,reject)=>{
  const workerData={
   file:path.join(__dirname,'source.jpg'),
   hash:'d42b5410353f3543c75ff5cbe71b8d44d462c0aa3370beac94a28504d41ea169',
   adapter:name+'-v1',extension
  };
  const w=new Worker(path.join(__dirname,'drpy-bootstrap-worker.cjs'),{workerData});
  w.once('message',resolve).once('error',reject).once('exit',()=>reject(Error('bootstrap_exit')));
 });
}

const fs=require('node:fs'),crypto=require('node:crypto');
const {SourceHttp}=require('./drpy-http.cjs');
const {RUNTIME}=require('./drpy-schema.cjs');
async function open(name,extension){
 const b=await bootstrap(name,extension);
 if(b.error)throw Error(b.error);
 const sourceId=crypto.createHash('sha256').update(name+'|'+(extension||'')).digest('hex');
 const state=path.join(process.env.LOCALAPPDATA,'WinTVBox','Plugins',sourceId);
 fs.mkdirSync(state,{recursive:true});
 const manifest={kind:'drpy',version:1,runtime:RUNTIME,origin:b.origin,rule:b.rule,sourceId,headers:{},requestTimeoutMs:9500};
 const http=new SourceHttp(manifest);
 const w=new Worker(path.join(__dirname,'drpy-worker.cjs'),{workerData:{manifest,state},stdout:true,stderr:true});
 w.stdout.resume();w.stderr.resume();
 const port=await new Promise((resolve,reject)=>{
  w.once('exit',()=>{http.close();reject(Error('worker_exit'))});
  w.on('error',reject).on('message',m=>{
   if(m.kind==='ready')resolve(m.port);
   if(m.kind==='fatal'){w.terminate();reject(Error(m.code));}
   if(m.kind==='http'||m.kind==='cancel')http.receive(m);
  });
 });
 async function call(method,...args){
  const r=await fetch('http://127.0.0.1:'+port+'/api/drpy',{method:'POST',body:JSON.stringify({version:1,method,args}),signal:AbortSignal.timeout(22000)});
  const j=await r.json();if(!r.ok)throw Error(j.error);return j;
 }
 return {call,close(){http.close();w.terminate()}};
}

module.exports={open};
if(require.main===module){
 const name=process.argv[2];
 if(!['dm84','bttwoo','yueting','ypanso','bpanso','szps'].includes(name))process.exit(2);
 const lines=require('node:readline').createInterface({input:process.stdin});
 lines.on('close',()=>process.exit());
 (async()=>{
  const extension=name==='szps'?JSON.stringify({siteUrl:'https://so.252035.xyz/'}):'';
  const pending=open(name,extension);
  // One small FIFO per process. Never cache expiring playback URLs.
  const cache=new Map();
  let bytes=0;
  function drop(key){
   bytes-=cache.get(key).size;
   cache.delete(key);
  }
  for await(const line of lines){
   const api=await pending;
   try{
    const [method,...args]=JSON.parse(Buffer.from(line,'base64').toString('utf8'));
    if(!['home','homeVod','category','search','detail','play'].includes(method))throw Error();
    const reusable=(method==='search'||method==='detail')&&line.length<8192;
    const hit=cache.get(line);
    if(hit&&Date.now()<hit.expires){
     process.stdout.write(hit.text);
     continue;
    }
    if(hit)drop(line);
    const data=await api.call(method,...args);
    const text=JSON.stringify(data)+'\n';
    const size=Buffer.byteLength(text);
    if(reusable&&data.list?.length&&size<1024*1024){
     while(cache.size>=16||bytes+size>4*1024*1024)drop(cache.keys().next().value);
     cache.set(line,{text,size,expires:Date.now()+90000});
     bytes+=size;
    }
    process.stdout.write(text);
   }catch(e){
    const error=/^drpy_[a-z_]+$/.test(e.message)?e.message:'plugin_error';
    process.stdout.write(JSON.stringify({error})+'\n');
   }
  }
 })().catch(()=>process.exit(1));
}
