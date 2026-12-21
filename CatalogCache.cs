using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;

// Only configuration and catalogue metadata are persisted. Search terms stay
// in this process, including any HLS URLs embedded in search results.
partial class TV {
 static readonly string cachePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinTVBox","Catalog-v1");
 static string CachedText(string name,int minutes){
  try{
   var file=new FileInfo(Path.Combine(cachePath,name));
   if(file.Exists&&file.Length<8000000&&file.LastWriteTimeUtc>DateTime.UtcNow.AddMinutes(-minutes))
    return File.ReadAllText(file.FullName,Encoding.UTF8);
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return null;
 }
 static void SaveText(string name,string text){
  try{
   Directory.CreateDirectory(cachePath);
   string path=Path.Combine(cachePath,name),tmp=path+"."+Guid.NewGuid().ToString("N");
   File.WriteAllText(tmp,text,new UTF8Encoding(false));
   try{if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
   finally{if(File.Exists(tmp))File.Delete(tmp);}
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 static async Task<string> FetchConfig(){
  var data=await Get("https://www.xn--sss604efuw.cc/tv","curl/8.12.1");
  var raw=Encoding.ASCII.GetString(data);
  string json=raw.TrimStart().StartsWith("{")?Encoding.UTF8.GetString(data):Encoding.UTF8.GetString(Convert.FromBase64String(raw.Substring(raw.LastIndexOf("**",StringComparison.Ordinal)+2)));
  json=System.Text.RegularExpressions.Regex.Replace(json,@"(?m)^\s*//.*$","");
  var obj=Json(json);
  if(!obj.ContainsKey("sites")||!obj.ContainsKey("lives"))throw new IOException("片源配置格式错误");
  SaveText("sources.json",json);
  return json;
 }
 static async void RenewConfig(){
  try{await FetchConfig();}catch(Exception){ /* keep last usable snapshot */ }
 }
 static async void FetchCategories(string url){
  try{SaveText("rabbit.txt",Encoding.UTF8.GetString(await Get(url)));}
  catch(Exception){ /* optional provider; keep built-in categories */ }
 }
 static string HomeKey(Plugin site){
  // Keys come from the built-in provider list, never from a remote path.
  return (site.Native?"native-v1-home-":"home-")+site.Key+".json";
 }
 static List<Entry> CachedHome(Plugin site){
  var text=CachedText(HomeKey(site),1440);
  if(text==null)return null;
  try{
   var items=Items(Json(text),"items").Select(x=>new Entry{Site=site,Title=Read(x,"title"),Label=Read(x,"label"),Detail=Read(x,"detail"),
    Image=Read(x,"image").StartsWith("https://")?Read(x,"image"):null,FilmId=Read(x,"film")==""?null:Read(x,"film"),
    TypeId=Read(x,"type")==""?null:Read(x,"type"),Year=Read(x,"year")}).Where(x=>x.TypeId!=null||x.FilmId!=null).ToList();
   return items.Count>0?items:null;
  }catch(Exception){return null;}
 }
 static void RememberHome(Plugin site,List<Entry> data){
  if(data.Count==0)return;
  var rows=data.Take(160).Select(e=>new{title=e.Title,label=e.Label,detail=e.Detail,image=e.Image,film=e.FilmId,type=e.TypeId,year=e.Year}).ToArray();
  SaveText(HomeKey(site),new JavaScriptSerializer().Serialize(new{items=rows}));
 }
 async Task UpdateHome(Source src,int id){
  try{
   var updated=await PluginLoad(src,1);
   if(updated.Count==0||id!=version||parent!=null)return;
   RememberHome(src.Site,updated);
   // Never move a poster out from under a click. Use this snapshot next time.
   if(!String.IsNullOrEmpty(query.Text))return;
   status.Text="已更新首页缓存，重新进入片源可查看最新内容。";
  }catch(Exception){if(id==version&&parent==null)status.Text="暂时无法更新，正在显示本地片单。";}
 }
}
