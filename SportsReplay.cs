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
 static readonly ReplaySport[] ReplaySports={
  new ReplaySport{Id=54,Key="football",Name="足球"},new ReplaySport{Id=55,Key="basketball",Name="篮球"},
  new ReplaySport{Id=56,Key="tennis",Name="网球"},new ReplaySport{Id=57,Key="snooker",Name="斯诺克"}
 };
 sealed class ReplaySport{public int Id;public string Key,Name;}
 bool CanSearchReplay{get{
  var current=sub??section;
  return current!=null&&Replay(current.Site)&&current.Site.PlaybackUrl==null&&parent==null;
 }}
 static string ReplayHint(Source src,int count){
  if(src.Site.PlaybackUrl!=null)return new Uri(src.Site.PlaybackUrl).Host+"   ·   单击播放，输入球队或赛事名筛选本页";
  if(count==0)return src.ReplayTerm==null?"此分类暂无回放":"此分类未找到匹配的回放，可切换运动项目或更换关键词";
  return "暴风回放   ·   输入队名、选手或赛事筛选本页，回车搜索本类全部回放";
 }
 void StartReplaySearch(Source sport,string term){
  if(!CanSearchReplay||sport.Site!=section.Site||String.IsNullOrWhiteSpace(term)||term.Length>100)return;
  sub=new Source{Site=sport.Site,Name=sport.Name,Category="catalogReplay",Section=sport.Section,Url=sport.Url,ReplayTerm=term};
  ShowList(1);
 }
 void ReplayButtons(StackPanel strip){
  var current=sub;
  foreach(var sport in sections.Where(x=>x.Site==current.Site)){
   var button=new Button{Content=sport.Section,Background=current.Url==sport.Url?selected:clear,FontSize=13};
   button.Click+=(s,e)=>{if(current==sub)StartReplaySearch(sport,current.ReplayTerm);};
   strip.Children.Add(button);
  }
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
  if(src.Site.PlaybackUrl!=null){
   string url=ReplayRequest(src,page);
   var root=new Uri(url).GetLeftPart(UriPartial.Authority)+"/";
   var bytes=await Get(url,desktop,stop,root);
   return ReplayItems(src,Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')),page);
  }
  var sport=ReplaySports.SingleOrDefault(x=>x.Key==src.Url);
  if(sport==null||page<1)throw new IOException("回放分类或页码错误");
  string category=sport.Id.ToString();
  string keyword=src.ReplayTerm==null?"":"&wd="+Uri.EscapeDataString(src.ReplayTerm);
  var doc=await Feed("gy","ac=detail&t="+category+"&pg="+page+keyword,stop);
  var items=Items(doc,"list").ToArray();
  var result=new List<Entry>();
  int last;Int32.TryParse(Read(doc,"pagecount"),out last);
  var seen=new HashSet<string>();
  int matched=0;
  foreach(var row in items){
   if(Read(row,"type_id")!=category)continue;
   var title=Read(row,"vod_name").Trim();if(title=="")continue;
   if(src.ReplayTerm!=null&&title.IndexOf(src.ReplayTerm,StringComparison.OrdinalIgnoreCase)<0)continue;
   matched++;
   var film=new Entry{Title=title,Site=src.Site};
   var parts=ParseEpisodes(film,row).Where(ep=>Hls(ep.PlayId)&&seen.Add(ep.PlayId)).ToArray();
   var date=Regex.Match(title,@"(?<y>20\d\d)(?<m>\d\d)(?<d>\d\d)$");
   var stamp=date.Success?date.Groups["y"].Value+"-"+date.Groups["m"].Value+"-"+date.Groups["d"].Value:Read(row,"vod_year");
   if(date.Success)title=title.Substring(0,date.Index).TrimEnd();
   if(!date.Success&&!Regex.IsMatch(stamp,@"^(19|20)\d\d$")){
    var updated=Regex.Match(Read(row,"vod_time"),@"^20\d\d-\d\d-\d\d");
    stamp=updated.Success?"更新于 "+updated.Value:"";
   }
   foreach(var ep in parts){
    var part=parts.Length>1?"   ·   "+ep.Title:"";
    result.Add(new Entry{Site=src.Site,Label=src.Section,Title=title,Detail=(stamp==""?"":stamp+"   ·   ")+"暴风回放"+part,
     LastPage=last,PlayId=ep.PlayId});
   }
  }
  if(matched>0&&result.Count==0)throw new IOException("当前页没有可播放的赛事回放");
  return result;
 }
 async Task CheckReplaySearch(){
  ChangeTab(true);
  nav.SelectedItem=nav.Items.Cast<Source>().Single(x=>Replay(x.Site)&&x.Site.PlaybackUrl==null);
  await WaitShelf();
  foreach(var test in new[]{new[]{"football","曼城"},new[]{"basketball","湖人"},new[]{"tennis","网球"},new[]{"snooker","斯诺克"}}){
   var sport=sections.Single(x=>x.Url==test[0]);
   SelectSection(sport);await WaitShelf();
   string term=test[1];query.Text=term;
   Find<Button>("search").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
   await WaitShelf();
   if(sub==null||sub.ReplayTerm!=term||list.Any(x=>x.Label!=sport.Section||!x.Title.Contains(term))||
      !Find<Button>("next").IsEnabled)throw new IOException("回放搜索或分页不匹配 "+term);
   var first=list.First().PlayId;TurnPage(1);await WaitShelf();
   if(list.Any(x=>!x.Title.Contains(term)||x.Detail.StartsWith("0   ·"))||list.First().PlayId==first||page!=2)throw new IOException("翻页丢失回放关键词");
   Log("PASS "+sport.Section+" "+term+" 跨页检索，第 2 页 "+list.Count+" 项");
   if(test[0]=="basketball"){
    Action<string> click=name=>Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b=>Equals(b.Content,name))
     .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
    click("足球回放");
    if(sub.Url!="football"||sub.ReplayTerm!=term||page!=1)throw new IOException("切换回放类别丢失关键词");
    click("篮球回放");await WaitShelf();
    if(sub.Url!="basketball"||sub.ReplayTerm!=term||list.Any(x=>x.Label!="篮球回放"||!x.Title.Contains(term)))
     throw new IOException("快速切换类别后出现过期结果");
    Log("PASS 回放检索切换项目保留关键词，快速返回篮球");
   }
   if(test[0]=="tennis"||test[0]=="snooker"){
    var pick=list.First();rows.SelectedItem=pick;
    await Task.Delay(220);Capture(w,"replay-"+test[0]+".png");
    await Watch(pick,true);
    if(page!=2||sub.ReplayTerm!=term||rows.SelectedItem!=pick)throw new IOException("回放搜索返回错误");
    Log("PASS "+sport.Section+" 主窗口实播 "+pick.Title);
   }
   Back();await WaitShelf();
   if(sub!=null||page!=1||section!=sport)throw new IOException("未恢复原回放分类");
  }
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
  if(sections.Count!=4||Providers("回放",true).Any(s=>Replay(s.Site))||!Find<Button>("search").IsEnabled)throw new IOException("赛事回放未隔离");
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
