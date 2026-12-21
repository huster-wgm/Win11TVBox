using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 // Only profiles validated with native playback enter Providers().
 static readonly Dictionary<string,string> profiles=new Dictionary<string,string>{
  {"csp_YpanSoGuard","YpanSo"},{"csp_BpanSoGuard","BpanSo"},
  {"csp_YueTingGuard","有声小说"},{"csp_BttwooGuard","比特"},{"csp_Dm84Guard","巴士动漫"}
 };
 static readonly Dictionary<string,PluginSession> sessions=new Dictionary<string,PluginSession>();
 sealed class PluginSession {
  readonly SemaphoreSlim gate=new SemaphoreSlim(1);
  readonly string id;
  Process child;
  int generation;
  async void Retire(int ticket){
   await Task.Delay(TimeSpan.FromMinutes(2));
   await gate.WaitAsync();
   try{if(ticket==generation)Stop();}
   finally{gate.Release();}
  }
  public PluginSession(string id){this.id=id;}
  void Stop(){
   if(child==null)return;
   try{if(!child.HasExited)child.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
   child.Dispose();child=null;
  }
  async Task<D> Send(object[] request){
   if(child==null||child.HasExited){
    Stop();
    var folder=Path.Combine(root,"plugins");
    var info=new ProcessStartInfo(Path.Combine(folder,"node.exe"),"PluginHost.cjs "+id){
     WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
     RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
    info.EnvironmentVariables.Remove("NODE_OPTIONS");
    info.EnvironmentVariables.Remove("NODE_PATH");
    child=Process.Start(info);
   }
   string line=Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(request)));
   await child.StandardInput.WriteLineAsync(line);
   var result=await child.StandardOutput.ReadLineAsync();
   if(result==null)throw new IOException("插件进程已退出");
   return Json(result);
  }
  public async Task<D> Call(object[] request){
   if(!await gate.WaitAsync(9000))throw new TimeoutException("插件忙");
   D data;
   try{
    var task=Send(request);
    if(await Task.WhenAny(task,Task.Delay(23000))!=task)throw new TimeoutException("插件超时");
    data=await task;
   }catch{Stop();throw;}
   finally{
    if(child!=null)Retire(++generation);
    gate.Release();
   }
   if(data.ContainsKey("error"))throw new IOException("插件请求失败 · "+Read(data,"error"));
   return data;
  }
 }
 static Task<D> PluginCall(Catalog site,params object[] args){
  PluginSession session;
  lock(sessions){
   if(!sessions.TryGetValue(site.Plugin,out session))
    sessions.Add(site.Plugin,session=new PluginSession(site.Plugin));
  }
  return session.Call(args);
 }
 static async Task<List<Entry>> PluginPage(Source src,int p){
  var site=src.Site;
  if(src.Category=="catalogSearch")return CatalogFilms(site,await PluginCall(site,"search",src.Url,false,p));
  if(src.Category=="catalogCategory")return CatalogFilms(site,await PluginCall(site,"category",src.Url,p,false,new D()));
  var data=await PluginCall(site,"home",false);
  var result=Items(data,"class").Where(x=>Read(x,"type_id")!=""&&Read(x,"type_name")!="")
    .Select(x=>new Entry{Site=site,TypeId=Read(x,"type_id"),Title=Read(x,"type_name"),Label="分类",Detail=site.Name}).ToList();
  if(site.Plugin=="yueting"&&result.Count>0){
   result.AddRange(CatalogFilms(site,await PluginCall(site,"category",result[0].TypeId,1,false,new D())));
   return result;
  }
  try{result.AddRange(CatalogFilms(site,await PluginCall(site,"homeVod")));}
  catch(IOException){if(result.Count==0)throw;}
  return result;
 }
 static async Task<string> PluginStream(Entry ep){
  var data=await PluginCall(ep.Site,"play",ep.Label,ep.PlayId,new string[0]);
  var url=Read(data,"url");
  if(Read(data,"parse","0")!="0"||!Media(url))throw new IOException("插件没有返回可直接播放的地址");
  object headers;
  if(data.TryGetValue("header",out headers)&&headers is D){
   var ua=Read((D)headers,"User-Agent");
   if(System.Text.RegularExpressions.Regex.IsMatch(ua,@"\A[\x20-\x21\x23-\x5b\x5d-\x7e]{1,512}\z"))ep.UA=ua;
  }
  return new Uri(url).AbsoluteUri;
 }
}
