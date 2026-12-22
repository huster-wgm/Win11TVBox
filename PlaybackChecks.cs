using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

partial class TV {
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
   var deck=new Deck(this,ep,true);
   try{
    await deck.Start(true);
    deck.AssertFrames();
    if(burst){await deck.VerifySeekBurst();return;}
    if(clickOnly){await deck.VerifyPlayingSeek();return;}
   }finally{deck.Close();}
  }finally{list=original;}
 }
 partial class Deck {
  public async Task VerifySeekBurst(){
   if(!testingDeck||!(engine is MediaEngine)||live)throw new InvalidOperationException();
   await Task.Delay(250);
   SeekTo(32);SeekTo(120);SeekTo(70);
   Send("seek",10,"relative");Send("seek",10,"relative");
   Send("set","pause",true);
   await WaitFor(()=>paused&&Math.Abs(pos-90)<2,15000,"burst paused target");
   await Task.Delay(2300);
   if(!paused||Math.Abs(pos-90)>2)throw new IOException("连续跳转未保留最后位置或暂停状态");
   Send("set","pause",false);
   await WaitFor(()=>!paused&&pos>91&&pos<100,22000,"resume after burst");
   Log("PASS 连续三次定位和两次快进，保留暂停并从 90 秒恢复出画");
  }
  public async Task VerifyPlayingSeek(){
   if(!testingDeck||!(engine is MediaEngine)||live)throw new InvalidOperationException();
   Send("set","pause",false);
   await WaitFor(()=>!paused&&length>0,8000,"resume for click seek");
   seek.UpdateLayout();
   var track=(System.Windows.Controls.Primitives.Track)seek.Template.FindName("PART_Track",seek);
   double thumb=track.Thumb.ActualWidth;
   var point=new System.Windows.Point(thumb/2+(track.ActualWidth-thumb)*.25,track.ActualHeight/2);
   double target=length*.25;
   TestTimelineClick(seek,track,point);
   await WaitFor(()=>!paused&&pos>target+.5&&pos<target+10,22000,"playing click seek");
   Log("PASS 播放中单击进度条 25% 后继续出画 "+pos+" 秒");
   Send("set","pause",true);
   await WaitFor(()=>paused,4000,"pause for edge clicks");
   foreach(var fraction in new[]{.65,.15}){
    seek.UpdateLayout();
    double x=thumb/2+(track.ActualWidth-thumb)*fraction;
    double y=fraction>.5?1:seek.ActualHeight-1;
    var edge=seek.TranslatePoint(new System.Windows.Point(seek.ActualWidth/2,y),track);
    TestTimelineClick(seek,track,new System.Windows.Point(x,edge.Y));
    await WaitFor(()=>paused&&!drag&&Math.Abs(pos-length*fraction)<3,22000,"paused edge click");
    Log("PASS 暂停时单击进度条边缘 "+fraction*100+"% 后保持暂停 "+pos+" 秒");
   }
  }
  public void AssertFrames(){
   if(!(engine is MediaEngine)||preview!=null||!testingDeck)throw new Exception("未通过 libmpv 出画");
   AssertEmbedded();
  }
 }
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


 static bool AdaptiveHeaders(string url,string agent,string referer){
  return (agent!=null||referer!=null)&&Hls(url)&&CanShareHlsHeaders(url,agent,referer);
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
}
