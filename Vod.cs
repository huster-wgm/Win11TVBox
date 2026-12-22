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
  s.AddRange(sites.Select(BiliSource).Where(x=>x!=null));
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
   var data=src.TopicData??Json(Encoding.UTF8.GetString(await Get(src.Url,desktop)).TrimStart('\uFEFF'));
   var topics=BiliTopics(src,data);
   if(topics.Count>0)src.TopicData=data;
   return topics;
  }
  return await BiliSearch(src,p,System.Threading.CancellationToken.None);
 }
 static async Task<List<Entry>> Episodes(Entry e,bool collection=false){
  if(e.Season!=null){
   var season=await Request("pgc/view/web/season?season_id="+Uri.EscapeDataString(e.Season),"result");
   return Items(season,"episodes").Where(x=>Regex.IsMatch(Read(x,"id"),"^[0-9]+$")).Select(x=>new Entry{Label="正片",Number=Read(x,"title"),Title=Read(x,"title")+"   "+Read(x,"long_title"),Detail=e.Title+"   "+Read(x,"badge"),EP=Read(x,"id"),Cid=Read(x,"cid"),UA=desktop,Image=Cover(Read(x,"cover"))}).ToList();
  }
  var video=await Request("x/web-interface/view?bvid="+e.BV,"data");
  var parts=Items(video,"pages").Select(x=>new Entry{Label="分集",Number="P"+Read(x,"page"),Title="P"+Read(x,"page")+"   "+Read(x,"part"),Detail=e.Title,BV=e.BV,Cid=Read(x,"cid"),Part=Read(x,"page"),UA=desktop}).ToList();
  if(collection&&parts.Count>0)parts.AddRange(BiliCollection(video,e.BV));
  return parts;
 }
 static async Task<string> BiliUrl(Entry e){
  var data=await Request((e.EP!=null?"pgc/player/web/playurl?ep_id="+e.EP:"x/player/playurl?bvid="+e.BV+"&cid="+Uri.EscapeDataString(e.Cid))+"&qn=64&fnval=0",e.EP!=null?"result":"data");
  var links=Items(data,"durl").ToList();
  if(links.Count!=1||!Media(Read(links[0],"url"))||Read(data,"is_preview")=="1")throw new Exception("请在官网查看播放权限");
  return Read(links[0],"url");
 }
 Source sub;List<Entry> parent;string oldFilter;
 void Adjust(){
  Find<Button>("back").Visibility=(sub!=null||parent!=null||InDrive&&driveFolder!=driveRoot)?Visibility.Visible:Visibility.Collapsed;
  var current=sub??section;
  bool paged=!InMusic&&!InDrive&&!InDriveSearch&&!InIndex&&current!=null&&current.Url!=GuideRoot&&current.Category!=null&&current.Category!="bv"&&(current.Category!="catalog"||Pd(current.Site)||Listening(current.Site)||IsMdd(current.Site)||Wasu(current.Site))&&!(current.Category=="lib"&&current.Url=="0");
  Find<StackPanel>("pager").Visibility=parent==null&&paged?Visibility.Visible:Visibility.Collapsed;
 }
 void Back(){
  if(InDrive){DriveUp();return;}
  if(parent==null){if(RestoreShelf())return;sub=null;ShowList(sectionPage);return;}
  ++playing;
  if(sub==null||!sub.Searching||!OnResults&&sub.Section!=CzSection)++version;
  list=parent;parent=null;loading=OnResults&&sub.Searching;query.Text=oldFilter;Filter();Adjust();
  if(OnResults){
   RestoreSearchPick(sub.SearchPick);
   if(rows.SelectedItem!=null)rows.ScrollIntoView(rows.SelectedItem);
  }
  if(InIndex&&sub.IndexSelected!=null&&list.Contains(sub.IndexSelected)){
   rows.SelectedItem=sub.IndexSelected;rows.UpdateLayout();
   var scroll=ResultsScroll(rows);if(scroll!=null)scroll.ScrollToVerticalOffset(sub.IndexOffset);
  }
  Find<TextBlock>("heading").Text=(sub??section).Caption;status.Text=OnResults&&sub.SearchSummary!=null?sub.SearchSummary:InIndex?CzHint:InMusic?MusicHint:CloudResults?"选择节目查看资源链接":"选择节目查看分集";
 }
}
