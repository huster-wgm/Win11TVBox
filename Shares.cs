using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 Catalog[] cloudSites=new Catalog[0];
 bool CloudResults{get{return sub==null?section!=null&&section.Site!=null&&section.Site.Cloud:sub.Category=="all"&&sub.Section=="cloud";}}

 // A share is not a stream. Accept only the providers and link forms used by these adapters.
 static string ShareUrl(string value){
  const string prefix="mmshare://";
  if(value==null||value.Length>2048||!value.StartsWith(prefix,StringComparison.Ordinal))return null;
  var raw=value.Substring(prefix.Length);
  if(!Regex.IsMatch(raw,@"\Ahttps://pan\.(?:baidu\.com|quark\.cn)/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z"))return null;
  return raw;
 }
 static async Task<List<Entry>> ShareRows(Entry film){
  if(film.Site.Key==SixKey)return await SixDetail(film);
  var detail=Items(await PluginCall(film.Site,"detail",film.FilmId),"list").FirstOrDefault();
  var links=new List<Entry>();
  var seen=new HashSet<string>(StringComparer.Ordinal);
  foreach(var ep in ParseEpisodes(film,detail)){
   var url=ShareUrl(ep.PlayId);
   if(url==null||!seen.Add(url))continue;
   links.Add(new Entry{Site=film.Site,ShareLink=url,Title=ep.Title,Label=ep.Label,
    Detail=new Uri(url).Host+(url.Contains("?pwd=")?"   ·   含提取码":"")});
  }
  return links;
 }
 async Task OpenShare(Entry entry,int id,int v){
  if(entry.ShareLink!=null){
   try{Clipboard.SetText(entry.ShareLink);status.Text="已复制资源链接。";}
   catch(System.Runtime.InteropServices.ExternalException){status.Text="剪贴板正忙，请重试。";}
   return;
  }
  status.Text="正在读取资源链接…";
  try{
   var links=await ShareRows(entry);
   if(id!=playing||v!=version||!CloudResults)return;
   if(links.Count==0){status.Text="没有可识别的分享链接。";return;}
   loading=false;versions=null;parent=list;oldFilter=query.Text;list=links;query.Clear();Filter();Adjust();
   Find<TextBlock>("heading").Text=entry.Title;
   status.Text="点击复制资源链接。链接有效期和访问权限由资源提供方决定。";
  }catch(Exception ex){if(id==playing&&v==version)status.Text=ex.Message;}
 }
 async Task CheckCloud(){
  if(ShareUrl("mmshare://https://pan.baidu.com.example.org/s/test")!=null||
     ShareUrl("mmshare://file:///example")!=null||
     ShareUrl("mmshare://https://pan.baidu.com/s/example?pwd=1234")==null)
   throw new Exception("分享链接校验失败");
  if(cloudSites.Count(x=>x.Plugin!=null)!=3||Providers("仙逆",false).Any(s=>s.Site!=null&&s.Site.Cloud))
   throw new Exception("网盘搜索范围错误");
  var pending=cloudSites.Where(x=>x.Plugin!=null).ToList();
  foreach(string word in new[]{"仙逆","唐"}){
   sub=new Source{Name=word,Url=word,Category="all",Section="cloud"};
   page=1;loading=true;
   await SearchAll(sub,1,++version);
   Log("资源搜索 "+word+" "+status.Text);
   foreach(var site in pending.ToArray()){
    var hits=list.Where(x=>x.Site==site).ToList();
    Log(site.Name+" 检索 "+hits.Count+" 项");
    var saved=list;
    int index=0;
    foreach(var film in hits.Take(5)){
     index++;
     await OpenShare(film,++playing,version);
     if(parent==saved)break;
    }
    if(parent!=saved)continue;
    if(list.Count==0||list.Any(e=>e.ShareLink==null||e.PlayId!=null||e.Url!=null))
     throw new Exception(site.Name+" 分享数据异常");
    Log("PASS "+site.Name+" 第 "+index+" 项 "+list.Count+" 条分享 "+new Uri(list[0].ShareLink).Host);
    Back();
    if(list!=saved)throw new Exception("网盘返回失败");
    pending.Remove(site);
   }
   if(pending.Count==0)break;
  }
  sub=null;
  if(pending.Count!=0)throw new Exception("未取得分享 "+String.Join("、",pending.Select(x=>x.Name)));
 }
}
