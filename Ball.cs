using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class TV {
 const string BallRoot="https://www.88kanqiu.one";
 const string BallLabel="88 看球";
 static readonly string[] ballTabs={"当前赛事","近一小时开赛"};
 static bool BallAlternative(D site){
  return Read(site,"type")=="3"&&Regex.IsMatch(Read(site,"api"),@"\Acsp_(LiveGz|K9580)(Guard)?\z");
 }
 static async Task<string> BallRead(string path,string referer=null){
  for(int attempt=0;;attempt++){
   using(var limit=new CancellationTokenSource(5500)){
    try{return Encoding.UTF8.GetString(await Get(BallRoot+path,desktop,limit.Token,referer));}
    catch(TaskCanceledException){if(attempt!=0)throw new IOException("88 看球响应超时，请稍后刷新");}
   }
  }
 }
 static async Task<List<Entry>> BallPage(int group){
  var html=await BallRead("/");
  var now=DateTime.UtcNow.AddHours(8);
  var rows=new List<Entry>();var seen=new HashSet<string>();
  string day="";
  foreach(Match li in Regex.Matches(html,@"(?s)<li class=""list-group-item (live-list-group-time|group-game-item)"">(.*?)</li>")){
   string item=li.Groups[2].Value;
   string line=RoomText(Regex.Replace(item,"<[^>]*>"," "));
   if(li.Groups[1].Value=="live-list-group-time"){day=line;continue;}
   var m=Regex.Match(line,@"^(\d\d:\d\d) (\S+) (.+?) VS (.+?) 直播中$");
   if(!m.Success)continue;
   DateTime start;
   if(!DateTime.TryParseExact(day+" "+m.Groups[1].Value,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out start))continue;
   var elapsed=(now-start).TotalMinutes;
   if(elapsed< -15||elapsed>(group==1?60:150))continue;
   string id=Regex.Match(item,@"/live/(\d{1,12})/play").Groups[1].Value;
   if(id==""||!seen.Add(id))continue;
   string league=m.Groups[2].Value,title=m.Groups[3].Value+" VS "+m.Groups[4].Value;
   rows.Add(new Entry{Room=BallLabel,Number=m.Groups[1].Value,ChannelGroup=league,Title=title,HomeTeam=m.Groups[3].Value,AwayTeam=m.Groups[4].Value,Detail=league+"   "+m.Groups[1].Value,
    Id=id,Label="LIVE",Url=BallRoot+"/live/"+id+"/play",UA=desktop});
  }
  return rows.AsEnumerable().Reverse().ToList();
 }
 static readonly string[] ballHosts={"sphscdnct.inter.71edge.com","pullal-ibo.njyg56.com","rrty-sound.hunbiad.cn","hello.ooo0ooo.top","www.rtmpcdn.com"};
 static List<string> BallLinks(D data){
  var links=new List<string>();
  if(Read(data,"shareStatus")!="0")return links;
  foreach(var item in Items(data,"links")){
   if(Read(item,"shareLock")!="0")continue;
   const string prefix="https://play.88player.top/m3u8.html?url=";
   string url=Read(item,"url");
   if(!url.StartsWith(prefix,StringComparison.Ordinal))continue;
   string target=url.Substring(prefix.Length);
   if(!target.StartsWith("https://",StringComparison.Ordinal))target=Uri.UnescapeDataString(target);
   Uri u;
   if(!Uri.TryCreate(target,UriKind.Absolute,out u)||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo!=""||!u.AbsolutePath.EndsWith(".m3u8")||!Media(target))continue;
   if(ballHosts.Contains(u.Host)&&u.Fragment=="")links.Add(target);
  }
  return links.Distinct().OrderBy(x=>Array.IndexOf(ballHosts,new Uri(x).Host)).ToList();
 }
 static List<string> BallOrder(List<string> links,string previous){
  // A refreshed query can still point to the same failing feed. Prefer another host and path.
  var last=previous==null?null:new Uri(previous);
  var seen=new HashSet<string>();
  var ranked=new List<Tuple<int,string>>();
  foreach(var url in links){
   var u=new Uri(url);
   bool same=last!=null&&u.Host==last.Host;
   int rank=same&&u.AbsolutePath==last.AbsolutePath?5:
    u.Host=="hello.ooo0ooo.top"||u.Host=="www.rtmpcdn.com"?4:
    same?2:seen.Add(u.Host)?0:1;
   ranked.Add(Tuple.Create(rank,url));
  }
  return ranked.OrderBy(x=>x.Item1).Select(x=>x.Item2).ToList();
 }
 static async Task<List<string>> BallStreams(Entry room){
  if(!Regex.IsMatch(room.Id,@"\A\d{1,12}\z"))throw new IOException("赛事编号无效");
  string payload=Read(Json(await BallRead("/live/"+room.Id+"/source",room.Url)),"data");
  if(payload.Length<=8||payload.Length>500000)throw new IOException("暂无赛事信号");
  // The public feed wraps its base64 JSON in a six-character prefix and a two-character suffix.
  return BallLinks(Json(Encoding.UTF8.GetString(Convert.FromBase64String(payload.Substring(6,payload.Length-8)))));
 }
 async Task CheckBall(bool testSwitch){
  var open=new D{{"url","https://play.88player.top/m3u8.html?url=https://www.rtmpcdn.com/live.m3u8"},{"shareLock",0}};
  var sample=new D{{"shareStatus",0},{"links",new[]{open}}};
  if(BallLinks(sample).Count!=1)throw new Exception("公开线路未识别");
  sample["shareStatus"]=1;
  if(BallLinks(sample).Any())throw new Exception("非公开场次未排除");
  sample["shareStatus"]=0;open["shareLock"]=1;
  if(BallLinks(sample).Any())throw new Exception("非公开线路未排除");
  open["shareLock"]=0;open["url"]="https://play.88player.top/m3u8.html?url=https://www.rtmpcdn.com.invalid/test.m3u8";
  if(BallLinks(sample).Any())throw new Exception("意外域名未排除");
  var first="https://rrty-sound.hunbiad.cn/a.m3u8";
  var backup="https://pullal-ibo.njyg56.com/b.m3u8";
  var other="https://rrty-sound.hunbiad.cn/second.m3u8";
  var sampleLinks=new List<string>{first+"?refresh=1",other,backup};
  if(!BallOrder(sampleLinks,first).SequenceEqual(new[]{backup,other,sampleLinks[0]})||
     !BallOrder(sampleLinks,null).SequenceEqual(new[]{sampleLinks[0],backup,other}))
   throw new Exception("相同路径刷新参数或同站备线排序异常");
  Log("PASS 赛事公开线路、域名限制与跨站优先顺序");
  ChangeTab(false);
  nav.SelectedItem=sources.Single(x=>x.Room==BallLabel);
  await WaitRoomList();
  Log("赛事 "+list.Count+" "+String.Join(",",list.Take(6).Select(x=>x.Title)));
  query.Text=list[0].HomeTeam;
  Filter();
  if(rows.Items.Count<1||rows.Items.Cast<Entry>().Any(x=>!x.Title.Contains(query.Text)))throw new Exception("球队筛选错误");
  query.Clear();Filter();
  await Task.Delay(400);
  Capture(w,"ball.png");
  if(testSwitch){
   var selected=list.FirstOrDefault(x=>x.ChannelGroup=="英超")??list.First();
   var deck=new Deck(this,selected,true);
   try{await deck.Start(true);await deck.CheckMatchSwitch(selected);}
   finally{deck.Close();}
   return;
  }
  await WatchRooms(BallLabel,list.OrderByDescending(e=>e.ChannelGroup=="西甲").ToList());
 }
}
