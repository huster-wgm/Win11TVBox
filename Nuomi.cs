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
 async Task CheckNuomi(){
  var original=sources;
  try{
   var nm=sources.Single(s=>s.Name=="糯米");
   var home=await NativePage(nm,1);
   Log("糯米首页 "+home.Count(x=>x.FilmId!=null)+" 项");
   foreach(var c in home.Where(x=>x.TypeId!=null)){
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
 static readonly Dictionary<string,string> NuomiTypes=new Dictionary<string,string>{{"1","电影"},{"2","电视剧"},{"3","综艺"},{"4","动漫"},{"26","短剧"}};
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
  if(search&&page!=1)return new List<Entry>();
  if(!homePage&&!search&&!names.ContainsKey(src.Url))throw new Exception("糯米分类无效");
  string path=homePage?"":search?"index.php?m=vod-search":"index.php?m=vod-list-id-"+src.Url+"-pg-"+page+"-order--by-time-class--year--letter--area--lang-.html";
  if(!search)return await NuomiList(src,path,homePage,null,stop);
  List<Entry> hits;
  try{hits=await NuomiList(src,path,false,src.Url,stop);}
  catch(HttpRequestException){hits=new List<Entry>();}
  if(hits.Count!=0)return hits;
  // A missing search template can still return 200. Only use Nuomi's own index.
  var index=CachedHome(src.Site);
  if(index==null||CachedText(HomeKey(src.Site),10)==null){
   try{
    index=await NuomiList(src,"",true,null,stop);
    RememberHome(src.Site,index);
   }catch(Exception){stop.ThrowIfCancellationRequested();if(index==null)throw;}
  }
  return index.Where(e=>e.FilmId!=null&&Canon(e.Title).Contains(Canon(src.Url))).Select(e=>e.CopyWebRow()).ToList();
 }
 static async Task<List<Entry>> NuomiList(Source src,string path,bool homePage,string keyword=null,CancellationToken stop=default(CancellationToken)){
  var html=await NuomiHtml(path,keyword,stop).ConfigureAwait(false);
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
   data.Add(new Entry{Site=src.Site,FilmId=id,Label=src.Site.Name,Title=title,Detail=info,Image=Media(image)?image:null});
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
