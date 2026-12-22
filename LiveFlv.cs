using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

partial class TV {
 // Pull only as fast as the system player consumes samples. Keep interleaved
 // packets for the other track until its next SampleRequested callback.
 sealed class LiveFlv:IDisposable {
  volatile HttpWebRequest request;
  readonly string url,referer;
  readonly System.Threading.ManualResetEventSlim cancel=new System.Threading.ManualResetEventSlim();
  readonly Queue<Tuple<MediaStreamSample,int>> sound=new Queue<Tuple<MediaStreamSample,int>>(),video=new Queue<Tuple<MediaStreamSample,int>>();
  BinaryReader reader;
  volatile bool stopped;
  byte[] config;
  int channels,frequency,index,nalSize,queued;
  long origin=-1,lastAudio=-1,lastVideo=-1;
  int stale;
  bool advanced;
  public MediaStreamSource Source;
  readonly bool test;
  public LiveFlv(string url,string referer,bool test){
   this.test=test;
   this.url=url;this.referer=referer;
  }
  HttpWebResponse Fetch(string target,string page){
   request=(HttpWebRequest)WebRequest.Create(target);
   if(stopped)throw new OperationCanceledException();
   request.UserAgent=desktop;request.Referer=page;request.Proxy=null;
   request.KeepAlive=false;request.AllowAutoRedirect=false;request.Timeout=3000;request.ReadWriteTimeout=5000;
   return (HttpWebResponse)request.GetResponse();
  }
  void Connect(){
   if(reader!=null)reader.Dispose();
   using(var timer=new System.Threading.Timer(_=>{var r=request;if(r!=null)r.Abort();},null,4000,-1)){
    var response=Fetch(url,referer);
    if(response.StatusCode!=HttpStatusCode.OK&&PlatformFlv(Huya,url)==url){
     Uri location;
     string next=Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out location)?
      RelayFlvLocation(Huya,(int)response.StatusCode,location,true):null;
     response.Dispose();
     if(next==null)throw new IOException();
     response=Fetch(next,null);
    }
    if(response.StatusCode!=HttpStatusCode.OK){response.Dispose();throw new IOException();}
    reader=new BinaryReader(new BufferedStream(response.GetResponseStream(),65536));
    var h=ReadBytes(13);
    if(h[0]!=70||h[1]!=76||h[2]!=86||h[3]!=1||h[4]!=5||h[5]!=0||U24(h,6)!=9)throw new InvalidDataException();
   }
  }
  public Task Open(){
   return Task.Run(()=>{
    using(var limit=new System.Threading.Timer(_=>{var r=request;if(r!=null)r.Abort();},null,4500,-1)){
     Connect();
     for(int packets=0;video.Count==0||sound.Count==0;packets++){
      if(packets>512)throw new InvalidDataException();
      Packet();
     }
    }
    var audio=AudioEncodingProperties.CreateAacAdts((uint)frequency,(uint)channels,128000);
    Source=new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateH264()),new AudioStreamDescriptor(audio));
    Source.BufferTime=TimeSpan.Zero;Source.CanSeek=false;Source.IsLive=true;
    Source.SampleRequested+=Requested;
   });
  }
  byte[] ReadBytes(int count){
   var b=reader.ReadBytes(count);
   if(b.Length!=count)throw new EndOfStreamException();
   return b;
  }
  static int U24(byte[] b,int p){return b[p]<<16|b[p+1]<<8|b[p+2];}
  static void Nal(MemoryStream dst,byte[] b,ref int p,int n){
   if(n<=0||n>b.Length-p)throw new InvalidDataException();
   dst.WriteByte(0);dst.WriteByte(0);dst.WriteByte(0);dst.WriteByte(1);
   dst.Write(b,p,n);p+=n;
  }
  void AvcHeader(byte[] b){
   if(b.Length<12||b[5]!=1)throw new InvalidDataException();
   nalSize=(b[9]&3)+1;
   int p=11,count=b[10]&31;
   using(var dst=new MemoryStream()){
    for(int group=0;group<2;group++){
     if(group==1)count=b[p++];
     if(count==0)throw new InvalidDataException();
     for(int i=0;i<count;i++){
      int n=b[p++]<<8|b[p++];
      Nal(dst,b,ref p,n);
     }
    }
    config=dst.ToArray();
   }
  }
  static MediaStreamSample Sample(byte[] data,long ms){
   using(var writer=new DataWriter()){
    writer.WriteBytes(data);
    return MediaStreamSample.CreateFromBuffer(writer.DetachBuffer(),TimeSpan.FromMilliseconds(ms));
   }
  }
  void Packet(){
   if(stopped||queued>12000000||sound.Count+video.Count>512)throw new IOException();
   var h=ReadBytes(11);
   int size=U24(h,1);
   if(size<2||size>2097152)throw new InvalidDataException();
   var b=ReadBytes(size);var prev=ReadBytes(4);
   if(prev[0]!=0||U24(prev,1)!=size+11)throw new InvalidDataException();
   long time=U24(h,4)+((long)h[7]<<24);
   MediaStreamSample sample;
   if(h[0]==9){
    if(size<6||(b[0]&15)!=7)throw new InvalidDataException();
    if(b[1]==0){AvcHeader(b);return;}
    bool key=(b[0]>>4)==1;
    if(b[1]!=1||config==null||origin<0&&!key||time<=lastVideo)return;
    bool gap=lastVideo>=0&&time-lastVideo>500;
    if(gap){
     if(!key)return;
     // A later live window can start beyond the previous GOP. Resume
     // both clocks at its keyframe without waiting out the missing data.
     if(test)Log("FLV 关键帧重同步 "+(time-lastVideo)+"ms");
     origin+=time-Math.Max(lastVideo,lastAudio)-40;
    }
    lastVideo=time;advanced=true;
    if(origin<0)origin=time;
    int cts=U24(b,2)<<8>>8;
    using(var dst=new MemoryStream()){
     if(key)dst.Write(config,0,config.Length);
     int p=5;
     while(p<size){
      int n=0;
      for(int i=0;i<nalSize;i++)n=n<<8|b[p++];
      Nal(dst,b,ref p,n);
     }
     sample=Sample(dst.ToArray(),time-origin+cts);
    }
    sample.DecodeTimestamp=TimeSpan.FromMilliseconds(time-origin);
    sample.KeyFrame=key;
    sample.Discontinuous=gap;
    if(key)size+=config.Length;
    video.Enqueue(Tuple.Create(sample,size));
   }else if(h[0]==8){
    if((b[0]>>4)!=10||size<4)throw new InvalidDataException();
    if(b[1]==0){
     index=(b[2]&7)<<1|b[3]>>7;channels=b[3]>>3&15;
     if(b[2]>>3!=2||index>12||channels<1||channels>2)throw new InvalidDataException();
     frequency=new[]{96000,88200,64000,48000,44100,32000,24000,22050,16000,12000,11025,8000,7350}[index];
     return;
    }
    if(time<origin||origin<0||frequency==0||time<=lastAudio||time-lastVideo>500)return;
    lastAudio=time;
    int n=size+5;
    if(n>8191)throw new InvalidDataException();
    var a=new byte[n];
    a[0]=255;a[1]=241;a[2]=(byte)(64|index<<2);a[3]=(byte)(channels<<6|n>>11);
    a[4]=(byte)(n>>3);a[5]=(byte)(n<<5|31);a[6]=252;
    Array.Copy(b,2,a,7,size-2);
    sample=Sample(a,time-origin);sample.Duration=TimeSpan.FromSeconds(1024.0/frequency);
    sound.Enqueue(Tuple.Create(sample,size));
   }else return;
   queued+=size;
  }
  async void Requested(MediaStreamSource sender,MediaStreamSourceSampleRequestedEventArgs args){
   var req=args.Request;var wait=req.GetDeferral();
   try{
    var q=req.StreamDescriptor is AudioStreamDescriptor?sound:video;
    req.Sample=await Task.Run(()=>{
     lock(video){
      while(q.Count==0){
       try{Packet();}
       catch(EndOfStreamException){
        // Some edges end a short rolling window. Resume by DTS, never
        // replay its overlap or spin on a frozen stream.
        stale=advanced?0:stale+1;advanced=false;
        if(test)Log("FLV 续播 "+(lastVideo-origin)+"ms 重复 "+stale);
        if(stale>=4||cancel.Wait(stale==0?350:1300))throw;
        Connect();
       }
      }
      var sample=q.Dequeue();queued-=sample.Item2;return sample.Item1;
     }
    }).ConfigureAwait(false);
   }catch(Exception ex){
    if(!stopped)try{
     if(test)Log("FLV 中断 "+ex.GetType().Name+" "+(lastVideo-origin));
     sender.NotifyError(MediaStreamSourceErrorStatus.FailedToOpenFile);
    }catch{}
   }
   finally{try{wait.Complete();}catch{}}
  }
  public void Dispose(){
   stopped=true;cancel.Set();var current=request;if(current!=null)current.Abort();
   if(Source!=null)Source.SampleRequested-=Requested;
   if(reader!=null)reader.Dispose();
  }
 }
}
