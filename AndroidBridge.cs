using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class TV {
 bool OnPlugin{get{return nav.SelectedItem is Source&&((Source)nav.SelectedItem).Category=="plugin";}}
 static string PluginHint(Plugin site){
  if(site.Native)return site.Name+"  ·  Windows 原生  ·  "+(site.Key=="热播"?"lz / ff 直连":"专线直连");
  if(site.Name=="瓜子")return "瓜子  ·  分集可查，部分播放服务器返回 403。";
  if(site.Name=="厂长")return "厂长   ·   搜索可用，部分影片暂无分集。";
  return site.Name+"   /   饭太硬原版插件   ·   选择分类或影片，按回车搜索片名。";
 }
 void AddPlugins(List<D> sites){
  int index=0;
  var verified=new HashSet<string>{"光影","热播","糯米","韩剧","奶酪","荐片","皮蛋","花生"};
  bool diagnostics=Environment.GetCommandLineArgs().Contains("--test");
  foreach(string definition in new[]{"光影:T4Guard","热播:AppTTGuard","糯米:NmyswvGuard","韩剧:HanquanGuard","奶酪:T4Guard","粤迷:MaiDuiDuiGuard","花生:HuashuGuard","荐片:JPJGuard","Dm84:Dm84Guard:巴士动漫","AiDj:AiDjGuard:AI剧","剧迷:JumiTvGuard:橘猫","皮蛋:PianDiGuard","比特:BttwooGuard","风云:FyGuard","多多:DoubaoGuard","爱刷:SsspGuard","瓜子:AppgzGuard","文采:JpysGuard","厂长:NewCzGuard"}){
   var parts=definition.Split(':');
   if(nativeOnly&&parts[0]!="光影"&&parts[0]!="热播")continue;
   var row=sites.FirstOrDefault(x=>Read(x,"key")==parts[0]&&Read(x,"api")=="csp_"+parts[1]);
   if(row==null&&!nativeOnly)continue;
   if(nativeOnly)row=new D();
   string ext = Read(row,"ext");
   if(row.ContainsKey("ext")&&row["ext"] is D)ext=new JavaScriptSerializer().Serialize(row["ext"]);
   var site=new Plugin{Native=nativeOnly,Key=parts[0],Name=parts.Length>2?parts[2]:parts[0]=="韩剧"?"韩迷":parts[0],Ext=ext};
   bool tested=site.Verified=verified.Contains(site.Key);
   if(!tested&&!IsLegacy(site.Key)&&!diagnostics)continue;
   sources.Insert(index++,new Source{Site=site,Name=site.Name+"   ·   "+(tested?"饭太硬":"测试"),Category="plugin"});
  }
 }
 static Task<D> AndroidCall(Plugin site,string op,string id="",int page=1,string flag=""){
  if(site.Native)throw new InvalidOperationException("原生源不可调用 Android");
  return HostRequest(site.Name,new{key=site.Key,ext=site.Ext,op,id,page=page.ToString(),flag});
 }
 static Task<string> launch;
 static Task<string> LaunchArgs(){
  if(launch==null||launch.IsFaulted)launch=Task.Run(()=>KvmLaunch.Arguments);
  return launch;
 }
 static async Task<string> ReadReplies(StreamReader reader,Action<D> receive){
  if(receive==null)return await reader.ReadToEndAsync();
  string line;
  while((line=await reader.ReadLineAsync())!=null){
   if(!line.StartsWith("{"))continue;
   var item=Json(line);
   if(item.ContainsKey("error"))return line;
   receive(item);
  }
  return "{\"data\":{}}";
 }
 static async Task<D> HostRequest(string name,object job,Action<D> receive=null){
  string msg=new JavaScriptSerializer().Serialize(job);
  var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe"),await LaunchArgs()){
   WorkingDirectory=root,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
  using(var proc=Process.Start(start)){
   byte[] payload=Encoding.UTF8.GetBytes(msg);await proc.StandardInput.BaseStream.WriteAsync(payload,0,payload.Length);proc.StandardInput.Close();
   var output=ReadReplies(proc.StandardOutput,receive);var err=proc.StandardError.ReadToEndAsync();
   if(!await Task.Run(()=>proc.WaitForExit(230000))){proc.Kill();throw new Exception("Android 请求超时");}
   var text=(await output).Trim();var reason=await err;
   if(!text.StartsWith("{"))throw new Exception("Android 宿主未就绪。"+reason.Substring(0,Math.Min(120,reason.Length)));
   var obj=Json(text);
   if(obj.ContainsKey("error")){
    var message=Read(obj,"error");
    if(message.Contains("DOCTYPE"))message="片源返回了网页，无法读取节目数据。";else if(message.Contains("JSONException"))message="站点未返回有效的节目数据";
    throw new Exception(name+" · "+message.Substring(0,Math.Min(130,message.Length)));
   }
   return (D)obj["data"];
  }
 }
 static List<Entry> PluginFilms(Plugin site,D data){
  return Items(data,"list").Where(x=>Read(x,"vod_id")!="").Select(x=>new Entry{Site=site,Year=YearOf(Read(x,"vod_year")),FilmId=Read(x,"vod_id"),Title=Read(x,"vod_name"),Label=site.Name,Detail=Read(x,"vod_remarks")+"   "+Read(x,"vod_year"),Image=Read(x,"vod_pic").StartsWith("https://")?Read(x,"vod_pic"):null}).ToList();
 }
 static async Task<List<Entry>> PluginLoad(Source src,int p){
  if(src.Site.Native)return await NativePage(src,p);
  if(src.Category=="pluginSearch")return PluginFilms(src.Site,await AndroidCall(src.Site,"search",src.Url,p));
  if(src.Category=="pluginCategory")return PluginFilms(src.Site,await AndroidCall(src.Site,"category",src.Url,p));
  var data=await AndroidCall(src.Site,"home");
  var entries=Items(data,"class").Select(x=>new Entry{Site=src.Site,Title=Read(x,"type_name"),Label="分类",TypeId=Read(x,"type_id"),Detail="饭太硬   /   "+src.Site.Name}).ToList();
  var films=PluginFilms(src.Site,data);
  if(films.Count==0&&(entries.Count==0||src.Site.Name=="瓜子"))films=PluginFilms(src.Site,await AndroidCall(src.Site,"recommend"));
  films.AddRange(entries);return films;
 }
 static async Task<List<Entry>> PluginEpisodes(Entry film){
  if(film.Site.Native)return await NativeEpisodes(film);
  var detail=Items(await AndroidCall(film.Site,"detail",film.FilmId),"list").FirstOrDefault();
  return ParseEpisodes(film,detail);
 }
 static List<Entry> ParseEpisodes(Entry film,D detail){
  if(detail==null)throw new Exception(film.Site.Name+" 未返回详情，当前没有可供 mpv 播放的分集。");
  var title=Read(detail,"vod_name").Trim();
  var year=YearOf(Read(detail,"vod_year"));
  if(title=="")title=film.Title;
  if(year=="")year=film.Year;
  var split=new[]{"$$$"};
  var flags=Read(detail,"vod_play_from").Split(split,StringSplitOptions.None);
  var lines=Read(detail,"vod_play_url").Split(split,StringSplitOptions.None);
  var entries=new List<Entry>();
  for(int i=0;i<lines.Length;i++){
   var flag=i<flags.Length?flags[i]:"";
   foreach(var pair in lines[i].Split('#')){
    if(String.IsNullOrWhiteSpace(pair))continue;
    int cut=pair.IndexOf('$');entries.Add(new Entry{Series=title,Year=year,Site=film.Site,Title=cut>0?pair.Substring(0,cut):"正片",Detail=title+"   ·   "+flag,Label=flag,PlayId=pair.Substring(cut+1)});
   }
  }
  return entries;
 }
 static async Task<string> PluginStream(Entry ep){
  if(ep.Site.Native){if(!Hls(ep.PlayId))throw new Exception("不是 HLS 地址");return new Uri(ep.PlayId).AbsoluteUri;}
  var result=await AndroidCall(ep.Site,"play",ep.PlayId,1,ep.Label);
  var url=Read(result,"url");
  // Only unwrap the declared HLS transport. Never forward an emulator loopback URL to Windows.
  var local=Regex.Match(url,@"^http://127\.0\.0\.1:(?:-1|[0-9]{1,5})/proxy\?(.+)$");
  if(local.Success){
   var query=HttpUtility.ParseQueryString(local.Groups[1].Value);
   if(query["do"]=="m3u8"&&Media(query["url"]??""))url=query["url"];
  }
  if(!Media(url)||Read(result,"parse","0")=="1"||Read(result,"jx","0")=="1")throw new Exception(ep.Site.Name+" 返回的线路需要额外解析，暂不能交给 mpv。");
  D headers=null;if(result.ContainsKey("header")){headers=result["header"] as D;if(headers==null&&Read(result,"header").TrimStart().StartsWith("{"))headers=Json(Read(result,"header"));}
  ep.UA=ep.Ref=null;
  var ua=Read(result,"UA");
  if(Regex.IsMatch(ua,@"\A[\x20-\x21\x23-\x5B\x5D-\x7E]{1,512}\z"))ep.UA=ua;ep.AcceptAll=ep.Icy=false;
  if(headers!=null)foreach(var item in headers){
   string val=Convert.ToString(item.Value);
   if(item.Key.Equals("Accept",StringComparison.OrdinalIgnoreCase)&&val=="*/*")ep.AcceptAll=true;
   if(item.Key.Equals("Icy-MetaData",StringComparison.OrdinalIgnoreCase)&&val=="1")ep.Icy=true;
   if(item.Key.Equals("User-Agent",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(val,@"\A[\x20-\x21\x23-\x5B\x5D-\x7E]{1,512}\z"))ep.UA=val;
   if(item.Key.Equals("Referer",StringComparison.OrdinalIgnoreCase)&&Media(Convert.ToString(item.Value)))ep.Ref=Convert.ToString(item.Value);
  }
  return url;
 }

 async Task VerifyAndroid(string[] names){
  await Config();
  if(names.Length==0)names=sources.Where(x=>x.Site!=null&&x.Site.Verified).Select(x=>x.Site.Name).ToArray();
  foreach(var request in names){
   var fields=request.Split(new[]{'='},2);string name=fields[0];
   try{
    if(name=="新增换源"){await CheckNewSources();continue;}
    if(name=="聚合"){await CheckRoutes();continue;}
    if(name=="直播"){
     list=await Load(sources.First(x=>x.Category==null),1);
     await Watch(list.First(),true);continue;
    }
    var src=sources.First(x=>x.Site!=null&&x.Site.Name==name);
    if(src.Site.Native)Log(name+" Windows C#");else{
    var init=await AndroidCall(src.Site,"init");
    Log(name+" "+Read(init,"className")+" "+Read(init,"arch"));}
    if(fields.Length==2){
     var timer=Stopwatch.StartNew();
     var hits=await PluginLoad(new Source{Site=src.Site,Category="pluginSearch",Url=fields[1]},1);
     Log(name+" 搜索 "+timer.ElapsedMilliseconds+"ms");timer.Restart();
     var selected=hits.FirstOrDefault(x=>Canon(x.Title)==Canon(fields[1]))??hits.FirstOrDefault();
     if(selected==null)throw new Exception("未检索到影片");
     list=await ReadFilm(selected);Log("分集 "+timer.ElapsedMilliseconds+"ms");
     Log(name+" 搜索 "+hits.Count+" 项   "+selected.Title+"  分集 "+list.Count);
     bool ok=false;
     foreach(var item in list.GroupBy(x=>x.Label).Select(x=>x.First()).Take(4)){
      try{await Watch(item,true);ok=true;Log("PASS "+name+" "+selected.Title+" "+item.Title+" "+item.Label);if(!src.Site.Native)break;}
      catch(Exception err){Log(name+" "+item.Label+" "+err.Message);}
     }
     if(!ok)throw new Exception("没有通过实播的线路");
     continue;
    }
    var home=await PluginLoad(src,1);
    var films=home.Where(x=>x.FilmId!=null).ToList();
    Log(name+" categories="+home.Count(x=>x.TypeId!=null)+" recommendations="+films.Count);
    if(films.Count==0&&home.Count>0)films=await PluginLoad(new Source{Site=src.Site,Category="pluginCategory",Url=home[0].TypeId},1);
    if(films.Count==0)films=await PluginLoad(new Source{Site=src.Site,Category="pluginSearch",Url="信号"},1);
    var film=films.First();
    list=await PluginEpisodes(film);
    Log(name+" "+film.Title+" items="+list.Count);
    var ep=list.First();
    await Watch(ep,true);
    Log("PASS "+name+" "+film.Title+" "+ep.Title);
   }catch(Exception ex){Log("FAIL "+name+" "+ex.Message);}
  }
 }
}
