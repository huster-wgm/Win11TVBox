using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Streaming.Adaptive;
using Windows.Web.Http.Filters;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Foundation;
using NativePlayer=Windows.Media.Playback.MediaPlayer;

partial class TV {
 sealed class StationSample:System.Net.Http.HttpMessageHandler {
  public int Calls;
  protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken stop){
   if(request.RequestUri.AbsoluteUri!="https://stream.example.org/live/news?quality=hd"||
      request.Headers.UserAgent.ToString()!="WinTVBox/1.0"||request.Headers.Referrer==null||
      request.Headers.Referrer.AbsoluteUri!="https://example.org/")throw new IOException("直播入口请求头错误");
   var response=new System.Net.Http.HttpResponseMessage();
   if(++Calls==1)response.Content=new System.Net.Http.StringContent("",System.Text.Encoding.UTF8,"application/vnd.apple.mpegurl");
   else{
    response.StatusCode=System.Net.HttpStatusCode.Found;
    response.Headers.Location=new Uri("https://cdn.example.org/live.m3u8");
   }
   return Task.FromResult(response);
  }
 }
 async Task CheckStationGateway(){
  var sample=Playlist("频道,https://stream.example.org/live/news?quality=hd",new Source()).Single();
  if(!TryFrames(sample,sample.Url,null,null)||TryFrames(sample,sample.Url,desktop,null)||
     TryFrames(sample,sample.Url,"","https://example.org/")||TryFrames(sample,sample.Url+"2",null,null)||
     TryFrames(AddressEntry(sample.Url,true),sample.Url,null,null))throw new IOException("直播入口适用范围错误");
  foreach(var path in new[]{"index.html","demo.flv","app.js","show.mp4","channel#part",""}){
   var copy=sample.CopyWebRow();copy.Url="https://stream.example.org/"+path;
   if(TryFrames(copy,copy.Url,null,null))throw new IOException("错误识别直播地址 "+path);
  }
  var root=new Uri(sample.Url);
  foreach(var rejected in new[]{"http://example.org/v.m3u8","https://localhost/v.m3u8","https://127.0.0.1/v.m3u8",
    "https://user@cdn.example.org/v.m3u8","https://cdn.example.org:8080/v.m3u8","/page.html","/live.m3u8#fragment"})
   if(GatewayLocation(root,302,new Uri(rejected,UriKind.RelativeOrAbsolute))!=null)throw new IOException("直播跳转范围错误");
  var relative=new Uri("next.m3u8?a=b",UriKind.Relative);
  if(GatewayLocation(root,307,relative)!="https://stream.example.org/live/next.m3u8?a=b"||
     GatewayLocation(root,403,relative)!=null||FrameRetryKey(sample.Url)==FrameRetryKey(sample.Url+"2"))
   throw new IOException("直播相对路径或失败隔离错误");
  Log("PASS 直播入口限制协议、地址、请求头及独立冷却");
  var custom=sample.CopyWebRow();
  custom.UA="WinTVBox/1.0";custom.Referer="https://example.org/";
  if(!HeaderStation(custom,custom.Url,custom.UA,custom.Referer)||HeaderStation(custom,custom.Url,"other",custom.Referer)||
     HeaderStation(custom,custom.Url,null,null))throw new IOException("直播入口未匹配频道请求头");
  var handler=new StationSample();
  using(var client=new System.Net.Http.HttpClient(handler)){
   var direct=await GatewayTarget(custom,client);
   var redirect=await GatewayTarget(custom,client);
   if(handler.Calls!=2||direct!=custom.Url||!StationAdaptive(custom,direct)||redirect!="https://cdn.example.org/live.m3u8"||
      StationAdaptive(custom,redirect))throw new IOException("直播入口跳转请求头未隔离");
   Log("PASS 模拟直播入口 UA 和来源页、直出清单及跨站跳转隔离");
  }
  custom.Referer+="watch?id=7";
  if(HeaderStation(custom,custom.Url,custom.UA,custom.Referer))throw new IOException("直播入口不应共享带参数的来源页");
  var saved=list;var queue=liveQueue;bool enabled=autoSwitch;
  try{
   var src=sources.Single(x=>x.Name=="直播   Supprise");
   var channels=await Load(src,1);
   var items=channels.Where(x=>StationGateway(x,x.Url)).ToList();
   Log("可尝试原生解码的无后缀和 PHP 直播入口 "+items.Count);
   foreach(var name in new[]{"CCTV9","浙江卫视4K"}){
    var item=items.First(x=>x.Title==name);
    list=liveQueue=new List<Entry>{item};autoSwitch=false;
    var original=item.Url;
    var deck=new Deck(this,item,true);
    try{await deck.Start(true);deck.AssertFrames();}
    finally{deck.Close();}
    if(item.Url!=original||item.PlaylistSource!=src||activeDeck!=null)throw new IOException("直播入口丢失");
    Log("PASS "+name+" 无后缀直播入口 Windows 原生出画，保留原频道地址");
   }
   var channel=items.First(x=>x.Title=="CCTV9").CopyWebRow();
   channel.UA=desktop;
   list=liveQueue=new List<Entry>{channel};
   var tagged=new Deck(this,channel,true);
   try{await tagged.Start(true);tagged.AssertFrames();}finally{tagged.Close();}
   Log("PASS 自定义 UA 无后缀直播入口主窗口原生实播");
   var other=channels.First(x=>SameStation(channel,x)&&Hls(x.Url)&&new Uri(x.Url).Host=="play.kankanlive.com");
   list=liveQueue=new List<Entry>{channel,other};
   var race=new Deck(this,channel,true);
   try{await race.CheckGatewayRace(channel,other);}finally{race.Close();}
  }finally{list=saved;liveQueue=queue;autoSwitch=enabled;}
 }
 async Task CheckHeaderStation(){
  await CheckManifestHeaders();
  var src=sources.Single(s=>s.Name=="直播   Supprise");
  var channels=await Load(src,1);
  var stream=channels.First(x=>Hls(x.Url)&&new Uri(x.Url).Host=="tvcdn.stream3.hndt.com");
  string address=stream.Url;
  var feed=new Source{Name="原生请求头",UA=desktop};
  var item=Playlist(stream.Title+","+address,feed).Single();
  if(!HeaderStation(item,item.Url,desktop,null)||HeaderStation(item,item.Url,"other",null)||
     HeaderStation(item,item.Url+"?extra",desktop,null))throw new Exception("频道请求头匹配错误");
  var saved=list;var previous=liveQueue;var swap=autoSwitch;
  try{
   list=new List<Entry>{item};liveQueue=null;autoSwitch=false;
   var deck=new Deck(this,item,true);
   try{
    await deck.Start(true);
    deck.AssertFrames();
    Log("PASS 直播列表自定义 UA Windows 原生实播");
    await deck.CheckHeaderRace(item);
   }finally{deck.Close();}
  }finally{list=saved;liveQueue=previous;autoSwitch=swap;}
 }
 async Task CheckNativeFrames(bool clickOnly=false,bool burst=false){
  var original=list;
  if(BiliCdn("https://a.bilivideo.com.example.org/v.mp4")||BiliCdn("http://a.bilivideo.com/v.mp4")||
     BiliCdn("https://a.bilivideo.com:4483/v.mp4")||!BiliCdn("https://a.edge.mountaintoys.cn:4483/v.mp4")||
     BiliCdn("https://127.0.0.1/v.mp4")||!BiliCdn("https://zz12.yirujs.com/v.mp4"))throw new Exception("媒体地址范围错误");
  try{
   var site=sources.First(s=>s.Site!=null&&s.Site.Key=="光影").Site;
   var films=await NativePage(new Source{Site=site,Category="catalogSearch",Url="心诉"},1);
   list=await ReadFilm(films.First(f=>f.Title=="心诉"));
   var ep=list.First(x=>NativeHls(x));
   if(TryFrames(ep,ep.PlayId,"custom",null)||TryFrames(ep,ep.PlayId,null,"https://example.org/")||
      TryFrames(ep,"http://127.0.0.1/video.m3u8",null,null))throw new Exception("原生媒体请求范围错误");
   var deck=new Deck(this,ep,true);
   try{
    await deck.Start(true);
    deck.AssertFrames();
    if(burst){await deck.VerifySeekBurst();return;}
    if(clickOnly){await deck.VerifyPlayingSeek();return;}
    await deck.VerifyResumeGuard();
    await deck.VerifyLocalOverlay();
   }finally{deck.Close();}
   DelayFrames(ep.PlayId);
   if(TryFrames(ep,ep.PlayId,null,null))throw new Exception("原生失败冷却未生效");
   frameRetry.Remove(new Uri(ep.PlayId).IdnHost);
   Log("PASS Windows 原生 HLS、弹幕与失败冷却");
  }finally{list=original;}
 }
 partial class Deck {
  public async Task VerifySeekBurst(){
   var native=engine as FramePlayer;
   if(!testingDeck||native==null||live)throw new InvalidOperationException();
   await Task.Delay(250);
   int sent=native.SeekRequests;
   SeekTo(32);SeekTo(120);SeekTo(70);
   Send("seek",10,"relative");Send("seek",10,"relative");
   Send("set","pause",true);
   if(native.SeekRequests!=sent+1)throw new IOException("连续定位提交了中间请求");
   await WaitFor(()=>paused&&Math.Abs(pos-90)<2,15000,"burst paused target");
   await Task.Delay(2300);
   if(native.SeekRequests!=sent+2||!paused||Math.Abs(pos-90)>2)throw new IOException("连续跳转未保留最后位置或暂停状态");
   int frames=native.Frames;
   Send("set","pause",false);
   await WaitFor(()=>!paused&&pos>91&&pos<100&&native.Frames>frames+2,22000,"resume after burst");
   Log("PASS 连续三次定位和两次快进只提交首尾两次请求，保留暂停并从 90 秒恢复出画");
  }
  public async Task VerifyPlayingSeek(){
   var native=engine as FramePlayer;
   if(!testingDeck||native==null||live)throw new InvalidOperationException();
   Send("set","pause",false);
   await WaitFor(()=>!paused&&length>0,8000,"resume for click seek");
   seek.UpdateLayout();
   var track=(System.Windows.Controls.Primitives.Track)seek.Template.FindName("PART_Track",seek);
   double thumb=track.Thumb.ActualWidth;
   var point=new System.Windows.Point(thumb/2+(track.ActualWidth-thumb)*.25,track.ActualHeight/2);
   double target=length*.25;
   int frames=native.Frames;
   TestTimelineClick(seek,track,point);
   await WaitFor(()=>!paused&&pos>target+.5&&pos<target+10&&native.Frames>frames+2,22000,"playing click seek");
   Log("PASS 播放中单击进度条 25% 后继续出画 "+pos+" 秒");
   Send("set","pause",true);
   await WaitFor(()=>paused,4000,"pause for edge clicks");
   foreach(var fraction in new[]{.65,.15}){
    seek.UpdateLayout();
    double x=thumb/2+(track.ActualWidth-thumb)*fraction;
    double y=fraction>.5?1:seek.ActualHeight-1;
    var edge=seek.TranslatePoint(new System.Windows.Point(seek.ActualWidth/2,y),track);
    frames=native.Frames;
    TestTimelineClick(seek,track,new System.Windows.Point(x,edge.Y));
    await WaitFor(()=>paused&&!drag&&Math.Abs(pos-length*fraction)<3&&native.Frames>frames,22000,"paused edge click");
    Log("PASS 暂停时单击进度条边缘 "+fraction*100+"% 后保持暂停 "+pos+" 秒");
   }
  }
  public async Task VerifyResumeGuard(){
   var native=engine as FramePlayer;
   if(!testingDeck||native==null||live)throw new InvalidOperationException();
   int retries=native.ResumeRetries;
   Send("set","pause",true);
   await WaitFor(()=>paused,3000,"pause for seek");
   Send("seek",20,"absolute");
   await WaitFor(()=>Math.Abs(pos-20)<2,10000,"seek for resume guard");
   native.SimulateMissedSeek();
   await WaitFor(()=>Math.Abs(pos-20)>5,4000,"simulate missed seek");
   await WaitFor(()=>Math.Abs(pos-20)<2&&native.SeekRetries==1,15000,"correct paused seek");
   if(!paused)throw new IOException("校正进度时意外恢复播放");
   Log("PASS 暂停定位偏离，单次校正后保持暂停");
   Send("set","pause",false);
   Send("set","pause",true);
   await Task.Delay(900);
   if(!paused||native.ResumeRetries!=retries)throw new IOException("手动暂停触发了恢复");
   int prior=native.Frames;
   Send("seek",24,"absolute");
   // Position can jump before the paused frame is decoded. Inject the delayed
   // pause only once the seek is complete, or the pending seek can undo it.
   await WaitFor(()=>Math.Abs(pos-24)<2&&native.Frames>prior&&native.SessionPaused,15000,"seek for delayed pause");
   Send("set","pause",false);
   native.SimulateDelayedPause();
   int before=native.Frames;
   await WaitFor(()=>pos>25&&native.Frames>before+2,15000,"delayed pause recovery");
   if(native.ResumeRetries!=retries+1)throw new IOException("未执行单次恢复，实际 "+(native.ResumeRetries)+" 次");
   Log("PASS 暂停跳转后模拟内核仍暂停，单次恢复出画，手动再次暂停不触发");
  }
  public async Task CheckHeaderRace(Entry item){
   if(!testingDeck)throw new InvalidOperationException();
   var second=Playlist(item.Title+","+item.Url,new Source{Name="备线",UA="WinTVBox/1.0"}).Single();
   var winner=await RaceStations(new[]{item,second});
   if(winner==null)throw new IOException("带请求头的备线未出画");
   AssertFrames();
   await VerifyControls(winner);
   Log("PASS 同址不同 UA 并行原生试播保留一个画面");
  }
  public async Task CheckGatewayRace(Entry gateway,Entry plain){
   var winner=await RaceStations(new[]{gateway,plain});
   if(winner!=gateway&&winner!=plain)throw new IOException("直播入口并行试播失败");
   AssertFrames();
   await VerifyControls(winner);
   Log("PASS 无后缀入口和同台 HLS 并行原生出画 "+Origin(winner));
  }
  async Task<bool> StartProbe(FramePlayer decoder,Entry entry,int run){
   try{
    var target=StationGateway(entry,entry.Url)?await GatewayTarget(entry):entry.Url;
    if(target==null||closed||generation!=run)return false;
    if(StationAdaptive(entry,target))
     await decoder.PrepareHls(target,entry.UA,entry.Referer,testingDeck,true);
    decoder.Send("loadfile",target,"replace");
    return true;
   }catch(Exception ex){
    if(testingDeck)Log("Windows 直播备线未就绪 "+ex.GetType().Name);
    return false;
   }
  }
  // Keep the probes muted and detached. The winner continues with the same decoder.
  async Task<Entry> NativeStation(Entry[] stations,int run){
   var probes=new List<KeyValuePair<Entry,FramePlayer>>();
   var starts=new Dictionary<FramePlayer,Task<bool>>();
   FramePlayer selected=null;
   var timer=System.Diagnostics.Stopwatch.StartNew();
   try{
    var host=Get<Grid>("mediaHost");
    foreach(var entry in stations.Where(e=>TryFrames(e,e.Url,e.UA,e.Referer)||HeaderStation(e,e.Url,e.UA,e.Referer)).Take(2)){
     try{
      var decoder=new FramePlayer(host,volume.Value,true,false);
      probes.Add(new KeyValuePair<Entry,FramePlayer>(entry,decoder));
      starts[decoder]=StartProbe(decoder,entry,run);
     }catch(Exception){break;}
    }
    while(!closed&&generation==run&&timer.ElapsedMilliseconds<3000){
     bool pending=false;
     foreach(var pair in probes){
      var decoder=pair.Value;
      if(!starts[decoder].IsCompleted){pending=true;continue;}
      if(!starts[decoder].Result||decoder.Finished)continue;
      pending=true;
      if(!decoder.Rendering)continue;
      Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
      decoder.Attach();
      decoder.Send("set","volume",volume.Value);
      decoder.Send("set","mute",testingDeck||muted);
      selected=decoder;
      engine=selected;
      return pair.Key;
     }
     if(!pending)break;
     await Task.Delay(32);
    }
    return null;
   }finally{
    foreach(var pair in probes)if(pair.Value!=selected)pair.Value.Dispose();
    if(testingDeck&&probes.Count>0)Log("Windows 直播备线 "+probes.Count+" 条，保留 "+(selected==null?0:1)+" 条 "+timer.ElapsedMilliseconds+"ms");
   }
  }
  public void AssertFrames(){
   if(!(engine is FramePlayer)||preview!=null||!testingDeck)throw new Exception("未通过 Windows 原生接口出画");
   AssertEmbedded();
  }
  public void AssertMp4(){
   AssertFrames();
   var player=(FramePlayer)engine;
   if(player.Received<=512*1024||player.Received>=player.FileSize)throw new Exception("未验证按需读取");
   Log("PASS Windows 原生 MP4 已读取 "+player.Received+" / "+player.FileSize+" 字节");
  }
 }
 static readonly Dictionary<string,DateTime> frameRetry=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
 static bool GatewayHost(Uri uri){
  return uri.HostNameType==UriHostNameType.Dns&&uri.IsDefaultPort&&uri.Host.Contains(".")&&
   uri.Fragment==""&&!System.Text.RegularExpressions.Regex.IsMatch(uri.IdnHost.TrimEnd('.'),@"\.(local|invalid|localhost|internal|lan)$");
 }
 static string GatewayLocation(Uri from,int code,Uri location){
  Uri target;
  if((code!=301&&code!=302&&code!=303&&code!=307&&code!=308)||location==null||
     !Uri.TryCreate(from,location,out target)||!Hls(target.AbsoluteUri)||!GatewayHost(target)||
     from.Scheme=="https"&&target.Scheme!="https")return null;
  return target.AbsoluteUri;
 }
 // Standard feeds declare a line type, not a guarantee that the URL is a playlist.
 // Never hand a landing page to the player or forward entry-specific headers on a redirect.
 static async Task<Tuple<string,byte[]>> VodGateway(System.Net.Http.HttpClient client,string url,string agent,string referer){
  using(var limit=new CancellationTokenSource(4000))
  using(var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,url)){
   if(!req.Headers.UserAgent.TryParseAdd(agent??desktop))throw new IOException("点播入口请求头无效");
   if(referer!=null)req.Headers.Referrer=new Uri(referer);
   using(var res=await client.SendAsync(req,limit.Token).ConfigureAwait(false)){
    if(!res.IsSuccessStatusCode){
     var target=GatewayLocation(req.RequestUri,(int)res.StatusCode,res.Headers.Location);
     if(target!=null&&ExtraEndpoint(target))return Tuple.Create(target,(byte[])null);
     throw new IOException("点播入口没有返回清单，HTTP "+(int)res.StatusCode);
    }
    var bytes=await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    if(!HlsManifest(bytes))throw new IOException("点播入口未返回有效的 HLS 清单");
    return Tuple.Create(url,CompleteVodPlaylist(bytes)?bytes:null);
   }
  }
 }
 static async Task<string> GatewayTarget(Entry entry,System.Net.Http.HttpClient client=null){
  using(var limit=new CancellationTokenSource(2200))
  using(var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,entry.Url)){
   req.Headers.UserAgent.ParseAdd(entry.UA??desktop);
   if(entry.Referer!=null)req.Headers.Referrer=new Uri(entry.Referer);
   using(var res=await (client??playlistClient).SendAsync(req,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,limit.Token).ConfigureAwait(false)){
    if(res.IsSuccessStatusCode){
     var type=res.Content.Headers.ContentType;
     return type!=null&&type.MediaType.EndsWith("mpegurl",StringComparison.OrdinalIgnoreCase)?entry.Url:null;
    }
    return GatewayLocation(req.RequestUri,(int)res.StatusCode,res.Headers.Location);
   }
  }
 }
 static bool StationGateway(Entry ep,string url){
  if(ep.PlaylistSource==null||ep.Room!=null||ep.Label!="LIVE"||ep.Url!=url||!Media(url))return false;
  var uri=new Uri(url);
  if(!GatewayHost(uri)||uri.AbsolutePath.EndsWith("/"))return false;
  string ext=Path.GetExtension(uri.AbsolutePath);
  return ext==""||ext.Equals(".php",StringComparison.OrdinalIgnoreCase);
 }
 static bool TryFrames(Entry ep,string url,string agent,string referer){
  if(!String.IsNullOrEmpty(agent)||!String.IsNullOrEmpty(referer)||ep.Room!=null)return false;
  if(!Hls(url))return ep.UA==null&&ep.Referer==null&&StationGateway(ep,url)&&FramesReady(url);
  bool direct=(ep.PlaylistSource!=null||ep.DirectInput)&&ep.Url==url;
  if(!direct&&!(NativeHls(ep)||Replay(ep.Site)||ep.Site!=null&&ep.Site.Api!=null))return false;
  return FramesReady(url);
 }
 // A redirect gets a fresh decoder without the original station's request headers.
 static bool StationAdaptive(Entry entry,string target){
  return target==entry.Url&&(!Hls(target)||HeaderStation(entry,target,entry.UA,entry.Referer));
 }
 static bool HeaderStation(Entry ep,string url,string agent,string referer){
  return ep.PlaylistSource!=null&&ep.Room==null&&ep.Label=="LIVE"&&ep.Url==url&&ep.UA==agent&&ep.Referer==referer&&
   (AdaptiveHeaders(url,agent,referer)||(agent!=null||referer!=null)&&StationGateway(ep,url)&&FramesReady(url)&&CanShareHlsHeaders(url,agent,referer));
 }
 static bool HeaderFeed(Entry ep,T4Option option,string url,string agent,string referer){
  return AdaptiveHeaders(url,agent,referer)&&FeedRequest(ep,option,url,agent,referer);
 }
 static bool FeedRequest(Entry ep,T4Option option,string url,string agent,string referer){
  if(ep.Site==null||ep.Site.Api==null||ep.PlayId==null||ep.Room!=null||ep.Label=="LIVE")return false;
  if(ep.Site.Format=="4")
   return option!=null&&option.Url==url&&option.Headers.Agent==agent&&option.Headers.Referer==referer;
  var expected=new PlaybackHeaders{Agent=ep.UA,Referer=ep.Referer};
  return option==null&&StandardFeed(ep.Site)&&(FeedMedia(ep.PlayId)||FeedAudio(ep))&&FeedStream(ep,expected)==url&&
   expected.Agent==agent&&expected.Referer==referer;
 }
 // WinRT defaults apply to child playlists and segments too. Keep path-specific
 // referrers on the embedded route which scopes headers to the original URL.
 static bool AdaptiveHeaders(string url,string agent,string referer){
  return (agent!=null||referer!=null)&&Hls(url)&&FramesReady(url)&&CanShareHlsHeaders(url,agent,referer);
 }
 static bool CanShareHlsHeaders(string url,string agent,string referer){
  var uri=new Uri(url);
  if(!uri.IsDefaultPort||uri.Fragment!=""||uri.Scheme!="https"&&referer!=null)return false;
  var headers=new PlaybackHeaders();
  headers.Set("ua",agent);headers.Set("referer",referer);
  if(headers.Agent!=agent||headers.Referer!=referer)return false;
  if(referer==null)return true;
  var origin=new Uri(referer);
  return origin.Scheme=="https"&&origin.IsDefaultPort&&origin.PathAndQuery=="/";
 }
 static bool RoomFlv(Entry ep,string url,string agent,string referer){
  return ep.Label=="LIVE"&&System.Text.RegularExpressions.Regex.IsMatch(ep.Id??"",@"\A[1-9][0-9]{0,14}\z")&&
   agent==desktop&&referer==(ep.Room==Huya?HuyaOrigin:"https://live.bilibili.com")+"/"+ep.Id&&
   url!=null&&PlatformFlv(ep.Room,url)==url&&FramesReady(url);
 }
 static bool RoomHls(Entry ep,string url,string agent,string referer){
  if(ep.Room==LiveGzLabel)return url==ep.Url&&referer==null&&ep.Id!=null&&LiveGzId(url)==ep.Id&&FramesReady(url);
  if((ep.Room!=BiliLive&&ep.Room!=BallLabel&&ep.Room!=Douyu)||agent!=(ep.Room==Douyu?dyMobile:desktop)||ep.Label!="LIVE"||
     !System.Text.RegularExpressions.Regex.IsMatch(ep.Id??"",@"\A[0-9]{1,15}\z")||!Hls(url))return false;
  var uri=new Uri(url);
  if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.Fragment!=""||!FramesReady(url))return false;
  if(ep.Room==Douyu)return referer==DyOrigin+"/"+ep.Id&&DyMediaHost(uri.IdnHost);
  return ep.Room==BiliLive?referer=="https://live.bilibili.com/"+ep.Id&&uri.IdnHost.EndsWith(".bilivideo.com",StringComparison.OrdinalIgnoreCase):
   referer==BallRoot+"/live/"+ep.Id+"/play"&&ballHosts.Contains(uri.IdnHost);
 }
 static string FrameRetryKey(string url){
  var uri=new Uri(url);
  // Match and commentary are encoded in the path. A renewed token is still the same feed.
  if(LiveGzId(url)!=null||uri.IdnHost=="hello.ooo0ooo.top"||uri.AbsolutePath.EndsWith(".flv",StringComparison.OrdinalIgnoreCase))return uri.IdnHost+uri.AbsolutePath;
  if(!Hls(url)&&(uri.AbsolutePath.EndsWith(".php",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(uri.AbsolutePath)==""))
   return FileKey(url);
  return uri.IdnHost;
 }
 static bool FramesReady(string url){
  DateTime retry;
  if(frameRetry.Count==0)return true;
  if(frameRetry.TryGetValue("slow:"+FileKey(url),out retry)&&retry>DateTime.UtcNow)return false;
  return !frameRetry.TryGetValue(FrameRetryKey(url),out retry)||retry<=DateTime.UtcNow;
 }
 static void DelayFrames(string url,bool slowVod=false){
  if(frameRetry.Count>=128)frameRetry.Clear();
  if(slowVod)frameRetry["slow:"+FileKey(url)]=DateTime.UtcNow.AddSeconds(30);
  else frameRetry[FrameRetryKey(url)]=DateTime.UtcNow.AddMinutes(5);
 }
 static int VodStartupGrace(long elapsed,bool progress,bool receivedMedia=false){
  int ceiling=receivedMedia?11000:8000;
  return progress&&elapsed<ceiling?Math.Min(2500,ceiling-(int)elapsed):0;
 }
 static void CheckVodStartup(){
  const string url="https://media.example.org/ep2.m3u8";
  if(VodStartupGrace(5500,false)!=0||VodStartupGrace(5500,true)!=2500||
     VodStartupGrace(7900,true)!=100||VodStartupGrace(8100,true)!=0||
     VodStartupGrace(8500,true,true)!=2500||VodStartupGrace(10990,true,true)!=10||
     VodStartupGrace(11000,true,true)!=0||VodStartupGrace(8500,false,true)!=0)throw new IOException("点播首帧等待上限错误");
  DelayFrames(url,true);
  string key="slow:"+FileKey(url);
  try{
   if(FramesReady(url)||!FramesReady(url.Replace("ep2","ep3")))throw new IOException("单集超时影响同站其他集");
   frameRetry[key]=DateTime.UtcNow.AddSeconds(-1);
   if(!FramesReady(url))throw new IOException("单集超时未恢复");
  }finally{frameRetry.Remove(key);}
  Log("PASS 原生点播无进度不延长，常规缓冲上限 8 秒，标准片库已收分片上限 11 秒，超时按地址隔离及过期恢复");
 }
 // WinRT owns the audio clock. Keep at most one GPU readback outstanding.
 sealed class FramePlayer:IPlayerEngine {
  [ComImport,Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMemoryBufferByteAccess {void GetBuffer(out IntPtr bytes,out uint capacity);}
  readonly Grid host;
  readonly Image image=new Image{Stretch=Stretch.Uniform,IsHitTestVisible=false};
  readonly NativePlayer player=new NativePlayer();
  LiveFlv flv;
  public bool UsingFlv{get{return flv!=null;}}
  public bool CuePreview(double target,double length){
   var session=player.PlaybackSession;
   if(!session.CanSeek||Math.Abs(session.NaturalDuration.TotalSeconds-length)>2||target>=length-1)return false;
   session.Position=TimeSpan.FromSeconds(target);
   return true;
  }
  public Task PrepareFlv(string url,string referer,bool test){flv=new LiveFlv(url,referer,test);return flv.Open();}
  MediaSource source;
  AdaptiveMediaSource adaptive;
  int startupSegments;
  public int StartupSegments{get{return Volatile.Read(ref startupSegments);}}
  public double ResumeFrom;
  public bool ResumedOnOpen{get;private set;}
  int resumeFrame;
  Windows.Web.Http.HttpClient hlsClient;
  IAsyncOperation<AdaptiveMediaSourceCreationResult> opening;
  public async Task PrepareHls(string url,string agent,string referer,bool test,bool live,byte[] playlist=null,bool webVod=false){
   player.RealTimePlayback=live;
   var filter=new HttpBaseProtocolFilter{AllowAutoRedirect=false,UseProxy=false,CookieUsageBehavior=HttpCookieUsageBehavior.NoCookies};
   // Two routes can share a URI but represent different media for different headers.
   filter.CacheControl.ReadBehavior=HttpCacheReadBehavior.MostRecent;
   filter.CacheControl.WriteBehavior=HttpCacheWriteBehavior.NoCache;
   hlsClient=new Windows.Web.Http.HttpClient(filter);
   if(agent!=null)hlsClient.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
   if(referer!=null)hlsClient.DefaultRequestHeaders.Referer=new Uri(referer);
   var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   if(playlist!=null&&!live){
    input=RandomStream(new MemoryStream(playlist,false));
    if(test)Log("Windows HLS 复用点播清单 "+playlist.Length+" 字节");
   }
   var op=opening=input==null?AdaptiveMediaSource.CreateFromUriAsync(new Uri(url),hlsClient):
    AdaptiveMediaSource.CreateFromStreamAsync(input,new Uri(url),"application/vnd.apple.mpegurl",hlsClient);
   op.Completed=(operation,status)=>host.Dispatcher.BeginInvoke(new Action(()=>{
    opening=null;
    try{
     if(disposed||status==AsyncStatus.Canceled){done.TrySetCanceled();return;}
     var result=operation.GetResults();
     if(result.Status!=AdaptiveMediaSourceCreationStatus.Success){
      if(result.HttpResponseMessage!=null)manifestStatus=(int)result.HttpResponseMessage.StatusCode;
      if(test)Log("Windows HLS 清单 "+result.Status+" HTTP "+(result.HttpResponseMessage==null?0:(int)result.HttpResponseMessage.StatusCode));
      throw new IOException("HLS 清单 "+result.Status);
     }
     adaptive=result.MediaSource;
     if(!live)adaptive.DownloadCompleted+=(sender,args)=>{
      if(!disposed&&Frames==0&&args.ResourceType==AdaptiveMediaSourceResourceType.MediaSegment)
       Interlocked.Increment(ref startupSegments);
     };
     if(webVod){
      // Some CDNs return HTTP 200 for unusable segments. Don't walk a whole season
      // before falling back. Ignore cancelled downloads during seeks and after startup.
      int failures=0;
      adaptive.DownloadCompleted+=(sender,args)=>{
       if(args.ResourceType==AdaptiveMediaSourceResourceType.MediaSegment)Interlocked.Exchange(ref failures,0);
      };
      adaptive.DownloadFailed+=(sender,args)=>{
       if(disposed||Frames!=0||args.ResourceType!=AdaptiveMediaSourceResourceType.MediaSegment)return;
       var reply=args.HttpResponseMessage;
       if(reply!=null&&(int)reply.StatusCode==200&&Interlocked.Increment(ref failures)==6)
        failure="连续 6 个媒体分片返回 HTTP 200 但无法解码";
      };
     }
     done.TrySetResult(true);
    }catch(Exception ex){done.TrySetException(ex);}
    finally{operation.Close();}
   }));
   if(await Task.WhenAny(done.Task,Task.Delay(5000))!=done.Task)throw new TimeoutException();
   await done.Task;
  }
  MediaRangeStream mediaBytes;
  Windows.Storage.Streams.IRandomAccessStream input;
  int manifestStatus;
  public int HttpError{get{return mediaBytes==null?(manifestStatus>=400?manifestStatus:0):mediaBytes.HttpError;}}
  public async Task PrepareStream(MediaRangeStream stream){
   mediaBytes=stream;
   await mediaBytes.Prime();
   if(!disposed)input=RandomStream(mediaBytes);
  }
  static Windows.Storage.Streams.IRandomAccessStream RandomStream(Stream stream){
   // Framework references the SDK's combined Windows.winmd, while we build against the OS metadata.
   return (Windows.Storage.Streams.IRandomAccessStream)typeof(WindowsRuntimeStreamExtensions)
    .GetMethod("AsRandomAccessStream",new[]{typeof(Stream)}).Invoke(null,new object[]{stream});
  }
  public long FileSize{get{return mediaBytes==null?0:mediaBytes.Length;}}
  public long Received{get{return mediaBytes==null?0:mediaBytes.Received;}}
  VideoFrame gpu,cpu;
  WriteableBitmap bitmap;
  volatile bool disposed,ended;
  volatile string failure;
  int pending,width,height;
  bool copying,started,paused;
  bool soughtPaused;
  // Submit isolated clicks immediately. During a burst keep only the newest
  // destination, so HLS does not fetch a segment for every intermediate click.
  const int SeekBurstMs=200;
  readonly System.Diagnostics.Stopwatch seekInterval=new System.Diagnostics.Stopwatch();
  double? pendingSeek;
  public int SeekRequests{get;private set;}
  void ApplySeek(double target){
   pendingSeek=null;
   if(!audio)seekInterval.Restart();
   seekTarget=target;
   player.PlaybackSession.Position=TimeSpan.FromSeconds(target);
   SeekRequests++;
   soughtPaused=paused;
   if(paused&&!audio)seekWatch.Restart();
  }
  readonly System.Diagnostics.Stopwatch seekWatch=new System.Diagnostics.Stopwatch();
  double seekTarget;
  public int SeekRetries{get;private set;}
  public void SimulateMissedSeek(){
   player.PlaybackSession.Position=TimeSpan.FromSeconds(60);
   SeekRetries=0;seekWatch.Restart();
  }
  int resumeStep;
  readonly System.Diagnostics.Stopwatch resumeWatch=new System.Diagnostics.Stopwatch();
  double resumeAt;
  public int ResumeRetries{get;private set;}
  public bool SessionPaused{get{return !disposed&&player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Paused;}}
  public void SimulateDelayedPause(){player.Pause();}
  public bool StartupProgress(){
   if(Finished)return false;
   var session=player.PlaybackSession;
   return Frames>0||StartupSegments>0||session.Position>TimeSpan.Zero||session.NaturalDuration>TimeSpan.Zero||session.BufferingProgress>0;
  }
  public string PlaybackDiagnostic{
   get{return disposed?"closed":player.PlaybackSession.PlaybackState+" frames="+Frames+" retries="+ResumeRetries+" "+failure;}
  }
  bool? lastMute,lastPause;
  double duration,last=-1,speed=1;
  public int Frames{get;private set;}
  public bool Finished{get{return disposed||failure!=null||ended||!started;}}
  public bool Rendering{get{return !Finished&&Frames>=3&&player.PlaybackSession.Position.TotalSeconds>.7;}}
  public void Attach(){
   // A muted trial may have consumed the initial state before the UI starts polling.
   lastMute=lastPause=null;
   host.Children.Add(image);
  }
  readonly bool audio;
  public FramePlayer(Grid host,double volume,bool mute,bool attach=true,bool audio=false){
   this.host=host;
   this.audio=audio;
   try{
    player.IsVideoFrameServerEnabled=true;
    player.IsMuted=mute;player.Volume=volume/100;
    player.CommandManager.IsEnabled=false;
    player.VideoFrameAvailable+=OnFrame;
    player.MediaFailed+=OnFailure;
    player.MediaEnded+=OnEnd;
    if(attach&&!audio)Attach();
   }catch{player.Dispose();throw;}
  }
  void OnFrame(NativePlayer sender,object e){
   if(disposed||Interlocked.Exchange(ref pending,1)!=0)return;
   host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render,new Action(ConsumeFrame));
  }
  void ConsumeFrame(){
   if(disposed||copying||Interlocked.Exchange(ref pending,0)==0)return;
   try{
    var session=player.PlaybackSession;
    int w=(int)session.NaturalVideoWidth,h=(int)session.NaturalVideoHeight;
    if(w<=0||h<=0)return;
    if(w>4096||h>4096){failure="视频尺寸过大";return;}
    CopyFrame(w,h);
   }catch(Exception ex){failure=ex.GetType().Name+" "+ex.HResult.ToString("X");}
  }
  public bool ControlsReady{
   get{return player.IsMuted&&Math.Abs(player.Volume-.25)<.01&&Math.Abs(player.PlaybackSession.PlaybackRate-1.5)<.01;}
  }
  public bool LiveControlsReady{get{return player.IsMuted&&Math.Abs(player.Volume-.25)<.01;}}
  void OnFailure(NativePlayer sender,Windows.Media.Playback.MediaPlayerFailedEventArgs e){
   failure=e.Error.ToString()+(e.ExtendedErrorCode==null?"":" "+e.ExtendedErrorCode.HResult.ToString("X"));
  }
  void OnEnd(NativePlayer sender,object e){ended=true;}
  void CopyFrame(int w,int h){
   if(bitmap==null||bitmap.PixelWidth!=w||bitmap.PixelHeight!=h){
    ReleaseFrames();
    gpu=VideoFrame.CreateAsDirect3D11SurfaceBacked(DirectXPixelFormat.B8G8R8A8UIntNormalized,w,h);
    cpu=new VideoFrame(BitmapPixelFormat.Bgra8,w,h);
    bitmap=new WriteableBitmap(w,h,96,96,PixelFormats.Bgr32,null);
   }
   player.CopyFrameToVideoSurface(gpu.Direct3DSurface);
   var copy=gpu.CopyToAsync(cpu);
   copying=true;
   copy.Completed=(op,status)=>host.Dispatcher.BeginInvoke(new Action(()=>Present(op)));
  }
  void Present(IAsyncAction copy){
   try{
    copying=false;
    if(disposed){ReleaseFrames();return;}
    copy.GetResults();
    using(var buffer=cpu.SoftwareBitmap.LockBuffer(BitmapBufferAccessMode.Read))
    using(var reference=buffer.CreateReference()){
     IntPtr data;uint capacity;
     ((IMemoryBufferByteAccess)reference).GetBuffer(out data,out capacity);
     var plane=buffer.GetPlaneDescription(0);
     bitmap.WritePixels(new Int32Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight),IntPtr.Add(data,plane.StartIndex),checked((int)capacity-plane.StartIndex),plane.Stride);
    }
    if(image.Source!=bitmap)image.Source=bitmap;
    Frames++;
    ConsumeFrame();
   }catch(Exception e){failure=e.GetType().Name+" "+e.HResult.ToString("X");}
   finally{copy.Close();}
  }
  public void Send(params object[] cmd){
   if(disposed)return;
   try{Control(cmd);}
   catch(COMException ex){throw new InvalidOperationException("Windows 暂时无法执行此播放操作",ex);}
  }
  void Control(object[] cmd){
   var action=(string)cmd[0];
   var session=player.PlaybackSession;
   if(action=="loadfile"){
    source=flv!=null?MediaSource.CreateFromMediaStreamSource(flv.Source):adaptive!=null?MediaSource.CreateFromAdaptiveMediaSource(adaptive):input==null?MediaSource.CreateFromUri(new Uri((string)cmd[1])):MediaSource.CreateFromStream(input,mediaBytes.ContentType);
    player.Source=source;player.Play();started=true;return;
   }
   if(action=="seek"){
    double target=Convert.ToDouble(cmd[1]);
    bool burst=seekInterval.IsRunning&&seekInterval.ElapsedMilliseconds<SeekBurstMs;
    if(Equals(cmd[2],"relative"))target+=pendingSeek??(burst?seekTarget:session.Position.TotalSeconds);
    if(session.CanSeek||burst||pendingSeek.HasValue){
     resumeWatch.Reset();
     seekWatch.Reset();
     target=Math.Max(0,Math.Min(duration,target));
     if(burst){
      pendingSeek=target;
      seekInterval.Restart();
     }else if(session.CanSeek)ApplySeek(target);
     else pendingSeek=target;
    }
    return;
   }
   var key=(string)cmd[1];
   bool toggle=action=="cycle";
   if(key=="pause"){
    seekWatch.Reset();
    paused=toggle?!paused:Convert.ToBoolean(cmd[2]);
    resumeWatch.Reset();
    if(paused)player.Pause();
    else{
     player.Play();
     if(soughtPaused){resumeStep=0;resumeAt=session.Position.TotalSeconds;resumeWatch.Restart();}
    }
    soughtPaused=false;
   }else if(key=="mute")player.IsMuted=toggle?!player.IsMuted:Convert.ToBoolean(cmd[2]);
   else if(key=="volume")player.Volume=Math.Max(0,Math.Min(1,Convert.ToDouble(cmd[2])/100));
   else if(key=="speed"){speed=Convert.ToDouble(cmd[2]);if(Frames>0||audio&&duration>0)session.PlaybackRate=speed;}
  }
  public string ReadProperty(string name){return "";}
  public string Poll(out object value,double timeout=0){
   value=null;
   if(disposed||!started)return null;
   if(failure!=null)throw new InvalidOperationException("Windows MediaPlayer "+failure);
   if(ended)return "eof";
   var session=player.PlaybackSession;
   int w=(int)session.NaturalVideoWidth,h=(int)session.NaturalVideoHeight;
   // A replacement VOD can become seekable before the first picture is ready.
   // A changed position alone does not mean a picture at that time has arrived.
   if(ResumeFrom>4){
    if(!ResumedOnOpen&&session.CanSeek&&session.NaturalDuration.TotalSeconds>ResumeFrom+3){
     resumeFrame=Frames;
     session.Position=TimeSpan.FromSeconds(ResumeFrom);
     ResumedOnOpen=true;
     return null;
    }
    if(ResumedOnOpen){
     if(Frames<=resumeFrame+1||session.Position.TotalSeconds<ResumeFrom+.15)return null;
     ResumeFrom=0;
    }else if(Frames>0)ResumeFrom=0;
   }
   if(audio){
    if(w>0||h>0)throw new InvalidDataException("音频地址返回了视频");
    if(session.NaturalDuration.TotalSeconds<=0)return null;
   }else if(Frames==0)return null;
   if(lastPause==null&&speed!=1)session.PlaybackRate=speed;
   if(lastPause!=paused){lastPause=paused;value=paused;return "pause";}
   if(lastMute!=player.IsMuted){lastMute=player.IsMuted;value=lastMute.Value;return "mute";}
   if(width!=w){value=width=w;return "width";}
   if(height!=h){value=height=h;return "height";}
   double length=session.NaturalDuration.TotalSeconds;
   if(duration!=length){value=duration=length;return "duration";}
   var pos=session.Position.TotalSeconds;
   if(pendingSeek.HasValue){
    if(seekInterval.ElapsedMilliseconds<SeekBurstMs)return null;
    if(session.CanSeek){
     ApplySeek(pendingSeek.Value);
     return null;
    }
    if(seekInterval.ElapsedMilliseconds<2000)return null;
    pendingSeek=null;
   }
   // A second seek during HLS buffering can settle on an earlier request.
   // Correct at most once, only while the user is still paused.
   if(seekWatch.IsRunning){
    long elapsed=seekWatch.ElapsedMilliseconds;
    if(!paused||elapsed>12000)seekWatch.Reset();
    else if(elapsed>=2000&&session.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Paused&&
     session.CanSeek&&Math.Abs(pos-seekTarget)>5){
     seekWatch.Reset();
     session.Position=TimeSpan.FromSeconds(seekTarget);
     SeekRetries++;
    }
   }
   // Position may change before the paused seek has finished fetching HLS data.
   // Retry only an explicit resume while the session remains paused, with backoff.
   if(resumeWatch.IsRunning){
    long elapsed=resumeWatch.ElapsedMilliseconds;
    if(paused||elapsed>12000||session.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing&&pos>resumeAt+.2)resumeWatch.Reset();
    else if(elapsed>=(resumeStep==0?800:resumeStep==1?3200:7500)&&session.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Paused){
     if(++resumeStep==3)resumeWatch.Reset();
     ResumeRetries++;
     player.Play();
    }
   }
   if(Math.Abs(pos-last)<.01)return null;
   value=last=pos;return "time-pos";
  }
  void ReleaseFrames(){
   if(gpu!=null){gpu.Dispose();gpu=null;}
   if(cpu!=null){cpu.Dispose();cpu=null;}
  }
  public void Dispose(){
   if(disposed)return;
   disposed=true;host.Children.Remove(image);image.Source=null;
   player.VideoFrameAvailable-=OnFrame;
   player.MediaFailed-=OnFailure;
   player.MediaEnded-=OnEnd;
   if(opening!=null){opening.Cancel();opening=null;}
   if(flv!=null)flv.Dispose();
   if(mediaBytes!=null)mediaBytes.Dispose();
   player.Dispose();
   if(source!=null)source.Dispose();
   if(input!=null)input.Dispose();
   if(adaptive!=null)adaptive.Dispose();
   if(hlsClient!=null)hlsClient.Dispose();
   if(!copying)ReleaseFrames();
  }
 }
}
