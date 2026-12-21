using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string ClipKey="bili-popular-clips",ClipLabel="短视频 · B 站";
 static bool Clips(Catalog site){return site!=null&&site.Key==ClipKey;}
 bool InClips{get{return section!=null&&sub==null&&Clips(section.Site);}}
 static bool ClipAlternative(D site,string address){
  return ConfigName(address)=="饭太硬"&&Read(site,"type")=="3"&&Read(site,"key")=="爱刷"&&
   (Read(site,"api")=="csp_SsspGuard"||Read(site,"api")=="csp_Sssp");
 }
 static async Task<List<Entry>> ClipPage(Source src,int page){
  string key="popular-"+page;
  var cached=RecallWeb(src.Site,key);
  if(cached!=null)return cached;
  var data=await Request("x/web-interface/popular?ps=50&pn="+page,"data");
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(var item in Items(data,"list")){
   string bv=Read(item,"bvid"),cid=Read(item,"cid"),title=RoomText(Read(item,"title"));
   int seconds;
   if(!Regex.IsMatch(bv,@"\ABV[0-9a-zA-Z]{10}\z")||!Regex.IsMatch(cid,@"\A[1-9]\d{0,18}\z")||
    title==""||Read(item,"videos")!="1"||!Int32.TryParse(Read(item,"duration"),out seconds)||
    seconds<1||seconds>180||!seen.Add(bv))continue;
   rows.Add(new Entry{Site=src.Site,Title=title,BV=bv,Cid=cid,Label="短视频",Image=Cover(Read(item,"pic")),
    Number=TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),Detail=RoomText(Read(Field(item,"owner"),"name")),
    LastPage=Read(data,"no_more")=="True"?page:page+1});
  }
  return SaveWeb(src.Site,key,rows);
 }
 async Task CheckClips(){
  var sample=new D{{"key","爱刷"},{"api","csp_SsspGuard"},{"type",3}};
  var imports=Scan(DefaultAddress,new List<D>{sample,sample});
  if(imports.Resources.Count(Clips)!=1||Scan("https://example.org/tv",new List<D>{sample}).Resources.Any(Clips))
   throw new IOException("短视频去重或订阅隔离失败");
  var provider=sources.Single(x=>Clips(x.Site));
  if(provider.Site.Searchable||provider.Site.Changeable||Providers("测试",true).Any(x=>Clips(x.Site)))
   throw new IOException("短视频误入全源检索");
  ChangeTab(true);nav.SelectedItem=provider;await WaitShelf();
  if(!Find<Button>("next").IsVisible||!Find<Button>("next").IsEnabled)throw new IOException("短视频翻页不可用");
  var first=list[0].BV;
  Log("短视频首页 "+list.Count+" 项");
  Find<Button>("next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await WaitShelf();
  if(page!=2||list[0].BV==first||list.Any(x=>x.Cid==null||x.BV==null))throw new IOException("短视频翻页失败");
  Log("短视频第二页 "+list.Count+" 项");
  await Task.Delay(1200);Capture(w,"clips.png");
  query.Text=list[0].Title;Filter();
  if(rows.Items.Count==0||rows.Items.Count>=list.Count)throw new IOException("短视频筛选失败");
  query.Clear();Filter();
  var deck=new Deck(this,list[0],true);
  try{await deck.Start(true);await deck.VerifyBiliNext();await deck.VerifyClipEnd();}
  finally{deck.Close();}
  Log("PASS 短视频翻页、筛选、主窗口播放与切换下一条");
 }
}
