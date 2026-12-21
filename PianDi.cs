using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class TV {
 const string PdRoot="https://dongpian17.com";
 const string PdKey="dongpian-web",PdLabel="片帝 · 推荐";
 static bool Pd(Catalog site){return site!=null&&site.Key==PdKey;}
 static async Task<string> PdScript(SiteParser parser,string code,CancellationToken stop){
  var read=parser.web.ExecuteScriptAsync(code);
  if(await Task.WhenAny(read,Task.Delay(9500,stop))!=read){
   stop.ThrowIfCancellationRequested();
   throw new IOException("片帝网页响应超时");
  }
  return await read;
 }
 static bool PdPath(string path){return Regex.IsMatch(path??"",@"\A/player/av_[a-zA-Z0-9_-]{12,256}\z");}
 // Use the visible "continue on this site" choice rather than following an assigned external domain.
 const string pdStay=@"const stay=[...document.querySelectorAll('button,a')].find(x=>x.innerText.trim().startsWith('继续访问当前网站'));
  if(stay){stay.click();return null;}";
 const string pdCards=@"(()=>{
  "+pdStay+@"
  const rows=[...document.querySelectorAll('a.home-feed-card-link')];
  if(!rows.length)return null;
  const films=rows.map(x=>({path:x.pathname,title:x.querySelector('h3')?.innerText.trim()||'',pic:x.querySelector('img')?.src||'',
   note:x.querySelector('.home-feed-card-status')?.innerText||'',meta:x.querySelector('.home-feed-card-meta')?.innerText||''}));
  const more=document.body.innerText.includes('点击加载更多');
  if(more)rows.at(-1).scrollIntoView();
  return {films,done:document.body.innerText.includes('已加载今日推荐')};
 })()";
 async Task<List<Entry>> PdLoad(Catalog site,CancellationToken stop){
  var parser=new SiteParser(this);
  try{
   await parser.Start(PdRoot);stop.ThrowIfCancellationRequested();
   parser.web.CoreWebView2.Navigate(PdRoot+"/");
   D data=null;int last=0,idle=0;
   for(int n=0;n<48;n++){
    await Task.Delay(210,stop);
    var json=await PdScript(parser,pdCards,stop);
    if(json=="null")continue;
    var current=Json(json);
    int count=Items(current,"films").Count();
    if(count>last){last=count;idle=0;data=current;}
    if(Read(current,"done")=="True"||++idle>9||count>300)break;
   }
   if(data==null)throw new IOException("片帝推荐暂无响应");
   var rows=new List<Entry>();var seen=new HashSet<string>();
   foreach(var row in Items(data,"films")){
    string path=Read(row,"path"),title=Read(row,"title"),meta=Read(row,"meta"),pic=Read(row,"pic");
    if(!PdPath(path)||!seen.Add(path)||title==""||title.Length>200)continue;
    rows.Add(new Entry{Title=title,Site=site,Label=site.Name,FilmId=path,Year=YearOf(meta),
     Image=Media(pic)&&pic.StartsWith("https://")&&pic.Length<2048?pic:null,Detail=(Read(row,"note")+"  "+meta).Trim()});
   }
   if(rows.Count==0)throw new IOException("片帝未返回有效推荐片目");
   return SaveWeb(site,"recommendations",rows);
  }finally{parser.Close();}
 }
 async Task<List<Entry>> PdPage(Source src,int page,CancellationToken stop){
  stop.ThrowIfCancellationRequested();
  var all=RecallWeb(src.Site,"recommendations")??await PdLoad(src.Site,stop);
  bool search=src.Category=="catalogSearch";
  if(search)all=all.Where(x=>Canon(x.Title).Contains(Canon(src.Url))).ToList();
  const int size=30;
  var rows=all.Skip((page-1)*size).Take(size).ToList();
  foreach(var item in rows)item.LastPage=(all.Count+size-1)/size;
  return rows;
 }
 const string pdNavigate=pdStay+@"
  if(location.pathname==='/'&&document.querySelector('a.home-feed-card-link')){
   if(!window.pdPending){window.pdPending=true;setTimeout(()=>location.assign(path),180);}
   return null;
  }";
 const string pdDirectory=@"path=>{
  "+pdNavigate+@"
  if(location.pathname!==path)return null;
  const eps=[...document.querySelectorAll('button[data-directory-episode]')];
  const tabs=[...document.querySelectorAll('button.movie-episode-range-tab')];
  const v=document.querySelector('.art-video-player video');
  if(!v&&!eps.length)return null;
  return {titles:eps.map(x=>x.title||x.innerText.trim()),ranges:tabs.map(x=>x.innerText.trim()),single:!eps.length&&v?.videoWidth>0};
 }";
 async Task<List<Entry>> PdEpisodes(Entry film,CancellationToken stop){
  if(!PdPath(film.FilmId))throw new IOException("片帝片目地址无效");
  var saved=RecallWeb(film.Site,film.FilmId);
  if(saved!=null)return saved;
  var p=new SiteParser(this);
  try{
   await p.Start(PdRoot);stop.ThrowIfCancellationRequested();
   p.web.CoreWebView2.Navigate(PdRoot+"/");
   var result=new List<Entry>();
   var serializer=new JavaScriptSerializer();
   string[] ranges=null;int group=0;string previousFirst=null;
   for(int i=0;i<90;i++){
    await Task.Delay(180,stop);
    string json=await PdScript(p,"("+pdDirectory+")("+serializer.Serialize(film.FilmId)+")",stop);
    if(json=="null")continue;
    var doc=Json(json);
    var titles=((System.Collections.IEnumerable)doc["titles"]).Cast<string>().ToArray();
    if(titles.Length==0){
     if(group!=0||Read(doc,"single")!="True"||i<30)continue;
     titles=new[]{"正片"};ranges=new string[0];
    }
    if(ranges==null)ranges=((System.Collections.IEnumerable)doc["ranges"]).Cast<string>().ToArray();
    if(ranges.Length>0){
     var match=Regex.Match(ranges[group],@"\A([0-9]{1,4})-([0-9]{1,4})\z");
     if(!match.Success||Int32.Parse(match.Groups[1].Value)!=result.Count+1)throw new IOException("片帝分集范围不连续");
     if(titles.Length!=Int32.Parse(match.Groups[2].Value)-result.Count||titles[0]==previousFirst)continue;
    }
    previousFirst=titles[0];
    foreach(var title in titles){
     if(title.Length<1||title.Length>96||result.Count>=3000)throw new IOException("片帝分集异常");
     result.Add(new Entry{Site=film.Site,Series=film.Title,Year=film.Year,Title=title,
      PlayId=film.FilmId+"#"+result.Count,Label="片帝官网",Detail=film.Title});
    }
    if(++group>=ranges.Length)return SaveWeb(film.Site,film.FilmId,result);
    string tab=serializer.Serialize(ranges[group]);
    await PdScript(p,@"[...document.querySelectorAll('button.movie-episode-range-tab')].find(x=>x.innerText.trim()==="+tab+")?.click()",stop);
   }
   throw new IOException("片帝未能加载完整选集");
  }finally{p.Close();}
 }
 static string PdSelect(Entry ep){
  return @"if(path.startsWith('/player/')){
   "+pdNavigate+@"
   if(location.pathname!==path)return {moved:true};
   const label="+new JavaScriptSerializer().Serialize(ep.Title)+@",n="+Int32.Parse(ep.PlayId.Split('#')[1])+@";
   const tabs=[...document.querySelectorAll('button.movie-episode-range-tab')];
   const eps=[...document.querySelectorAll('button[data-directory-episode]')];
   if(!eps.length){if(label!=='正片')return null;}
   else{
    const tab=tabs.find(x=>{const [a,b]=x.innerText.split('-').map(Number);return n+1>=a&&n+1<=b});
    const idx=tab?n+1-Number(tab.innerText.split('-')[0]):n;
    const target=eps[idx];
    if(!target||(target.title||target.innerText.trim())!==label){
     if(tab&&(!window.pdTabAt||Date.now()-window.pdTabAt>1100)){
      window.pdTabAt=Date.now();tab.click();
     }
     return null;
    }
    if(!target.classList.contains('movie-button-primary')){
     if(window.pdSelected)return {moved:true};
     if(!window.pdUntil||Date.now()-window.pdUntil>1200){
      window.pdUntil=Date.now()+900;target.click();
     }
     return null;
    }
    if(Date.now()<window.pdUntil)return null;
    const playing=document.querySelector('.art-video-player video');
    if(playing&&playing.videoWidth>0&&playing.currentTime>0&&!playing.paused)window.pdSelected=true;
   }
  }";
 }
 async Task CheckPdRoute(){
  var original=sources;var saved=list;var prior=sub;
  var oldParent=parent;var oldVersions=versions;
  try{
   var pd=sources.Single(x=>Pd(x.Site));
   ChangeTab(true);nav.SelectedItem=pd;await WaitShelf();
   if(list.Count==0||!HasNextPage(list,1))throw new IOException("片帝推荐未分页");
   var first=list.First().FilmId;
   await Task.Delay(2700);Capture(w,"piandi.png");
   TurnPage(1);await WaitShelf();
   if(page!=2||list.Count==0||list.First().FilmId==first)throw new IOException("片帝翻页异常");
   Log("PASS 片帝推荐翻页 "+list.Count+" 项");
   const string term="仙逆";
   sub=new Source{Category="all",Name=term,Url=term};parent=null;loading=true;page=1;
   await SearchAll(sub,1,++version);
   var hits=list.SelectMany(x=>x.Versions??new[]{x}).Where(x=>x.Title==term).ToList();
   Log("片帝换源检索 "+String.Join("、",hits.Select(x=>Origin(x)+x.Year))+" "+status.Text);
   var anime=hits.Single(x=>x.Site==pd.Site&&x.Year=="2023");
   var gy=hits.First(x=>Origin(x)=="光影"&&x.Year==anime.Year);
   var start=(await ReadFilm(gy)).First(x=>EpisodeKey(x.Title)==EpisodeKey("2"));
   list=new List<Entry>{start};sources=new List<Source>{pd};versions=null;
   var deck=new Deck(this,start,true);
   try{
    await deck.Start(true,true,true);
    if(deck.Actual!=PdLabel)throw new IOException("未切换到片帝");
    Log("PASS 光影中断 -> 片帝，仙逆 2023 第 2 集主窗口实播");
   }finally{deck.Close();}
  }finally{sources=original;list=saved;sub=prior;parent=oldParent;versions=oldVersions;}
 }
 async Task CheckPianDi(){
  var src=sources.Single(x=>Pd(x.Site));
  if(PdPath("/player/av_../../bad")||PdPath("/player/av_hello?url=elsewhere"))throw new IOException("片帝地址校验失败");
  var timer=Stopwatch.StartNew();
  var data=await NativePage(new Source{Category="catalogSearch",Site=src.Site,Url="仙逆"},1);
  Log("片帝公开推荐检索 "+timer.ElapsedMilliseconds+"ms "+data.Count+" 项");
  var film=data.Single(x=>x.Title=="仙逆"&&x.Year=="2023");
  timer.Restart();list=await ReadFilm(film);
  Log("片帝 "+film.Title+" "+list.Count+" 集 "+timer.ElapsedMilliseconds+"ms");
  if(list.Count<100||EpisodeKey(list[1].Title)!=EpisodeKey("2")||EpisodeKey(list[48].Title)!=EpisodeKey("49"))throw new IOException("片帝分集不完整");
  if(Environment.GetCommandLineArgs().Contains("片帝分组")){
   await Watch(list[48],true);
   Log("PASS 片帝跨组第 49 集原窗实播");
   return;
  }
  await Watch(list[1],true);
  Log("PASS 片帝公开片目、跨组选集、第 2 集原窗实播");
  if(Environment.GetCommandLineArgs().Contains("片帝跨组")){
   await Watch(list[48],true);
   Log("PASS 片帝跨组第 49 集原窗实播");
  }
 }
}
