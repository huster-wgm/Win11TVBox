using System;
using System.Text;
using System.Net;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string desktop="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36";
 const string api="https://api.bilibili.com/";
 static IEnumerable<D> Items(D obj,string key){
  return obj.ContainsKey(key)&&obj[key] is System.Collections.IEnumerable?((System.Collections.IEnumerable)obj[key]).OfType<D>():Enumerable.Empty<D>();
 }
 static async Task<D> Request(string path,string field){
  var obj=Json(Encoding.UTF8.GetString(await Get(api+path,desktop)));
  if(Read(obj,"code")!="0"||!obj.ContainsKey(field)||!(obj[field] is D))throw new Exception("哔哩哔哩："+Read(obj,"message","暂时无法读取"));
  return (D)obj[field];
 }
 void AddVod(List<D> sites){
  var s=new List<Source>();
  foreach(var k in new[]{"2电影","5电视剧","3纪录片","4国创","1番剧","7综艺"})
   s.Add(new Source{Name="B 站",Section=k.Substring(1),Category="pg",Url=k.Substring(0,1)});
  foreach(var key in new[]{"Bili","Biliych","MTV","少儿教育","小学课堂","初中课堂","高中教育"}){
   var site=sites.FirstOrDefault(x=>Read(x,"api")=="csp_BiliGuard"&&Read(x,"key")==key);
   if(site==null||!site.ContainsKey("ext")||!(site["ext"] is D))continue;
   string url=Read((D)site["ext"],"json");
   if(url.StartsWith("https://nos.netease.com/"))s.Add(new Source{Name="B 站",Section=key=="Bili"?"精选合集":key=="Biliych"?"演唱会":key=="MTV"?"明星 MV":key,Category="bv",Url=url});
  }
  s.AddRange(sources.OrderBy(x=>x.Category==null?1:0));sources=s;
 }
 static string Cover(string url){
  url=Regex.Replace(url,@"^(http:)?//","https://");
  return Regex.IsMatch(url,@"^https://i\d+\.hdslb\.com/")?url+"@180w_108h_1c.jpg":null;
 }
 static async Task<List<Entry>> Catalog(Source src,int p){
  if(src.Category=="pg"){
   var data=await Request("pgc/season/index/result?season_type="+src.Url+"&order=2&sort=0&page="+p+"&pagesize=20&type=1","data");
   return Items(data,"list").Select(x=>new Entry{Title=Read(x,"title"),Label="片单",Season=Read(x,"season_id"),Image=Cover(Read(x,"cover")),Detail=Read(x,"index_show")+"   "+Read(x,"badge")+"   "+Read(x,"subTitle")+"   "+Read(x,"order")}).ToList();
  }
  if(src.Category=="bv"){
   var data=Json(Encoding.UTF8.GetString(await Get(src.Url,desktop)));
   return Items(data,"class").Where(x=>Read(x,"type_id")!="peizhi"&&Read(x,"type_id")!="").Select(x=>new Entry{Title=Read(x,"type_name"),Label="分类",Detail=src.Name+"   /   "+src.Section,Keyword=Read(x,"type_id")}).ToList();
  }
  var videos=await Request("x/web-interface/search/type?search_type=video&keyword="+Uri.EscapeDataString(src.Url)+"&page="+p,"data");
  return Items(videos,"result").Where(x=>Regex.IsMatch(Read(x,"bvid"),"^BV[a-zA-Z0-9]+$")).Select(x=>new Entry{Title=WebUtility.HtmlDecode(Regex.Replace(Read(x,"title"),"<[^>]*>","")),Label="视频",BV=Read(x,"bvid"),Image=Cover(Read(x,"pic")),Detail=Read(x,"author")+"    "+Read(x,"duration")+"    "+Read(x,"play")+" 次播放"}).ToList();
 }
 static async Task<List<Entry>> Episodes(Entry e){
  if(e.Season!=null){
   var season=await Request("pgc/view/web/season?season_id="+Uri.EscapeDataString(e.Season),"result");
   return Items(season,"episodes").Where(x=>Regex.IsMatch(Read(x,"id"),"^[0-9]+$")).Select(x=>new Entry{Label="正片",Title=Read(x,"title")+"   "+Read(x,"long_title"),Detail=e.Title+"   "+Read(x,"badge"),EP=Read(x,"id"),UA=desktop,Image=Cover(Read(x,"cover"))}).ToList();
  }
  var video=await Request("x/web-interface/view?bvid="+e.BV,"data");
  return Items(video,"pages").Select(x=>new Entry{Label="分集",Title="P"+Read(x,"page")+"   "+Read(x,"part"),Detail=e.Title,BV=e.BV,Cid=Read(x,"cid"),Part=Read(x,"page"),UA=desktop}).ToList();
 }
 static async Task<string> BiliUrl(Entry e){
  var data=await Request((e.EP!=null?"pgc/player/web/playurl?ep_id="+e.EP:"x/player/playurl?bvid="+e.BV+"&cid="+Uri.EscapeDataString(e.Cid))+"&qn=64&fnval=0",e.EP!=null?"result":"data");
  var links=Items(data,"durl").ToList();
  if(links.Count!=1||!Media(Read(links[0],"url"))||Read(data,"is_preview")=="1")throw new Exception("请在官网查看播放权限");
  return Read(links[0],"url");
 }
 Source sub;List<Entry> parent;string oldFilter;
 void Adjust(){
  Find<Button>("back").Visibility=(sub!=null||parent!=null)?Visibility.Visible:Visibility.Collapsed;
  var current=sub??section;
  bool paged=current!=null&&current.Category!=null&&current.Category!="bv"&&current.Category!="catalog"&&!(current.Category=="lib"&&current.Url=="0");
  Find<StackPanel>("pager").Visibility=parent==null&&paged?Visibility.Visible:Visibility.Collapsed;
 }
 void Back(){
  if(parent==null){sub=null;ShowList(sectionPage);return;}
  ++version;list=parent;parent=null;query.Text=oldFilter;Filter();Adjust();
  Find<TextBlock>("heading").Text=(sub??section).Caption;status.Text="选择节目查看分集";
 }
 void Official(Entry e,string reason){
  string path=e.EP!=null?"bangumi/play/ep"+e.EP:e.Season!=null?"bangumi/play/ss"+e.Season:"video/"+e.BV+"?p="+e.Part;
  if(MessageBox.Show(w,reason+"\n是否在浏览器中打开哔哩哔哩官方页面？","WinTVBox",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
   Process.Start(new ProcessStartInfo("https://www.bilibili.com/"+path){UseShellExecute=true});
 }
}
