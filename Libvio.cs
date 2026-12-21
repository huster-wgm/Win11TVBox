using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string lib="https://www.libvio.pw";
 void AddLib(List<D> sites){
  if(!sites.Any(IsLibSite))return;
  int i=0;
  foreach(var c in new[]{"0最近更新","1电影","2剧集","4番剧","3综艺","15日韩","16欧美"}){
   var n=Regex.Match(c,"^[0-9]+").Value;
   sources.Insert(i++,new Source{Category="lib",Name="立播",Section=c.Substring(n.Length),Url=n});
  }
 }
 bool OnLib{get{return nav.SelectedItem is Source&&((Source)nav.SelectedItem).Category=="lib";}}
 // Keep the parser in the main visual tree without a second top-level HWND.
 sealed class SiteParser {
  readonly Panel host;
  readonly Window main;
  public readonly WebView2 web=new WebView2{Width=1120,Height=760,Focusable=false,IsHitTestVisible=false};
  public bool closed;
  public SiteParser(TV tv,Grid visible=null){
   host=(Panel)visible??tv.Find<Canvas>("siteHost");main=tv.w;
   if(visible==null)Canvas.SetLeft(web,-1200);
   else{web.Width=web.Height=Double.NaN;}
   host.Children.Add(web);
   main.Closed+=OnClosed;
  }
  void OnClosed(object sender,EventArgs e){Close();}
  public void Close(){
   if(closed)return;
   closed=true;main.Closed-=OnClosed;
   host.Children.Remove(web);web.Dispose();
  }
  public async Task Start(string origin=lib){
   bool system=origin==SystemOrigin;
   var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinTVBox",system?"SystemVideo":origin==PdRoot?"PianDi":origin==WcRoot?"Wencai":origin==GzRoot?"Gz360":origin==MusicRoot?"Music":origin==WasuRoot?"Wasu":origin==MddRoot?"Mdd":origin==ListenRoot?"Listen":origin==lib?"Libvio":origin==BtRoot?"Bttwoo":origin==DmRoot?"Dm84":origin==YyOrigin?"YY":"Douyu"));
   if(closed)throw new OperationCanceledException();
   if(system||origin==GzRoot||origin==WcRoot||origin==PdRoot){
    var options=env.CreateCoreWebView2ControllerOptions();
    options.IsInPrivateModeEnabled=true;await web.EnsureCoreWebView2Async(env,options);
   }else await web.EnsureCoreWebView2Async(env);
   if(closed)throw new OperationCanceledException();
   var core=web.CoreWebView2;
   core.IsMuted=true;
   if(system||origin==GzRoot||origin==WcRoot||origin==PdRoot)core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
   core.Settings.AreDefaultScriptDialogsEnabled=false;
   core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;
   core.NewWindowRequested+=(s,e)=>e.Handled=true;
   core.DownloadStarting+=(s,e)=>e.Cancel=true;
   core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
   core.NavigationStarting+=(s,e)=>{if(system?e.Uri!="about:blank":!e.Uri.StartsWith(origin+"/",StringComparison.OrdinalIgnoreCase))e.Cancel=true;};
  }
 }
 const string collect=@"(()=>{
 const boxes=[...document.querySelectorAll('a.stui-vodlist__thumb[href^=""/detail/""]')];
 const buttons=[...document.querySelectorAll('.detail-source-tab')];
 const titles=boxes.map(a=>({path:a.pathname,title:a.title,detail:a.innerText.trim().replace(/\s+/g,'  '),pic:a.dataset.original||''}));
 const episodes=[...document.querySelectorAll('.stui-content__playlist a[href^=""/w/""]')].map(a=>{
 const sid=a.closest('[data-sid]')?.dataset.sid;
 const line=buttons.find(b=>b.dataset.sid===sid);
 return {path:a.pathname,title:a.title||a.innerText,detail:line?.textContent.trim()||('线路 '+sid)};
 });
 const last=[...document.querySelectorAll('a[href]')].find(x=>x.textContent.trim()==='尾页');
 const pages=last?.pathname.match(/-(\d+)(?:---)?\.html$/);
 return {path:location.pathname,titles,episodes,last:pages?.[1]||'',disks:!!document.querySelector('.netdisk-cta'),ready:document.title.includes('LIBVIO')&&document.readyState!='loading'};
 })()";
 async Task<List<Entry>> LibPage(string path,Entry film=null,CancellationToken stop=default(CancellationToken)){
  stop.ThrowIfCancellationRequested();
  var window=new SiteParser(this);
  try{
   await window.Start();stop.ThrowIfCancellationRequested();window.web.CoreWebView2.Navigate(lib+path);
   for(int i=0;i<65&&!window.closed;i++){
    await Task.Delay(300,stop);
    var json=await window.web.ExecuteScriptAsync(collect);if(json=="null")continue;
    var obj=Json(json);if(Read(obj,"path")!=path.Split('?')[0]||Read(obj,"ready")!="True")continue;
    int lastPage;
    Int32.TryParse(Read(obj,"last"),out lastPage);
    if(path=="/")lastPage=1;
    var entries=new List<Entry>();var seen=new HashSet<string>();
    foreach(var x in Items(obj,film==null?"titles":"episodes")){
     string url=Read(x,"path"),name=Read(x,"title"),line=Read(x,"detail"),pic=Read(x,"pic");
     if(!Regex.IsMatch(url,film==null?@"^/detail/\d+\.html$":@"^/w/\d+-\d+-\d+\.html$")||!seen.Add(url))continue;
     entries.Add(new Entry{LastPage=lastPage,Title=name,Label=film==null?"立播":line,Detail=film==null?line:film.Title+"   ·   "+line,LibPath=url,Image=film==null&&pic.StartsWith("https://img.meituan.net/")?pic:null});
    }
    if(entries.Count==0&&film!=null&&Read(obj,"disks")=="True")throw new Exception("此片目前只有网盘资源，暂无站内播放线路。");
    if(entries.Count>0||i>9){
     // Prefer the direct BD line while retaining other lines for manual and automatic retries.
     return film==null?entries:entries.OrderBy(x=>x.Label=="BD播放"?0:1).ToList();
    }
   }
   throw new Exception("立播页面未就绪，请稍后重试。");
  }finally{if(!window.closed)window.Close();}
 }
 static string LibAddress(Source src,int p){
  if(src.Category=="libquery"){
   var term=Uri.EscapeDataString(src.Url);
   return p==1?"/search/-------------.html?wd="+term:"/search/"+term+"----------"+p+"---.html";
  }
  return src.Url=="0"?"/":"/type/"+src.Url+(p==1?"":"-"+p)+".html";
 }
 const string sample=@"(()=>{
 const f=[...document.querySelectorAll('iframe')].find(x=>x.getAttribute('src')?.startsWith('/vid/'));
 const d=f?.contentDocument;if(!d)return {stage:f?'frame':'page'};
 const b=d.querySelector('#tap-play,#lv-init-play');
 if(b&&b.offsetWidth&&!b.dataset.started){b.dataset.started='1';b.click();}
 const v=d.querySelector('video');
 if(!v)return {stage:b?'control':'no-video'};
 if(v.currentSrc&&v.paused&&!v.dataset.tried){v.dataset.tried='1';v.play().catch(()=>{});}
 return {url:v.currentSrc,stage:v.error?'video-error':v.currentSrc.split(':')[0]||'loading'};
 })()";
 async Task<string> StreamFor(Entry ep,Func<bool> cancelled,bool test){
  string phase="";
  var win=new SiteParser(this);
  try{
   await win.Start();win.web.CoreWebView2.Navigate(lib+ep.LibPath);
   for(int i=0;i<32;i++){
    await Task.Delay(500);if(win.closed||cancelled())throw new OperationCanceledException();
    var json=await win.web.ExecuteScriptAsync(sample);if(json=="null")continue;
    var data=Json(json);
    if(test&&phase!=Read(data,"stage")){phase=Read(data,"stage");Log("立播页面 "+phase);}
    var url=Read(data,"url");if(url.StartsWith("https://")&&Media(url))return url;
   }
   throw new Exception("立播没有返回可播放的视频地址，请切换线路。");
  }finally{if(!win.closed)win.Close();}
 }
 async Task CheckLibPlayer(){
  var hits=await Load(new Source{Category="libquery",Url="信号"},1);
  var film=hits.FirstOrDefault(x=>x.Title=="第二个信号")??hits.First();
  Log("立播搜索 "+hits.Count+" 项 "+film.Title);
  list=await ReadFilm(film);
  if(list.Count==0)throw new Exception("立播无分集");
  Exception last=null;
  foreach(var ep in list.GroupBy(e=>e.Label).Select(g=>g.First()).Take(3)){
   try{await Watch(ep,true);last=null;break;}catch(Exception err){last=err;}
  }
  if(last!=null)throw last;
  if(Find<Canvas>("siteHost").Children.Count!=0)throw new Exception("解析组件未释放");
  Log("PASS 立播主窗口解析和实播");
 }
}
