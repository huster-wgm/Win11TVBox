using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

partial class TV {
 static bool LibMp4(Entry ep,string url,string agent,string referer){
  if(ep.DirectInput||ep.Site!=null||ep.Label!="BD播放"||agent!=null||referer!=lib+"/"||
     !System.Text.RegularExpressions.Regex.IsMatch(ep.LibPath??"",@"\A/w/[0-9]+-[0-9]+-[0-9]+\.html\z")||
     !Media(url))return false;
  var uri=new Uri(url);
  // This CDN may return a signed path without a filename extension. The first
  // range still has to be a seekable MP4 with an ftyp box before decoding.
  return uri.Scheme=="https"&&uri.IsDefaultPort&&uri.Fragment==""&&
   uri.IdnHost=="media-snxa-fy-corp.sn8oss.ctyunxs.cn"&&FramesReady(url);
 }
 static bool DirectMp4(Entry ep,T4Option option,string url,string agent,string referer){
  if(!Media(url)||ep.Room!=null||ep.LiveInput||ep.Cid!=null||ep.EP!=null||ep.Label=="LIVE")return false;
  if(ep.LibPath!=null)return LibMp4(ep,url,agent,referer);
  var uri=new Uri(url);
  if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.Fragment!=""||
     !uri.AbsolutePath.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)||!FramesReady(url))return false;
  var checkedHeaders=new PlaybackHeaders();
  checkedHeaders.Set("ua",agent);checkedHeaders.Set("referer",referer);
  if(checkedHeaders.Agent!=agent||checkedHeaders.Referer!=referer)return false;
  if(ep.DirectInput)return ep.Url==url&&ep.UA==agent&&ep.Referer==referer;
  if(IsWebVod(ep.Site))return ep.PlayId!=null&&uri.IdnHost=="ltshwy.gtimg.com"&&agent==null&&referer==null;
  if(ep.RabbitVideo)return uri.Host=="resource-cdn.tuxiaobei.com"&&agent==mobile&&referer==null;
  if(Lessons(ep.Site))return (uri.Host=="vod.youlai.cn"||uri.Host=="gdvideo.southcn.com")&&
   ep.UA==agent&&referer==null;
  return FeedRequest(ep,option,url,agent,referer);
 }
 static bool BiliMp4(Entry ep,string url,string agent,string referer){
  return (ep.Cid!=null||ep.EP!=null)&&referer=="https://www.bilibili.com/"&&
   (String.IsNullOrEmpty(agent)||agent==desktop)&&BiliCdn(url)&&FramesReady(url);
 }
 static bool BiliCdn(string url){
  if(url==null||url.Length>2048||!Media(url))return false;
  var uri=new Uri(url);
  var host=uri.IdnHost;
  if(uri.Scheme!="https"||uri.Fragment!="")return false;
  if(host.EndsWith(".edge.mountaintoys.cn",StringComparison.OrdinalIgnoreCase))
   return uri.IsDefaultPort||uri.Port==4483;
  if(!uri.IsDefaultPort)return false;
  return host.EndsWith(".bilivideo.com",StringComparison.OrdinalIgnoreCase)||
   host.EndsWith(".bilivideo.cn",StringComparison.OrdinalIgnoreCase)||
   host.EndsWith(".yirujs.com",StringComparison.OrdinalIgnoreCase);
 }
 // Give Media Foundation seekable media bytes without a loopback server or disk file.
 sealed class MediaRangeStream:Stream {
  public const int MaxBlock=512*1024;
  readonly int block;
  static HttpClient RangeClient(int seconds){return new HttpClient(new HttpClientHandler{
   AllowAutoRedirect=false,UseCookies=false,UseProxy=false
  }){Timeout=TimeSpan.FromSeconds(seconds),MaxResponseContentBufferSize=MaxBlock};}
  static readonly HttpClient client=RangeClient(5),mpvClient=RangeClient(12);
  readonly CancellationTokenSource stop=new CancellationTokenSource();
  readonly Dictionary<long,byte[]> cache=new Dictionary<long,byte[]>();
  readonly Queue<long> order=new Queue<long>();
  readonly Func<string,bool> redirect;
  readonly string agent,referer;
  string url;
  public int HttpError{get;private set;}
  long size,position;
  public long Received;
  public MediaRangeStream(string address,bool pd):this(address,desktop,pd?PdRoot+"/":"https://www.bilibili.com/"){
   if(pd)redirect=PdMedia;else redirect=BiliCdn;
  }
  public readonly string ContentType;
  public MediaRangeStream(string address,string ua,string origin,bool mp3=false){
   url=address;agent=ua;referer=origin;ContentType=mp3?"audio/mpeg":"video/mp4";
   block=mp3?256*1024:MaxBlock;
  }
  bool ValidStart(byte[] bytes){
   if(bytes.Length<8)return false;
   if(ContentType=="audio/mpeg")return (bytes[0]==255&&(bytes[1]&224)==224)||
    System.Text.Encoding.ASCII.GetString(bytes,0,3)=="ID3";
   return System.Text.Encoding.ASCII.GetString(bytes,4,4)=="ftyp";
  }
  public async Task Prime(){
   using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token,CancellationToken.None)){
    limit.CancelAfter(5000);
    await Fetch(0,limit.Token).ConfigureAwait(false);
   }
  }
  async Task<byte[]> Fetch(long start,CancellationToken cancel){
   byte[] bytes;
   if(cache.TryGetValue(start,out bytes))return bytes;
   bytes=await ReadBlock(start,cancel).ConfigureAwait(false);
   Received+=bytes.Length;
   if(order.Count>=4)cache.Remove(order.Dequeue());
   order.Enqueue(start);cache.Add(start,bytes);
   return bytes;
  }
  public async Task<byte[]> ReadBlock(long start,CancellationToken cancel,bool mpv=false){
   for(int redirects=0;;redirects++)
   using(var req=new HttpRequestMessage(HttpMethod.Get,url)){
    if(referer!=null)req.Headers.Referrer=new Uri(referer);
    if(agent!=null)req.Headers.UserAgent.ParseAdd(agent);
    // After the first 206 we know the exact final byte, including a partial tail block.
    long end=size>0?Math.Min(size-1,start+block-1):start+block-1;
    req.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(start,end);
    using(var response=await (mpv?mpvClient:client).SendAsync(req,cancel).ConfigureAwait(false)){
     int status=(int)response.StatusCode;
     if(status>=400)HttpError=status;
     if(start==0&&redirects<2&&(status==301||status==302||status==307||status==308)){
      Uri next;
      if(redirect==null||response.Headers.Location==null||!Uri.TryCreate(req.RequestUri,response.Headers.Location,out next)||
         !redirect(next.AbsoluteUri))throw new InvalidDataException();
      url=next.AbsoluteUri;
      continue;
     }
     var r=response.Content.Headers.ContentRange;
     if(status!=206||r==null||r.Unit!="bytes"||r.From!=start||
        !r.Length.HasValue||r.Length.Value<=start||(size!=0&&r.Length!=size))throw new InvalidDataException();
     if(start==0)size=r.Length.Value;
     var bytes=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
     if(bytes.Length!=Math.Min(block,size-start)||r.To!=start+bytes.Length-1||
        start==0&&!ValidStart(bytes))throw new InvalidDataException();
     return bytes;
    }
   }
  }
  public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){
   if(buffer==null||offset<0||count<0||offset>buffer.Length-count)throw new ArgumentException();
   using(var linked=CancellationTokenSource.CreateLinkedTokenSource(token,stop.Token)){
    int done=0;
    while(position<size&&done<count){
     linked.Token.ThrowIfCancellationRequested();
     int index=(int)(position%block);
     var bytes=await Fetch(position-index,linked.Token).ConfigureAwait(false);
     int n=Math.Min(count-done,bytes.Length-index);
     Buffer.BlockCopy(bytes,index,buffer,offset+done,n);
     done+=n;position+=n;
    }
    return done;
   }
  }
  public override int Read(byte[] b,int off,int n){return ReadAsync(b,off,n,CancellationToken.None).GetAwaiter().GetResult();}
  public override long Seek(long offset,SeekOrigin origin){
   if(origin!=SeekOrigin.Begin&&origin!=SeekOrigin.Current&&origin!=SeekOrigin.End)throw new ArgumentException();
   Position=checked(offset+(origin==SeekOrigin.Begin?0:origin==SeekOrigin.Current?position:size));
   return position;
  }
  public override long Position{get{return position;}set{if(value<0)throw new IOException();position=value;}}
  public override long Length{get{return size;}}
  public override bool CanRead{get{return true;}}
  public override bool CanSeek{get{return true;}}
  public override bool CanWrite{get{return false;}}
  public override void SetLength(long v){throw new NotSupportedException();}
  public override void Write(byte[] b,int o,int n){throw new NotSupportedException();}
  public override void Flush(){}
  protected override void Dispose(bool disposing){if(disposing)stop.Cancel();base.Dispose(disposing);}
 }
}
