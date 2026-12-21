using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string SeedSection="seed-web",SeedLabel="聚剧 · 网页";
 bool hasSeed;
 static bool SeedSite(string address,D site){
  var api=Read(site,"api");
  return ConfigName(address)=="饭太硬"&&Read(site,"type")=="3"&&Read(site,"key")=="seed"&&
   (api=="csp_SeedhubGuard"||api=="csp_Seedhub")&&Read(site,"searchable","1")!="0";
 }
 static string SeedUrl(string word){
  if(String.IsNullOrWhiteSpace(word)||word.Length>100||word=="."||word==".."||
    word.IndexOfAny(new[]{'/','\\'})>=0||word.Any(Char.IsControl))return null;
  return "https://www.seedhub.cc/s/"+Uri.EscapeDataString(word)+"/?page=1";
 }
 Task OpenSeed(string word,Action<CoreWebView2> fixture=null){
  var url=SeedUrl(word);
  if(url==null){status.Text="请使用不含斜杠的片名。";return Task.CompletedTask;}
  return OpenSharePreview(new Entry{DirectInput=true,ShareLink=url,SeedQuery=word},fixture);
 }
 async Task SeedMenu(Action<CoreWebView2> fixture=null){
  var page=sharePage;
  var entry=previewEntry;
  if(entry==null||entry.SeedQuery==null||page==null||page.CoreWebView2==null||
     !ShareNavigation(new Uri(entry.ShareLink),page.CoreWebView2.Source))return;
  var message=Find<TextBlock>("shareStatus");
  var button=Find<Button>("seedShares");
  var source=page.CoreWebView2.Source;
  try{
   // Accept only visible public anchors. Do not follow arbitrary redirectors or parse scripts.
   string json=await page.ExecuteScriptAsync(@"Array.from(document.querySelectorAll('a[href]')).slice(0,1500)
    .filter(a=>a.getClientRects().length&&getComputedStyle(a).visibility==='visible'&&a.href.length<=2048&&a.href.startsWith('https://')&&a.pathname.startsWith('/s/'))
    .slice(0,80).map(a=>a.href)");
   if(page!=sharePage||page.CoreWebView2.Source!=source)return;
   var urls=(new JavaScriptSerializer().Deserialize<string[]>(json)??new string[0]).Where(CanPreviewShare).Distinct().Take(30).ToList();
   if(urls.Count==0){message.Text="本页没有可预览的公开分享链接。请先打开影片详情，或返回其他来源。";return;}
   var menu=new ContextMenu{PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
   foreach(var url in urls){
    var uri=new Uri(url);
    var item=new MenuItem{Header=uri.Host+"   "+uri.AbsolutePath,ToolTip="在主窗口打开分享页，关闭聚剧页面"};
    item.Click+=async(s,e)=>{
     if(sharePage!=page||page.CoreWebView2.Source!=source)return;
     var target=AddressEntry(url,false);
     if(target==null||target.ShareLink==null)return;
     CloseSharePreview();
     await OpenSharePreview(target,fixture);
    };
    menu.Items.Add(item);
   }
   button.ContextMenu=menu;menu.IsOpen=true;
  }catch(Exception){if(sharePage==page)message.Text="未能读取当前页面，请等加载完成后重试。";}
 }
 async Task CheckSeed(bool online){
  var demo=new D{{"key","seed"},{"type",3},{"api","csp_SeedhubGuard"}};
  if(!hasSeed||!Scan(DefaultAddress,new System.Collections.Generic.List<D>{demo}).Seed||
    SeedSite("https://example.org/tv",demo)||SeedUrl("..")!=null||SeedUrl("a/b")!=null||
    SeedUrl("A & B")!="https://www.seedhub.cc/s/A%20%26%20B/?page=1")throw new IOException("聚剧识别或片名编码错误");
  demo["searchable"]=0;
  if(SeedSite(DefaultAddress,demo))throw new IOException("未遵循搜索开关");
  var saved=sub;var before=list;
  try{
   sub=new Source{Category="all",Section="cloud",Url="仙逆"};
   var bar=new StackPanel();SearchTabs(bar);
   if(!bar.Children.OfType<Button>().Any(x=>Equals(x.Content,SeedLabel)))throw new IOException("缺少聚剧入口");
   var done=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
   await OpenSeed(sub.Url,core=>{
    core.IsMuted=true;
    core.NavigationCompleted+=(s,e)=>done.TrySetResult(e.HttpStatusCode);
    if(online)return;
    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
    core.WebResourceRequested+=(s,e)=>{
     string html=@"<!doctype html><meta charset=utf-8><a href='https://pan.quark.cn/s/demo'>夸克</a>
      <a href='https://pan.quark.cn/s/demo'>重复</a><a href='https://pan.baidu.com/s/test?pwd=Ab12'>百度</a>
      <a hidden href='https://pan.quark.cn/s/hide'>隐藏</a><a href='https://pan.quark.cn.example.org/s/bad'>错误</a>
      <a href='https://www.seedhub.cc/s/other'>站内</a>";
     e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html");
    };
   });
   if(sharePage==null||Window.GetWindow(sharePage)!=w||!sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled)throw new IOException("聚剧未在原窗口隔离加载");
   if(await Task.WhenAny(done.Task,Task.Delay(18000))!=done.Task)throw new IOException("聚剧站点未响应");
   if(online){
    Log("聚剧网页 HTTP "+done.Task.Result);
    for(int i=0;i<16;i++){
     await Task.Delay(500);
     if(await sharePage.ExecuteScriptAsync(@"Array.from(document.querySelectorAll('div.cover-container .cover,ul.movies li')).some(x=>x.innerText.includes('仙逆')||x.querySelector('img[alt*=仙逆]'))")=="true"){
      Log("PASS 聚剧网页显示匹配片目，未验证网盘文件");return;
     }
    }
    throw new IOException("未显示匹配片目，可能需要网站验证");
   }
   var opened=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
   await SeedMenu(core=>{
    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
    core.WebResourceRequested+=(s,e)=>{
     e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("<html>Test</html>")),200,"OK","Content-Type: text/html");
    };
    core.NavigationCompleted+=(s,e)=>opened.TrySetResult(e.HttpStatusCode);
   });
   var button=Find<Button>("seedShares");
   if(button.ContextMenu==null||button.ContextMenu.Items.Count!=2||!button.IsVisible||Find<Button>("shareCopy").IsVisible)throw new IOException("分享识别或菜单状态错误");
   ((MenuItem)button.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
   if(await Task.WhenAny(opened.Task,Task.Delay(8000))!=opened.Task||opened.Task.Result!=200||sharePage==null||
      sharePage.CoreWebView2.Source!="https://pan.quark.cn/s/demo"||Window.GetWindow(sharePage)!=w||button.IsVisible||
      !Find<Button>("shareCopy").IsVisible||!sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled)
    throw new IOException("未在原窗口切换到隔离网盘预览");
   CloseSharePreview();
   if(sharePage!=null||list!=before||!Find<Grid>("libraryView").IsVisible||button.IsVisible)throw new IOException("返回错误");
   Log("PASS 聚剧入口、搜索开关、地址编码、隐私窗口、可见分享筛选、去重、切换到网盘预览和返回（本地样例）");
  }finally{CloseSharePreview();sub=saved;}
 }
}
