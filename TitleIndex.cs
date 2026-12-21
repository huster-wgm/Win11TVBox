using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 const string CzSection="cz-index";
 const string CzHint="厂长仅提供片目   ·   已匹配的片名可直接在标注来源选集，其他片名继续全源搜索";
 bool indexAvailable;
 string indexTiming;
 bool hasCz{get{return indexAvailable&&ScopeLevel("index",1)>0;}}
 bool InIndex{get{return parent==null&&sub!=null&&sub.Category=="all"&&sub.Section==CzSection;}}
 static List<Entry> CzTitles(string text){
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(string line in text.Trim().Split(new[]{"$$$"},StringSplitOptions.RemoveEmptyEntries)){
   var parts=line.Split('|');
   if(parts.Length<2)continue;
   string id=parts[0].Trim(),name=WebUtility.HtmlDecode(parts[1]).Trim();
   if(!Regex.IsMatch(id,@"\A[0-9]{1,12}\z")||name.Length==0||name.Length>100||
      Regex.IsMatch(name,@"[\x00-\x1f<>]|://")||!seen.Add(id))continue;
   string detail=parts.Length>3?WebUtility.HtmlDecode(parts[3]).Trim():"";
   rows.Add(new Entry{Title=name,Label="厂长",Number=(rows.Count+1).ToString("D2"),IndexId=id,
    Detail="厂长片目"+(detail.Length>0&&detail.Length<=48?"   ·   "+detail:"")});
   if(rows.Count>=200)break;
  }
  if(rows.Count==0&&!String.IsNullOrWhiteSpace(text)&&text.Trim()!="$$")throw new Exception("厂长没有返回片目数据");
  return rows;
 }
 // Keep title metadata separate from playable providers and their 12-second search batch.
 string indexedTerm;
 DateTime indexExpires;
 Task<List<Entry>> indexRequest;
 CancellationTokenSource indexCancel;
 void ResetIndex(){
  var stop=indexCancel;
  indexRequest=null;indexCancel=null;indexedTerm=null;indexTiming=null;
  if(stop!=null)stop.Cancel();
 }
 async Task<List<Entry>> FetchTitles(string term,CancellationTokenSource stop){
  using(stop){
   try{
    var bytes=await Get("https://czzy.xn--t75a.eu.org/czzysearch.php?wd="+Uri.EscapeDataString(term),desktop,stop.Token);
    stop.Token.ThrowIfCancellationRequested();
    return CzTitles(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
   }catch(Exception){return null;}
   finally{if(indexCancel==stop)indexCancel=null;}
  }
 }
 async void StartIndex(string term){
  var pending=PrepareIndex(term);
  if(!pending.IsCompleted)Shortcuts();
  await pending;
 }
 async Task PrepareIndex(string term){
  if(indexRequest!=null&&indexedTerm==term&&DateTime.UtcNow<indexExpires&&
     (!indexRequest.IsCompleted||indexRequest.Result!=null))return;
  ResetIndex();
  indexedTerm=term;indexExpires=DateTime.UtcNow.AddMinutes(3);
  indexCancel=new CancellationTokenSource(10000);
  var timer=System.Diagnostics.Stopwatch.StartNew();
  indexTiming="正在检索…";
  var request=indexRequest=FetchTitles(term,indexCancel);
  await request;
  if(indexRequest==request)indexTiming=request.Result==null?"未响应":timer.ElapsedMilliseconds+" 毫秒 · "+request.Result.Count+" 项";
  if(indexRequest==request&&sub!=null&&sub.Url==term&&sub.Section==null&&parent==null)Shortcuts();
 }
 string IndexCaption(){
  if(indexRequest==null||sub.Url!=indexedTerm)return "厂长片目";
  if(!indexRequest.IsCompleted)return "厂长片目 …";
  var items=indexRequest.Result;
  return items==null?"厂长片目 · 重试":"厂长片目 "+items.Count;
 }
 static List<Entry> MatchTitles(List<Entry> titles,List<Entry> films){
  var cards=titles.Select(x=>x.CopyWebRow()).ToList();
  if(films==null)return cards;
  var candidates=films.Where(x=>x.IndexId==null&&!IsMdd(x.Site)&&
   (x.FilmId!=null&&x.Site!=null&&!x.Site.Cloud||x.LibPath!=null)).ToLookup(x=>Canon(x.Title));
  foreach(var g in cards.GroupBy(x=>Canon(x.Title))){
   if(g.Count()!=1||g.Key=="")continue;
   var hits=candidates[g.Key].Take(2).ToList();
   if(hits.Count!=1)continue;
   var card=g.First();var match=hits[0];
   card.IndexMatch=match;
   card.Detail=Origin(match)+(match.Versions==null?"":" 等 "+match.Versions.Length+" 源")+
    (String.IsNullOrEmpty(match.Year)?"":"  ·  "+match.Year)+"  ·  点击选集    /    "+card.Detail;
  }
  return cards;
 }
 async Task SearchIndex(Source src,int id){
  status.Text="正在搜索厂长片目…";
  await PrepareIndex(src.Url);
  if(id!=version||indexedTerm!=src.Url||indexRequest==null)return;
  var request=indexRequest;
  var titles=await request;
  if(id!=version||request!=indexRequest)return;
  loading=false;src.IndexSelected=null;
  if(titles==null)status.Text="厂长检索暂不可用，可重新加载或切换到影视";
  else{
   list=MatchTitles(titles,src.IndexVideos);
   status.Text=list.Count>0?CzHint:"厂长未找到匹配片目，可切换到影视继续查找";
  }
  Filter();
 }
 void SearchTabs(StackPanel strip){
  var modes=new List<string>{null};
  if(hasCz)modes.Add(CzSection);
  if(CanSearchDrive)modes.Add(DriveSection);
  if(cloudSites.Length>0)modes.Add("cloud");
  if(hasSeed&&(sub.Section=="cloud"||sub.Section==SeedPosts||cloudSites.Length==0)){
   modes.Add(SeedPosts);
   modes.Add(SeedSection);
  }
  if(hasWoggWeb&&(sub.Section=="cloud"||sub.Section==SeedPosts||cloudSites.Length==0))modes.Add(WoggSection);
  if(ManualSite(UcSection)!=null)modes.Add(UcSection);
  if(ManualSite(ZPanSection)!=null)modes.Add(ZPanSection);
  foreach(string mode in modes){
   var choice=new Button{Content=mode==null?"影视":mode==SeedPosts?SeedPostsLabel:mode==WoggSection?WoggLabel:mode==SeedSection?SeedLabel:mode==CzSection?IndexCaption():mode==DriveSection?"我的云盘":mode==UcSection?UcLabel:mode==ZPanSection?ZPanLabel:"网盘与磁力",
    Background=sub.Section==mode?selected:clear,Margin=new Thickness(0,0,6,0)};
   if(modes.Count>5&&rows.ActualWidth<850){
    choice.Padding=new Thickness(5,7,5,7);choice.Margin=new Thickness(0,0,2,0);choice.FontSize=13;
    if(rows.ActualWidth>0&&rows.ActualWidth<715){
     if(mode==WoggSection)choice.Content="玩偶";
     if(mode==SeedSection)choice.Content="聚剧网页";
     if(mode==SeedPosts)choice.Content="聚剧频道";
     if(mode==DriveSection)choice.Content="云盘";
     if(mode==CzSection)choice.Content="厂长片目";
     if(mode=="cloud")choice.Content="资源";
    }
   }
   if(mode==WoggSection){
    choice.ToolTip="手动将片名发送至 www.wogg.net，站点可能要求验证。";
    choice.Click+=async(s,e)=>{if(sub!=null&&hasWoggWeb)await OpenSeed(sub.Url,null,true);};
    strip.Children.Add(choice);continue;
   }
   if(mode==SeedSection){
    choice.ToolTip="手动将片名发送至 www.seedhub.cc，站点可能要求验证。";
    choice.Click+=async(s,e)=>{if(sub!=null&&hasSeed)await OpenSeed(sub.Url);};
    strip.Children.Add(choice);continue;
   }
   if(mode==SeedPosts)choice.ToolTip="将片名发送到 t.me，检索 SeedHub 公开频道的网盘分享。";
   if(ManualMode(mode))choice.ToolTip="手动通过明文 HTTP 向 "+ManualSite(mode).Name+" 发送片名。仅查看和复制分享链接。";
   if(mode==CzSection)choice.ToolTip=CzHint;
   if(mode==DriveSection)choice.ToolTip="使用当前片名在已选 Windows 目录及其子目录中搜索";
   choice.Click+=(s,e)=>{
    if(sub.Section==mode)return;
    if(sub.Section==null)sub.IndexVideos=list;
    sub.Section=mode;ShowList(1);
   };
   strip.Children.Add(choice);
  }
 }
 async Task CheckCzUnified(){
  var demo=CzTitles("1|电影|||");
  var one=new Entry{Title="电影",Site=new Catalog{Name="样例"},FilmId="1",Year="2000"};
  var conflict=new Entry{Title="电影",Site=one.Site,FilmId="2",Year="2022"};
  if(MatchTitles(demo,new List<Entry>{one}).Single().IndexMatch!=one||
     MatchTitles(demo,new List<Entry>{one,conflict}).Single().IndexMatch!=null||
     MatchTitles(CzTitles("1|电影|||$$$2|电影|||"),new List<Entry>{one}).Any(x=>x.IndexMatch!=null)||
     demo[0].IndexMatch!=null)throw new Exception("同名或缓存隔离错误");
  Log("PASS 厂长同名冲突、重复片目和缓存隔离");
  ChangeTab(true);ResetIndex();
  query.Text="仙逆";
  var timer=System.Diagnostics.Stopwatch.StartNew();
  Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  if(indexRequest==null||indexedTerm!="仙逆")throw new Exception("未并行发起片目检索");
  var request=indexRequest;
  await WaitShelf();
  var matches=list.Where(x=>Canon(x.Title)=="仙逆"&&x.Site!=null).ToArray();
  if(matches.Length!=1)throw new Exception("未取得唯一同名分组 "+matches.Length);
  var titles=await request;
  if(titles==null||titles.Count==0||!IndexCaption().EndsWith(" "+titles.Count))throw new Exception("未取得厂长片目");
  Log("统一检索完成 "+timer.ElapsedMilliseconds+"ms，"+IndexCaption());
  timer.Restart();
  Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x=>Equals(x.Content,IndexCaption()))
   .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  await WaitShelf();
  if(request!=indexRequest||!InIndex)throw new Exception("未复用厂长检索请求");
  Log("切到片目 "+timer.ElapsedMilliseconds+"ms");
  var previous=list;
  var card=list.Single(x=>x.Title=="仙逆");
  if(card.IndexMatch!=matches[0]||card.PlayId!=null||card.Site!=null)throw new Exception("片目和可播放源混淆");
  Capture(w,"cz-unified.png");
  Play(card);
  for(int i=0;i<300&&parent==null;i++)await Task.Delay(100);
  if(parent!=previous||!EpisodeGrid||sub.Section!=CzSection)throw new Exception("未直接进入选集 "+status.Text);
  var track=list.First(x=>x.Series==card.Title&&EpisodeKey(x.Title)==EpisodeKey("01"));
  var deck=new Deck(this,track,true);
  try{
   await deck.Start(true,true);
   if(String.IsNullOrEmpty(deck.Actual)||deck.Actual=="厂长")throw new Exception("实际来源错误");
   Log("厂长同名直接选集，主窗口实播 "+deck.Actual);
  }finally{deck.Close();}
  Back();
  if(!InIndex||list!=previous||rows.SelectedItem!=card)throw new Exception("未返回厂长原片目");
  Log("PASS 厂长并行检索、复用同名分组、主窗口实播和返回");
 }
 async Task CheckCz(){
  if(!hasCz||Providers("仙",false).Any(x=>x.Name=="厂长"))throw new Exception("厂长检索范围错误");
  if(CzTitles("7|正常|||$$$7|重复|||$$$8|https://example.org|||$$$x|无效|||").Count!=1)throw new Exception("片目校验失败");
  ChangeTab(true);
  query.Text="仙";
  Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  var tab=Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x=>x.Content.ToString().StartsWith("厂长片目"));
  var timer=System.Diagnostics.Stopwatch.StartNew();
  tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await WaitShelf();
  Log("厂长原始检索 仙 "+list.Count+" 项 "+timer.ElapsedMilliseconds+"ms");
  var previous=list;
  var poster=list.Single(x=>x.Title=="仙逆");
  if(poster.PlayId!=null||poster.FilmId!=null||!InIndex)throw new Exception("片目误作播放源");
  await Task.Delay(350);Capture(w,"changzhang.png");
  timer.Restart();
  bool direct=poster.IndexMatch!=null;
  Play(poster);
  if(!direct){
   for(int n=0;loading&&n<160&&!list.Any(x=>x.Title==poster.Title&&x.Site!=null);n++)await Task.Delay(100);
   Log("厂长片名转影视首条匹配 "+timer.ElapsedMilliseconds+"ms");
   var hit=list.First(x=>x.Title==poster.Title&&x.Site!=null);
   Play(hit);
  }
  for(int i=0;i<450&&parent==null;i++)await Task.Delay(100);
  if(parent==null||!EpisodeGrid)throw new Exception("未进入选集 "+status.Text);
  var track=list.First(x=>x.Series==poster.Title&&EpisodeKey(x.Title)==EpisodeKey("01"));
  var deck=new Deck(this,track,true);
  try{
   await deck.Start(true,true);
   if(String.IsNullOrEmpty(deck.Actual)||deck.Actual=="厂长")throw new Exception("未识别实际播放源");
   Log("厂长片目 仙逆 第1集 实际播放 "+deck.Actual);
  }finally{deck.Close();}
  Back();if(!direct)Back();
  if(!InIndex||list!=previous||rows.SelectedItem!=poster||sub.Url!="仙")throw new Exception("片目返回失败");
  Log("PASS 厂长仅检索、跨源选集、主窗实播、返回片目");
 }
}
