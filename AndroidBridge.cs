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
  if(site.Name=="瓜子")return "瓜子  ·  分集可查，部分播放服务器返回 403。";
  if(site.Name=="厂长")return "厂长   ·   搜索可用，部分影片暂无分集。";
  return site.Name+"   /   饭太硬原版插件   ·   选择分类或影片，按回车搜索片名。";
 }
 void AddPlugins(List<D> sites){
  int index=0;
  foreach(string definition in new[]{"光影:T4Guard","糯米:NmyswvGuard","韩剧:HanquanGuard","瓜子:AppgzGuard","文采:JpysGuard","厂长:NewCzGuard"}){
   var parts=definition.Split(':');
   var row=sites.FirstOrDefault(x=>Read(x,"key")==parts[0]&&Read(x,"api")=="csp_"+parts[1]);
   if(row==null)continue;
   var site=new Plugin{Key=parts[0],Name=parts[0]=="韩剧"?"韩迷":parts[0],Ext=Read(row,"ext")};
   bool tested=site.Name=="光影"||site.Name=="糯米"||site.Name=="韩迷";
   sources.Insert(index++,new Source{Site=site,Name=site.Name+"   ·   "+(tested?"饭太硬":"测试"),Category="plugin"});
  }
 }
 static async Task<D> AndroidCall(Plugin site,string op,string id="",int page=1,string flag=""){
  string msg=new JavaScriptSerializer().Serialize(new{key=site.Key,ext=site.Ext,op,id,page=page.ToString(),flag});
  var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe"),KvmLaunch.Arguments){
   WorkingDirectory=root,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
  using(var proc=Process.Start(start)){
   byte[] payload=Encoding.UTF8.GetBytes(msg);proc.StandardInput.BaseStream.Write(payload,0,payload.Length);proc.StandardInput.Close();
   var output=proc.StandardOutput.ReadToEndAsync();var err=proc.StandardError.ReadToEndAsync();
   if(!await Task.Run(()=>proc.WaitForExit(230000))){proc.Kill();throw new Exception("Android 请求超时");}
   var text=(await output).Trim();var reason=await err;
   if(!text.StartsWith("{"))throw new Exception("Android 宿主未就绪。"+reason.Substring(0,Math.Min(120,reason.Length)));
   var obj=Json(text);
   if(obj.ContainsKey("error")){
    var message=Read(obj,"error");
    if(message.Contains("DOCTYPE"))message="片源返回了网页，无法读取节目数据。";else if(message.Contains("JSONException"))message="站点未返回有效的节目数据";
    throw new Exception(site.Name+" · "+message.Substring(0,Math.Min(130,message.Length)));
   }
   return (D)obj["data"];
  }
 }
 static List<Entry> PluginFilms(Plugin site,D data){
  return Items(data,"list").Where(x=>Read(x,"vod_id")!="").Select(x=>new Entry{Site=site,FilmId=Read(x,"vod_id"),Title=Read(x,"vod_name"),Label=site.Name,Detail=Read(x,"vod_remarks")+"   "+Read(x,"vod_year"),Image=Read(x,"vod_pic").StartsWith("https://")?Read(x,"vod_pic"):null}).ToList();
 }
 static async Task<List<Entry>> PluginLoad(Source src,int p){
  if(src.Category=="pluginSearch")return PluginFilms(src.Site,await AndroidCall(src.Site,"search",src.Url,p));
  if(src.Category=="pluginCategory")return PluginFilms(src.Site,await AndroidCall(src.Site,"category",src.Url,p));
  var data=await AndroidCall(src.Site,"home");
  var entries=Items(data,"class").Select(x=>new Entry{Site=src.Site,Title=Read(x,"type_name"),Label="分类",TypeId=Read(x,"type_id"),Detail="饭太硬   /   "+src.Site.Name}).ToList();
  var films=PluginFilms(src.Site,data);
  if(films.Count==0&&(entries.Count==0||src.Site.Name=="瓜子"))films=PluginFilms(src.Site,await AndroidCall(src.Site,"recommend"));
  films.AddRange(entries);return films;
 }
 static async Task<List<Entry>> PluginEpisodes(Entry film){
  var detail=Items(await AndroidCall(film.Site,"detail",film.FilmId),"list").FirstOrDefault();
  if(detail==null)throw new Exception(film.Site.Name+" 未返回详情，当前没有可供 mpv 播放的分集。");
  var split=new[]{"$$$"};
  var flags=Read(detail,"vod_play_from").Split(split,StringSplitOptions.None);
  var lines=Read(detail,"vod_play_url").Split(split,StringSplitOptions.None);
  var entries=new List<Entry>();
  for(int i=0;i<lines.Length;i++){
   var flag=i<flags.Length?flags[i]:"";
   foreach(var pair in lines[i].Split('#')){
    if(String.IsNullOrWhiteSpace(pair))continue;
    int cut=pair.IndexOf('$');entries.Add(new Entry{Site=film.Site,Title=cut>0?pair.Substring(0,cut):"正片",Detail=film.Title+"   ·   "+flag,Label=flag,PlayId=pair.Substring(cut+1)});
   }
  }
  return entries;
 }
 static async Task<string> PluginStream(Entry ep){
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
  ep.UA=ep.Ref=null;ep.AcceptAll=ep.Icy=false;
  if(headers!=null)foreach(var item in headers){
   string val=Convert.ToString(item.Value);
   if(item.Key.Equals("Accept",StringComparison.OrdinalIgnoreCase)&&val=="*/*")ep.AcceptAll=true;
   if(item.Key.Equals("Icy-MetaData",StringComparison.OrdinalIgnoreCase)&&val=="1")ep.Icy=true;
   if(item.Key.Equals("User-Agent",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(val,@"\A[\x20-\x21\x23-\x5B\x5D-\x7E]{1,512}\z"))ep.UA=val;
   if(item.Key.Equals("Referer",StringComparison.OrdinalIgnoreCase)&&Media(Convert.ToString(item.Value)))ep.Ref=Convert.ToString(item.Value);
  }
  return url;
 }

 Process mirror;
 bool opening,closeAfterAndroid;
 int activeAndroid;
 async Task AndroidWatch(Entry ep,bool test=false){
  if(opening)return;
  string session=null;Exception failure=null;
  opening=true;activeAndroid++;
  bool pending=true;
  try{
   string directory=Path.Combine(root,"scrcpy-win64-v5.1");
   string exe=Path.Combine(directory,"scrcpy.exe");
   if(!File.Exists(exe))throw new Exception("尚未安装 Android 显示组件，请运行 android-display.ps1 后重新构建。");
   status.Text="Android 系统播放器正在加载 "+ep.Title;
   var result=await AndroidCall(ep.Site,test?"nativeWindowTest":"native",ep.PlayId,1,ep.Label);
   session=Read(result,"session");
   if(closeAfterAndroid)throw new OperationCanceledException();
   if(mirror!=null&&!mirror.HasExited)mirror.CloseMainWindow();
   var start=new ProcessStartInfo(exe,"-s emulator-5584 --force-adb-forward --no-clipboard-autosync --window-title=WinTVBox-Android --window-width=1024"+(test?" --time-limit=5":"")){
    WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
   start.EnvironmentVariables["ADB"]=Path.Combine(directory,"adb.exe");
   using(var proc=Process.Start(start)){
    mirror=proc;
    var output=proc.StandardOutput.ReadToEndAsync();var errors=proc.StandardError.ReadToEndAsync();
    status.Text="Android 系统播放   "+ep.Detail+"   "+ep.Title+"    ·    点击画面显示控制栏";
    opening=false;pending=false;
    await Task.Run(()=>proc.WaitForExit());
    string messages=(await output)+(await errors);
    if(mirror==proc)mirror=null;
    if(proc.ExitCode!=0||test&&!messages.Contains("Texture"))throw new Exception("Android 显示连接失败，请检查 WSL 的 ADB 连接。");
    if(test)Log("PASS Android MediaPlayer "+ep.Site.Name+" "+Read(result,"video")+" Windows display");
    if(mirror==null)status.Text="已关闭 Android 播放窗口。";
   }
  }catch(Exception ex){
   failure=ex;
   status.Text=ep.Site.Name+" · "+(ex.Message.Contains("-1004")?"Android 读取媒体失败，片源可能拒绝了请求。":ex.Message);
  }
  if(session!=null)try{await AndroidCall(ep.Site,"endNative",session);}catch(Exception){}
  if(pending)opening=false;
  activeAndroid--;
  if(closeAfterAndroid&&activeAndroid==0)w.Close();
  if(test&&failure!=null)throw failure;
 }
 async Task VerifyAndroid(string[] names){
  await Config();
  if(names.Length==0)names=new[]{"光影","糯米","瓜子","韩迷","文采","厂长"};
  foreach(var name in names){
   try{
    if(name=="直播"){
     list=await Load(sources.First(x=>x.Category==null),1);
     await Watch(list.First(),true);continue;
    }
    bool native=name.StartsWith("Android-");
    string provider=native?name.Substring(8):name;
    var src=sources.First(x=>x.Site!=null&&x.Site.Name==provider);
    var init=await AndroidCall(src.Site,"init");
    Log(name+" "+Read(init,"className")+" "+Read(init,"arch"));
    var home=await PluginLoad(src,1);
    var films=home.Where(x=>x.FilmId!=null).ToList();
    Log(name+" categories="+home.Count(x=>x.TypeId!=null)+" recommendations="+films.Count);
    if(films.Count==0&&home.Count>0)films=await PluginLoad(new Source{Site=src.Site,Category="pluginCategory",Url=home[0].TypeId},1);
    if(films.Count==0)films=await PluginLoad(new Source{Site=src.Site,Category="pluginSearch",Url="信号"},1);
    var film=films.First();
    list=await PluginEpisodes(film);
    Log(name+" "+film.Title+" items="+list.Count);
    var ep=list.First();
    if(native)await AndroidWatch(ep,true);else await Watch(ep,true);
    Log("PASS "+name+" "+film.Title+" "+ep.Title);
   }catch(Exception ex){Log("FAIL "+name+" "+ex.Message);}
  }
 }
}
