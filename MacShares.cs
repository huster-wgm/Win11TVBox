using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string KkMirror="https://tv.yydsys.top/";
 const string MacShareKey="mac-share-";
 static bool MacShare(Catalog site){return site!=null&&site.Key!=null&&site.Key.StartsWith(MacShareKey,StringComparison.Ordinal);}
 static bool WoggApi(string api){
  return api.Equals("csp_WoGGGuard",StringComparison.OrdinalIgnoreCase)||api.Equals("csp_WoGG",StringComparison.OrdinalIgnoreCase);
 }
 static string WoggSetting(string address){return "wogg-"+FileKey(address)+".txt";}
 static string WoggAddress(string value){
  return PanEndpoint(new D{{"ext",new D{{"siteUrl",value}}}});
 }
 static bool NeedsWoggAddress(D site){
  var ext=Field(site,"ext");
  return Read(ext,"siteUrl").Trim()==""&&Read(ext,"login")==""&&Read(ext,"searchApi")==""&&Read(ext,"host")==""&&!Read(site,"ext").Contains("$$$");
 }
 static string WoggRoot(D site,string fallback){
  var ext=Field(site,"ext");
  if(Read(ext,"siteUrl").Trim()!="")return PanEndpoint(site);
  if(Read(ext,"login")!=""||Read(ext,"searchApi")!=""||Read(ext,"host")!="")return null;
  // Legacy format contains local credential paths. Read only the separate public site field.
  var legacy=Read(site,"ext").Split(new[]{"$$$"},StringSplitOptions.None);
  if(legacy.Length>1)return WoggAddress(legacy[1]);
  return NeedsWoggAddress(site)?WoggAddress(fallback??""):null;
 }
 static string ShareMirror(string address,string api,D site){
  bool kk=api=="csp_KkSsGuard"||api=="csp_KkSs";
  if(!kk&&api!="csp_UuSsGuard"&&api!="csp_UuSs")return null;
  var ext=Field(site,"ext");
  if(Read(ext,"siteUrl")!="")return PanEndpoint(site);
  if(Read(ext,"host")!=""||Read(ext,"searchApi")!=""||Read(ext,"login")!=""||Read(site,"ext").StartsWith("http"))return null;
  return ConfigName(address)=="饭太硬"?(kk?KkMirror:UcOrigin):null;
 }
 static List<Entry> ShareTitles(Catalog site,string html){
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"<h3>\s*<a\s+href=""/index\.php/vod/detail/id/([0-9]{1,12})\.html""[^>]*>([^<]{1,220})</a>\s*</h3>",RegexOptions.IgnoreCase)){
   string id=m.Groups[1].Value,title=RoomText(m.Groups[2].Value);
   if(title==""||!seen.Add(id))continue;
   rows.Add(new Entry{Site=site,FilmId=id,Title=title,Label=site.Name,Detail="网盘分享   ·   查看资源"});
   if(rows.Count>=100)break;
  }
  if(site.Wogg&&rows.Count==0){
   foreach(Match m in Regex.Matches(html,@"<a\b[^>]{0,700}?\bhref\s*=\s*[""'](?<path>/(?:index\.php/)?vod(?:detail|play)/(?<id>[0-9]{1,12})(?:-1-1)?\.html)[""'](?<attrs>[^>]{0,700})>(?<body>[\s\S]{0,900}?)</a>",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1))){
    string id=m.Groups["id"].Value,path=m.Groups["path"].Value;
    if(seen.Contains(id))continue;
    string title=RoomText(Regex.Match(m.Value,@"\btitle=[""']([^""']{1,220})[""']",RegexOptions.IgnoreCase).Groups[1].Value);
    if(title=="")title=SixText(m.Groups["body"].Value);
    if(title==""||title.Length>220)continue;
    seen.Add(id);
    string detail=(path.StartsWith("/index.php/")?"index.php/":"")+"voddetail/"+id+".html";
    rows.Add(new Entry{Site=site,FilmId=id,SharePath=detail,Title=title,Label=site.Name,Detail="网盘分享   ·   查看资源"});
    if(rows.Count>=100)break;
   }
  }
  if(rows.Count==0&&!html.Contains("mac_total")&&!(site.Wogg&&html.Contains("没有找到")))throw new IOException("未收到网盘搜索页");
  return rows;
 }
 static async Task<byte[]> WoggFetch(Catalog site,string path,CancellationToken stop,bool tryClassic=false){
  using(var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,site.PanRoot+path)){
   req.Headers.Add("User-Agent",desktop);
   using(var response=await shareClient.SendAsync(req,stop)){
    if(tryClassic&&response.StatusCode==HttpStatusCode.NotFound)return null;
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsByteArrayAsync();
   }
  }
 }
 static async Task<List<Entry>> MacSharePage(Source src,int page,CancellationToken stop){
  string term=Uri.EscapeDataString(src.Url);
  string path=page==1?"search.html?wd="+term:"search/page/"+page+"/wd/"+term+".html";
  byte[] data;
  if(src.Site.Wogg){
   string compact="index.php/vodsearch/---------"+(page==1?"":page.ToString())+"----.html?wd="+term;
   data=src.Site.ClassicSearch?null:await WoggFetch(src.Site,compact,stop,page==1);
   if(data==null){
    data=await WoggFetch(src.Site,"index.php/vod/"+path,stop);
    src.Site.ClassicSearch=true;
   }
  }else data=await SharePageBytes(src.Site,"index.php/vod/"+path,stop);
  stop.ThrowIfCancellationRequested();
  var html=Encoding.UTF8.GetString(data);
  var rows=ShareTitles(src.Site,html);
  int count;
  var total=Regex.Match(html,@"mac_total[""']\)\.text\(['""](\d{1,8})['""]\)");
  src.MoreShares=rows.Count>0&&(!Int32.TryParse(total.Groups[1].Value,out count)||page*10<count);
  return rows;
 }
 static List<Entry> ShareLinks(Catalog site,string html){
  var result=new List<Entry>();
  var seen=new HashSet<string>();
  string pattern=site.Wogg?@"\s(?:data-clipboard-text|href|data-url)=[""']([^""']{1,2048})[""']":@"\sdata-clipboard-text=""([^""]{1,2048})""";
  foreach(Match m in Regex.Matches(html,pattern,RegexOptions.IgnoreCase)){
   var url=WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
   var row=new D{{"url",url}};
   string label=null;
   for(int i=0;i<panLabels.Length;i++)if(PanLink(row,i)!=null){label=panLabels[i];break;}
   if(Regex.IsMatch(url,@"\Ahttps://pan\.xunlei\.com/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z"))label="迅雷";
   if(label==null||!seen.Add(url))continue;
   result.Add(new Entry{Site=site,Title=label+"网盘",Label=label,ShareLink=url,
    Detail=ManualShare(site)?url:new Uri(url).Host+(url.Contains("?pwd=")?"   ·   含提取码":"")});
   if(result.Count>=80)break;
  }
  return result;
 }
 static Task<List<Entry>> MacShareDetail(Entry film){
  // One pending request per visible result. Keep successful details for this list only.
  var pending=film.ShareRequest;
  if(pending==null||pending.IsFaulted||pending.IsCanceled||
     (pending.Status==TaskStatus.RanToCompletion&&pending.Result.Count==0))
   film.ShareRequest=FetchShareDetail(film);
  return film.ShareRequest;
 }
 static async Task<List<Entry>> FetchShareDetail(Entry film){
  if(!Regex.IsMatch(film.FilmId,@"\A[0-9]{1,12}\z"))throw new IOException("无效资源编号");
  var path="index.php/vod/detail/id/"+film.FilmId+".html";
  if(film.Site.Wogg){
   if(film.SharePath=="index.php/voddetail/"+film.FilmId+".html"||film.SharePath=="voddetail/"+film.FilmId+".html")path=film.SharePath;
   return ShareLinks(film.Site,Encoding.UTF8.GetString(await WoggFetch(film.Site,path,CancellationToken.None)));
  }
  return ShareLinks(film.Site,Encoding.UTF8.GetString(await SharePageBytes(film.Site,path,CancellationToken.None)));
 }
 static async Task CheckWogg(){
  var ext=new D{{"Cloud-drive","tvfan/Cloud-drive.txt"}};
  var row=new D{{"type",3},{"key","玩偶"},{"api","csp_WoGGGuard"},{"ext",ext}};
  var sites=new List<D>{row};
  if(Scan(DefaultAddress,sites,"").Resources.Any()||!NeedsWoggAddress(row))throw new IOException("缺少玩偶站点时误启用");
  foreach(var invalid in new[]{"http://example.org/","https://127.0.0.1/","https://a.local/","https://example.org/?id=1","https://user@example.org/"})
   if(WoggAddress(invalid)!=null)throw new IOException("未拒绝无效站点");
  var site=Scan(DefaultAddress,sites,KkMirror).Resources.Single();
  if(!site.Wogg||!site.Cloud||!MacShare(site)||site.Changeable||!site.Searchable)throw new IOException("玩偶资源分类错误");
  ext["siteUrl"]="https://example.org";
  if(Scan(DefaultAddress,sites,KkMirror).Resources.Single().PanRoot!="https://example.org/"||NeedsWoggAddress(row))throw new IOException("未优先使用订阅站点");
  ext["login"]="required";
  if(Scan(DefaultAddress,sites,KkMirror).Resources.Any())throw new IOException("误接入登录站点");
  row["api"]="csp_Wogg";row["ext"]="local-file$$$https://example.org/$$$弹";
  if(Scan(DefaultAddress,sites,KkMirror).Resources.Single().PanRoot!="https://example.org/")throw new IOException("旧版站点识别错误");
  string html="<a href='/index.php/vodplay/17-1-1.html' title='甲&amp;乙'><img></a><a href='/voddetail/17.html'>重复</a><a href='https://example.org/voddetail/1.html'>异站</a>";
  var card=ShareTitles(site,html).Single();
  if(card.SharePath!="index.php/voddetail/17.html"||card.Title!="甲&乙")throw new IOException("玩偶详情解析错误");
  if(ShareLinks(site,"<a href='https://pan.quark.cn/s/test'></a><div data-url='https://pan.quark.cn/s/test'></div><a href='https://pan.quark.cn.example.org/s/test'>").Count!=1)
   throw new IOException("玩偶链接过滤错误");
  Log("PASS 玩偶配置缺省、站点优先级、旧版声明、详情路径和分享链接过滤");
  var request=new Source{Site=site,Url="仙逆"};
  var hits=await PanPage(request,1,CancellationToken.None);
  var links=await ShareRows(hits.First(x=>x.Title.Contains("仙逆")));
  if(links.Count==0)throw new IOException("兼容站点未返回分享链接");
  Log("PASS 玩偶适配器在抠搜兼容站点检索 "+hits.Count+" 条，首个匹配项含 "+links.Count+" 条分享，未验证玩偶原站");
 }
 static async Task CheckMacShares(){
  var fixture=new D{{"type",3},{"key","样例"},{"api","csp_UuSsGuard"},{"searchable",0},{"changeable",1},{"ext",new D{{"siteUrl","https://resource.example.org/"}}}};
  var plan=Scan("https://example.org/tv",new List<D>{fixture});
  var item=plan.Resources.Single();
  if(!MacShare(item)||item.Searchable||!item.Cloud||item.Changeable||item.PanRoot!="https://resource.example.org/")throw new Exception("镜像配置映射错误");
  fixture.Remove("ext");
  if(Scan("https://example.org/tv",new List<D>{fixture}).Resources.Any())throw new Exception("缺少镜像时误用其他站点");
  var site=new Catalog{Key=MacShareKey+"test",Name="抠搜",PanRoot=KkMirror,Cloud=true,Changeable=false};
  string a="<h3><a href=\"/index.php/vod/detail/id/27.html\">甲</a></h3>";
  if(ShareTitles(site,a+a+a.Replace("27","../28")).Count!=1)throw new Exception("网盘编号校验错误");
  var html=String.Join("",new[]{"https://pan.quark.cn/s/demo","https://pan.quark.cn/s/demo","https://pan.quark.cn.example.org/s/a",
   "https://pan.xunlei.com/s/demo?pwd=1234","https://drive.uc.cn/s/demo?redirect=evil","javascript:void(0)"}
   .Select(url=>"<a data-clipboard-text=\""+url+"\">"));
  if(ShareLinks(site,html).Count!=2)throw new Exception("分享链接过滤错误");
  var src=new Source{Site=site,Url="唐"};
  var p1=await MacSharePage(src,1,CancellationToken.None);
  var p2=await MacSharePage(src,2,CancellationToken.None);
  if(p1.Count==0||p2.Count==0||p1.Select(x=>x.FilmId).Intersect(p2.Select(x=>x.FilmId)).Any())throw new Exception("网盘分页错误");
  Log("PASS 抠搜链接过滤、编号去重和两页检索 "+p1.Count+" / "+p2.Count);
 }
}
