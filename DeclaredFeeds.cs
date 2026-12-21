using System;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // A type 3 declaration is only a data source here. Never execute the site's api or ext.
 static IEnumerable<string> EndpointFields(object field,int depth=0){
  if(field==null||depth>3)yield break;
  var map=field as D;
  if(map!=null){
   foreach(string key in new[]{"api","url","host","site","urls"}){
    object value;
    if(map.TryGetValue(key,out value))foreach(var item in EndpointFields(value,depth+1))yield return item;
   }
   yield break;
  }
  var sequence=field as System.Collections.IEnumerable;
  if(sequence!=null&&!(field is string)){
   foreach(var value in sequence.Cast<object>().Take(24))
    foreach(var item in EndpointFields(value,depth+1))yield return item;
   yield break;
  }
  string text=field as string;
  if(String.IsNullOrWhiteSpace(text)||text.Length>32768)yield break;
  text=text.Trim();
  if(depth==0&&Regex.IsMatch(text,@"^(?:eyJ|aHR0c|W3s|WyJ)")){
   try{text=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(text)).Trim();}
   catch(FormatException){text="";}
   catch(DecoderFallbackException){text="";}
  }
  if(text.StartsWith("{")||text.StartsWith("[")){
   object parsed=null;
   try{parsed=Json("{\"value\":"+text+"}")["value"];}
   catch(ArgumentException){}catch(InvalidOperationException){}
   foreach(var value in EndpointFields(parsed,depth+1))yield return value;
   yield break;
  }
  foreach(var part in Regex.Split(text,@"\s*[$,|;]\s*(?=https?://)|\s+(?=https?://)",RegexOptions.IgnoreCase).Take(24))
   yield return part.Trim();
 }
 static string FeedFormat(string url){
  if(!Media(url))return null;
  var uri=new Uri(url);
  if(uri.Fragment!=""||uri.HostNameType!=UriHostNameType.Dns||!uri.Host.Contains(".")||
     uri.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase))return null;
  string path=uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
  if(Regex.IsMatch(path,@"/(?:api\.php/provide/vod(?:/from/[\w-]+)?|inc/apijson\.php)$"))return "1";
  if(Regex.IsMatch(path,@"/(?:api\.php/provide/vod/at/xml|inc/api\.php)$"))return "0";
  return null;
 }
 static IEnumerable<string> DeclaredFeeds(string address,string api,D site){
  if(!api.StartsWith("csp_",StringComparison.OrdinalIgnoreCase)){
   var direct=AbsoluteUrl(address,api);
   if(FeedFormat(direct)!=null)yield return direct;
   yield break;
  }
  object field;
  if(!site.TryGetValue("ext",out field))yield break;
  foreach(var text in EndpointFields(field).Take(64)){
   if(!Regex.IsMatch(text,@"^(?:https?://|/[^/]|\.{1,2}/)",RegexOptions.IgnoreCase))continue;
   string link=AbsoluteUrl(address,text);
   if(FeedFormat(link)!=null)yield return link;
  }
 }
 static string RegisterFeed(ImportPlan plan,HashSet<string> used,HashSet<string> urls,D site,string name,string type,string link){
  if(link==""||name=="")return "地址或名称无效";
  if(!urls.Add(link))return "重复接口，已合并";
  string label=name;
  for(int n=2;!used.Add(label);n++)label=name+" ("+n+")";
  var item=new Catalog{Key=FileKey(type+"|"+link),Name=label,Api=link,Format=type,
   Searchable=Read(site,"searchable","1")!="0",Changeable=Read(site,"changeable","1")=="1"};
  var headers=new PlaybackHeaders();
  headers.Fields(site);item.Agent=headers.Agent;item.Referer=headers.Referer;
  plan.Feeds.Add(item);
  return (type=="0"?"XML":type=="1"?"JSON":"T4")+" 接口 · "+(item.Searchable?(item.Changeable?"搜索和换源":"仅搜索"):"仅浏览");
 }
 async Task CheckDeclared(){
  const string url="https://example.org/tv/config.json";
  const string first="https://bfzyapi.com/api.php/provide/vod/";
  const string next="https://api.dyttcj.com/api.php/provide/vod/";
  var encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"api\":\"../inc/api.php?token=sample\"}"));
  var sample=new List<D>{
   new D{{"type",3},{"api","csp_Example"},{"name","双接口"},{"ext",new D{{"urls",new object[]{first,new D{{"url",next}}}}}}},
   new D{{"type",3},{"api","csp_Example"},{"name","重复"},{"ext",first+"|"+next}},
   new D{{"type",3},{"api","csp_Other"},{"name","只浏览"},{"ext",encoded},{"searchable",0}},
   new D{{"type",3},{"api","csp_Other"},{"name","只搜索"},{"ext","{\"host\":\"/inc/apijson.php\"}"},{"changeable",0}},
   new D{{"type",3},{"api","./api.php/provide/vod/at/xml/"},{"name","XML"}},
   new D{{"type",3},{"api","./engine.js"},{"name","脚本"},{"ext",first}},
   new D{{"type",3},{"api","csp_Other"},{"name","普通主页"},{"ext","https://example.org/"}},
   new D{{"type",3},{"api","csp_Other"},{"name","无效"},{"ext","http://127.0.0.1/api.php/provide/vod/"}}
  };
  var plan=Scan(url,sample);
  if(plan.Feeds.Count!=5||plan.Unsupported!=3||plan.FeedRows!=4||plan.Feeds[2].Api!="https://example.org/inc/api.php?token=sample"||
    plan.Feeds[2].Searchable||plan.Feeds[3].Changeable||plan.Feeds[4].Format!="0")throw new Exception("扩展字段识别错误");
  Log("PASS 多接口、去重、相对路径、Base64、XML、搜索权限、拒绝脚本及无效地址");
  var original=sources;var savedCloud=cloudSites;var savedManual=manualSites;var savedList=list;
  try{
   sources=new List<Source>();AddCatalogs(plan);
   sources=sources.Where(s=>s.Site!=null&&plan.Feeds.Take(2).Contains(s.Site)).ToList();
   var providers=Providers("心诉",false).ToArray();
   if(providers.Length!=2||providers[0].Name==providers[1].Name)throw new Exception("扩展接口未进入换源");
   var hits=await Task.WhenAll(providers.Select(x=>FeedPage(x,1)));
   var film=GroupFilms(hits.SelectMany(x=>x).Where(x=>x.Title=="心诉").ToList(),"心诉").Single();
   if(film.Versions==null||film.Versions.Length!=2)throw new Exception("同片未聚合");
   var eps=await ReadFilm(film);
   var start=eps.First(e=>EpisodeKey(e.Title)=="集1");
   list=new List<Entry>{start};
   var deck=new Deck(this,start,true);
   try{
    await deck.Start(true,true,true);
    if(deck.Actual!=providers[1].Name)throw new Exception("扩展接口未切换");
    Log("PASS type 3 扩展接口聚合 心诉 第1集 模拟首源中断 -> "+deck.Actual+" 主窗播放");
   }finally{deck.Close();}
  }finally{sources=original;cloudSites=savedCloud;manualSites=savedManual;list=savedList;}
 }
}
