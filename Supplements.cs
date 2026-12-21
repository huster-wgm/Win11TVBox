using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 static string SupplementKey(string address){return "feeds-"+FileKey(address);}
 static string FeedIdentity(string url){
  var uri=new Uri(url);
  return uri.GetLeftPart(UriPartial.Path).TrimEnd('/')+uri.Query;
 }
 static bool ExtraEndpoint(string link){
  if(link.Length>2048||!Media(link))return false;
  var url=new Uri(link);
  return url.Scheme=="https"&&url.IsDefaultPort&&url.Fragment==""&&url.HostNameType==UriHostNameType.Dns&&
   url.Host.Contains(".")&&!Regex.IsMatch(url.Host.TrimEnd('.'),@"\.(local|invalid|localhost|internal|lan)$",RegexOptions.IgnoreCase)&&
   !Regex.IsMatch(url.AbsolutePath,@"\.(js|jar|exe|dll|apk)$",RegexOptions.IgnoreCase);
 }
 static List<D> ParseSupplements(string json){
  var root=Json(Regex.Replace(json.TrimStart('\uFEFF'),@"(?m)^\s*//.*$",""));
  var rows=new List<D>();
  foreach(var site in Items(root,"sites").Take(1000)){
   string name=Read(site,"name",Read(site,"key")).Trim(),api=Read(site,"api").Trim(),type=Read(site,"type");
   if(name.Length==0||name.Length>80||name.Any(Char.IsControl))continue;
   if(type!="0"&&type!="1"&&type!="4"&&type!="3")continue;
   var links=type=="3"?DeclaredFeeds("https://relative.invalid/",api,site).Take(8):new[]{api};
   var headers=new PlaybackHeaders();headers.Fields(site);
   foreach(string url in links){
    if(!ExtraEndpoint(url))continue;
    rows.Add(new D{{"name",name},{"type",type=="3"?FeedFormat(url):type},{"api",url},
     {"searchable",Read(site,"searchable","1")=="0"?0:1},{"changeable",Read(site,"changeable","1")=="1"?1:0},
     {"ua",headers.Agent},{"referer",headers.Referer}});
    if(rows.Count>200)throw new IOException("单次最多补充 200 个接口");
   }
  }
  return rows;
 }
 static string SupplementJson(List<D> sites){
  return new JavaScriptSerializer{MaxJsonLength=8000000}.Serialize(new{sites=sites});
 }
 static List<D> SavedSupplements(string address){
  var text=CachedText(SupplementKey(address),5256000);
  if(!String.IsNullOrEmpty(text))try{return ParseSupplements(text);}catch(Exception){}
  return new List<D>();
 }
 static List<D> AddSupplements(ImportPlan plan,IEnumerable<D> rows){
  var all=plan.Resources.Concat(plan.Feeds).ToList();
  var apis=new HashSet<string>(all.Where(x=>!String.IsNullOrEmpty(x.Api)&&Media(x.Api)).Select(x=>FeedIdentity(x.Api)));
  foreach(string line in new[]{"gy","nl","ff","lz","hj"})apis.Add(FeedIdentity(BuiltinApi(line)));
  var used=new HashSet<string>(all.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
  var urls=new HashSet<string>();
  var added=new List<D>();
  foreach(var row in rows){
   string api=Read(row,"api");
   if(!apis.Add(FeedIdentity(api)))continue;
   var label="补充 · "+Read(row,"name");
   var info=RegisterFeed(plan,used,urls,row,label,Read(row,"type"),api);
   plan.Details.Add(plan.Feeds.Last().Name+"   /   "+new Uri(api).IdnHost+"   ·   "+info);
   added.Add(row);
  }
  return added;
 }
 static List<D> ReadSupplementFiles(string[] files){
  var rows=new List<D>();
  long size=0;
  foreach(string path in files){
   if(!Regex.IsMatch(path,@"^[a-zA-Z]:\\")||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
    throw new IOException("请选择本地 JSON 文件");
   using(var stream=File.OpenRead(path)){
    size+=stream.Length;
    if(size>8000000)throw new IOException("文件总大小不能超过 8 MB");
    using(var reader=new StreamReader(stream,new UTF8Encoding(false,true)))rows.AddRange(ParseSupplements(reader.ReadToEnd()));
   }
   if(rows.Count>200)throw new IOException("单次最多补充 200 个接口");
  }
  return rows;
 }
 async Task CheckSupplements(){
  const string a="https://hhzyapi.com/api.php/provide/vod/";
  const string b="https://huyazy.net/api.php/provide/vod/";
  var sample=SupplementJson(new List<D>{
   new D{{"type",1},{"name","线路"},{"api",a},{"cookie","private"}},
   new D{{"type",3},{"name","线路"},{"api","csp_Demo"},{"ext",new D{{"siteUrl","https://example.org/"},{"urls",new[]{b,a.TrimEnd('/')}}}}},
   new D{{"type",1},{"name","重复光影"},{"api",BuiltinApi("gy")}},
   new D{{"type",0},{"name","浏览"},{"api","https://example.org/xml"},{"searchable",0}},
   new D{{"type",4},{"name","搜索"},{"api","https://example.org/t4"},{"changeable",0}},
   new D{{"type",4},{"name","拒绝"},{"api","https://127.0.0.1/t4"}},
   new D{{"type",3},{"name","脚本"},{"api","https://example.org/script.js"}},
   new D{{"type",1},{"name","相对"},{"api","./vod"}}});
  var rows=ParseSupplements(sample);
  var plan=Scan(DefaultAddress,new List<D>());
  var accepted=AddSupplements(plan,rows);
  if(rows.Count!=6||accepted.Count!=4||plan.Feeds.Count!=4||plan.Feeds.Select(x=>x.Name).Distinct().Count()!=4||
     SupplementJson(accepted).Contains("private")||ParseSupplements(SupplementJson(accepted)).Count!=4||
     AddSupplements(plan,rows).Count!=0||SupplementKey(DefaultAddress)==SupplementKey(MirrorAddress))throw new IOException("补充接口隔离或去重错误");
  var before=CachedText(SupplementKey(configUrl),5256000);
  var path=Path.Combine(root,"test-feeds-"+Guid.NewGuid().ToString("N")+".json");
  try{
   File.WriteAllText(path,sample,Encoding.UTF8);
   var dialog=CheckSupplementDialog();
   Settings(()=>ReadSupplementFiles(new[]{path}));await dialog;
  }finally{File.Delete(path);}
  if(before!=CachedText(SupplementKey(configUrl),5256000))throw new IOException("取消后补充片库改变");
  Log("PASS 跨配置隔离、标准接口、过滤脚本、内置去重、同名区分、清空和取消");
  var prior=sources;var cloud=cloudSites;var manual=manualSites;var old=list;var enabled=autoSwitch;
  try{
   sources=new List<Source>();AddCatalogs(plan);autoSwitch=true;
   sources=sources.Where(x=>plan.Feeds.Contains(x.Site)).ToList();
   var providers=Providers("仙逆",false).ToList();
   if(providers.Count!=2||Providers("仙逆",true).Count(x=>x.Site!=null)!=3)throw new IOException("补充来源权限错误");
   var hits=await Task.WhenAll(providers.Select(x=>FeedPage(x,1)));
   var editions=GroupFilms(hits.SelectMany(x=>x).Where(x=>x.Title=="仙逆").ToList(),"仙逆");
   Log("补充片库 仙逆 "+String.Join("、",editions.Select(x=>x.Year+" 年 "+(x.Versions==null?1:x.Versions.Length)+" 源")));
   var film=editions.Single(x=>x.Year=="2023");
   if(film.Versions==null||film.Versions.Length!=2)throw new IOException("补充片库未聚合");
   list=await ReadFilm(film.Versions[0]);
   var start=list.First(x=>EpisodeKey(x.Title)=="集2");
   list=new List<Entry>{start};
   var deck=new Deck(this,start,true);
   try{
    await deck.Start(true,true,true);
    if(deck.Actual!=film.Versions[1].Site.Name)throw new IOException("补充片库未换源");
    Log("PASS 补充来源聚合，模拟首源失效，主窗口实播 "+deck.Actual);
   }finally{deck.Close();}
  }finally{sources=prior;cloudSites=cloud;manualSites=manual;list=old;autoSwitch=enabled;}
 }
 async Task CheckSupplementDialog(){
  await Task.Delay(300);
  var win=w.OwnedWindows.Cast<Window>().First();
  try{
   var probe=(Button)win.FindName("probe");var add=(Button)win.FindName("addFeeds");
   var clear=(Button)win.FindName("clearFeeds");var report=(TextBox)win.FindName("report");
   ((ComboBox)win.FindName("presets")).SelectedIndex=0;
   probe.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   while(!probe.IsEnabled)await Task.Delay(100);
   if(!add.IsEnabled)throw new IOException("补充入口不可用");
   clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   while(!add.IsEnabled)await Task.Delay(100);
   if(!clear.IsEnabled||!report.Text.Contains("补充 · 浏览")||report.Text.Contains("private"))throw new IOException("补充预览错误");
   await Task.Delay(300);Capture(win,"supplements.png");
   clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(clear.IsEnabled||report.Text.Contains("补充 · 浏览"))throw new IOException("补充清空错误");
  }finally{win.Close();}
 }
}
