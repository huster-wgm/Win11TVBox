using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // Only these two media options cross the subscription/player boundary.
 sealed class PlaybackHeaders {
  public string Agent,Referer;
  public PlaybackHeaders Copy(){return (PlaybackHeaders)MemberwiseClone();}
  public void Set(string name,string value){
   if(String.IsNullOrWhiteSpace(value)||value.Length>2048||Regex.IsMatch(value,@"[^\x20-\x7e]"))return;
   name=Regex.Replace(name.Trim().ToLowerInvariant(),"^http-","");
   value=value.Trim();
   if(name=="user-agent"||name=="ua"){
    if(value.Length<=512)Agent=value;
   }else if(name=="referer"||name=="referrer"){
    // Some APTV entries have only one slash after the scheme.
    value=Regex.Replace(value,@"^(https?):/([^/])","$1://$2",RegexOptions.IgnoreCase);
    if(Media(value)&&!value.Contains("#"))Referer=value;
   }
  }
  public void Pair(string pair,bool encoded=false){
   int split=pair.IndexOf('=');
   if(split<=0)return;
   string key=pair.Substring(0,split),value=pair.Substring(split+1);
   if(encoded)value=System.Net.WebUtility.UrlDecode(value);
   Set(key,value);
  }
  public void Fields(D data){
   foreach(var kv in data)if(kv.Value is string)Set(kv.Key,(string)kv.Value);
   foreach(string field in new[]{"header","headers"}){
    object value;
    if(!data.TryGetValue(field,out value))continue;
    var map=value as D;
    var text=value as string;
    if(text!=null&&text.Length<=8192&&text.TrimStart().StartsWith("{")){
     try{map=Json(text);}catch(ArgumentException){}catch(InvalidOperationException){}
    }
    if(map!=null)foreach(var kv in map)if(kv.Value is string)Set(kv.Key,(string)kv.Value);
   }
  }
  public void Attributes(string attributes){
   foreach(Match m in Regex.Matches(attributes,@"(?:^|\s)(http-(?:header|user-agent|refer+er))\s*=\s*""([^""]{1,2048})""",RegexOptions.IgnoreCase)){
    string key=m.Groups[1].Value,value=m.Groups[2].Value;
    if(key.Equals("http-header",StringComparison.OrdinalIgnoreCase))Pair(value);
    else Set(key,value);
   }
  }
  public string MediaPath(string raw){
   int split=raw.IndexOf('|');
   if(split<0)return raw.Trim();
   foreach(var pair in raw.Substring(split+1).Split('&','|').Take(16))Pair(pair,true);
   return raw.Substring(0,split).Trim();
  }
 }
 async Task CheckPlaybackHeaders(){
  const string refUrl="https://example.org/live/";
  var src=new Source{Name="样例",UA="Test/1"};
  var sample=Playlist("#EXTINF:-1 http-user-agent=\"Player 2.0\" http-referer=\"https:/example.org/live/\",样例\n"+
    "https://media.example.org/s.m3u8\n#EXTINF:-1 http-header=\"Referer=https://example.org/live/\",样例\n"+
    "#EXTVLCOPT:http-user-agent=Player 3.0\nhttps://media.example.org/s.m3u8\n"+
    "https://media.example.org/other.m3u8\nhttps://media.example.org/f.m3u8|User-Agent=x%0d%0aTest%3A1&Referer=http%3A%2F%2Flocalhost%2F",src);
  if(sample.Count!=4||sample[0].UA!="Player 2.0"||sample[1].UA!="Player 3.0"||
     sample.Take(2).Any(x=>x.Referer!=refUrl)||sample.Skip(2).Any(x=>x.Referer!=null||x.UA!=src.UA))
   throw new IOException("直播请求头识别或隔离错误");
  var t4=new D{{"url","https://media.example.org/watch"},{"header","{\"user-agent\":\"Player 2.0\",\"Referer\":\""+refUrl+"\"}"}};
  var single=T4Options(t4,new PlaybackHeaders()).Single();
  if(single.Url!="https://media.example.org/watch"||single.Headers.Agent!="Player 2.0"||single.Headers.Referer!=refUrl)throw new IOException("T4 字符串请求头错误");
  t4["header"]=new D{{"User-Agent","Player 3.0"},{"Referer",refUrl}};
  t4["url"]="https://media.example.org/watch|User-Agent=Test%204.0";
  single=T4Options(t4,new PlaybackHeaders()).Single();
  if(single.Url!="https://media.example.org/watch"||single.Headers.Agent!="Test 4.0"||single.Headers.Referer!=refUrl)throw new IOException("T4 对象或地址请求头错误");
  Log("PASS 直播、T4 请求头优先级、换台隔离和无效值过滤");
  var saved=list;var savedQueue=liveQueue;bool previous=autoSwitch;
  var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
  server.Start();
  try{
   string url="http://127.0.0.1:"+((System.Net.IPEndPoint)server.LocalEndpoint).Port+"/video.y4m";
   if(Media(url))throw new IOException("外部本机链接未被拒绝");
   list=sample.Take(2).ToList();liveQueue=null;autoSwitch=true;
   foreach(var item in list)item.Url=url;
   bool failed=false,played=false;
   var deck=new Deck(this,list[0],true);
   try{
    var playback=deck.Start(true,true);
    while(!playback.IsCompleted){
     if(!server.Pending()){await Task.WhenAny(playback,Task.Delay(20));continue;}
     using(var client=await server.AcceptTcpClientAsync())
     using(var stream=client.GetStream()){
      client.ReceiveTimeout=2000;
      var request=await Task.Run(()=>{
       var bytes=new byte[8192];int n=0;
       while(n<bytes.Length){
        int count=stream.Read(bytes,n,bytes.Length-n);if(count==0)break;n+=count;
        if(Encoding.ASCII.GetString(bytes,0,n).Contains("\r\n\r\n"))break;
       }
       return Encoding.ASCII.GetString(bytes,0,n);
      });
      if(request.Length==0)continue;
      bool match=request.Contains("\r\nReferer: "+refUrl+"\r\n");
      bool ok=match&&request.Contains("\r\nUser-Agent: Player 3.0\r\n");
      failed|=match&&request.Contains("\r\nUser-Agent: Player 2.0\r\n");
      using(var body=new MemoryStream()){
       if(ok){WriteTestVideo(body);played=true;}
       var reply=Encoding.ASCII.GetBytes("HTTP/1.1 "+(ok?"200 OK":"403 Forbidden")+"\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\n\r\n");
       try{
        await stream.WriteAsync(reply,0,reply.Length);
        if(ok)await stream.WriteAsync(body.GetBuffer(),0,(int)body.Length);
       }catch(IOException){/* The player may close the stream once the test frame is ready. */}
      }
     }
    }
    await playback;
    if(!failed||!played)throw new IOException("未验证同址不同参数切换");
    Log("PASS 主窗口实际发送两组不同请求头，首线路模拟 403 后同址切换出画");
   }finally{deck.Close();}
  }finally{server.Stop();list=saved;liveQueue=savedQueue;autoSwitch=previous;}
 }
}
