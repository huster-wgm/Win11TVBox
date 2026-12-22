using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

partial class TV {
 const string BtRoot="https://www.bttwo.life",DmRoot="https://dmbus.cc";
 static bool IsWebVod(Catalog site){return site!=null&&(site.Key=="bttwoo"||site.Key=="dm84");}
 static string WebAttr(string html,string key){
  return WebUtility.HtmlDecode(Regex.Match(html,"(?:^|\\s)"+key+"=\"([^\"]{0,2048})\"").Groups[1].Value);
 }
 static Task<string> WebText(bool bt,string path,CancellationToken stop=default(CancellationToken)){
  return FetchWebText((bt?BtRoot:DmRoot)+path,bt?"比特":"巴士动漫",stop);
 }
 static async Task<string> FetchWebText(string url,string name,CancellationToken stop){
  for(int attempt=0;;attempt++){
   using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop))
   using(var request=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,url)){
    stop.ThrowIfCancellationRequested();timeout.CancelAfter(attempt==0?5500:6000);
    request.Headers.Add("User-Agent",desktop);
    if(attempt!=0)request.Headers.ConnectionClose=true;
    System.Net.Http.HttpResponseMessage response;
    try{response=await http.SendAsync(request,timeout.Token).ConfigureAwait(false);}
    catch(TaskCanceledException){stop.ThrowIfCancellationRequested();if(attempt==0)continue;throw new IOException(name+" 片库连接超时");}
    catch(System.Net.Http.HttpRequestException){if(attempt==0)continue;throw;}
    using(response){
     response.EnsureSuccessStatusCode();
     return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
    }
   }
  }
 }
 // Keep only parsed catalogue rows. Playback always obtains a fresh URL.
 static List<Entry> RecallWeb(Catalog site,string path){
  lock(site.WebCache){
   Tuple<DateTime,List<Entry>> cached;
   return site.WebCache.TryGetValue(path,out cached)&&cached.Item1>DateTime.UtcNow?
    cached.Item2.Select(x=>x.CopyWebRow()).ToList():null;
  }
 }
 static List<Entry> SaveWeb(Catalog site,string path,List<Entry> entries){
  if(entries.Count>0)lock(site.WebCache){
   if(site.WebCache.Count>=8)site.WebCache.Remove(site.WebCache.OrderBy(x=>x.Value.Item1).First().Key);
   site.WebCache[path]=Tuple.Create(DateTime.UtcNow.AddMinutes(3),entries.Select(x=>x.CopyWebRow()).ToList());
  }
  return entries;
 }
 static async Task<List<Entry>> WebPage(Source src,int page,CancellationToken stop=default(CancellationToken)){
  var site=src.Site;
  bool bt=site.Key=="bttwoo",home=src.Category=="catalog",search=src.Category=="catalogSearch";
  var rows=new List<Entry>();
  string path="/";
  if(home){
   if(page!=1)return rows;
   var labels=bt?new[]{"电影","电视剧","动漫"}:new[]{"国漫","日漫","欧美动漫","电影"};
   for(int i=0;i<labels.Length;i++)rows.Add(new Entry{Site=site,TypeId=(i+1).ToString(),Title=labels[i],Label="分类",Detail=site.Name});
  }else if(search){
   if(bt&&page!=1)return rows;
   string term=Uri.EscapeDataString(src.Url);
   path=bt?"/search?q="+term:page==1?"/s----------.html?wd="+term:"/s-"+term+"---------"+page+".html";
  }else{
   if(!Regex.IsMatch(src.Url,bt?"^[123]$":"^[1-4]$"))throw new IOException("未识别的分类");
   path=bt?"/filter?classify="+src.Url+"&page="+page:"/show-"+src.Url+"--time----"+page+".html";
  }
  var cached=RecallWeb(site,path);
  if(cached!=null)return cached;
  var html=await WebText(bt,path,stop).ConfigureAwait(false);
  int lastPage=home||bt&&search?1:0;
  if(!bt&&!home)Int32.TryParse(Regex.Match(html,@"href=""/(?:s-|show-)[^""]{1,1200}?-(\d{1,6})\.html"">\s*尾页").Groups[1].Value,out lastPage);
  var starts=Regex.Matches(html,bt?(search?"<div class=\"group relative\"":"data-vod-id=\"[a-zA-Z0-9_-]+\""):"<div class=\"item\"");
  var ids=new HashSet<string>();
  for(int i=0;i<starts.Count;i++){
   int from=starts[i].Index,to=i+1<starts.Count?starts[i+1].Index:html.Length;
   string card=html.Substring(from,Math.Min(to-from,bt?9000:2000));
   if(bt&&Regex.IsMatch(card,@">\s*VIP\s*<"))continue;
   string id=Regex.Match(card,bt?"href=\"(/play/[a-zA-Z0-9_-]+)\"":"href=\"(/v/[0-9]+\\.html)\"").Groups[1].Value;
   if(id==""||!ids.Add(id))continue;
   string title=bt?WebAttr(card,"alt"):RoomText(Regex.Match(card,"<a class=\"title\"[^>]*>([^<]+)").Groups[1].Value);
   if(String.IsNullOrWhiteSpace(title))continue;
   string image=WebAttr(card,bt?"data-src":"data-bg");
   if(image.StartsWith("http://p.qpic.cn/"))image="https"+image.Substring(4);
   string detail=RoomText(Regex.Match(card,bt?"<span class=\"text-(?:right|text-muted)[^\"]*\">([^<]+)":"<span class=\"desc\">([^<]+)").Groups[1].Value);
   rows.Add(new Entry{LastPage=lastPage,Site=site,Title=title.Trim(),FilmId=id,Label=site.Name,Detail=detail,Image=image.StartsWith("https://")&&Media(image)?image:null});
  }
  if(!search&&page==1&&!rows.Any(x=>x.FilmId!=null))throw new IOException(site.Name+" 未返回片单");
  return SaveWeb(site,path,rows);
 }
 static bool WebPath(bool bt,string path,bool episode){
  return Regex.IsMatch(path??"",bt?@"\A/play/[a-zA-Z0-9_-]{1,128}\z":episode?@"\A/p/\d+-\d+-\d+\.html\z":@"\A/v/\d+\.html\z");
 }
 static async Task<List<Entry>> WebEpisodes(Entry film,CancellationToken stop=default(CancellationToken)){
  bool bt=film.Site.Key=="bttwoo";
  if(!WebPath(bt,film.FilmId,false))throw new IOException("无效节目地址");
  var cached=RecallWeb(film.Site,film.FilmId);
  if(cached!=null)return cached;
  string html=await WebText(bt,film.FilmId,stop).ConfigureAwait(false);
  var episodes=new List<Entry>();
  var seen=new HashSet<string>();
  string pattern=bt?"<a href=\"(/play/[a-zA-Z0-9_-]+)\"[^<]{1,650}?data-line=\"([0-9]+)\"[^<]{0,1500}>(?:(?!</a>)[\\s\\S]){0,1300}?<span x-show=\"!isEpisodeActive[^\"]*\">([^<]{1,140})</span>":
    "<a href=\"(/p/"+Regex.Match(film.FilmId,@"\d+").Value+"-([0-9]+)-[0-9]+\\.html)\">([^<]{1,140})</a>";
  foreach(Match m in Regex.Matches(html,pattern)){
   string id=m.Groups[1].Value,line="线路"+m.Groups[2].Value,title=RoomText(m.Groups[3].Value);
   if(title==""||!seen.Add(id))continue;
   episodes.Add(new Entry{Site=film.Site,Series=film.Title,Year=film.Year,Label=line,Title=title,
    Detail=film.Title+"   ·   "+line,PlayId=id});
  }
  if(episodes.Count==0)throw new IOException(film.Site.Name+" 未返回可播放的分集");
  // The last number in a URL can be a position within a line, not an episode number.
  return SaveWeb(film.Site,film.FilmId,episodes.GroupBy(e=>e.Label).SelectMany(g=>g.OrderBy(e=>{
   int n;return Int32.TryParse(e.Title,out n)?n:Int32.MaxValue;
  })).ToList());
 }
 static async Task StartWebMedia(SiteParser parser){
  try{
   await parser.web.ExecuteScriptAsync(@"(()=>{
    const v=document.querySelector('video');
    if(v&&v.paused&&!v.dataset.started){v.dataset.started='1';v.muted=true;v.play().catch(()=>{})}
   })()");
  }catch(Exception){ /* navigation or disposal may interrupt this optional play request */ }
 }
 sealed class WebMedia {
  public string Url;
  public bool Manifest;
 }
 async Task<WebMedia> WebVideo(Entry ep,Func<bool> cancelled,bool test){
  var origin=ep.Site.Key=="bttwoo"?BtRoot:DmRoot;
  if(!WebPath(origin==BtRoot,ep.PlayId,true))throw new IOException("无效分集地址");
  var parser=new SiteParser(this);
  try{
   await parser.Start(origin);
   var core=parser.web.CoreWebView2;
   var found=new TaskCompletionSource<WebMedia>(TaskCreationOptions.RunContinuationsAsynchronously);
   core.WebResourceResponseReceived+=(sender,e)=>{
    if(parser.closed||found.Task.IsCompleted||cancelled())return;
    string url=e.Request.Uri;
    if(!Media(url))return;
    var u=new Uri(url);
    if(u.Scheme!="https"||!Regex.IsMatch(u.Host,@"\.(douyinbyte\.com|gtimg\.com|hhplayer\.com)$",RegexOptions.IgnoreCase))return;
    var mime=e.Response.Headers.Contains("Content-Type")?e.Response.Headers.GetHeader("Content-Type").Split(';')[0]:"";
    if(!Regex.IsMatch(mime,@"^(?:application/(?:vnd\.apple\.mpegurl|x-mpegurl)|video/mp4)$",RegexOptions.IgnoreCase)&&
       !Regex.IsMatch(u.AbsolutePath,@"\.(m3u8|mp4)$",RegexOptions.IgnoreCase))return;
    if(test)Log("页面媒体 "+u.Host+" "+mime+" "+e.Response.StatusCode+" "+u.Scheme);
    if(e.Response.StatusCode==200||e.Response.StatusCode==206){
     found.TrySetResult(new WebMedia{Url=url,Manifest=Hls(url)||mime.EndsWith("mpegurl",StringComparison.OrdinalIgnoreCase)});
    }
   };
   core.NavigationCompleted+=(sender,e)=>{
    if(!parser.closed&&!e.IsSuccess&&!cancelled())found.TrySetException(new IOException("播放页加载失败 "+e.WebErrorStatus));
   };
   core.Navigate(origin+ep.PlayId);
   Task nudge=null;
   for(int n=0;n<36;n++){
    await Task.WhenAny(found.Task,Task.Delay(400));
    if(cancelled()||parser.closed)throw new OperationCanceledException();
    if(found.Task.IsCompleted)return await found.Task;
    // A pending script during navigation must not stall the media timeout or cancellation.
    if(n%5==3&&(nudge==null||nudge.IsCompleted))nudge=StartWebMedia(parser);
   }
   throw new IOException("未获得播放地址");
  }finally{parser.Close();}
 }
 async Task ProbeWebVod(string key){
  var site=sources.Single(x=>(IsWebVod(x.Site)||Jianpian(x.Site))&&x.Site.Key==key).Site;
  var hits=await NativePage(new Source{Site=site,Category="catalogSearch",Url="仙逆"},1);
  list=await ReadFilm(hits.First(x=>x.Title=="仙逆"));
  await Watch(list.First(x=>EpisodeKey(x.Title)==EpisodeKey("01")),true);
  Log("PASS "+site.Name+" 原生检索、分集和第一集实播");
 }
 async Task CheckWebVod(){
  var webSites=sources.Where(x=>IsWebVod(x.Site)).ToArray();
  if(webSites.Length!=2)throw new Exception("缺少网页片库");
  foreach(var src in webSites){
   var site=src.Site;
   Log("检查 "+site.Name+" 片单和分类");
   var home=await WebPage(src,1);
   var cat=await WebPage(new Source{Site=site,Category="catalogCategory",Url=site.Key=="bttwoo"?"3":"1"},2);
   var data=await WebPage(new Source{Site=site,Category="catalogSearch",Url="仙逆"},1);
   var episodes=await WebEpisodes(data.First(x=>x.Title=="仙逆"));
   if(!home.Any(x=>x.TypeId!=null)||cat.Count==0||episodes.Count<2||episodes.First().Title!="1")throw new Exception("片单检查失败");
   var mismatch=episodes.FirstOrDefault(x=>x.PlayId.EndsWith("-2-1.html")&&x.Title!="1");
   if(mismatch!=null&&MatchEpisode(episodes.First(),mismatch))throw new Exception("错误匹配集号");
   Log("PASS "+site.Name+" 推荐 "+home.Count(x=>x.FilmId!=null)+" 分类第二页 "+cat.Count+" 搜索 "+data.Count+" 分集 "+episodes.Count);
  }
 }
}
