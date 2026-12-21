using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 partial class Deck {
  public void AssertNuomiSwitch(Entry initial,Entry expected){
   AssertFrames();
   if(queue[current]!=expected||!MatchEpisode(initial,expected)||episodes.SelectedItem!=expected||
      queue.Any(e=>e.Site!=expected.Site||e.Label!=expected.Label)||queue.Length!=pool.Count(e=>e.Site==expected.Site&&e.Label==expected.Label))
    throw new Exception("糯米自动切线分集或队列错误");
  }
 }
 async Task CheckNuomiNative(){
  var origin=new Uri("https://example.org/a/master.m3u8");
  if(PlaylistLocation(origin,302,new Uri("index.m3u8?x=1",UriKind.Relative))!="https://example.org/a/index.m3u8?x=1"||
     PlaylistLocation(origin,200,null)!=origin.AbsoluteUri||PlaylistLocation(origin,503,null)!=null||
     new[]{"http://example.org/v.m3u8","https://127.0.0.1/v.m3u8","https://example.org/index.html","file:///a.m3u8"}
      .Any(x=>PlaylistLocation(origin,302,new Uri(x))!=null))throw new Exception("清单跳转地址检查错误");
  foreach(int code in new[]{404,410}){
   try{PlaylistLocation(origin,code,null);throw new Exception("清单失效状态未识别");}catch(System.IO.IOException){}
  }
  Log("PASS 清单跳转、相对地址、查询参数、异常状态与无效地址");
  var old=list;bool enabled=autoSwitch;
  try{
   autoSwitch=true;
   var site=sources.Single(s=>s.Name=="糯米").Site;
   var films=await NativePage(new Source{Site=site,Category="catalogSearch",Url="心诉"},1);
   list=await ReadFilm(films.First(f=>f.Title=="心诉"));
   var initial=list.First(e=>e.Label=="线路2"&&EpisodeKey(e.Title)==EpisodeKey("1"));
   var expected=list.First(e=>e.Label=="线路1"&&MatchEpisode(initial,e));
   var deck=new Deck(this,initial,true);
   try{
    await deck.Start(true,true);
    deck.AssertNuomiSwitch(initial,expected);
    Log("PASS 糯米 心诉 第1集 线路2 -> 线路1，Windows 原生播放和队列");
   }finally{deck.Close();}
  }finally{list=old;autoSwitch=enabled;}
 }
 async Task CheckNuomiIndex(){
  var site=new Catalog{Key="糯米",Name="糯米"};
  var home=await NuomiPage(new Source{Site=site,Category="catalog"},1);
  var category=new Source{Site=site,Category="catalogCategory",Url="1"};
  var sample=await NuomiPage(category,1);
  var title=sample.First(x=>home.All(h=>h.Title!=x.Title)).Title;
  site.WebCache.Clear();
  var request=new Source{Site=site,Category="catalogSearch",Url=title};
  var timer=System.Diagnostics.Stopwatch.StartNew();
  var found=await NuomiPage(request,1);
  if(!found.Any(x=>x.Title==title))throw new Exception("未检索到首页之外的分类片目");
  Log("糯米 首页 "+home.Count(x=>x.FilmId!=null)+" 项，本地可检索 "+IndexedNuomi(site,home,"").Count+" 项，首次补查 "+timer.ElapsedMilliseconds+"ms");
  var second=await NuomiPage(category,2);
  var older=second.First(x=>home.Concat(sample).All(h=>h.FilmId!=x.FilmId));
  if(older.LastPage<2)throw new Exception("糯米分类未读取总页数");
  request.Url=older.Title;timer.Restart();
  var again=await NuomiPage(request,1);
  if(!again.Any(x=>x.FilmId==older.FilmId))throw new Exception("未检索到浏览过的第二页");
  Log("PASS 糯米首页外检索、分类第 2 / "+older.LastPage+" 页及复用 "+timer.ElapsedMilliseconds+"ms");
  var selected=again.First(x=>x.FilmId==older.FilmId);
  var original=selected.Detail;
  selected.Detail="聚合";
  if(IndexedNuomi(site,home,Canon(older.Title)).First(x=>x.FilmId==older.FilmId).Detail!=original||
     site.WebCache["1/2"].Item2.First(x=>x.FilmId==older.FilmId).Detail!=older.Detail)throw new Exception("缓存被检索结果覆盖");
  Log("PASS 片目年份合并后保留分类缓存和原始详情");
 }
 async Task CheckNuomi(){
  var original=sources;
  try{
   var nm=sources.Single(s=>s.Name=="糯米");
   var home=await NativePage(nm,1);
   Log("糯米首页 "+home.Count(x=>x.FilmId!=null)+" 项");
   foreach(var c in home.Where(x=>NmMain.Contains(x.TypeId))){
    var page=await NativePage(new Source{Site=nm.Site,Category="catalogCategory",Url=c.TypeId},1);
    Log(c.Title+" "+page.Count);
   }
   const string title="心诉";
   sub=new Source{Category="all",Name=title,Url=title};loading=true;
   await SearchAll(sub,1,++version);
   var results=list.SelectMany(f=>f.Versions??new[]{f}).Where(f=>f.Title==title).ToList();
   Log("聚合 "+String.Join("、",results.Select(Origin)));
   if(!results.Any(e=>e.Site==nm.Site))throw new Exception("聚合未返回糯米");
   list=await ReadFilm(results.First(e=>Origin(e)=="光影"));
   sources=new List<Source>{nm};
   var start=list.First(e=>EpisodeKey(e.Title)==EpisodeKey("1"));
   start.PlayId="forced-failure";
   var deck=new Deck(this,start,true);
   try{
    await deck.Start(true,true);
    if(deck.Actual!="糯米")throw new Exception("换源失败");
    Log("PASS 心诉 第1集 光影 -> 糯米");
   }finally{deck.Close();}
  }finally{sources=original;sub=null;}
 }
 const string NuomiHost="https://vip.wwgz.cn:5200/";
 static readonly string[] NmMain={"1","2","3","4","26"};
 static readonly Dictionary<string,string> NuomiTypes=new Dictionary<string,string>{
  {"1","电影"},{"2","电视剧"},{"3","综艺"},{"4","动漫"},{"26","短剧"},
  {"5","动作片"},{"6","喜剧片"},{"7","爱情片"},{"8","科幻片"},{"9","恐怖片"},{"10","剧情片"},{"11","战争片"},
  {"12","国产剧"},{"13","港台泰"},{"14","日韩剧"},{"15","欧美剧"}
 };
 static async Task<string> NuomiHtml(string path,string keyword=null,CancellationToken stop=default(CancellationToken)){
  using(var req=new HttpRequestMessage(keyword==null?HttpMethod.Get:HttpMethod.Post,NuomiHost+path)){
   req.Headers.Referrer=new Uri(NuomiHost);
   req.Headers.Add("User-Agent",mobile);
   if(keyword!=null)req.Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"wd",keyword}});
   using(var response=await http.SendAsync(req,stop).ConfigureAwait(false)){
    response.EnsureSuccessStatusCode();
    return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
   }
  }
 }
 static string NmField(string html,string pattern){
  return WebUtility.HtmlDecode(Regex.Match(html,pattern,RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)).Groups[1].Value).Trim();
 }
 static async Task<List<Entry>> NuomiPage(Source src,int page,CancellationToken stop=default(CancellationToken)){
  bool search=src.Category=="catalogSearch",homePage=src.Category=="catalog";
  var names=NuomiTypes;
  stop.ThrowIfCancellationRequested();
  if((search||homePage)&&page!=1)return new List<Entry>();
  if(!homePage&&!search&&!names.ContainsKey(src.Url))throw new Exception("糯米分类无效");
  string path=homePage?"":search?"index.php?m=vod-search":"index.php?m=vod-list-id-"+src.Url+"-pg-"+page+"-order--by-time-class--year--letter--area--lang-.html";
  if(homePage)return await NuomiList(src,path,true,null,stop);
  if(!search){
   var category=await NuomiList(src,path,false,null,stop);
   if(category.Count>0){
    var cache=src.Site.WebCache;
    lock(cache){
     string key=src.Url+"/"+page;
     if(cache.Count>=32&&!cache.ContainsKey(key))
      cache.Remove(cache.Where(x=>!x.Key.EndsWith("/1")).OrderBy(x=>x.Value.Item1).First().Key);
     cache[key]=Tuple.Create(DateTime.UtcNow.AddMinutes(20),category.Select(x=>x.CopyWebRow()).ToList());
    }
   }
   return category;
  }
  if(src.Site.NuomiRetry<=DateTime.UtcNow){
   try{
    var hits=await NuomiList(src,path,false,src.Url,stop);
    if(hits.Count!=0){
     foreach(var hit in hits)hit.LastPage=1;
     return hits;
    }
   }catch(HttpRequestException){stop.ThrowIfCancellationRequested();}
  }
  // A missing search template can still return 200. Search only this provider's own listings.
  await LoadNmMap(src.Site,stop);
  var index=CachedHome(src.Site);
  if(src.Site.NuomiMap.Count==0&&(index==null||CachedText(HomeKey(src.Site),10)==null)){
   try{
    index=await NuomiList(src,"",true,null,stop);
    RememberHome(src.Site,index);
   }catch(Exception){stop.ThrowIfCancellationRequested();}
  }
  string term=Canon(src.Url);
  var matches=IndexedNuomi(src.Site,index,term);
  if(!matches.Any(e=>Canon(e.Title)==term)){
   // Limit the cold lookup to one page per category and two concurrent requests.
   using(var budget=CancellationTokenSource.CreateLinkedTokenSource(stop))
   using(var slots=new SemaphoreSlim(2)){
    budget.CancelAfter(4500);
    await Task.WhenAll(NmMain.Select(async id=>{
     Tuple<DateTime,List<Entry>> cached;
     lock(src.Site.WebCache)if(src.Site.WebCache.TryGetValue(id+"/1",out cached)&&cached.Item1>DateTime.UtcNow)return;
     try{
      await slots.WaitAsync(budget.Token);
      try{await NuomiPage(new Source{Site=src.Site,Category="catalogCategory",Url=id},1,budget.Token);}
      finally{slots.Release();}
     }catch(OperationCanceledException){}catch(HttpRequestException){}catch(RegexMatchTimeoutException){}
    }));
   }
   stop.ThrowIfCancellationRequested();
   matches=IndexedNuomi(src.Site,index,term);
  }
  lock(src.Site.WebCache)if(index==null&&src.Site.NuomiMap.Count==0&&!src.Site.WebCache.Values.Any(x=>x.Item1>DateTime.UtcNow))throw new HttpRequestException("糯米片单暂不可用");
  return matches;
 }
 static List<Entry> IndexedNuomi(Catalog site,List<Entry> home,string term){
  var pool=home==null?new List<Entry>():new List<Entry>(home);
  lock(site.WebCache){
   foreach(var cached in site.WebCache.Values.Where(x=>x.Item1>DateTime.UtcNow))pool.AddRange(cached.Item2);
  }
  if(site.NuomiMap!=null)pool.AddRange(site.NuomiMap);
  return pool.Where(e=>e.FilmId!=null&&Canon(e.Title).Contains(term)).GroupBy(e=>e.FilmId)
   .Select(g=>{
    var hit=g.First().CopyWebRow();hit.LastPage=1;
    var info=g.FirstOrDefault(x=>x.Year!=""&&Canon(x.Title)==Canon(hit.Title));
    if(info!=null&&hit.Year==""){hit.Year=info.Year;hit.Detail=info.Detail+"   "+hit.Detail;}
    return hit;
   })
   .OrderByDescending(e=>Canon(e.Title)==term).ToList();
 }
 static async Task<List<Entry>> NuomiList(Source src,string path,bool homePage,string keyword=null,CancellationToken stop=default(CancellationToken)){
  var html=await NuomiHtml(path,keyword,stop).ConfigureAwait(false);
  if((homePage&&html.Contains("搜索功能升级中"))||(keyword!=null&&html.Contains("缺少文件")&&html.Contains("vod_search.html")))
   src.Site.NuomiRetry=DateTime.UtcNow.AddMinutes(10);
  int lastPage;
  Int32.TryParse(NmField(html,@"当前\s*[:：]\s*\d+/(\d+)页"),out lastPage);
  var data=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"(?is)<li\b[^>]*>(.*?)</li>",RegexOptions.None,TimeSpan.FromSeconds(2))){
   var row=m.Groups[1].Value;
   string id=NmField(row,@"href=[""']/vod-detail-id-(\d+)\.html");
   if(id=="")continue;
   string title=NmField(row,@"class=[""']sTit[""']>([^<]+)");
   if(title==""||!seen.Add(id))continue;
   string image=NmField(row,@"(?:data-)?src=[""'](https://[^""']+)");
   string info=NmField(row,@"class=[""']sBottom[""']>\s*<span>([^<]+)");
   if(info=="")info=NmField(row,@"class=[""']sStyle[""']>([^<]+)");
   data.Add(new Entry{LastPage=homePage?1:lastPage,Site=src.Site,FilmId=id,Label=src.Site.Name,Title=title,Detail=info,Image=Media(image)?image:null});
  }
  if(homePage){
   if(data.Count==0)throw new Exception("糯米未返回推荐片单");
   foreach(var c in NuomiTypes)data.Add(new Entry{Site=src.Site,Title=c.Value,TypeId=c.Key,Label="分类",Detail="糯米"});
  }
  return data;
 }
 static async Task<List<Entry>> NuomiEpisodes(Entry film,CancellationToken stop=default(CancellationToken)){
  if(!Regex.IsMatch(film.FilmId??"",@"^[0-9]+$"))throw new Exception("糯米影片编号错误");
  var info=await NuomiHtml("vod-detail-id-"+film.FilmId+".html",null,stop).ConfigureAwait(false);
  string title=NmField(info,@"<title>《([^》]+)》");
  if(Canon(title)!=Canon(film.Title))throw new Exception("糯米详情片名不匹配");
  string year=NmField(info,@"上映于(\d{4})年");
  if(!SameYear(film.Year,year))throw new Exception("糯米详情年份与片目不匹配");
  string first=NmField(info,@"href=[""']/(vod-play-id-"+film.FilmId+@"-src-\d+-num-\d+\.html)");
  if(first=="")throw new Exception("糯米未提供播放线路");
  // The play page lists all episodes. Read text only, without executing site scripts.
  var html=await NuomiHtml(first,null,stop).ConfigureAwait(false);
  var urls=NmField(html,@"\bmac_url\s*=\s*['""]([^'""]+)").Replace(@"\/","/");
  var flags=String.Join("$$$",Enumerable.Range(1,urls.Split(new[]{"$$$"},StringSplitOptions.None).Length).Select(i=>"线路"+i));
  var detail=new D{{"vod_name",title},{"vod_year",year},{"vod_play_from",flags},{"vod_play_url",urls}};
  var eps=ParseEpisodes(film,detail).Where(e=>Hls(e.PlayId)).ToList();
  if(eps.Count==0)throw new Exception("糯米没有可直接播放的 HLS 分集");
  return eps;
 }
}
