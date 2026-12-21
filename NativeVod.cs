using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Collections.Generic;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // The two public Rebo lines have independent catalogues and numeric IDs.
 // Never pass one catalogue's ID to another, even for an identical title.
 static async Task<D> Feed(string line,string query){
  string host=line=="gy"?"bfzyapi.com":line=="lz"?"cj.lziapi.com":line=="ff"?"api.ffzyapi.com":null;
  if(host==null)throw new Exception("未知线路");
  var bytes=await Get("https://"+host+"/api.php/provide/vod/?"+query,"Mozilla/5.0").ConfigureAwait(false);
  var data=Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
  if(!data.ContainsKey("list"))throw new Exception("片库未返回列表");
  return data;
 }
 static async Task<D> OptionalFeed(string line,string query){
  try{return await Feed(line,query);}catch(Exception ex){if(Environment.GetCommandLineArgs().Contains("--test"))Log(line+" "+ex.Message);return null;}
 }
 static async Task<List<Entry>> NativePage(Source src,int page){
  var site=src.Site;
  bool search=src.Category=="pluginSearch",home=src.Category=="plugin";
  string line=site.Key=="光影"?"gy":"ff";
  string q="pg="+page;
  if(src.Category=="pluginCategory")q+="&t="+Uri.EscapeDataString(src.Url);
  if(search)q+="&wd="+Uri.EscapeDataString(src.Url);
  var categories=home?OptionalFeed(line,"ac=list&"+q):null;
  var other=search&&line=="ff"?OptionalFeed("lz","ac=detail&"+q):null;
  var primary=OptionalFeed(line,"ac=detail&"+q);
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
  var films=PluginFilms(site,data);
  foreach(var film in films){
   var row=Items(data,"list").First(x=>Read(x,"vod_id")==film.FilmId);
   if(Read(row,"vod_play_url")!="")film.NativeRow=row;
   film.FilmId=line+":"+film.FilmId;
   film.OtherFeed=other;
  }
  if(home){
   var types=await categories;
   if(types!=null)films.AddRange(Items(types,"class").Where(x=>Regex.IsMatch(Read(x,"type_id"),"^[0-9]+$")&&
    !Regex.IsMatch(Read(x,"type_name"),"^(电影片|连续剧|综艺片|动漫片|伦理片|理论片)$"))
    .Select(x=>new Entry{Site=site,Title=Read(x,"type_name"),Label="分类",TypeId=Read(x,"type_id"),Detail=site.Name+"  ·  Windows"}));
  }
  return films;
 }
 static bool Hls(string url){
  return Media(url)&&new Uri(url).AbsolutePath.EndsWith(".m3u8",StringComparison.OrdinalIgnoreCase);
 }
 static async Task<List<Entry>> NativeEpisodes(Entry film){
  var id=Regex.Match(film.FilmId??"",@"^(gy|ff|lz):([0-9]+)$");
  if(!id.Success)throw new Exception("影片编号错误");
  string line=id.Groups[1].Value,number=id.Groups[2].Value;
  var row=film.NativeRow;
  if(row==null)row=Items(await Feed(line,"ac=detail&ids="+number),"list").FirstOrDefault(x=>Read(x,"vod_id")==number);
  if(row==null||Canon(Read(row,"vod_name"))!=Canon(film.Title)||!SameYear(film.Year,YearOf(Read(row,"vod_year"))))throw new Exception("片库详情不匹配");
  var entries=ParseEpisodes(film,row).Where(x=>Hls(x.PlayId)).ToList();
  foreach(var ep in entries)ep.Label=line=="gy"?"专线":line;
  if(line!="gy"){
   // Bound the wait for the optional second line when a playable line is present.
   var second=ExtraLine(film,line=="lz"?"ff":"lz",YearOf(Read(row,"vod_year")));
   if(await Task.WhenAny(second,Task.Delay(entries.Count>0?500:6000))==second)entries.AddRange(await second);
  }
  return entries.OrderBy(x=>x.Label=="lz"?1:0).ToList();
 }
 static async Task<List<Entry>> ExtraLine(Entry film,string line,string year){
  try{
   var data=await (film.OtherFeed??OptionalFeed(line,"ac=detail&wd="+Uri.EscapeDataString(film.Title)));
   if(data==null)return new List<Entry>();
   var matches=Items(data,"list").Where(x=>Canon(Read(x,"vod_name"))==Canon(film.Title)&&SameYear(year,YearOf(Read(x,"vod_year")))).ToList();
   if(matches.Count==1){
    var eps=ParseEpisodes(film,matches[0]).Where(x=>Hls(x.PlayId)).ToList();
    foreach(var ep in eps)ep.Label=line;
    return eps;
   }
  }catch(Exception){ }
  return new List<Entry>();
 }
}
