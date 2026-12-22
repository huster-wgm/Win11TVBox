'use strict';
// Sequential requests only. The client discards the process on any interrupted exchange.
const {open}=require('./PluginHost.cjs');
const input=require('node:readline').createInterface({input:process.stdin,crlfDelay:Infinity});
let host;
let deadline=setTimeout(()=>process.exit(0),30000);
async function read(key){
 const match=/^([12])-([1-9]\d{5,11})$/.exec(key);
 if(!match&&!['1-hot','1-0','2-0'].includes(key))throw Error();
 if(!host)host=await open('livegz','');
  if(!match){
   // Retry a failed schedule read once within the same overall deadline.
   const schedule=()=>host.call('category',key,1,false,{});
   const result=await schedule().catch(async()=>{
    await new Promise(resolve=>setTimeout(resolve,250));
    return schedule();
   });
   if(!Array.isArray(result.list))throw Error();
   const list=[];
   for(const row of result.list.slice(0,100)){
    const id=/^([12])###([1-9]\d{5,11})$/.exec(row.vod_id);
    if(!id||key!=='1-hot'&&id[1]!==key[0])continue;
    const name=String(row.vod_name||'');
    list.push({id:id[1]+'-'+id[2],name:name.length<=180&&!/[\x00-\x1f]/.test(name)?name:'',time:Number(row.vod_remarks)});
   }
   return {list};
  }
  const detail=(await host.call('detail',match[1]+'###'+match[2])).list?.[0];
  const flags=String(detail?.vod_play_from||'').split('$$$');
  const groups=String(detail?.vod_play_url||'').split('$$$');
  let tries=0;
  const lines=[];
  for(const [i,group] of groups.entries()){
   for(const line of group.split('#')){
    const pos=line.indexOf('$');
    if(pos<0||!line.slice(pos+1))continue;
    if(++tries>4)return {lines};
    try{
     const p=await host.call('play',flags[i]||'',line.slice(pos+1),[]);
     const u=new URL(p.url);
     if(Number(p.parse||0)===0&&Number(p.jx||0)===0&&!u.username&&!u.password&&!u.hash&&
        u.origin==='https://pullgz721.qmuiw.com'&&u.href.length<=4096&&
        ['sd','hd-zh','hd-en'].some(type=>u.pathname==='/live/'+type+'-'+key))
      lines.push({url:u.href,ua:typeof p.header?.['User-Agent']==='string'?p.header['User-Agent'].slice(0,512):''});
    }catch{}
   }
  }
  return {lines};
}
async function run(){
 for await(const key of input){
  clearTimeout(deadline);
  deadline=setTimeout(()=>process.exit(2),16000);
  const result=await read(key);
  process.stdout.write(JSON.stringify({key,result})+'\n');
  clearTimeout(deadline);
  deadline=setTimeout(()=>process.exit(0),30000);
 }
}
run().then(()=>process.exit(0),()=>process.exit(1));
