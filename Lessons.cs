using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV {
 const string LessonRoot="https://wjw.sz.gov.cn/ztzl/jjzskds/gzjjzs/";
 const string LessonHint="深圳市卫健委  ·  急救知识口袋书  ·  公开替代片库，仅供学习";
 static bool Lessons(Catalog site){return site!=null&&site.Key=="sz-aid";}
 static IEnumerable<Source> LessonSections(Catalog site){
  foreach(var dir in new[]{"jxsp","xcsp"})
   yield return new Source{Site=site,Category="lesson",Name=site.Name,Section=dir=="jxsp"?"教学视频":"宣传视频",Url=LessonRoot+dir+"/"};
 }
 static async Task<List<Entry>> LessonPage(Source src,int p){
  var html=Encoding.UTF8.GetString(await Get(src.Url+(p==1?"":"index_"+p+".html"),desktop));
  var result=new List<Entry>();
  string card="<li>\\s*<a href=\"("+Regex.Escape(src.Url)+"content/post_[0-9]+\\.html)\"><img src=\"(https://wjw\\.sz\\.gov\\.cn/img/[0-9/]+\\.jpg)\"[^>]*>.*?<p>([^<]+)</p><span>([0-9-]+)</span>";
  foreach(Match m in Regex.Matches(html,card,RegexOptions.Singleline)){
   result.Add(new Entry{Site=src.Site,Label=src.Section,Title=WebUtility.HtmlDecode(m.Groups[3].Value),
    PlayId=m.Groups[1].Value,Image=m.Groups[2].Value,Detail="深圳市卫健委    ·    "+m.Groups[4].Value,UA=desktop});
  }
  if(result.Count==0)throw new Exception("深圳市卫健委视频列表暂不可用");
  src.MoreLessons=html.Contains("class=\"next\" href=\""+src.Url+"index_"+(p+1)+".html\"");
  return result;
 }
 static async Task<string> LessonVideo(Entry ep){
  if(!Regex.IsMatch(ep.PlayId,"^"+Regex.Escape(LessonRoot)+@"(?:jxsp|xcsp)/content/post_[0-9]+\.html$"))throw new Exception("课程地址无效");
  var html=Encoding.UTF8.GetString(await Get(ep.PlayId,desktop));
  var options=Regex.Match(html,@"var\s+playerOpt\s*=\s*(\{[^\r\n]+?\})\s*;");
  if(options.Success){
   var streams=Json(Read(Json(options.Groups[1].Value),"source"));
   foreach(string key in new[]{"HD","SD","LD"}){
    string url=Read(streams,key);
    if(Regex.IsMatch(url,@"^https://gdvideo\.southcn\.com/[a-zA-Z0-9/_-]+\.mp4$"))return url;
   }
  }
  throw new Exception("课程未提供可播放的视频");
 }
 async Task CheckLessons(){
  ChangeTab(true);
  nav.SelectedItem=nav.Items.Cast<Source>().Single(x=>Lessons(x.Site));
  await WaitShelf();
  if(!section.MoreLessons||Providers("测试",true).Any(x=>Lessons(x.Site)))throw new Exception("课程分页或检索范围错误");
  var first=list;
  Log("教学视频首页 "+first.Count);
  await Task.Delay(900);Capture(w,"lessons.png");
  TurnPage(1);await WaitShelf();
  if(page!=2||section.MoreLessons||list.Any(x=>first.Any(y=>y.PlayId==x.PlayId)))throw new Exception("课程翻页错误");
  Log("教学视频第二页 "+list.Count);
  await Watch(list.First(),true);
  SelectSection(sections.Single(x=>x.Section=="宣传视频"));await WaitShelf();
  Log("宣传视频 "+list.Count);
  await Watch(list.First(),true);
  if(activeDeck!=null||section.Section!="宣传视频"||page!=1)throw new Exception("未返回课程列表");
  Log("PASS 深圳市卫健委公开替代片库，分类、分页、主窗口实播和返回");
 }
}
