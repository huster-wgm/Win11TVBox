using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string KkMirror="https://tv.yydsys.top/";
 const string MacShareKey="mac-share-";
 static bool MacShare(Catalog site){return site!=null&&site.Key!=null&&site.Key.StartsWith(MacShareKey,StringComparison.Ordinal);}
 static string ShareMirror(string address,string api,D site){
  bool kk=api=="csp_KkSsGuard"||api=="csp_KkSs";
  if(!kk&&api!="csp_UuSsGuard"&&api!="csp_UuSs")return null;
  var ext=Field(site,"ext");
  if(Read(ext,"siteUrl")!="")return PanEndpoint(site);
  if(Read(ext,"host")!=""||Read(ext,"searchApi")!=""||Read(ext,"login")!=""||Read(site,"ext").StartsWith("http"))return null;
  return ConfigName(address)=="饭太硬"?(kk?KkMirror:UcOrigin):null;
 }
 static List<Entry> ShareTitles(Catalog site,string html){
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"<h3>\s*<a\s+href=""/index\.php/vod/detail/id/([0-9]{1,12})\.html""[^>]*>([^<]{1,220})</a>\s*</h3>",RegexOptions.IgnoreCase)){
   string id=m.Groups[1].Value,title=RoomText(m.Groups[2].Value);
   if(title==""||!seen.Add(id))continue;
   rows.Add(new Entry{Site=site,FilmId=id,Title=title,Label=site.Name,Detail="网盘分享   ·   查看资源"});
   if(rows.Count>=100)break;
  }
  if(rows.Count==0&&!html.Contains("mac_total"))throw new IOException("未收到网盘搜索页");
  return rows;
 }
 static async Task<List<Entry>> MacSharePage(Source src,int page,CancellationToken stop){
  string term=Uri.EscapeDataString(src.Url);
  string path=page==1?"search.html?wd="+term:"search/page/"+page+"/wd/"+term+".html";
  var data=await SharePageBytes(src.Site,"index.php/vod/"+path,stop);
  stop.ThrowIfCancellationRequested();
  var html=Encoding.UTF8.GetString(data);
  var rows=ShareTitles(src.Site,html);
  int count;
  var total=Regex.Match(html,@"mac_total[""']\)\.text\(['""](\d{1,8})['""]\)");
  src.MoreShares=rows.Count>0&&(!Int32.TryParse(total.Groups[1].Value,out count)||page*10<count);
  return rows;
 }
 static List<Entry> ShareLinks(Catalog site,string html){
  var result=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"\sdata-clipboard-text=""([^""]{1,2048})""",RegexOptions.IgnoreCase)){
   var url=WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
   var row=new D{{"url",url}};
   string label=null;
   for(int i=0;i<panLabels.Length;i++)if(PanLink(row,i)!=null){label=panLabels[i];break;}
   if(Regex.IsMatch(url,@"\Ahttps://pan\.xunlei\.com/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z"))label="迅雷";
   if(label==null||!seen.Add(url))continue;
   result.Add(new Entry{Site=site,Title=label+"网盘",Label=label,ShareLink=url,
    Detail=ManualShare(site)?url:new Uri(url).Host+(url.Contains("?pwd=")?"   ·   含提取码":"")});
   if(result.Count>=80)break;
  }
  return result;
 }
 static Task<List<Entry>> MacShareDetail(Entry film){
  // One pending request per visible result. Keep successful details for this list only.
  var pending=film.ShareRequest;
  if(pending==null||pending.IsFaulted||pending.IsCanceled||
     (pending.Status==TaskStatus.RanToCompletion&&pending.Result.Count==0))
   film.ShareRequest=FetchShareDetail(film);
  return film.ShareRequest;
 }
 static async Task<List<Entry>> FetchShareDetail(Entry film){
  if(!Regex.IsMatch(film.FilmId,@"\A[0-9]{1,12}\z"))throw new IOException("无效资源编号");
  var path="index.php/vod/detail/id/"+film.FilmId+".html";
  return ShareLinks(film.Site,Encoding.UTF8.GetString(await SharePageBytes(film.Site,path,CancellationToken.None)));
 }
 static async Task CheckMacShares(){
  var fixture=new D{{"type",3},{"key","样例"},{"api","csp_UuSsGuard"},{"searchable",0},{"changeable",1},{"ext",new D{{"siteUrl","https://resource.example.org/"}}}};
  var plan=Scan("https://example.org/tv",new List<D>{fixture});
  var item=plan.Resources.Single();
  if(!MacShare(item)||item.Searchable||!item.Cloud||item.Changeable||item.PanRoot!="https://resource.example.org/")throw new Exception("镜像配置映射错误");
  fixture.Remove("ext");
  if(Scan("https://example.org/tv",new List<D>{fixture}).Resources.Any())throw new Exception("缺少镜像时误用其他站点");
  var site=new Catalog{Key=MacShareKey+"test",Name="抠搜",PanRoot=KkMirror,Cloud=true,Changeable=false};
  string a="<h3><a href=\"/index.php/vod/detail/id/27.html\">甲</a></h3>";
  if(ShareTitles(site,a+a+a.Replace("27","../28")).Count!=1)throw new Exception("网盘编号校验错误");
  var html=String.Join("",new[]{"https://pan.quark.cn/s/demo","https://pan.quark.cn/s/demo","https://pan.quark.cn.example.org/s/a",
   "https://pan.xunlei.com/s/demo?pwd=1234","https://drive.uc.cn/s/demo?redirect=evil","javascript:void(0)"}
   .Select(url=>"<a data-clipboard-text=\""+url+"\">"));
  if(ShareLinks(site,html).Count!=2)throw new Exception("分享链接过滤错误");
  var src=new Source{Site=site,Url="唐"};
  var p1=await MacSharePage(src,1,CancellationToken.None);
  var p2=await MacSharePage(src,2,CancellationToken.None);
  if(p1.Count==0||p2.Count==0||p1.Select(x=>x.FilmId).Intersect(p2.Select(x=>x.FilmId)).Any())throw new Exception("网盘分页错误");
  Log("PASS 抠搜链接过滤、编号去重和两页检索 "+p1.Count+" / "+p2.Count);
 }
}
