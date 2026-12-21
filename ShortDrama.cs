using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string ShortLabel="短剧 · 360";
 static bool ShortDrama(Catalog site){return site!=null&&site.Key=="short-360";}
 static Catalog ShortSource(bool searchable){
  return new Catalog{Key="short-360",Name=ShortLabel,Api="https://360zy.com/api.php/provide/vod",
   Format="1",Searchable=searchable,Changeable=false};
 }
 static bool ShortRow(D row){
  return row!=null&&Read(row,"type_id")=="46"&&Read(row,"type_name").Contains("短剧")&&
   Regex.IsMatch(Read(row,"vod_id"),@"\A[0-9]{1,12}\z")&&!String.IsNullOrWhiteSpace(Read(row,"vod_name"));
 }
 static List<Entry> ShortCards(Catalog site,D data){
  var byId=Items(data,"list").Where(ShortRow).GroupBy(x=>Read(x,"vod_id")).ToDictionary(g=>g.Key,g=>g.First());
  var filtered=new D(data);
  filtered["list"]=byId.Values;
  var cards=CatalogFilms(site,filtered);
  foreach(var film in cards){
   film.NativeRow=byId[film.FilmId];
   film.Detail=(Read(film.NativeRow,"vod_remarks")+"  "+film.Year).Trim();
  }
  return cards;
 }
 async Task CheckShortDrama(){
  var src=sources.Single(x=>ShortDrama(x.Site));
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
