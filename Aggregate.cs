using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 bool autoSwitch=true;
 Entry[] versions;
 static List<Entry> GroupFilms(List<Entry> all,string term){
  var grouped=new List<Entry>();
  foreach(var g in all.GroupBy(f=>f.BV!=null?"bv:"+f.BV:Canon(f.Title))){
   var rows=g.ToArray();
   if(rows.Length<2||g.Key==""||rows.Select(Origin).Distinct().Count()!=rows.Length||
      rows.Select(f=>f.Year).Where(y=>y!="").Distinct().Count()>1){
    grouped.AddRange(rows);continue;
   }
   var first=rows[0];
   grouped.Add(new Entry{Title=first.Title,FilmId=first.FilmId,LibPath=first.LibPath,Site=first.Site,
    Label=first.Label,Year=first.Year,Image=rows.Select(f=>f.Image).FirstOrDefault(pic=>pic!=null),
    Detail=rows.Length+" 个来源  ·  "+String.Join("、",rows.Select(Origin)),Versions=rows});
  }
  return grouped.OrderByDescending(f=>Canon(f.Title)==Canon(term)).ThenByDescending(f=>f.Versions!=null).ToList();
 }
 async void SelectVersion(Entry film){
  int v=version,id=++playing;
  status.Text="正在读取 "+Origin(film)+" 的分集…";
  try{
   var eps=await ReadFilm(film);
   if(v!=version||id!=playing)return;
   list=eps;line=null;query.Clear();Filter();
   status.Text=Origin(film)+"   ·   选择分集播放";
  }catch(Exception ex){if(v==version&&id==playing)status.Text=ex.Message;}
 }
 static string YearOf(string s){return Regex.Match(s??"", @"\b(?:19|20)\d{2}\b").Value;}
 static string Canon(string s){return Regex.Replace((s??"").Normalize().Trim(),@"\s+","").ToUpperInvariant();}
 static string Origin(Entry ep){return ep.Site!=null?ep.Site.Name:ep.LibPath!=null?"立播":ep.Label=="LIVE"?new Uri(ep.Url).Host:ep.BV!=null||ep.EP!=null?"B 站":ep.Label;}
 static bool SameYear(string a,string b){return String.IsNullOrEmpty(a)||String.IsNullOrEmpty(b)||a==b;}
 static string EpisodeKey(string name){
  string s=Canon(name);
  var m=Regex.Match(s,@"^(?:第|EP)?0*(\d+)(集|话|期)?$");
  if(!m.Success)return s;
  return (m.Groups[2].Value=="期"?"期":"集")+m.Groups[1].Value;
 }
 static bool MatchEpisode(Entry a,Entry b){
  if(Canon(a.Series)==""||Canon(a.Series)!=Canon(b.Series)||!SameYear(a.Year,b.Year))return false;
  var x=EpisodeKey(a.Title);var y=EpisodeKey(b.Title);
  if(x!=""&&x==y)return true;
  const string movie="^(正片|HD|HD中字|HD国语|HD高清|高清|全集|集1|1080P|蓝光)$";
  return a.Single&&b.Single&&(x==Canon(a.Series)||Regex.IsMatch(x,movie))&&(y==Canon(b.Series)||Regex.IsMatch(y,movie));
 }
 static bool IsLegacy(string key){return key=="瓜子"||key=="文采"||key=="厂长";}
 IEnumerable<Source> Providers(string term,bool bili){
  foreach(var s in sources.Where(x=>x.Site!=null&&(x.Site.Verified||bili&&IsLegacy(x.Site.Key))).OrderBy(x=>x.Site.Key=="热播"?0:1).ToArray())
   yield return new Source{Category="pluginSearch",Site=s.Site,Url=term,Name=s.Site.Name};
  if(sources.Any(x=>x.Category=="lib"))yield return new Source{Category="libquery",Name="立播",Url=term};
  if(bili)yield return new Source{Category="search",Name="B 站",Url=term};
 }
 async Task SearchAll(Source src,int p,int id){
  var all=new List<Entry>();var failed=new List<string>();
  var providers=Providers(src.Url,true).ToList();
  var seen=new HashSet<string>();int completed=0;
  Action<Source,List<Entry>> merge=(provider,data)=>{
   if(data==null){failed.Add(provider.Name);return;}
   foreach(var film in data){
    if(!seen.Add(provider.Name+"|"+(film.FilmId??film.LibPath??film.BV??film.Title)))continue;
    film.Detail=provider.Name+"  ·  "+film.Detail.Trim();all.Add(film);
   }
  };
  // Keep each batch small so that opening a result can preempt later batches.
  var plugins=providers.Where(x=>x.Site!=null).ToList();
  for(int i=0;i<plugins.Count;i+=5){
   if(id!=version||parent!=null)return;
   var batch=plugins.Skip(i).Take(5).ToList();
   status.Text="全源搜索  "+completed+" / "+providers.Count+"    "+String.Join("、",batch.Select(x=>x.Name));
   Dictionary<string,object> result=null;
   try{
    var jobs=batch.Select(x=>new{key=x.Site.Key,ext=x.Site.Ext,op="search",id=x.Url,page=p.ToString()}).ToArray();
    result=await HostRequest("全源搜索",new{op="searchBatch",jobs});
   }catch(Exception){}
   if(id!=version||parent!=null)return;
   foreach(var provider in batch){
    object obj=null;
    if(result!=null)result.TryGetValue(provider.Site.Key,out obj);
    var data=obj as Dictionary<string,object>;
    try{merge(provider,data==null?null:PluginFilms(provider.Site,data));}catch(Exception){failed.Add(provider.Name);}
    completed++;
   }
   list=GroupFilms(all,src.Url);Filter();
  }
  foreach(var provider in providers.Where(x=>x.Site==null)){
   if(id!=version||parent!=null)return;
   status.Text="全源搜索  "+completed+" / "+providers.Count+"    "+provider.Name;
   List<Entry> data=null;
   try{data=await Load(provider,p);}catch(Exception){}
   if(id!=version||parent!=null)return;
   merge(provider,data);completed++;list=GroupFilms(all,src.Url);Filter();
  }
  if(id!=version||parent!=null)return;
  loading=false;
  Find<Button>("next").IsEnabled=list.Count>0;
  status.Text=(list.Count==0?"未找到匹配的节目":"共 "+list.Count+" 条结果")+"    ·    已检索 "+completed+" 个来源"+(failed.Count>0?"    ·    暂不可用  "+String.Join("、",failed):"");
  Filter();
 }
 async Task<List<Entry>> ReadFilm(Entry film){
  var data=film.Site!=null?await PluginEpisodes(film):await LibPage(film.LibPath,film);
  if(data.Count==0)throw new Exception("没有可用分集");
  foreach(var g in data.GroupBy(e=>e.Label)){
   int n=g.Count();
   foreach(var e in g){e.Single=n==1;if(e.Series=="")e.Series=film.Title;}
  }
  return data;
 }
 async Task<List<Entry>> Equivalent(Source src,string title,string year,Func<bool> cancel){
  var results=await Load(src,1);
  var hits=results.Where(f=>Canon(f.Title)==Canon(title)&&SameYear(year,f.Year)).ToArray();
  if(hits.Length>3||hits.Length>1&&year=="")return null;
  var matches=new List<List<Entry>>();
  foreach(var f in hits.Take(3)){
   if(cancel())throw new OperationCanceledException();
   var a=await ReadFilm(f);
   if(Canon(a[0].Series)==Canon(title)&&SameYear(year,a[0].Year))matches.Add(a);
  }
  return matches.Count==1?matches[0]:null;
 }
 async Task<List<Entry>> OpenFilm(Entry film,Func<bool> cancel){
  try{return await ReadFilm(film);}
  catch(Exception){
   if(!autoSwitch||cancel())throw;
  }
  foreach(var s in Providers(film.Title,false).Where(x=>x.Name!=Origin(film)).ToArray()){
   if(cancel())throw new OperationCanceledException();
   status.Text="原来源暂无分集，正在查询 "+s.Name;
   try{var result=await Equivalent(s,film.Title,film.Year,cancel);if(result!=null)return result;}catch(Exception){}
  }
  throw new Exception("没有找到匹配的分集，请手动选择其他影片。");
 }
 async Task<Entry> TryRoutes(Entry first,Entry[] local,Func<Entry,Task> open,Func<bool> cancel,bool allow,Action<Entry[]> changeQueue){
  Exception last=null;
  var tried=new HashSet<string>();int count=0;
  Func<Entry,Task<bool>> attempt=async candidate=>{
   if(cancel())throw new OperationCanceledException();
   if(!tried.Add(Origin(candidate)+"|"+candidate.Label+"|"+(candidate.PlayId??candidate.LibPath??candidate.Url)))return false;
   count++;
   status.Text=(count==1?"正在打开 ":"播放失败，正在切换到 ")+Origin(candidate)+"   "+candidate.Title;
   try{await open(candidate);return true;}
   catch(OperationCanceledException){if(cancel())throw;last=new Exception("请求超时");}
   catch(Exception ex){last=ex;}
   return false;
  };
  if(await attempt(first))return first;
  if(cancel())throw new OperationCanceledException();
  if(!allow||first.Series==""&&first.Label!="LIVE")throw last;
  foreach(var alt in local.Where(e=>e!=first&&(first.Label=="LIVE"?e.Label=="LIVE"&&Canon(first.Title)==Canon(e.Title):MatchEpisode(first,e))).Take(4)){
   if(await attempt(alt)){changeQueue(local);return alt;}
  }
  if(first.Label!="LIVE")foreach(var s in Providers(first.Series,false).Where(x=>x.Name!=Origin(first)).ToArray()){
   if(cancel())throw new OperationCanceledException();
   status.Text="正在查找同名分集   ·   "+s.Name;
   List<Entry> data;
   try{data=await Equivalent(s,first.Series,first.Year,cancel);}catch(Exception){continue;}
   if(data==null)continue;
   foreach(var ep in data.Where(x=>MatchEpisode(first,x)).Take(3)){
    if(await attempt(ep)){changeQueue(data.ToArray());return ep;}
   }
  }
  throw new Exception("已尝试 "+count+" 条匹配线路。"+last.Message);
 }
 async Task CheckNewSources(){
  var original=sources;
  try{
   var search=Providers("新聊斋",true).Select(x=>x.Name).ToList();
   var fallback=Providers("新聊斋",false).Select(x=>x.Name).ToList();
   Log("统一搜索 "+String.Join("、",search));
   Log("自动换源 "+String.Join("、",fallback));
   foreach(var name in new[]{"奶酪","荐片","皮蛋","花生"})
    if(!search.Contains(name)||!fallback.Contains(name))throw new Exception("缺少来源 "+name);
   // Isolate the two providers so an existing alternative cannot mask a failed integration.
   sources=original.Where(x=>x.Site!=null&&(x.Site.Key=="瓜子"||x.Site.Key=="皮蛋")).ToList();
   var src=new Source{Category="all",Name="新聊斋",Url="新聊斋"};
   sub=src;loading=true;
   await SearchAll(src,1,++version);
   var results=list.SelectMany(x=>x.Versions??new[]{x}).ToList();
   if(!results.Any(e=>Origin(e)=="皮蛋"&&e.Title=="新聊斋"))throw new Exception("聚合搜索缺少皮蛋");
   list=await ReadFilm(results.First(e=>Origin(e)=="瓜子"&&e.Title=="新聊斋"));
   var deck=new Deck(this,list.First(),true);
   try{
    await deck.Start(true,true);
    if(deck.Actual!="皮蛋")throw new Exception("未切至皮蛋，当前来源 "+deck.Actual);
    Log("PASS 新聊斋 瓜子 -> 皮蛋");
   }finally{deck.Close();}
  }finally{sources=original;sub=null;}
 }
 async Task CheckRoutes(){
  if(EpisodeKey("01")!=EpisodeKey("第1集")||EpisodeKey("02")==EpisodeKey("1")||MatchEpisode(new Entry{Series="信号",Year="2016",Title="1"},new Entry{Series="信号",Year="2026",Title="1"}))throw new Exception("分集匹配错误");
  nav.ItemsSource=sources.Where(x=>x.Category!=null).ToList();
  Find<TextBlock>("info").Text="饭太硬    /    点播源   "+nav.Items.Count;
  Find<Button>("vod").Background=selected;
  var src=new Source{Category="all",Name="吞噬星空",Url="吞噬星空"};
  sub=src;loading=true;Find<TextBlock>("heading").Text=src.Name;
  Adjust();Find<TextBlock>("page").Text="第 1 页";
  await SearchAll(src,1,++version);await Task.Delay(1000);Capture(w,"search.png");
  var results =list.SelectMany(f=>f.Versions??new[]{f}).ToList();
  Log("聚合 "+results.Count+" -> "+list.Count+" "+String.Join("、",results.Select(Origin).Distinct()));
  var film=results.First(e=>Origin(e)=="瓜子"&&e.Title=="吞噬星空");
  list=await ReadFilm(film);
  var start=list.First();
  int calls=0;
  try{
   await TryRoutes(start,list.ToArray(),e=>{calls++;throw new Exception("forced");},()=>false,false,_=>{});
  }catch(Exception ex){if(ex.Message!="forced")throw;}
  if(calls!=1)throw new Exception("禁用换源无效");
  Log("PASS 已禁止错集、年份冲突和关闭自动换源时的重试");
  var deck=new Deck(this,start,true);
  try{await deck.Start(true,true);Log("实际来源 "+deck.Actual);if(deck.Actual=="瓜子")throw new Exception("原来源可用，未触发换源");Log("PASS 同名同集自动换源");}
  finally{deck.Close();}
 }
}
