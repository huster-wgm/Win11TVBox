using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string ShortLabel="短剧 · 替代";
 static bool ShortDrama(Catalog site){return site!=null&&site.ShortType!=null;}
 static Catalog ShortSource(bool searchable){
  return new Catalog{Key="short-360",ShortType="46",Name="短剧 · 360",Api="https://360zy.com/api.php/provide/vod",
   Format="1",Searchable=searchable,Changeable=false};
 }
 static IEnumerable<Source> ShortSections(Catalog primary){
  yield return new Source{Name=ShortLabel,Section="360 合集",Category="catalog",Site=primary};
  foreach(var line in new[]{Tuple.Create("ff","非凡","api.ffzyapi.com","36"),Tuple.Create("nl","电影天堂","api.dyttcj.com","36"),Tuple.Create("gy","暴风","bfzyapi.com","58")}){
   // These endpoints already participate in global searches as 热播, 奶酪 and 光影.
   var site=new Catalog{Key="short-"+line.Item1,Name="短剧 · "+line.Item2,ShortType=line.Item4,
    Api="https://"+line.Item3+"/api.php/provide/vod/",Format="1",Searchable=false,Changeable=false};
   yield return new Source{Name=ShortLabel,Section=line.Item2,Category="catalogShort",Site=site};
  }
 }
 static bool ShortRow(D row,string type="46"){
  return row!=null&&Read(row,"type_id")==type&&Read(row,"type_name").Contains("短剧")&&
   Regex.IsMatch(Read(row,"vod_id"),@"\A[0-9]{1,12}\z")&&!String.IsNullOrWhiteSpace(Read(row,"vod_name"));
 }
 static List<Entry> ShortCards(Catalog site,D data){
  var byId=Items(data,"list").Where(x=>ShortRow(x,site.ShortType)).GroupBy(x=>Read(x,"vod_id")).ToDictionary(g=>g.Key,g=>g.First());
  var filtered=new D(data);
  filtered["list"]=byId.Values;
  var cards=CatalogFilms(site,filtered);
  foreach(var film in cards){
   film.NativeRow=byId[film.FilmId];
   var count=ParseEpisodes(film,film.NativeRow).Where(x=>FeedMedia(x.PlayId)).Select(x=>EpisodeKey(x.Title)).Distinct().Count();
   film.Detail=((count>1?count+" 集可选":Read(film.NativeRow,"vod_remarks"))+"  "+film.Year).Trim();
  }
  return cards;
 }
 async Task CheckShortSeries(){
  var sd=new Catalog{Key="片库A",Name="片库A"};
  var series=new Entry{ShortForm=true,Site=sd,Year="2026",Title="同名"};
  var movie=new Entry{Site=new Catalog{Key="片库B",Name="片库B"},Year="2026",Title="同名"};
  var other=new Entry{ShortForm=true,Site=movie.Site,Year="2026",Title="同名"};
  var cards=GroupFilms(new List<Entry>{series,movie,other},"同名");
  if(cards.Count!=2||!cards.Contains(movie)||cards.Single(x=>x.ShortForm).Versions.Length!=2)
   throw new IOException("短剧与电影未隔离");
  Log("PASS 同名同年短剧与电影独立分组");
  ChangeTab(true);
  nav.SelectedItem=sources.Single(x=>x.Site!=null&&x.Site.Key=="short-360");
  for(int n=0;loading&&n<190;n++)await Task.Delay(100);
  if(sections.Count!=4||sections.Skip(1).Any(x=>x.Site.Searchable||x.Site.Changeable))throw new IOException("短剧分类或权限异常");
  foreach(var choice in sections.Skip(1).ToArray()){
   SelectSection(choice);await WaitShelf();
   if(list.Any(x=>!ShortRow(x.NativeRow,choice.Site.ShortType)))throw new IOException("混入非短剧节目");
   var film=list.First(x=>x.Detail.Contains("集可选"));
   var eps=await ReadFilm(film);
   Log(choice.Section+" "+list.Count+" 项 "+film.Title+" "+eps.Count+" 集");
   if(eps.Count<2||eps.Any(x=>!x.ShortForm||x.Site!=choice.Site||!FeedMedia(x.PlayId)))throw new IOException("短剧集数或媒体地址异常");
   if(choice.Section=="非凡"){
    await Task.Delay(1200);Capture(w,"short-series.png");
    TurnPage(1);await WaitShelf();
    if(page!=2||list.Any(x=>x.FilmId==film.FilmId))throw new IOException("短剧翻页异常");
    TurnPage(-1);await WaitShelf();
    if(!list.Any(x=>x.FilmId==film.FilmId))throw new IOException("短剧返回第一页异常");
    film=list.First(x=>x.FilmId==film.FilmId);
   }
   Play(film);
   for(int n=0;n<100&&parent==null;n++)await Task.Delay(100);
   if(parent==null||list.Count!=eps.Count)throw new IOException("短剧选集异常");
   await Watch(list.First(x=>EpisodeKey(x.Title)=="集2"),true);
   Back();
   if(section!=choice||page!=1||parent!=null)throw new IOException("未回到短剧列表");
   Log("PASS "+choice.Section+" 短剧第 2 集实播与返回");
  }
 }
 async Task CheckShortDrama(){
  var src=sources.Single(x=>ShortDrama(x.Site)&&x.Site.Key=="short-360");
  var example=new D{{"vod_id",7},{"type_id",46},{"type_name","爽文短剧"},{"vod_name","样片"}};
  var invalid=new D(example);invalid["type_id"]=1;invalid["type_name"]="电影";invalid["vod_name"]="同编号电影";
  var mixed=new D{{"list",new[]{invalid,example,example}}};
  if(ShortCards(src.Site,mixed).Single().Title!="样片")throw new IOException("分类隔离和去重异常");
  var off=Scan("https://www.xn--sss604efuw.cc/tv",new List<D>{
   new D{{"key","AiDj"},{"api","csp_AiDj"},{"type",3},{"searchable",0},{"changeable",1}}});
  if(off.Mapped!=0||off.Unsupported!=1||off.Resources.Count!=1||off.Resources[0].Searchable||off.Resources[0].Changeable)
   throw new IOException("AI 剧替代标记或搜索开关异常");
  if(!Providers("测试",true).Any(x=>x.Site==src.Site)||Providers("测试",false).Any(x=>x.Site==src.Site))
   throw new IOException("短剧搜索、换源范围异常");
  ChangeTab(true);nav.SelectedItem=src;await WaitShelf();
  if(list.Count==0||!HasNextPage(list,1))throw new IOException("短剧首页异常");
  var first=list.First();
  TurnPage(1);await WaitShelf();
  if(page!=2||list.Count==0||list.First().FilmId==first.FilmId||list.Any(x=>!ShortRow(x.NativeRow)))throw new IOException("短剧分页或分类异常");
  await Task.Delay(6700);Capture(w,"short-drama.png");
  Log("PASS 360 短剧分类翻页，第二页 "+list.Count+" 项");
  var timer=Stopwatch.StartNew();
  var matches=await NativePage(new Source{Category="catalogSearch",Site=src.Site,Url=first.Title},1);
  var target=matches.First(x=>x.FilmId==first.FilmId&&x.Title==first.Title);
  Log("360 短剧搜索 "+timer.ElapsedMilliseconds+"ms "+target.Title);
  var other=new Entry{Title=target.Title,Year=target.Year,Site=new Catalog{Key="test",Name="同名电视剧"}};
  if(GroupFilms(new List<Entry>{target,other},target.Title).Count!=2)throw new IOException("同名短剧与影视错误合并");
  var prior=sub;
  try{
   sub=new Source{Category="all",Name=first.Title,Url=first.Title};loading=true;page=1;
   await SearchAll(sub,1,++version);
   if(!list.Any(x=>ShortDrama(x.Site)&&x.FilmId==target.FilmId&&x.Versions==null))throw new IOException("短剧未独立显示在统一搜索中");
   Log("PASS 短剧独立显示，"+status.Text);
  }finally{sub=prior;}
  var disk=target.CopyWebRow();disk.NativeRow=null;
  var fresh=await ReadFilm(disk);
  list=await ReadFilm(target);
  if(list.Count!=fresh.Count||list[0].Title!=fresh[0].Title)throw new IOException("短剧详情不一致");
  await Watch(list[0],true);
  Log("PASS 360 短剧搜索、同名隔离、缓存详情和主窗口实播 "+target.Title+" "+list[0].Title);
 }
}
