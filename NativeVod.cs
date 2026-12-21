using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // The two public Rebo lines have independent catalogues and numeric IDs.
 // Never pass one catalogue's ID to another, even for an identical title.
 static string BuiltinApi(string line){
  string host=line=="hj"?"api.yzzy-api.com":line=="nl"?"api.dyttcj.com":line=="gy"?"bfzyapi.com":line=="lz"?"cj.lziapi.com":line=="ff"?"api.ffzyapi.com":null;
  if(host==null)throw new Exception("未知线路");
  return "https://"+host+(line=="hj"?"/inc/apijson.php":"/api.php/provide/vod/");
 }
 static async Task<D> Feed(string line,string query,CancellationToken stop=default(CancellationToken)){
  var bytes=await Get(BuiltinApi(line)+"?"+query,"Mozilla/5.0",stop).ConfigureAwait(false);
  var data=Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
  if(!data.ContainsKey("list"))throw new Exception("片库未返回列表");
  return data;
 }
 static async Task<D> OptionalFeed(string line,string query,CancellationToken stop=default(CancellationToken)){
  try{return await Feed(line,query,stop);}catch(Exception ex){stop.ThrowIfCancellationRequested();if(Environment.GetCommandLineArgs().Contains("--test"))Log(line+" "+ex.Message);return null;}
 }
 async Task<List<Entry>> NativePage(Source src,int page,CancellationToken stop=default(CancellationToken)){
  if(Pd(src.Site))return await PdPage(src,page,stop);
  if(Wencai(src.Site))return await WcPage(src,page,stop);
  if(Gimy(src.Site))return await GimyPage(src,page,stop);
  if(Gz(src.Site))return await GzPage(src,page,stop);
  if(Replay(src.Site))return await ReplayPage(src,page,stop);
  if(Music(src.Site))return await MusicPage(src);
  if(Wasu(src.Site))return await WasuPage(src,page,stop);
  if(Jianpian(src.Site))return await JpPage(src,page,stop);
  if(IsMdd(src.Site))return await MddPage(src,page,stop);
  if(Listening(src.Site))return await ListenPage(src,page);
  if(IsWebVod(src.Site))return await WebPage(src,page,stop);
  if(src.Site.Key==SixKey)return await SixPage(src,page,stop);
  if(src.Site.Api!=null)return await FeedPage(src,page,stop);
  if(src.Site.Key=="糯米")return await NuomiPage(src,page,stop);
  var site=src.Site;
  bool search=src.Category=="catalogSearch",home=src.Category=="catalog";
  string line=site.Key=="韩迷"?"hj":site.Key=="奶酪"?"nl":site.Key=="光影"?"gy":"ff";
  string q="pg="+page;
  if(src.Category=="catalogCategory")q+="&t="+Uri.EscapeDataString(src.Url);
  if(search)q+="&wd="+Uri.EscapeDataString(src.Url);
  if(line=="hj"&&home)q+="&t=14";
  var categories=home&&line!="hj"?OptionalFeed(line,"ac=list&"+q):null;
  var other=search&&line=="ff"?OptionalFeed("lz","ac=detail&"+q,stop):null;
  var primary=OptionalFeed(line,"ac=detail&"+q,stop);
  D data=null;
  if(other!=null){
   // Prefer ff for playback but let lz supply the catalogue if ff is slow or empty.
   if(await Task.WhenAny(primary,Task.Delay(1500))!=primary&&
      await Task.WhenAny(primary,other)==other&&other.Result!=null&&Items(other.Result,"list").Any()){
    line="lz";data=other.Result;other=primary;
   }
  }
  if(data==null)data=await primary;
  if(line=="ff"&&other!=null&&(data==null||!Items(data,"list").Any())){
   var backup=await other;
   if(backup!=null){line="lz";data=backup;other=primary;}
  }
  if(data==null&&!search)data=await (categories??OptionalFeed(line,"ac=list&"+q));
  if(data==null)throw new Exception(site.Name+" 片库暂不可用");
  if(line=="hj"){
   // Only include Korean productions. The upstream feed also lists unrelated films.
   data["list"]=Items(data,"list").Where(x=>Read(x,"type_id")=="14"||
    (Read(x,"vod_area").Contains("韩国")&&Regex.IsMatch(Read(x,"type_id"),"^(5|6|7|8|9|10|11|20|64|67)$"))).ToArray();
  }
  var films=CatalogFilms(site,data);
  foreach(var film in films){
   var row=Items(data,"list").First(x=>Read(x,"vod_id")==film.FilmId);
   if(Read(row,"vod_play_url")!="")film.NativeRow=row;
   film.FilmId=line+":"+film.FilmId;
   film.OtherFeed=other;
  }
  if(home&&line=="hj")films.Add(new Entry{Site=site,Title="最新韩剧",TypeId="14",Label="分类",Detail=site.Name});
  else if(home){
   var types=await categories;
   if(types!=null)films.AddRange(FeedCategories(site,types,true));
  }
  return films;
 }
 static bool Hls(string url){
  return Media(url)&&new Uri(url).AbsolutePath.EndsWith(".m3u8",StringComparison.OrdinalIgnoreCase);
 }
 async Task<List<Entry>> NativeEpisodes(Entry film,CancellationToken stop=default(CancellationToken)){
  if(Music(film.Site))return await MusicAlbum(film);
  if(Pd(film.Site))return await PdEpisodes(film,stop);
  if(Wencai(film.Site))return await WcEpisodes(film,stop);
  if(Gimy(film.Site))return await GimyEpisodes(film,stop);
  if(Gz(film.Site))return await GzEpisodes(film,stop);
  if(Wasu(film.Site))return await WasuEpisodes(film,stop);
  if(Jianpian(film.Site))return await JpEpisodes(film,stop);
  if(IsMdd(film.Site))return await MddEpisodes(film);
  if(Listening(film.Site))return await ListenEpisodes(film);
  if(IsWebVod(film.Site))return await WebEpisodes(film,stop);
  if(film.Site.Api!=null)return await FeedEpisodes(film,stop);
  if(film.Site.Key=="糯米")return await NuomiEpisodes(film,stop);
  var id=Regex.Match(film.FilmId??"",@"^(gy|nl|hj|ff|lz):([0-9]+)$");
  if(!id.Success)throw new Exception("影片编号错误");
  string line=id.Groups[1].Value,number=id.Groups[2].Value;
  var row=film.NativeRow;
  if(row==null)row=Items(await Feed(line,"ac=detail&ids="+number,stop),"list").FirstOrDefault(x=>Read(x,"vod_id")==number);
  if(row==null||Canon(Read(row,"vod_name"))!=Canon(film.Title)||!SameYear(film.Year,YearOf(Read(row,"vod_year"))))throw new Exception("片库详情不匹配");
  var entries=ParseEpisodes(film,row).Where(x=>Hls(x.PlayId)).ToList();
  foreach(var ep in entries)ep.Label=line=="hj"?"云播资源":line=="gy"||line=="nl"?"专线":line;
  if((line=="ff"||line=="lz")&&!film.ShortForm&&!Read(row,"type_name").Contains("短剧")){
   // Bound the wait for the optional second line when a playable line is present.
   var second=ExtraLine(film,line=="lz"?"ff":"lz",YearOf(Read(row,"vod_year")),stop);
   if(await Task.WhenAny(second,Task.Delay(entries.Count>0?500:6000))==second)entries.AddRange(await second);
  }
  return entries.OrderBy(x=>x.Label=="lz"?1:0).ToList();
 }
 static async Task<List<Entry>> ExtraLine(Entry film,string line,string year,CancellationToken stop){
  try{
   var data=await (film.OtherFeed!=null&&!film.OtherFeed.IsCanceled?film.OtherFeed:OptionalFeed(line,"ac=detail&wd="+Uri.EscapeDataString(film.Title),stop));
   if(data==null)return new List<Entry>();
   var matches=Items(data,"list").Where(x=>!Read(x,"type_name").Contains("短剧")&&Canon(Read(x,"vod_name"))==Canon(film.Title)&&SameYear(year,YearOf(Read(x,"vod_year")))).ToList();
   if(matches.Count==1){
    var eps=ParseEpisodes(film,matches[0]).Where(x=>Hls(x.PlayId)).ToList();
    foreach(var ep in eps)ep.Label=line;
    return eps;
   }
  }catch(Exception){ }
  return new List<Entry>();
 }
}
