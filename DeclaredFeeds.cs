using System;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // A type 3 declaration is only a data source here. Never execute the site's api or ext.
 sealed class FeedEndpoint {
  public string Url,Name;
  public PlaybackHeaders Headers;
  public bool Searchable,Changeable;
  public FeedEndpoint(D row,FeedEndpoint parent=null){
   Headers=parent==null?new PlaybackHeaders():parent.Headers.Copy();
   Headers.Fields(row);
   Searchable=(parent==null||parent.Searchable)&&Read(row,"searchable","1")!="0";
   Changeable=(parent==null||parent.Changeable)&&Read(row,"changeable","1")=="1";
   Name=parent==null?null:parent.Name;
   string title=Read(row,"name").Trim();
   if(parent!=null&&title.Length>0&&title.Length<=40&&!title.Any(Char.IsControl))Name=title;
  }
  public FeedEndpoint At(string url){
   var copy=(FeedEndpoint)MemberwiseClone();copy.Url=url;return copy;
  }
  public D Settings(){
   return new D{{"ua",Headers.Agent},{"referer",Headers.Referer},{"searchable",Searchable?1:0},{"changeable",Changeable?1:0}};
  }
 }
 static IEnumerable<FeedEndpoint> EndpointFields(object field,FeedEndpoint options,int depth=0){
  if(field==null||depth>3)yield break;
  var map=field as D;
  if(map!=null){
   var nested=new FeedEndpoint(map,options);
   foreach(string key in new[]{"api","url","host","site","urls","lines","sites","siteUrl"}){
    object value;
    if(map.TryGetValue(key,out value))foreach(var item in EndpointFields(value,nested,depth+1))yield return item;
   }
   yield break;
  }
  var sequence=field as System.Collections.IEnumerable;
  if(sequence!=null&&!(field is string)){
   foreach(var value in sequence.Cast<object>().Take(24))
    foreach(var item in EndpointFields(value,options,depth+1))yield return item;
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
   foreach(var value in EndpointFields(parsed,options,depth+1))yield return value;
   yield break;
  }
  foreach(var part in Regex.Split(text,@"\s*[$,|;]\s*(?=https?://)|\s+(?=https?://)",RegexOptions.IgnoreCase).Take(24))
   yield return options.At(part.Trim());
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
 static IEnumerable<FeedEndpoint> DeclaredFeeds(string address,string api,D site){
  var options=new FeedEndpoint(site);
  if(!api.StartsWith("csp_",StringComparison.OrdinalIgnoreCase)){
   var direct=AbsoluteUrl(address,api);
   if(FeedFormat(direct)!=null)yield return options.At(direct);
   yield break;
  }
  object field;
  if(!site.TryGetValue("ext",out field))yield break;
  var seen=new HashSet<string>(StringComparer.Ordinal);
  foreach(var endpoint in EndpointFields(field,options).Take(64)){
   string text=endpoint.Url;
   if(!Regex.IsMatch(text,@"^(?:https?://|/[^/]|\.{1,2}/)",RegexOptions.IgnoreCase))continue;
   string link=AbsoluteUrl(address,text);
   if(FeedFormat(link)!=null&&seen.Add(link))yield return endpoint.At(link);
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
  var nested=Json(@"{'name':'多线','type':3,'api':'csp_Demo','ua':'Default/1','changeable':0,
   'ext':{'headers':{'Referer':'https://example.org/','Cookie':'private'},'lines':[
    {'name':'甲','siteUrl':'https://example.org/inc/apijson.php','ua':'First/1','changeable':1},
    {'name':'乙','url':'https://example.org/inc/api.php','searchable':0}]}}");
  var variants=new List<D>{nested};
  var typed=Scan(url,variants).Feeds;
  var imported=ParseSupplements(SupplementJson(variants));
  var restored=new ImportPlan();
  AddSupplements(restored,ParseSupplements(SupplementJson(imported)));
  if(restored.Feeds.Count!=2||restored.Feeds.Any(x=>x.LineGroup!="补充 · 多线"||x.Changeable)||restored.Feeds[1].Searchable)
   throw new Exception("补充线路分组或权限未保留");
  if(typed.Count!=2||typed.Any(x=>x.Changeable||x.Referer!="https://example.org/")||
     typed[0].Agent!="First/1"||typed[1].Agent!="Default/1"||!typed[0].Searchable||typed[1].Searchable||
     imported.Count!=2||Read(imported[0],"name")!="多线 · 甲"||Read(imported[1],"ua")!="Default/1"||
     Read(imported[0],"changeable")!="0"||Read(imported[1],"searchable")!="0"||SupplementJson(imported).Contains("private"))
   throw new Exception("嵌套线路设置未保留");
  var fixture=Json(@"{'list':[{'vod_name':'样例','vod_id':'7','vod_play_url':'1$https://example.org/1.m3u8','cookie':'private'},
    {'vod_name':'外链','vod_id':'8','vod_play_url':'1$https://example.org/page'}]}");
  var cards=CatalogFilms(typed[0],fixture);
  AttachFeedDetails(cards,fixture);
  if(cards[0].NativeRow==null||cards[0].NativeRow.ContainsKey("cookie")||cards[1].NativeRow!=null||
     (await ReadFilm(cards[0])).Single().PlayId!="https://example.org/1.m3u8")throw new Exception("详情复用错误");
  var xml=XmlFeed("<rss><list><video><id>7</id><name>同编号</name><dl><dd flag='线路乙'>1$https://example.org/b.mp4</dd></dl></video></list></rss>");
  var video=CatalogFilms(typed[1],xml);
  AttachFeedDetails(video,xml);
  if(video[0].NativeRow==null||(await ReadFilm(video[0])).Single().PlayId!="https://example.org/b.mp4")throw new Exception("XML 同编号串源");
  var duplicate=Items(xml,"list").Single();
  xml["list"]=new[]{duplicate,duplicate};
  video=CatalogFilms(typed[1],xml);AttachFeedDetails(video,xml);
  if(video.Any(x=>x.NativeRow!=null))throw new Exception("重复编号误用分集");
  Log("PASS 嵌套线路参数、上级限制、本地导入、JSON 和 XML 内存分集复用及重复编号隔离");
  var plan=Scan(url,sample);
  if(plan.Feeds.Count!=5||plan.Unsupported!=3||plan.FeedRows!=4||plan.Feeds[2].Api!="https://example.org/inc/api.php?token=sample"||
    plan.Feeds[2].Searchable||plan.Feeds[3].Changeable||plan.Feeds[4].Format!="0")throw new Exception("扩展字段识别错误");
  Log("PASS 多接口、去重、相对路径、Base64、XML、搜索权限、拒绝脚本及无效地址");
  var original=sources;var savedCloud=cloudSites;var savedManual=manualSites;var savedList=list;
  try{
   sources=new List<Source>();AddCatalogs(plan);
   sources=sources.Where(s=>s.Site!=null&&plan.Feeds.Take(2).Contains(s.Site)).ToList();
   if(VodNavigation().Count!=1||sources.Any(x=>x.Site.LineGroup!="双接口"))throw new Exception("多线路侧栏重复");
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
