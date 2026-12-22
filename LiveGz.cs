using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 static readonly string[] gzTabs={"足球","篮球","热门赛事"};
 static bool GzSite(D site){
  return Read(site,"type")=="3"&&Read(site,"key")=="吃瓜"&&Read(site,"api")=="csp_LiveGzGuard";
 }
 static async Task<D> GzRequest(string key,Func<bool> cancelled){
  if(!Regex.IsMatch(key,@"\A(?:1-hot|[12]-(?:0|[1-9]\d{5,11}))\z"))throw new IOException("吃瓜赛事编号无效");
  var folder=PluginPackage.Folder;
  var info=new ProcessStartInfo(Path.Combine(folder,"node.exe"),"LiveGz.cjs "+key){
   WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
   StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
  info.EnvironmentVariables.Remove("NODE_OPTIONS");
  info.EnvironmentVariables.Remove("NODE_PATH");
  await PluginPackage.Require();
  if(cancelled())throw new OperationCanceledException();
  return await RunGzWorker(info,cancelled);
 }
 static async Task<D> RunGzWorker(ProcessStartInfo info,Func<bool> cancelled){
  using(var worker=Process.Start(info)){
   try{
    worker.BeginErrorReadLine();
    var read=worker.StandardOutput.ReadToEndAsync();
    var timer=Stopwatch.StartNew();
    while(!worker.HasExited){
     if(cancelled())throw new OperationCanceledException();
     if(timer.ElapsedMilliseconds>18000)throw new IOException("吃瓜响应超时");
     await Task.Delay(80);
    }
    if(cancelled())throw new OperationCanceledException();
    var result=await read;
    if(worker.ExitCode!=0||result.Length>65536||result.Length==0)throw new IOException("吃瓜未返回有效数据");
    return Json(result);
   }finally{
    try{if(!worker.HasExited)worker.Kill();}catch(InvalidOperationException){}
   }
  }

 }
 async Task<List<Entry>> GzPage(int group){
  int request=version;
  var result=await GzRequest(new[]{"1-0","2-0","1-hot"}[group],()=>request!=version);
  var now=DateTime.UtcNow;
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(var item in Items(result,"list")){
   var id=Read(item,"id");
   long seconds;
   if(!Regex.IsMatch(id,@"\A[12]-[1-9]\d{5,11}\z")||!long.TryParse(Read(item,"time"),out seconds)||
      seconds<1||seconds>4102444800||!seen.Add(id))continue;
   var start=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(seconds);
   if(start<now.AddMinutes(-150)||start>now.AddHours(48))continue;
   var sport=id[0]=='1'?"足球":"篮球";
   var league=RoomText(Read(item,"league"));
   var title=sport+" · "+(league==""?"赛事":league);
   var number="场次 "+id.Substring(2);
   var time=start.AddHours(8).ToString("MM-dd HH:mm");
   rows.Add(new Entry{Room=LiveGzLabel,Id=id,Label="LIVE",MatchStart=start,Upcoming=start>now,Number=time,
    Title=title+"   "+number,HomeTeam=title,AwayTeam=number,ChannelGroup="吃瓜",Detail=time+"   "+title+"   "+number});
  }
  if(autoSwitch)foreach(var index in gzIndex)index.Decorate(rows);
  return rows.OrderBy(x=>x.Upcoming).ThenBy(x=>Math.Abs((x.MatchStart-now).TotalSeconds)).ToList();
 }
 sealed class GzLine {public string Url,UA,Name;}
 static List<GzLine> GzLines(D result,string id,string previous=null){
  var lines=new List<GzLine>();
  var paths=new HashSet<string>();
  if(previous!=null&&LiveGzId(previous)==id)paths.Add(new Uri(previous).AbsolutePath);
  foreach(var item in Items(result,"lines")){
   string url=Read(item,"url");
   if(String.IsNullOrEmpty(id)||url==null||url.Length>4096||LiveGzId(url)!=id)continue;
   string path=new Uri(url).AbsolutePath;
   if(!paths.Add(path))continue;
   var headers=new PlaybackHeaders();
   headers.Set("User-Agent",Read(item,"ua"));
   lines.Add(new GzLine{Url=url,UA=headers.Agent,Name=path.Contains("hd-zh-")?"中文解说":path.Contains("hd-en-")?"英文解说":"赛场原声"});
  }
  return lines;
 }
 async Task CheckGzSwitch(){
  ChangeTab(false);
  var src=sources.Single(x=>x.Room==LiveGzLabel);
  nav.SelectedItem=src;
  Find<System.Windows.Controls.StackPanel>("shortcuts").Children.OfType<System.Windows.Controls.Button>()
   .Single(x=>Equals(x.Content,gzTabs[1])).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
  await WaitShelf();
  var index=gzIndex[1];
  index.Until=DateTime.MinValue;
  var games=list.Where(e=>!e.Upcoming&&e.Detail.Contains("· NBA")).ToList();
  if(games.Count<2)throw new IOException("需要两场同期 NBA 赛事进行换场验证");
  var saved=autoSwitch;
  try{
   autoSwitch=true;
   await Watch(games[0],true);
   var next=games.Skip(1).First(e=>e.GzTeams&&index.Get(e.Id)!=null);
   var until=index.Until;
   query.Text=next.HomeTeam;
   Filter();
   if(!rows.Items.Contains(next)||!liveQueue.Contains(next)||activeDeck!=null)throw new IOException("按队名筛选失败");
   var timer=Stopwatch.StartNew();
   await Watch(next,true);
   if(index.Until!=until||activeDeck!=null||!rows.Items.Contains(next))throw new IOException("换场重查赛程或返回异常");
   Log("PASS 按队名筛选后换场主窗口实播、返回并复用赛程。含连续画面检查 "+timer.ElapsedMilliseconds+"ms");
  }finally{autoSwitch=saved;query.Clear();}
 }
 async Task CheckGzPage(bool playback=false){
  ChangeTab(false);
  nav.SelectedItem=sources.Single(x=>x.Room==LiveGzLabel);
  int count=0;
  for(int i=0;i<3;i++){
   if(i>0){section.RoomGroup=i;ShowList(1);}
   for(int j=0;j<210&&loading;j++)await Task.Delay(100);
   if(loading||list.Any(e=>e.Room!=LiveGzLabel||e.Url!=null)||rows.Items.Count!=list.Count||
      status.Text.StartsWith("列表加载失败"))throw new IOException("吃瓜列表加载异常 "+status.Text);
   count+=list.Count;
   Log("吃瓜 "+gzTabs[i]+" "+list.Count+" 场，其中已开赛 "+list.Count(e=>!e.Upcoming));
   if(liveQueue.Any(e=>e.Upcoming)||liveQueue.Count!=list.Count(e=>!e.Upcoming))throw new IOException("吃瓜播放队列不符");
   var future=list.FirstOrDefault(e=>e.MatchStart>DateTime.UtcNow.AddMinutes(1));
   if(future!=null){
    Play(future);
    if(activeDeck!=null||!status.Text.Contains("预计"))throw new IOException("待开赛误播放");
   }
   if(i==2)continue;
   if(playback){
    var live=list.Where(e=>!e.Upcoming).OrderByDescending(e=>e.Detail.Contains("· NBA")).ThenByDescending(e=>e.Detail.Contains("· NCAA")).FirstOrDefault();
    if(live==null)continue;
    try{
     var deck=new Deck(this,live,true);
     try{
      await deck.Start(true);
      Log("PASS 吃瓜赛事入口主窗口出画，实际来源 "+deck.Actual+"，已核对队名 "+list.Count(x=>x.GzTeams)+" 场");
     }finally{deck.Close();}
     return;
    }catch(Exception ex){
     Log(gzTabs[i]+" 实播未通过 "+ex.GetType().Name);
     if(activeDeck!=null)throw new IOException("播放失败未恢复列表");
    }
    continue;
   }
   foreach(var entry in list.Where(e=>!e.Upcoming).Take(3)){
    var lines=GzLines(await GzRequest(entry.Id,()=>false),entry.Id);
    if(lines.Count==0)continue;
    Log("PASS 吃瓜原插件返回同项目、同编号的直播地址 "+lines.Count+" 条");
    foreach(var line in lines){
     try{
      var manifest=await Get(line.Url,line.UA??desktop);
      if(HlsManifest(manifest)){await Watch(entry,true);break;}
      else Log("吃瓜原站未返回 HLS 清单");
     }catch(Exception ex){Log("吃瓜原站 "+line.Name+" 试播失败 "+ex.GetType().Name);}
    }
    break;
   }
  }
  if(playback)throw new IOException("未验证到可播的吃瓜赛事");
  if(count==0)throw new IOException("暂无可核对的吃瓜赛事");
  Log("PASS 吃瓜原插件赛程已加载到主窗口，信号结果单列");
 }
}
