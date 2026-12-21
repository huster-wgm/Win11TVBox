using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;

partial class TV {
 const string SixRoot="https://www.xb6v.com";
 const string SixKey="sixv";
 static readonly TimeSpan sixTimeout=TimeSpan.FromSeconds(1);
 static string SixText(string s){
  return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s,"<[^>]+>","")),@"\s+"," ").Trim();
 }
 static List<Entry> SixList(Catalog site,string html,bool home){
  var rows=new List<Entry>();
  var seen=new HashSet<string>();
  if(home){
   foreach(Match m in Regex.Matches(html,@"<option\s+value=""(/[a-z]+/)"">([^<]+)</option>",RegexOptions.IgnoreCase,sixTimeout)){
    if(seen.Add(m.Groups[1].Value))rows.Add(new Entry{Site=site,TypeId=m.Groups[1].Value,Title=SixText(m.Groups[2].Value),Label="分类",Detail=site.Name});
   }
  }
  // The site highlights search terms with markup inside title attributes.
  var posters=new Dictionary<string,string>();
  foreach(Match m in Regex.Matches(html,@"<a href=""(/[a-z0-9/]+\.html)"" class=""zoom""[\s\S]{0,512}?<img src=""(https://www\.66tutup\.com/[a-z0-9/._-]+)""",RegexOptions.IgnoreCase,sixTimeout))
   posters[m.Groups[1].Value]=m.Groups[2].Value;
  foreach(Match m in Regex.Matches(html,@"<h2>\s*<a href=""(/[a-z0-9/]+/\d+\.html)""[^""]*""bookmark""\s+title=""([^""]+)""",RegexOptions.IgnoreCase,sixTimeout)){
   string id=m.Groups[1].Value,title=SixText(m.Groups[2].Value),image;
   if(!seen.Add(id)||title=="")continue;
   posters.TryGetValue(id,out image);
   rows.Add(new Entry{Site=site,FilmId=id,Title=title,Label=site.Name,Detail="资源链接",Image=image});
  }
  return rows;
 }
 static async Task<List<Entry>> SixPage(Source src,int page,CancellationToken stop=default(CancellationToken)){
  if(page<1||page>9999)throw new ArgumentOutOfRangeException("page");
  string html;
  if(src.Category=="catalogSearch"){
   // Search result pages after the first require a server-generated search id.
   if(page!=1)return new List<Entry>();
   using(var request=new HttpRequestMessage(HttpMethod.Post,SixRoot+"/e/search/so.php")){
    request.Headers.ExpectContinue=false;
    request.Headers.Add("User-Agent",desktop);
    request.Headers.Referrer=new Uri(SixRoot);
    request.Content=new FormUrlEncodedContent(new Dictionary<string,string>{
    {"show","title"},{"tempid","1"},{"tbname","article"},{"mid","1"},{"dopost","search"},{"keyboard",src.Url},{"submit",""}});
    using(var response=await http.SendAsync(request,stop)){
     response.EnsureSuccessStatusCode();
     html=Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
    }
   }
  }else{
   var path=src.Category=="catalog"?"/":src.Url;
   if(!Regex.IsMatch(path,@"^/(?:[a-z]+/)?$"))throw new Exception("新6V 分类地址无效");
   html=Encoding.UTF8.GetString(await Get(SixRoot+path+(page==1?"":"index_"+page+".html"),desktop,stop));
  }
  return SixList(src.Site,html,src.Category=="catalog");
 }
 static List<Entry> SixLinks(Entry film,string html){
  var result=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"<a\b[^>]*?\bhref=['""]([^'""]+)['""][^>]*>(.*?)</a>",RegexOptions.IgnoreCase|RegexOptions.Singleline,sixTimeout)){
   var link=WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
   if(link.Length>4096||Regex.IsMatch(link,@"[\x00-\x1f]")||!seen.Add(link))continue;
   string kind;
   if(Regex.IsMatch(link,@"\Amagnet:\?xt=urn:btih:(?:[A-F0-9]{40}|[A-Z2-7]{32})(?:&[^#\s]*)?\z",RegexOptions.IgnoreCase))kind="磁力";
   else if(Regex.IsMatch(link,@"\Aed2k://\|file\|[^|]+\|\d+\|[a-fA-F0-9]{32}\|/\z"))kind="电驴";
   else if(ShareUrl("mmshare://"+link)!=null)kind="网盘";
   else continue;
   var title=SixText(m.Groups[2].Value);
   if(title==""||title.Contains("://")||title.StartsWith("magnet:"))title=film.Title;
   result.Add(new Entry{Site=film.Site,Label=kind,Title=title,Detail="新6V  ·  点击复制链接",ShareLink=link});
  }
  return result;
 }
 static async Task<List<Entry>> SixDetail(Entry film){
  if(!Regex.IsMatch(film.FilmId,@"\A/[a-z0-9/]+/\d+\.html\z"))throw new Exception("新6V 详情地址无效");
  return SixLinks(film,Encoding.UTF8.GetString(await Get(SixRoot+film.FilmId,desktop)));
 }
 static async Task<int> ProbeSix(){
  var site=new Catalog{Key=SixKey,Name="新6V",Cloud=true};
  try{
   var hits=await SixPage(new Source{Site=site,Category="catalogSearch",Url="星际穿越"},1);
   var film=hits.FirstOrDefault(x=>x.Title.StartsWith("星际穿越"));
   if(film==null)return 2;
   var links=await SixDetail(film);
   if(!links.Any(x=>x.Label=="磁力"))return 3;
   return 0;
  }catch(TaskCanceledException){return 4;}catch(Exception){return 5;}
 }
 async Task CheckSix(){
  var src=sources.Single(s=>s.Site!=null&&s.Site.Key==SixKey);
  if(Providers("测试",true).Any(x=>x.Site==src.Site)||!cloudSites.Contains(src.Site))throw new Exception("资源搜索范围错误");
  var homeRows=await SixPage(src,1);
  var category=homeRows.First(x=>x.TypeId!=null);
  var second=await SixPage(new Source{Site=src.Site,Category="catalogCategory",Url=category.TypeId},2);
  Log("新6V 分类 "+homeRows.Count(x=>x.TypeId!=null)+" 推荐 "+homeRows.Count(x=>x.FilmId!=null)+" "+category.Title+"第 2 页 "+second.Count);
  if(second.Count==0||!homeRows.Any(x=>x.FilmId!=null))throw new Exception("新6V 列表不完整");
  Log("新6V 正在检索");
  var hits=await NativePage(new Source{Site=src.Site,Url="星际穿越",Category="catalogSearch"},1);
  Log("新6V 检索返回 "+hits.Count+" 项，正在读取详情");
  var film=hits.First(x=>x.Title.StartsWith("星际穿越"));
  var links=await ShareRows(film);
  if(!links.Any(x=>x.Label=="磁力")||links.Any(x=>x.PlayId!=null||x.Url!=null))throw new Exception("新6V 资源识别失败");
  Log("PASS 新6V 检索 "+hits.Count+" 项，首项 "+String.Join("、",links.GroupBy(x=>x.Label).Select(g=>g.Key+g.Count())));
 }
}
