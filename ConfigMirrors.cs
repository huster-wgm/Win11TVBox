using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

partial class TV {
 static int PresetIndex(string url){
  int exact=Array.IndexOf(presetUrls,url);
  if(exact>=0||!Media(url))return exact;
  try{
   var u=new Uri(url);
   if(!u.IsDefaultPort||u.Query!=""||u.Fragment!="")return -1;
   return Array.FindIndex(presetUrls,x=>{
    var p=new Uri(x);
    return p.Scheme==u.Scheme&&p.IdnHost==u.IdnHost&&p.AbsolutePath==u.AbsolutePath;
   });
  }catch(UriFormatException){return -1;}
 }
 static bool IsFtyHttps(string url){
  int i=PresetIndex(url);
  return i>=0&&(presetUrls[i]==DefaultAddress||presetUrls[i]==MirrorAddress);
 }
 static readonly HttpClient configHttp=new HttpClient(new HttpClientHandler{
  AllowAutoRedirect=false,UseCookies=false,UseProxy=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
 }){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=8000000};
 static async Task<ConfigData> SecureConfig(string url,CancellationToken stop){
  int i=PresetIndex(url);
  if(!IsFtyHttps(url))throw new IOException("无效的饭太硬地址");
  using(var req=new HttpRequestMessage(HttpMethod.Get,presetUrls[i])){
   req.Headers.UserAgent.ParseAdd("curl/8.12.1");
   using(var res=await configHttp.SendAsync(req,stop)){
    res.EnsureSuccessStatusCode();
    var data=ParseConfig(url,await res.Content.ReadAsByteArrayAsync());
    return data;
   }
  }
 }
 static async Task<ConfigData> MirroredConfig(string url,Func<string,CancellationToken,Task<ConfigData>> read,int delay){
  if(!IsFtyHttps(url))throw new IOException("无效的饭太硬地址");
  string other=presetUrls[PresetIndex(url)]==DefaultAddress?MirrorAddress:DefaultAddress;
  using(var stop=new CancellationTokenSource()){
   Func<string,Task<ConfigData>> attempt=async address=>{
    try{
     var data=await read(address,stop.Token);
     UsableConfig(data);
     if(address!=url&&!Items(Json(data.JsonText),"sites").Any(s=>Read(s,"api").StartsWith("csp_")))return null;
     return data;
    }catch(Exception){return null;}
   };
   try{
    var primary=attempt(url);
    if(await Task.WhenAny(primary,Task.Delay(delay,stop.Token))==primary&&primary.Result!=null)return primary.Result;
    var secondary=attempt(other);
    var first=await Task.WhenAny(primary,secondary);
    var winner=await first??await (first==primary?secondary:primary);
    if(winner==null)throw new IOException("两条 HTTPS 配置线路均不可用");
    return winner;
   }finally{stop.Cancel();}
  }
 }
 static async Task CheckMirrors(){
  if(ConfigName("https://www.饭太硬.cc/tv")!="饭太硬"||ConfigName("http://www.xn--sss604efuw.com/tv/")!="饭太硬"||
     IsFtyHttps("https://www.饭太硬.net/tv?custom=1")||IsFtyHttps("https://www.饭太硬.net.example.org/tv")||
     IsFtyHttps("http://www.饭太硬.net/tv")||IsFtyHttps("https://www.饭太硬.cc:8080/tv"))throw new IOException("域名匹配越界");
  var mixed=ParseConfig(DefaultAddress,Encoding.UTF8.GetBytes(@"{""urls"":[{""url"":""./child""}],""sites"":[{""type"":1,""api"":""https://example.org/api.php/provide/vod"",""name"":""test""}]}"));
  if(mixed.Lines.Count!=1||UsableConfig(mixed)!=mixed.JsonText)throw new IOException("混合目录未保留当前线路");
  int calls=0;
  await MirroredConfig(DefaultAddress,(url,stop)=>{calls++;return Task.FromResult(mixed);},100);
  if(calls!=1)throw new IOException("主线成功时仍请求备用");
  var canceled=new TaskCompletionSource<bool>();
  var timer=System.Diagnostics.Stopwatch.StartNew();
  var backup=await MirroredConfig(DefaultAddress,async(url,stop)=>{
   if(url==DefaultAddress){
    try{await Task.Delay(15000,stop);}finally{canceled.TrySetResult(stop.IsCancellationRequested);}
    return null;
   }
   return await SecureConfig(url,stop);
  },1500);
  if(backup.Url!=MirrorAddress||await Task.WhenAny(canceled.Task,Task.Delay(1000))!=canceled.Task||!canceled.Task.Result)
   throw new IOException("未切换或未取消挂起的请求");
  Log("PASS 主线模拟无响应，备用 HTTPS 实测 "+timer.ElapsedMilliseconds+"ms "+backup.Summary);
  var main=await MirroredConfig(MirrorAddress,(url,stop)=>url==MirrorAddress?Task.FromResult(new ConfigData()):SecureConfig(url,stop),1500);
  if(main.Url!=DefaultAddress)throw new IOException("未回退到默认 HTTPS");
  Log("PASS 备用模拟空配置，默认 HTTPS 实测 "+main.Summary);
  var retained=await LoadConfig(main.JsonText,true,async()=>UsableConfig(await MirroredConfig(DefaultAddress,(url,stop)=>Task.FromResult(new ConfigData()),1)));
  if(!Items(retained,"sites").Any())throw new IOException("丢失原片库");
  Log("PASS 两线失效保留片库、混合目录、域名和自定义地址隔离");
 }
}
