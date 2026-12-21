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
