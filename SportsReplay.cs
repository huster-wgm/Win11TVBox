using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string ReplayKey="sports-replay";
 static bool Replay(Catalog site){return site!=null&&site.Key==ReplayKey;}
 static string ReplayHint(Catalog site){
  return (site.PlaybackUrl==null?"暴风公开片库   ·   多多原站未提供回放接口":new Uri(site.PlaybackUrl).Host)+"   ·   单击播放，输入球队或赛事名筛选本页";
 }
 static string ReplayEndpoint(D site){
  var ext=Field(site,"ext");
  var url=Read(ext,"playbackUrl").Trim();
  if(Read(ext,"login")!=""||!Media(url))return null;
  var uri=new Uri(url);
  if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.Fragment!=""||uri.Query!=""||uri.HostNameType!=UriHostNameType.Dns||
    !uri.Host.Contains(".")||uri.Host.EndsWith(".local")||uri.AbsolutePath=="/")return null;
  return uri.AbsoluteUri;
 }
 static string ReplayRequest(Source src,int page){
  if(page<1||(src.Url!="football"&&src.Url!="basketball"))throw new IOException("赛事分类错误");
  return src.Site.PlaybackUrl+"?page="+page+"&pageSize=20&dataType="+src.Url;
 }
 static List<Entry> ReplayItems(Source src,D doc,int page){
  object value;
  if(!doc.TryGetValue("data",out value))value=doc;
  var data=value as D??new D{{"items",value}};
  if(!data.ContainsKey("items"))throw new IOException("未收到回放列表");
  var items=Items(data,"items").Take(60).ToList();
  var result=new List<Entry>();var seen=new HashSet<string>();
  string root=new Uri(src.Site.PlaybackUrl).GetLeftPart(UriPartial.Authority)+"/";
  foreach(var item in items){
   var match=Field(item,"schedule");if(match.Count==0)match=item;
   var pb=Field(item,"playback");if(pb.Count==0)pb=item;
   string home=Read(match,"teamAName",Read(match,"homeTeamName",Read(Field(match,"homeTeam"),"name")));
   string away=Read(match,"teamBName",Read(match,"awayTeamName",Read(Field(match,"awayTeam"),"name")));
   string title=home!=""&&away!=""?home+" VS "+away:Read(match,"title",Read(match,"name"));
   if(String.IsNullOrWhiteSpace(title))continue;
   string league=Read(match,"leagueName",Read(match,"competitionName"));
   foreach(var line in Items(pb,"lines").Take(30)){
    string path=Read(line,"proxyUrl").Trim();
    if(path=="")path=Read(line,"url").Trim();
    if(path.Contains("\\")||path.StartsWith("//"))continue;
    if(path.StartsWith("/")&&!path.StartsWith("//"))path=AbsoluteUrl(root,path);
    if(!path.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||!Media(path)||path.Contains("|")||!FeedMedia(path)||!seen.Add(path))continue;
    result.Add(new Entry{Site=src.Site,Label=src.Section,Title=title,Detail=league+"   ·   "+Read(line,"title","全场回放"),
     PlayId=path,UA=desktop,Referer=root,LastPage=items.Count>=20?page+1:page});
   }
  }
  if(items.Count>0&&result.Count==0)throw new IOException("当前页没有兼容的 HTTPS 回放直链");
  return result;
 }
 static async Task<List<Entry>> ReplayPage(Source src,int page,CancellationToken stop){
  string url=ReplayRequest(src,page);
  if(src.Site.PlaybackUrl!=null){
   var root=new Uri(url).GetLeftPart(UriPartial.Authority)+"/";
   var bytes=await Get(url,desktop,stop,root);
   return ReplayItems(src,Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')),page);
  }
  string category=src.Url=="football"?"54":"55";
  var doc=await Feed("gy","ac=detail&t="+category+"&pg="+page,stop);
  var items=Items(doc,"list").ToArray();
  var result=new List<Entry>();
  int last;Int32.TryParse(Read(doc,"pagecount"),out last);
  var seen=new HashSet<string>();
  foreach(var row in items){
   if(Read(row,"type_id")!=category)continue;
   var title=Read(row,"vod_name").Trim();if(title=="")continue;
   var film=new Entry{Title=title,Site=src.Site};
   var parts=ParseEpisodes(film,row).Where(ep=>Hls(ep.PlayId)&&seen.Add(ep.PlayId)).ToArray();
   var date=Regex.Match(title,@"(?<y>20\d\d)(?<m>\d\d)(?<d>\d\d)$");
   var stamp=date.Success?date.Groups["y"].Value+"-"+date.Groups["m"].Value+"-"+date.Groups["d"].Value:Read(row,"vod_year");
   if(date.Success)title=title.Substring(0,date.Index).TrimEnd();
   foreach(var ep in parts){
    var part=parts.Length>1?"   ·   "+ep.Title:"";
    result.Add(new Entry{Site=src.Site,Label=src.Section,Title=title,Detail=stamp+"   ·   暴风回放"+part,
     LastPage=last,PlayId=ep.PlayId});
   }
  }
  if(items.Length>0&&result.Count==0)throw new IOException("当前页没有可播放的赛事回放");
  return result;
 }
 async Task CheckReplays(){
  var declared=new D{{"type",3},{"key","回放测试"},{"api","csp_Doubao"},{"ext",new D{{"playbackUrl","https://sports.example.org/api/replay"}}}};
  var fixture=Scan("https://example.org/config",new List<D>{declared});
  var src=new Source{Site=fixture.Resources.Single(),Url="football",Section="足球回放"};
  if(fixture.Mapped!=1||!Replay(src.Site)||ReplayRequest(src,2)!="https://sports.example.org/api/replay?page=2&pageSize=20&dataType=football")
   throw new IOException("多多回放请求错误");
  var sample=Json(@"{""data"":{""items"":[{""schedule"":{""teamAName"":""甲"",""teamBName"":""乙""},
   ""playback"":{""lines"":[{""proxyUrl"":""/play/1.m3u8""},{""url"":""/play/1.m3u8""},{""url"":""file:///sample.mp4""},{""url"":""https://example.org/2.mp4""}]}}]}}");
  var parsed=ReplayItems(src,sample,2);
  if(parsed.Count!=2||parsed[0].Title!="甲 VS 乙"||DirectStream(parsed[0])!="https://sports.example.org/play/1.m3u8"||
    HasNextPage(parsed,2)||ReplayEndpoint(new D{{"ext",new D{{"playbackUrl","http://localhost/test"}}}})!=null)throw new IOException("多多回放格式错误");
  Log("PASS 多多公开回放接口声明、分段、去重、地址校验及末页（本地样例）");
  ChangeTab(true);
  var menu=nav.Items.Cast<Source>().Single(x=>Replay(x.Site)&&x.Site.PlaybackUrl==null);
  nav.SelectedItem=menu;await WaitShelf();
  if(sections.Count!=2||Providers("回放",true).Any(s=>Replay(s.Site))||Find<Button>("search").IsEnabled)throw new IOException("赛事回放未隔离");
  var first=list.First().PlayId;
  TurnPage(1);await WaitShelf();
  if(page!=2||list.First().PlayId==first)throw new IOException("足球回放翻页失败");
  var football=list.First();
  rows.SelectedItem=football;await Watch(football,true);
  if(page!=2||rows.SelectedItem!=football)throw new IOException("足球回放未保留第二页");
  Log("PASS 暴风足球回放第 2 页 "+list.Count+" 项，主窗口实播 "+football.Title);
  SelectSection(sections.Single(s=>s.Url=="basketball"));await WaitShelf();
  var before=list;var chosen=list.First();
  query.Text=chosen.Title.Split(':')[0];
  if(rows.Items.Count==0||!rows.Items.Contains(chosen)||page!=1)throw new IOException("回放筛选失败");
  rows.SelectedItem=chosen;await Task.Delay(200);Capture(w,"sports-replay.png");
  await Watch(chosen,true);
  if(before!=list||rows.SelectedItem!=chosen||section.Url!="basketball")throw new IOException("回放返回错误");
  Log("PASS 暴风篮球回放原窗实播、筛选队列和返回 "+chosen.Title+"，未验证多多原站");
  query.Clear();
 }
}
