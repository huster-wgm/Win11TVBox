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
 const string CzHint="厂长仅提供片目   ·   点击片名，在其他影视来源中查找可播放版本";
 bool hasCz;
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
 async Task SearchIndex(string term,int id){
  status.Text="正在搜索厂长片目…";
  using(var batch=new CancellationTokenSource(10000)){
   subscriptionSearch=batch;
   try{
    var bytes=await Get("https://czzy.xn--t75a.eu.org/czzysearch.php?wd="+Uri.EscapeDataString(term),desktop,batch.Token);
    if(id!=version)return;
    list=CzTitles(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
    status.Text=list.Count>0?CzHint:"厂长未找到匹配片目，可切换到影视继续查找";
   }catch(Exception ex){
    if(id==version)status.Text="厂长检索暂不可用   ·   "+ex.Message;
   }finally{
    if(subscriptionSearch==batch)subscriptionSearch=null;
    if(id==version){loading=false;Filter();}
   }
  }
 }
 void SearchTabs(StackPanel strip){
  var modes=new List<string>{null};
  if(hasCz)modes.Add(CzSection);
  if(cloudSites.Length>0)modes.Add("cloud");
  if(ManualSite(UcSection)!=null)modes.Add(UcSection);
  if(ManualSite(ZPanSection)!=null)modes.Add(ZPanSection);
  foreach(string mode in modes){
   var choice=new Button{Content=mode==null?"影视":mode==CzSection?"厂长片目":mode==UcSection?UcLabel:mode==ZPanSection?ZPanLabel:"网盘与磁力",
    Background=sub.Section==mode?selected:clear,Margin=new Thickness(0,0,6,0)};
   if(ManualMode(mode))choice.ToolTip="手动通过明文 HTTP 向 "+ManualSite(mode).Name+" 发送片名。仅查看和复制分享链接。";
   choice.Click+=(s,e)=>{if(sub.Section!=mode){sub.Section=mode;ShowList(1);}};
   strip.Children.Add(choice);
  }
 }
 async Task CheckCz(){
  if(!hasCz||Providers("仙",false).Any(x=>x.Name=="厂长"))throw new Exception("厂长检索范围错误");
  if(CzTitles("7|正常|||$$$7|重复|||$$$8|https://example.org|||$$$x|无效|||").Count!=1)throw new Exception("片目校验失败");
  ChangeTab(true);
  query.Text="仙";
  Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  var tab=Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x=>Equals(x.Content,"厂长片目"));
  var timer=System.Diagnostics.Stopwatch.StartNew();
  tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await WaitShelf();
  Log("厂长原始检索 仙 "+list.Count+" 项 "+timer.ElapsedMilliseconds+"ms");
  var previous=list;
  var poster=list.Single(x=>x.Title=="仙逆");
  if(poster.PlayId!=null||poster.FilmId!=null||!InIndex)throw new Exception("片目误作播放源");
  await Task.Delay(350);Capture(w,"changzhang.png");
  timer.Restart();
  Play(poster);
  for(int n=0;loading&&n<160&&!list.Any(x=>x.Title==poster.Title&&x.Site!=null);n++)await Task.Delay(100);
  Log("厂长片名转影视首条匹配 "+timer.ElapsedMilliseconds+"ms");
  var hit=list.First(x=>x.Title==poster.Title&&x.Site!=null);
  Play(hit);
  for(int i=0;i<450&&parent==null;i++)await Task.Delay(100);
  if(parent==null||!EpisodeGrid)throw new Exception("未进入选集 "+status.Text);
  var track=list.First(x=>x.Series==poster.Title&&EpisodeKey(x.Title)==EpisodeKey("01"));
  var deck=new Deck(this,track,true);
  try{
   await deck.Start(true,true);
   if(String.IsNullOrEmpty(deck.Actual)||deck.Actual=="厂长")throw new Exception("未识别实际播放源");
   Log("厂长片目 仙逆 第1集 实际播放 "+deck.Actual);
  }finally{deck.Close();}
  Back();Back();
  if(!InIndex||list!=previous||rows.SelectedItem!=poster||sub.Url!="仙")throw new Exception("片目返回失败");
  Log("PASS 厂长仅检索、跨源选集、主窗实播、返回片目");
 }
}
