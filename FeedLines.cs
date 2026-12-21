using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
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
    Searchable=Read(site,"searchable","1")!="0",Changeable=Read(site,"changeable","1")=="1"});
  }
 }
 async Task CheckFyLines(){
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
   if(sections.Count!=2||list.Any(x=>x.Site!=section.Site))throw new IOException("多线入口异常");
   var first=section.Site;SelectSection(sections[1]);await WaitShelf();
   if(section.Site==first||list.Any(x=>x.Site!=section.Site))throw new IOException("多线切换异常");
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
    if(choice==film.Versions[0])await Watch(ep,true);
    else{
     var start=(await ReadFilm(film.Versions[0])).First(x=>EpisodeKey(x.Title)==EpisodeKey("2"));
     list=new List<Entry>{start};
     var deck=new Deck(this,start,true);
     try{
      await deck.Start(true,true,true);
      if(deck.Actual!=choice.Site.Name)throw new IOException("没有切换到备用源");
      Log("PASS 模拟首线中断，"+film.Versions[0].Site.Name+" -> "+deck.Actual+" 第 2 集主窗口实播");
     }finally{deck.Close();}
    }
   }
  }finally{sources=original;list=prior;sub=priorSub;parent=priorParent;versions=priorVersions;recent.Clear();}
 }
}
