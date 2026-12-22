'use strict';
// Offline inventory, then bounded online probes of recognized adapters only.
const fs=require('node:fs'),path=require('node:path'),{spawn}=require('node:child_process');
const withMpv=process.argv[2]!=='--system-media',engine=withMpv?'mpv':'Windows MediaPlayer';
const native=path.join(__dirname,'..',withMpv?'native':'system-media'),client=path.join(native,'WinTVBox.exe');
const {open}=require('./plugins/PluginHost.cjs');
const config=JSON.parse(fs.readFileSync(path.join(process.env.LOCALAPPDATA,'WinTVBox','Catalog-v1','sources.json'),'utf8').replace(/^\uFEFF/,''));
const only=process.argv.slice(['--mpv','--system-media'].includes(process.argv[2])?3:2);
const sites=config.sites.filter(s=>(!only.length||only.includes(String(s.key)))&&!['光影','热播','韩剧','奶酪','糯米','立播','dr_兔小贝'].includes(s.key)&&s.api!=='csp_BiliGuard');
if(only.length&&only.some(key=>!sites.some(s=>s.key===key)))throw new Error('指定的批测条目不存在');
const groups={
 '点播':'jpys jpj newcz jumitv appgz fy',
 '直播或音频':'doubao livegz',
 '网盘或资源':'seedhub szps kkss uuss'
};
function decode(p,audio=false){
 const u=new URL(p.url);
 if(!['http:','https:'].includes(u.protocol)||u.username||u.password||String(p.parse??0)!=='0')throw Error('no_direct_stream');
 return new Promise((resolve,reject)=>{
  const agent=p.header?.['User-Agent'];
  const ua=typeof agent==='string'&&/^[\x20-\x7e]{1,512}$/.test(agent)?agent:'';
  const child=spawn(client,['--probe-media',audio?'audio':'video'],{windowsHide:true,stdio:['pipe','ignore','ignore']});
  const timer=setTimeout(()=>child.kill(),18000);
  child.stdin.on('error',()=>reject(Error('media_error')));
  child.stdin.end(Buffer.from(JSON.stringify({url:u.href,ua})).toString('base64')+'\n');
  child.on('error',()=>reject(Error('media_error')));
  child.on('close',code=>{
   clearTimeout(timer);
   if(code===0)resolve();
   else if(code>=400&&code<600)reject(Error('HTTP '+code));
   else reject(Error(({2:'media_invalid_input',3:'media_no_media',4:'media_error',5:'media_timeout'})[code]||'media_timeout'));
  });
 });
}
const clean=e=>/^(?:(?:guard_|drpy_|media_|no_direct_stream)[a-z_]*|HTTP [45]\d\d)$/.test(e.message)?e.message:'请求失败';
async function checkSports(host,categories){
 const seen=new Set(),failures=new Map(),deadline=Date.now()+90000;
 let matches=0,empty=0,streams=0;
 const record=(phase,e)=>{
  const key=phase+' '+clean(e);
  failures.set(key,(failures.get(key)||0)+1);
 };
 const summary=message=>[
  '近期赛事抽查 '+matches+' 场',empty?'无线路 '+empty+' 场':'','试播 '+streams+' 条',
  ...Array.from(failures,([key,n])=>key+' × '+n),message
 ].filter(Boolean).join(' · ');
 for(const group of categories.filter(g=>/足球|篮球/.test(g.type_name))){
  let cat;
  try{cat=await host.call('category',String(group.type_id),1,false,{});}
  catch(e){record('赛程',e);continue;}
  const active=(cat.list||[]).filter(v=>{
   const elapsed=Date.now()/1000-Number(v.vod_remarks);
   return elapsed>=0&&elapsed<6300;
  });
  for(const item of active.slice(0,5)){
   if(Date.now()>=deadline)return summary('已到抽查时限');
   matches++;
   let d;
   try{d=(await host.call('detail',String(item.vod_id))).list?.[0];}
   catch(e){record('详情',e);continue;}
   if(!d?.vod_play_url){empty++;continue;}
   const flags=String(d.vod_play_from||'').split('$$$');
   for(const [i,group] of d.vod_play_url.split('$$$').entries()){
    for(const line of group.split('#')){
     const id=line.slice(line.indexOf('$')+1).trim();
     if(!id||seen.has(id))continue;
     if(Date.now()>=deadline||seen.size>=20)return summary('已到抽查上限');
     seen.add(id);
     let p;
     try{p=await host.call('play',flags[i]||'',id,[]);}
     catch(e){record('解析',e);continue;}
     streams++;
     try{await decode(p);return summary('视频出画通过');}
     catch(e){record('试播',e);}
    }
   }
  }
 }
 return summary(matches?'未取得可播放信号':'当前无可抽查赛事');
}
// Only fixed client test names may be passed to the executable.
function checkClient(test,label,success,timeout=160000){
 return new Promise(resolve=>{
  const child=spawn(client,['--test',test],{windowsHide:true,stdio:'ignore'});
  let expired=false;
  const timer=setTimeout(()=>{expired=true;child.kill();},timeout);
  child.on('error',()=>{clearTimeout(timer);resolve(label+'未启动');});
  child.on('close',code=>{
   clearTimeout(timer);
   resolve(label+' · '+(expired?'超时':code===0?success:'未通过，查看 check.log'));
  });
 });
}
async function probe(s){
 if(Number(s.type)===3){
  if(s.key==='爱刷'&&/^csp_Sssp(Guard)?$/.test(s.api))
   return checkClient('热门短视频','公开替代 · B 站短视频','翻页、筛选、主窗口播放和连播通过，未验证爱刷原站');
  if(s.key==='九五'&&/^csp_K9580(Guard)?$/.test(s.api)){
   const schedule=await checkClient('赛事日程','公开替代 · 88 看球','赛程分类、时间范围及待开赛保护通过');
   const playback=await checkClient('体育直播','当前赛事','筛选及主窗口实播通过');
   return schedule+' · '+playback+' · 未验证九五原站';
  }
  if(s.key==='玩偶'&&/^csp_WoGG(Guard)?$/.test(s.api)){
   if(!Number(s.searchable))return '已关闭搜索';
   if(!only.length)return '手动网页入口 · 单独指定玩偶时检查公开网页';
   return checkClient('玩偶实测','玩偶公开网页','已显示匹配片目，未验证网盘文件',60000);
  }
 }
 if(Number(s.type)===3&&s.api==='csp_XPathGuard'&&s.key==='cc'&&s.name==='请勿信视频中任何广告'&&!('ext' in s))return '订阅提示 · 不参与播放';
 const wasu=['csp_Huashu','csp_HuashuGuard'].includes(s.api);
 const mdd=['csp_MaiDuiDui','csp_MaiDuiDuiGuard'].includes(s.api);
 const drive=['csp_MyDrive','csp_MyDriveGuard'].includes(s.api);
 const lesson=['csp_FirstAid','csp_FirstAidGuard'].includes(s.api);
 const shorts=s.key==='AiDj'&&['csp_AiDj','csp_AiDjGuard'].includes(s.api)&&!('ext' in s);
 const pd=s.key==='皮蛋'&&['csp_PianDi','csp_PianDiGuard'].includes(s.api)&&!('ext' in s);
 if(Number(s.type)===3&&(pd||shorts||wasu||mdd||drive||lesson||['csp_DouDou','csp_DouDouGuard'].includes(s.api))){
  return new Promise(resolve=>{
   const child=spawn(client,[pd?'--probe-piandi':shorts?'--probe-short':wasu?'--probe-wasu':mdd?'--probe-mdd':drive?'--probe-drive':lesson?'--probe-lessons':'--probe-shelf'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),180000);
   child.on('error',()=>resolve(pd?'片帝检查未启动':shorts?'短剧检查未启动':wasu?'华数检查未启动':mdd?'官网试看检查未启动':drive?'目录检查未启动':lesson?'教学检查未启动':'片单检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    if(pd)return resolve(code===0?'公开替代 · 懂片帝推荐片库检索、选集、第 2 集主窗口实播通过，未确认皮蛋原站':'懂片帝推荐片库检查未通过，查看 check.log');
    if(shorts)return resolve(code===0?'公开替代 · 360 短剧翻页、统一搜索和主窗口实播通过，未验证 AI 剧原站和弹幕':'360 短剧替代片库检查未通过，查看 check.log');
    if(wasu)return resolve(code===0?'公开替代 · 华数 TV 官网，分类、翻页、搜索、免费分集筛选、主窗口第 2 集实播和返回通过':'华数官网检查未通过，查看 check.log');
    if(mdd)return resolve(code===0?'埋堆堆 · 分类、翻页、统一搜索、选集、主窗口官网试看和返回通过，不参与换源':'埋堆堆官网试看未通过，查看 check.log');
    if(drive)return resolve(code===0?'Windows 目录模式 · 本机样片筛选及主窗口实播通过，未验证网盘登录或云端同步':'Windows 目录模式检查失败');
    if(lesson)return resolve(code===0?'公开替代 · 有来医生及深圳市卫健委教学和宣传视频，分类、翻页、主窗口实播和返回通过':'公开替代片库检查未通过，查看 check.log');
    resolve(code===0?'豆瓣片单 · 分类、翻页、星际穿越全源搜索、主窗口实播和返回通过':'片单检索或实播未通过，查看 check.log');
   });
  });
 }
 const music=['csp_Music','csp_MusicGuard'].includes(s.api);
 if(music||s.api==='csp_YueTingGuard'){
  return new Promise(resolve=>{
   const child=spawn(client,[music?'--probe-music':'--probe-listen'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),160000);
   child.on('error',()=>resolve(music?'音乐检查未启动':'听书检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    if(music)return resolve(code===0?'公开替代 · 一听音乐网，专辑、曲风、筛选、主窗口试听、换曲和返回通过':'音乐检查未通过，查看 check.log');
    resolve(code===0?'原生听书 · 最新、翻页、评书、第 51 集主窗口实播和播放控制通过':'听书检查失败或超时，查看 check.log');
   });
  });
 }
 if(s.api==='csp_BttwooGuard'||s.api==='csp_Dm84Guard'||['csp_JPJ','csp_JPJGuard'].includes(s.api)){
  const id=s.api==='csp_BttwooGuard'?'bttwoo':s.api==='csp_Dm84Guard'?'dm84':'jianpian';
  return new Promise(resolve=>{
   const child=spawn(client,['--probe-webvod',id],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),118000);
   child.on('error',()=>resolve('原生片库检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'原生片库 · 仙逆检索、分集、第一集主窗口实播和播放控制通过':'原生片库检查失败或超时，查看 check.log');
   });
  });
 }
 const repo='https://raw.githubusercontent.com/fantaiying7/EXT/refs/heads/main/';
 const direct=url=>String(url).replace('https://ghproxy.net/https://','https://');
 if(Number(s.type)===3){
  const platform=s.api==='csp_AllliveGuard'?'一直播':direct(s.api)===repo+'drpy2.min.js'?
   new Map([[repo+'虎牙.js','虎牙'],[repo+'斗鱼直播.js','斗鱼']]).get(direct(s.ext)):null;
  if(platform)return new Promise(resolve=>{
   const aggregate=platform==='一直播';
   const child=spawn(client,['--probe-room',platform],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),aggregate?220000:120000);
   child.on('error',()=>resolve('直播间检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    const ok=aggregate?'原生一直播 · 虎牙、斗鱼、哔哩主窗口实播、翻页筛选和返回通过':'原生直播间 · 推荐、分类翻页、搜索和主窗口实播通过';
    resolve(code===0?ok:'直播间检查失败或超时，查看 check.log');
   });
  });
 }
 if(Number(s.type)===3&&['csp_UuSsGuard','csp_UuSs'].includes(s.api)&&!s.ext?.siteUrl&&!s.ext?.host)
  return '优汐 · 手动 HTTP 搜索，批测不访问。单独运行 --test 优汐 可验证检索、分享详情和返回';
 if(Number(s.type)===3&&s.key==='ZPan'&&['csp_S_zpsGuard','csp_S_zps'].includes(s.api)&&s.ext?.siteUrl==='http://107.173.211.148/'&&!s.ext.login&&!s.ext.searchApi){
  return new Promise(resolve=>{
   const child=spawn(client,['--probe-zpan-format'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),55000);
   child.on('error',()=>resolve('协议检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'手动 HTTP · 本地样例通过两种格式、分页和返回，批测不访问 ZPan，原站待验证':'ZPan 本地协议检查失败或超时，查看 check.log');
   });
  });
 }
 const kk=['csp_KkSs','csp_KkSsGuard'].includes(s.api)&&!s.ext?.siteUrl&&!s.ext?.host;
 if(kk||s.api==='csp_YpanSoGuard'||s.api==='csp_BpanSoGuard'||
    (s.api==='csp_S_zpsGuard'&&s.ext?.siteUrl==='https://so.252035.xyz/')){
  const key=kk?'KkSs':s.api==='csp_YpanSoGuard'?'YpanSo':s.api==='csp_BpanSoGuard'?'BpanSo':'JPan';
  return new Promise(resolve=>{
   const start=Date.now();
   const child=spawn(client,['--probe-pan',key],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),38000);
   child.on('error',()=>resolve('原生盘搜检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve('原生盘搜 · '+(code>=11&&code<=15?(kk?'多多影音镜像 · 仙逆检索和详情校验通过，含 ':'检索及链接校验通过，首页含 ')+(code-10)+' 类网盘':code===2?'无匹配分享':'请求失败或超时')+' · '+(Date.now()-start)+'ms');
   });
  });
 }
 if(s.api==='csp_PushGuard'){
  return new Promise(resolve=>{
   const child=spawn(client,['--probe-phone'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),18000);
   child.on('error',()=>resolve('原生接收器检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'原生手机推送 · 本机回环测试通过，未用实体手机验证':'本机推送测试失败');
   });
  });
 }
 if(s.api==='csp_SixVGuard'&&String(s.ext).replace(/\/$/,'')==='https://www.xb6v.com'){
  return new Promise(resolve=>{
   const child=spawn(client,['--probe-six'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),35000);
   child.on('error',()=>resolve('新6V 检查程序无法启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve('原生资源目录 · '+({0:'检索、详情及磁力格式验证通过',2:'检索未匹配',3:'详情无磁力链接',4:'请求超时'}[code]||'请求失败'));
   });
  });
 }
 const id=s.api.toLowerCase().replace(/^csp_/,'').replace(/guard$/,'').replace(/^s_zps$/,'szps');
 const group=Object.keys(groups).find(k=>groups[k].split(' ').includes(id));
 if(!group)return s.api.startsWith('csp_')?'无对应适配器，未联网':'外部脚本，未执行';
 const events=[group];
 let host;
 try{
  const ext=typeof s.ext==='string'?s.ext:JSON.stringify(s.ext||'');
  host=await open(id,ext);
  events.push('已初始化');
  if(!Number(s.searchable)){
   const j=await host.call('home',false);
   events.push('首页分类 '+(j.class?.length||0));
   if(id==='livegz'){
    events.push(await checkSports(host,j.class||[]));
    return events.join(' · ');
   }
   if(id==='doubao'){
    for(const tid of ['replay_football','replay_basketball']){
     const kind=tid==='replay_football'?'足球回放':'篮球回放';
     try{
      const page=await host.call('category',tid,1,false,{});
      if(!page.list?.length){events.push(kind+'无结果');continue;}
      const d=(await host.call('detail',String(page.list[0].vod_id))).list?.[0];
      if(!d?.vod_play_url){events.push(kind+'无线路');continue;}
      const ep=d.vod_play_url.split('$$$')[0].split('#')[0];
      const play=await host.call('play',d.vod_play_from.split('$$$')[0],ep.slice(ep.indexOf('$')+1),[]);
      await decode(play);events.push(kind+'原站实播通过');
     }catch(e){events.push(kind+' '+clean(e));}
    }
   }else if(j.class?.length){
    const cat=await host.call('category',String(j.class[0].type_id),1,false,{});
    events.push('首分类 '+(cat.list?.length||0)+' 条');
    if(cat.list?.length){
     const d=(await host.call('detail',String(cat.list[0].vod_id))).list?.[0];
     if(!d?.vod_play_url)events.push('无可播分集');
     else{
      const ep=d.vod_play_url.split('$$$')[0].split('#')[0];
      const p=await host.call('play',d.vod_play_from.split('$$$')[0],ep.slice(ep.indexOf('$')+1),[]);
      await decode(p);
      events.push(engine+' 视频通过');
     }
    }
   }
   if(id!=='doubao')return events.join(' · ');
  }

  if(Number(s.searchable))for(const word of ['仙逆','唐']){
   let phase='检索';
   try{
    const start=Date.now();
    const hits=(await host.call('search',word,false,1)).list||[];
    events.push(word+' '+hits.length+' 条 '+(Date.now()-start)+'ms');
    if(!hits.length)continue;
    phase='详情';
    const film=hits.find(h=>h.vod_name===word)||hits[0];
    const d=(await host.call('detail',String(film.vod_id))).list[0];
    if(group==='网盘或资源'){
     const count=(d.vod_play_url||'').split('$$$').flatMap(line=>line.split('#'))
      .filter(ep=>/^mmshare:\/\/https:\/\/pan\.(?:baidu\.com|quark\.cn)\/s\/[a-zA-Z0-9_-]+\/?(?:\?pwd=[a-zA-Z0-9]{4,8})?$/.test(ep.slice(ep.indexOf('$')+1))).length;
     events.push('首项可识别分享 '+count+' 条');
     break;
    }
    const flag=d.vod_play_from.split('$$$')[0];
    const ep=d.vod_play_url.split('$$$')[0].split('#')[0];
    if(!ep)throw Error();
    events.push('有分集');
    phase='解析';
    const p=await host.call('play',flag,ep.slice(ep.indexOf('$')+1),[]);
    phase=engine;
    await decode(p);
    events.push(engine+' 视频通过');
    break;
   }catch(e){events.push(phase+' '+clean(e));}
  }
 }catch(e){events.push(clean(e));}
 finally{host?.close();}
 if(id==='fy'&&s.key==='风云'&&s.ext?.name==='Fy'&&s.ext?.type==='video')
  events.push(await checkClient('多线片库','公开替代 · 豪华资源和虎牙资源','统一检索、同集预检和主窗口换源实播通过，未验证风云原站'));
 if(id==='seedhub'&&s.key==='seed'&&Number(s.searchable)){
  if(only.length)events.push(await checkClient('聚剧实测','聚剧公开网页','已显示匹配片目，未验证网盘文件',60000));
  events.push(await checkClient('聚剧浏览','聚剧公开频道','分类、翻页、检索与分享列表通过，未验证网盘文件'));
 }
 const official={
  appgz:['瓜子','--probe-guazi','gz360.tv'],
  jumitv:['剧迷','--probe-gimy','gimytw.cc'],
  jpys:['文采','--probe-wencai','追剧影视']
 }[id];
 if(official&&official[0]===s.key){
  const [name,flag,site]=official;
  events.push(await new Promise(resolve=>{
   const child=spawn(client,[flag],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),100000);
   child.on('error',()=>resolve(name+'官网测试未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'官网适配 · '+site+' 检索、分集及主窗口第 2 集实播通过':name+'官网测试未通过，查看 check.log');
   });
  }));
 }
 if(id==='doubao'&&s.key==='多多'&&!s.ext){
  events.push(await new Promise(resolve=>{
   const child=spawn(client,['--probe-replays'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),160000);
   child.on('error',()=>resolve('暴风替代回放测试未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'公开替代 · 暴风足球和篮球回放主窗口实播通过，不能证明多多原站可用':'暴风替代回放测试未通过，查看 check.log');
   });
  }));
 }
 if(id==='newcz'&&Number(s.searchable)){
  events.push(await new Promise(resolve=>{
   const child=spawn(client,['--probe-cz'],{windowsHide:true,stdio:'ignore'});
   const limit=setTimeout(()=>child.kill(),150000);
   child.on('error',()=>resolve('厂长片目检查未启动'));
   child.on('close',code=>{
    clearTimeout(limit);
    resolve(code===0?'原生片目检索及其他来源实播通过，未验证厂长原站播放':'原生片目检索或其他来源实播未通过');
   });
  }));
 }
 return events.join(' · ');
}
const rows=[];
let next=0;
async function run(){
 while(next<sites.length){
  const i=next++,s=sites[i],r=await probe(s);
  const name=String(s.key).replace(/[^\p{L}\p{N}_-]/gu,'');
  rows[i]='| '+name+' | '+r+' |';
  console.log(rows[i]);
 }
}
Promise.all(Array.from({length:4},run)).then(()=>{
 fs.writeFileSync(path.join(native,only.length?'plugin-selected.md':'plugin-report.md'),'# 饭太硬插件检查\n\n'+new Date().toLocaleString('zh-CN')+'，共 '+rows.length+' 项。片单通过统一搜索交给点播来源播放。检索只测第一页，点播抽取匹配项首线路首集，'+engine+' 无窗口短时视频解码。一直播抽查三个平台的推荐直播间。虎牙和斗鱼独立入口抽查搜索结果前 3 间，至少一间出画才算通过。吃瓜抽查足球、篮球开赛后 105 分钟内各前 5 场，逐条检查去重后的信号，出画即止，最多 20 条。文采、剧迷和瓜子另测官网《仙逆》第 2 集。多多原插件检查足球、篮球两类首项，暴风替代回放单列。听书验证跨组播放，其他直播抽查首分类首项，网盘检查检索和分享链接格式，不访问文件。未执行订阅脚本。初始化失败不代表源已下线。\n\n| 条目 | 检查结果 |\n| --- | --- |\n'+rows.join('\n')+'\n');
 process.exit(0);
});
