using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 static void GroupFeedLines(Catalog[] endpoints,string name,HashSet<string> used){
  if(endpoints.Length<2)return;
  string label=name;
  if(!endpoints.Any(x=>x.Name==label))
   for(int i=2;!used.Add(label);i++)label=name+" ("+i+")";
  foreach(var site in endpoints)site.LineGroup=label;
 }
 // Some providers return posters only with ac=detail and categories only with ac=list.
 static Task<D> LineHome(Catalog site,string query,CancellationToken stop){
  return LineHome(token=>QueryFeed(site,query,token),token=>QueryFeed(site,"ac=list&pg=1",token),stop);
 }
 static async Task<D> OptionalLine(Func<CancellationToken,Task<D>> read,CancellationToken stop){
  try{return await read(stop);}catch(Exception){return null;}
 }
 static async Task<D> LineHome(Func<CancellationToken,Task<D>> readDetail,Func<CancellationToken,Task<D>> readList,CancellationToken stop){
  using(var detailStop=CancellationTokenSource.CreateLinkedTokenSource(stop))
  using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop)){
   var detail=OptionalLine(readDetail,detailStop.Token);
   timeout.CancelAfter(4000);
   var categories=OptionalLine(readList,timeout.Token);
   if(await Task.WhenAny(detail,categories)==detail){
    var full=await detail;
    if(full!=null&&Items(full,"class").Any()&&Items(full,"list").Any()){
     timeout.Cancel();stop.ThrowIfCancellationRequested();return full;
    }
   }
   var types=await categories;
   if(types!=null&&Items(types,"class").Any()&&Items(types,"list").Any()&&!detail.IsCompleted){
    // Some ac=list responses already include browsable titles. Don't wait 16s for posters.
    if(await Task.WhenAny(detail,Task.Delay(1000,stop))!=detail){
     detailStop.Cancel();stop.ThrowIfCancellationRequested();return types;
    }
   }
   var data=await detail;
   stop.ThrowIfCancellationRequested();
   if(data==null||!Items(data,"list").Any())return types??data??new D();
   if(!Items(data,"class").Any()&&types!=null&&types.ContainsKey("class"))data["class"]=types["class"];
   return data;
  }
 }
 double LineButtonWidth{get{
  var button=Find<Button>("feedLine");
  return button.Visibility==Visibility.Visible?button.MaxWidth+8:0;
 }}
 IEnumerable<Source> FeedLineSources(){
  if(section==null||section.Site==null||section.Site.LineGroup==null||sub!=null||parent!=null)return Enumerable.Empty<Source>();
  return sources.Where(s=>s.Site!=null&&s.Site.LineGroup==section.Site.LineGroup);
 }
 string FeedLineName(Source source){
  var site=source.Site;
  string prefix=site.LineGroup+" · ";
  if(site.Name.StartsWith(prefix,StringComparison.Ordinal))return site.Name.Substring(prefix.Length);
  return site.Name==site.LineGroup||site.Name.StartsWith(site.LineGroup+" (",StringComparison.Ordinal)?new Uri(site.Api).IdnHost:site.Name;
 }
 void RefreshLineButton(){
  var button=Find<Button>("feedLine");
  if(!FeedLineSources().Skip(1).Any()){button.Visibility=Visibility.Collapsed;return;}
  button.Visibility=Visibility.Visible;
  button.Content=FeedLineName(section)+"  ▾";
  button.ToolTip="选择片库线路   ·   "+new Uri(section.Site.Api).IdnHost;
 }
 ContextMenu FeedLineMenu(){
  var menu=new ContextMenu();
  var prior=section;
  foreach(var line in FeedLineSources()){
   var item=new MenuItem{Header=(menu.Items.Count+1)+"  "+FeedLineName(line),IsChecked=section.Site==line.Site,ToolTip=new Uri(line.Site.Api).IdnHost};
   item.Click+=(s,e)=>{
    if(section!=prior||sub!=null||parent!=null||!sources.Contains(line))return;
    SelectProvider(line);
   };
   menu.Items.Add(item);
  }
  return menu;
 }
 const string FyLabel="风云 · 替代";
 static bool FyPlaceholder(string address,D site){
  string api=Read(site,"api");
  var ext=Field(site,"ext");
  return ConfigName(address)=="饭太硬"&&Read(site,"type")=="3"&&Read(site,"key")=="风云"&&
   (api=="csp_FyGuard"||api=="csp_Fy")&&ext.Count==2&&Read(ext,"type")=="video"&&Read(ext,"name")=="Fy";
 }
 static void AddFyLines(ImportPlan plan,D site,HashSet<string> used,HashSet<string> urls){
  if(!used.Add(FyLabel))return;
  // Independent public catalogues. Do not forward headers or credentials from the plugin declaration.
  foreach(var pair in new[]{Tuple.Create("豪华资源","https://hhzyapi.com/api.php/provide/vod/"),
                            Tuple.Create("虎牙资源","https://huyazy.net/api.php/provide/vod/")}){
   if(!urls.Add(pair.Item2))continue;
   string label=pair.Item1;
   for(int n=2;!used.Add(label);n++)label=pair.Item1+" ("+n+")";
   plan.Resources.Add(new Catalog{Key=FileKey("1|"+pair.Item2),Name=label,Api=pair.Item2,Format="1",LineGroup=FyLabel,
    Searchable=AllowsSearch(site),Changeable=AllowsSwitch(site)});
  }
 }
 async Task CheckFyLines(){
  var metadata=Json("{'class':[{'type_id':'1','type_name':'电影'}],'list':[{'vod_id':'1','vod_name':'样例'}]}");
  var cancelled=new TaskCompletionSource<bool>();
  var fallback=await LineHome(async token=>{
   try{await Task.Delay(10000,token);}finally{cancelled.TrySetResult(token.IsCancellationRequested);}
   return new D();
  },token=>Task.FromResult(metadata),CancellationToken.None);
  if(fallback!=metadata||await Task.WhenAny(cancelled.Task,Task.Delay(1000))!=cancelled.Task||!await cancelled.Task)
   throw new IOException("完整列表未及时替代慢详情");
  Log("PASS 多线首页优先显示可用列表，取消超时详情");
  var demo=new D{{"key","风云"},{"api","csp_FyGuard"},{"type",3},{"ext",new D{{"type","video"},{"name","Fy"}}},{"searchable",0},{"changeable",0}};
  var sample=new List<D>{demo,demo};
  var group=Scan(DefaultAddress,sample).Resources;
  if(group.Count!=2||group.Any(x=>x.Searchable||x.Changeable)||Scan("https://example.org/",sample).Resources.Any())
   throw new IOException("多线映射隔离或权限异常");
  var rows=group.SelectMany(site=>new[]{"2023","2025",""}.Select(year=>new Entry{Site=site,Title="同名",Year=year})).ToList();
  var editions=GroupFilms(rows,"同名");
  if(editions.Count!=4||editions.Count(x=>x.Versions!=null&&x.Versions.Length==2&&x.Detail.StartsWith(x.Year)&&x.Versions.All(f=>f.Year==x.Year&&x.Year!=""))!=2)
   throw new IOException("同名不同年份或缺少年份时发生错误合并");
  Log("PASS 同名影片按年份合并，冲突时未知年份保持独立");
  var original=sources;var prior=list;var priorSub=sub;var priorParent=parent;var priorVersions=versions;
  try{
   ChangeTab(true);
   nav.SelectedItem=nav.Items.Cast<Source>().Single(x=>x.Name==FyLabel);await WaitShelf();
   var menu=FeedLineMenu();
   if(menu.Items.Count!=2||sections.Count<2||!Find<Button>("feedLine").IsVisible||
      this.rows.Items.Cast<Entry>().Any(x=>x.TypeId!=null)||list.Any(x=>x.Site!=section.Site))throw new IOException("多线入口异常");
   var first=section.Site;int count=sections.Count-1;
   var category=sections.First(x=>x.Url!=null&&x.Section.Contains("动作"));
   SelectSection(category);await WaitShelf();
   if(list.Any(x=>x.Site!=first)||!FeedQuery(category,1).Contains("&t="+category.Url))throw new IOException("多线分类请求错误");
   menu=FeedLineMenu();
   ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await WaitShelf();
   if(section.Site==first||sections.Count<2||sections.Any(x=>x.Site!=section.Site)||page!=1||list.Any(x=>x.Site!=section.Site))
    throw new IOException("多线切换异常");
   Log("PASS 风云两线分类 "+count+" / "+(sections.Count-1)+"，动作分类、切线及首页隔离");
   await Task.Delay(1000);Capture(w,"feed-lines.png");
   Log("PASS 风云替代双线单入口、切换、去重、配置隔离与开关");
   sources=original.Where(x=>x.Name==FyLabel).ToList();
   const string term="仙逆";
   sub=new Source{Category="all",Name=term,Url=term};parent=null;loading=true;page=1;
   await SearchAll(sub,1,++version);
   var film=list.SingleOrDefault(x=>x.Title==term&&x.Year=="2023"&&x.Versions!=null&&x.Versions.Length==2);
   if(film==null)throw new IOException("未同时取得两条 2023 年仙逆线路 "+status.Text);
   Log("多线检索 "+status.Text+" "+film.Detail);
   foreach(var choice in film.Versions){
    list=await ReadFilm(choice);
    var ep=list.First(x=>EpisodeKey(x.Title)==EpisodeKey("2"));
    Log(choice.Site.Name+" 分集 "+list.Count);
    versions=film.Versions;parent=new List<Entry>{film};
    if(choice==film.Versions[0]){
     var player=new Deck(this,ep,true);
     bool enabled=autoSwitch;
     try{
      autoSwitch=true;
      await player.Start(true);
      await player.VerifyWarmStall(film.Versions[1].Site.Name);
     }finally{player.Close();autoSwitch=enabled;}
    }
    else{
     var start=(await ReadFilm(film.Versions[0])).First(x=>EpisodeKey(x.Title)==EpisodeKey("2"));
     var listSize=list.Count;
     list=new List<Entry>{start};
     var standby=new WarmRoute();
     var timer=System.Diagnostics.Stopwatch.StartNew();
     Log("预检同集 "+ProbeHls(start)+" / "+ProbeHls(ep)+" 已匹配 "+KnownNativeFilm(choice)+" 可用并发 "+manifestSlots.CurrentCount);
     using(var deadline=new CancellationTokenSource(4000))
      await PrimeRoute(start,list.ToArray(),standby,deadline.Token,async (entry,token)=>{
       byte[] data;
       try{data=await standby.Probe(entry,token);}
       catch(Exception ex){Log("清单失败 "+entry.Site.Name+" "+ex.GetType().Name+" "+timer.ElapsedMilliseconds+"ms");throw;}
       Log("预检响应 "+entry.Site.Name+" "+data.Length+" 字节 "+HlsManifest(data));
       return data;
      });
     if(!ProbeHls(start)||standby.Selected==null||standby.Selected.Site!=ep.Site||
        standby.Selected.PlayId!=ep.PlayId||standby.Pool.Length!=listSize||!MatchEpisode(start,standby.Selected))
      throw new IOException("未取得标准片库同集备用清单 "+timer.ElapsedMilliseconds+"ms");
     Log("PASS 标准片库 "+start.Site.Name+" -> "+choice.Site.Name+" 同集预检 "+timer.ElapsedMilliseconds+"ms 完整队列 "+standby.Pool.Length);
     var deck=new Deck(this,start,true);
     try{
      await deck.Start(true,true,true,prepared:standby);
      if(deck.Actual!=choice.Site.Name)throw new IOException("没有切换到备用源");
      Log("PASS 模拟首线中断，"+film.Versions[0].Site.Name+" -> "+deck.Actual+" 第 2 集主窗口实播");
     }finally{deck.Close();}
    }
   }
  }finally{sources=original;list=prior;sub=priorSub;parent=priorParent;versions=priorVersions;recent.Clear();}
 }
}
