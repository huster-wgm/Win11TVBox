using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string lib="https://www.libvio.pw";
 void AddLib(List<D> sites){
  var site=sites.FirstOrDefault(x=>Read(x,"key")=="立播"&&Read(x,"api")=="csp_LibvioGuard");
  if(site==null||!site.ContainsKey("ext")||!(site["ext"] is D)||Read((D)site["ext"],"siteUrl").TrimEnd('/')!=lib)return;
  int i=0;
  foreach(var c in new[]{"0最近更新","1电影","2剧集","4番剧","3综艺","15日韩","16欧美"}){
   var n=Regex.Match(c,"^[0-9]+").Value;
   sources.Insert(i++,new Source{Category="lib",Name="立播",Section=c.Substring(n.Length),Url=n});
  }
 }
 bool OnLib{get{return nav.SelectedItem is Source&&((Source)nav.SelectedItem).Category=="lib";}}
 static bool testing;
 class SiteWindow:Window {
  public WebView2 web=new WebView2();
  public bool closed;
  public SiteWindow(bool hidden){
   Content=web;Title="WinTVBox  ·  立播";Width=1120;Height=760;
   if(hidden){Left=-5000;ShowInTaskbar=false;ShowActivated=false;}else WindowStartupLocation=WindowStartupLocation.CenterScreen;
   Closed+=(s,e)=>{closed=true;web.Dispose();};
  }
  public async Task Start(bool silent){
   Show();
   var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinTVBox",testing?"Sites":"Libvio"));
   if(closed)throw new OperationCanceledException();
   await web.EnsureCoreWebView2Async(env);
   var core=web.CoreWebView2;
   core.IsMuted=silent;
   core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;
   core.NewWindowRequested+=(s,e)=>e.Handled=true;
   core.DownloadStarting+=(s,e)=>e.Cancel=true;
   core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
   core.NavigationStarting+=(s,e)=>{if(!e.Uri.StartsWith(lib+"/",StringComparison.OrdinalIgnoreCase))e.Cancel=true;};
   core.ContainsFullScreenElementChanged+=(s,e)=>{
    if(core.ContainsFullScreenElement){WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;}
    else{WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;}
   };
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
 return {path:location.pathname,titles,episodes,disks:!!document.querySelector('.netdisk-cta'),ready:document.title.includes('LIBVIO')&&document.readyState!='loading'};
 })()";
 async Task<List<Entry>> LibPage(string path,Entry film=null){
  var window=new SiteWindow(true){Owner=w};
  try{
   await window.Start(true);window.web.CoreWebView2.Navigate(lib+path);
   for(int i=0;i<65&&!window.closed;i++){
    await Task.Delay(300);
    var json=await window.web.ExecuteScriptAsync(collect);if(json=="null")continue;
    var obj=Json(json);if(Read(obj,"path")!=path.Split('?')[0]||Read(obj,"ready")!="True")continue;
    var entries=new List<Entry>();var seen=new HashSet<string>();
    foreach(var x in Items(obj,film==null?"titles":"episodes")){
     string url=Read(x,"path"),name=Read(x,"title"),line=Read(x,"detail"),pic=Read(x,"pic");
     if(!Regex.IsMatch(url,film==null?@"^/detail/\d+\.html$":@"^/w/\d+-\d+-\d+\.html$")||!seen.Add(url))continue;
     entries.Add(new Entry{Title=name,Label=film==null?"立播":line,Detail=film==null?line:film.Title+"   ·   "+line,LibPath=url,Image=film==null&&pic.StartsWith("https://img.meituan.net/")?pic:null});
    }
    if(entries.Count==0&&film!=null&&Read(obj,"disks")=="True")throw new Exception("此片目前只有网盘资源，暂无站内播放线路。");
    if(entries.Count>0||i>9)return entries;
   }
   throw new Exception("立播页面未就绪，请稍后重试。");
  }finally{if(!window.closed)window.Close();}
 }
 static string LibAddress(Source src,int p){
  if(src.Category=="libquery")return "/search/-------------.html?wd="+Uri.EscapeDataString(src.Url);
  return src.Url=="0"?"/":"/type/"+src.Url+(p==1?"":"-"+p)+".html";
 }
 const string sample=@"(()=>{
 const f=[...document.querySelectorAll('iframe')].find(x=>x.getAttribute('src')?.startsWith('/vid/'));
 const d=f?.contentDocument;if(!d)return {};
 const b=d.querySelector('#tap-play,#lv-init-play');
 if(b&&b.offsetWidth&&!b.dataset.started){b.dataset.started='1';b.click();}
 const v=d.querySelector('video');
 if(!v)return {};
 if(v.currentSrc&&v.paused&&!v.dataset.tried){v.dataset.tried='1';v.play().catch(()=>{});}
 return {url:v.currentSrc};
 })()";
 async Task<string> StreamFor(Entry ep){
  var win=new SiteWindow(true){Owner=w,Title="立播   ·   "+ep.Detail+"   "+ep.Title};
  try{
   await win.Start(true);win.web.CoreWebView2.Navigate(lib+ep.LibPath);
   for(int i=0;i<80;i++){
    await Task.Delay(500);if(win.closed)throw new OperationCanceledException();
    var json=await win.web.ExecuteScriptAsync(sample);if(json=="null")continue;
    var data=Json(json);
    var url=Read(data,"url");if(url.StartsWith("https://")&&Media(url))return url;
   }
   throw new Exception("立播没有返回可播放的视频地址，请切换线路。");
  }finally{if(!win.closed)win.Close();}
 }
 async Task VerifyLib(){
  testing=true;await Refresh();
  for(int i=0;i<90&&list.Count==0;i++)await Task.Delay(300);
  Log("home "+list.Count+" "+list.First().Title);
  var src=sources.First(x=>x.Category=="lib"&&x.Section=="电影");
  foreach(var p in new[]{1,2})Log("movie "+p+" "+(await Load(src,p)).First().Title);
  var hits=await Load(new Source{Category="libquery",Url="信号"},1);Log("search "+hits.Count);
  var film=hits.First(x=>x.Title=="第二个信号");Play(film);for(int n=0;n<90&&parent==null;n++)await Task.Delay(300);if(parent==null)throw new Exception(status.Text);var eps=list;
  Log("episodes "+eps.Count);Back();await Task.Delay(900);
var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1020,730,96,96,System.Windows.Media.PixelFormats.Pbgra32);
  bmp.Render((System.Windows.Media.Visual)w.Content);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine(root,"preview.png")))enc.Save(f);

  list=eps;foreach(var ep in eps.GroupBy(x=>x.Label).Select(g=>g.First()).Take(2)){try{await Watch(ep,true);}catch(Exception ex){Log(ex.Message);}}
 }
}
