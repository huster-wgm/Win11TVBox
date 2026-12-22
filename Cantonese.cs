using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

partial class TV {
 const string MddRoot="https://www.mddcloud.com.cn";
 const string MddHint="埋堆堆官网试看   ·   搜索覆盖精选、电视剧和综艺在列的片目，播放范围由原站决定";
 static bool IsMdd(Catalog site){return site!=null&&site.Key=="mdd-preview";}
 static readonly Dictionary<string,string> mddTabs=new Dictionary<string,string>{
  {"/","精选"},{"/tab/820fb1eaf0f411e78c9a246e967656d2","电视剧"},{"/tab/ff8080816775403b01677d06c9e00d36","综艺"}};
 static async Task<List<Entry>> MddListing(Catalog site,string path,CancellationToken stop=default(CancellationToken)){
  if(!mddTabs.ContainsKey(path))throw new IOException("未知的粤迷分类");
  Tuple<DateTime,List<Entry>> cached;
  if(site.WebCache.TryGetValue(path,out cached)&&cached.Item1>DateTime.UtcNow)return cached.Item2;
  var html=Encoding.UTF8.GetString(await Get(MddRoot+path,desktop,stop));
  var films=new List<Entry>();
  var seen=new HashSet<string>();
  foreach(Match m in Regex.Matches(html,@"<a title=""([^""]{1,180})""[^>]*href=""/video/([a-f0-9]{32})\.html[^""]*""[^>]*>(.*?)</a>",RegexOptions.Singleline)){
   string id=m.Groups[2].Value,inner=m.Groups[3].Value;
   if(!inner.Contains("data-src=")||!seen.Add(id))continue;
   var title=RoomText(m.Groups[1].Value);
   var score=Regex.Match(title,@"\s+([0-9]\.[0-9])$");
   if(score.Success)title=title.Substring(0,score.Index);
   var cover=WebAttr(inner,"data-src");
   if(!Regex.IsMatch(cover,@"^https?://(?:qiniufile\.mddcloud\.com\.cn/prod/image|(?:live|test)-1254361794\.file\.myqcloud\.com/images)/[\w%./-]+\.(?:png|jpe?g)$",RegexOptions.IgnoreCase))cover=null;
   else cover="https://"+new Uri(cover).Host+new Uri(cover).AbsolutePath;
   var status=RoomText(Regex.Match(inner,@"<span[^>]*>([^<]{1,30})</span>").Groups[1].Value);
   films.Add(new Entry{Site=site,FilmId=id,Title=title,Label=site.Name,Image=cover,Detail="官网试看   "+status+(score.Success?"   "+score.Groups[1].Value+" 分":"")});
  }
  if(films.Count==0)throw new IOException("埋堆堆未返回片目");
  site.WebCache[path]=Tuple.Create(DateTime.UtcNow.AddMinutes(10),films);
  return films;
 }
 static async Task<List<Entry>> MddPage(Source src,int p,CancellationToken stop=default(CancellationToken)){
  if(p!=1&&src.Category=="catalogSearch")return new List<Entry>();
  if(src.Category=="catalogSearch"){
   var pages=await Task.WhenAll(mddTabs.Keys.Select(async path=>{
    try{return await MddListing(src.Site,path,stop);}catch(Exception){stop.ThrowIfCancellationRequested();return null;}
   }));
   if(pages.All(x=>x==null))throw new IOException("粤迷片目暂不可用");
   var term=Canon(src.Url);
   return pages.Where(x=>x!=null).SelectMany(x=>x).Where(x=>Canon(x.Title).Contains(term))
    .GroupBy(x=>x.FilmId).Select(g=>g.First().CopyWebRow()).ToList();
  }
  bool home=src.Category=="catalog";
  var all=await MddListing(src.Site,home?"/":src.Url,stop);
  src.MoreMdd=p*PosterCount<all.Count;
  var result=all.Skip((p-1)*PosterCount).Take(PosterCount).ToList();
  if(home)foreach(var tab in mddTabs.Where(x=>x.Key!="/"))
   result.Add(new Entry{Site=src.Site,TypeId=tab.Key,Title=tab.Value,Label="分类",Detail="官网试看"});
  return result;
 }
 static async Task<List<Entry>> MddEpisodes(Entry film){
  if(!Regex.IsMatch(film.FilmId,@"\A[a-f0-9]{32}\z"))throw new IOException("片目编号无效");
  var path="/video/"+film.FilmId+".html";
  var html=Encoding.UTF8.GetString(await Get(MddRoot+path,desktop));
  var title=RoomText(Regex.Match(html,@"<title>([^<]+?)第\d*集-埋堆堆").Groups[1].Value);
  var numbers=Regex.Matches(html,Regex.Escape(path)+@"\?num=(\d{1,5})</li>").Cast<Match>()
   .Select(m=>Int32.Parse(m.Groups[1].Value)).Where(n=>n>0).Distinct().OrderBy(n=>n);
  var result=numbers.Select(n=>new Entry{Site=film.Site,Series=title==""?film.Title:title,Title="第"+n+"集",Label="官网试看",
   PlayId=path+"?num="+n,Detail="埋堆堆 · 试看范围以官网为准"}).ToList();
  if(result.Count==0)throw new IOException("官网暂未列出可选分集");
  return result;
 }
 const string SystemOrigin="about:blank";
 partial class Deck {
  SiteParser preview;
  // Runs only in the application's empty direct-video document. No markup comes from the XML.
  const string SystemComments=@"(()=>{
    let canvas,ctx,rows=[],visible=false,last=-1,frame=0;
    function draw(){
     if(!visible)return;
     frame=requestAnimationFrame(draw);
     const now=video.currentTime*100;
     if(now===last)return;
     last=now;ctx.clearRect(0,0,1280,720);
     let lo=0,hi=rows.length,shown='';
     while(lo<hi){const m=(lo+hi)>>1;if(rows[m].At<now-1900)lo=m+1;else hi=m;}
     for(let i=lo;i<rows.length&&rows[i].At<=now;i++){
      const r=rows[i];if(r.End<=now)continue;
      const moving=r.Mode<4;
      const x=moving?1280-(now-r.At)*(1280+r.Width)/(r.End-r.At):640;
      const y=moving?66+r.Lane*42:r.Mode===4?549:18;
      ctx.textAlign=moving?'left':'center';
      ctx.fillStyle='#'+r.Color.toString(16).padStart(6,'0');
      ctx.strokeText(r.Text,x,y);ctx.fillText(r.Text,x,y);
      if(!shown)shown=r.Text;
     }
     canvas.shown=shown;
    }
    window.track=(op,k,val)=>{
     if(op==='overlay'){
      rows=k;val=true;
      if(!canvas){
       canvas=document.createElement('canvas');canvas.width=1280;canvas.height=720;
       canvas.style='position:absolute;inset:0;width:100%;height:100%;object-fit:contain;pointer-events:none';
       holder.appendChild(canvas);ctx=canvas.getContext('2d');
       ctx.font='31px Microsoft YaHei UI, sans-serif';ctx.textBaseline='top';
       ctx.lineWidth=3;ctx.lineJoin='round';ctx.globalAlpha=.9;
      }
     }else if(op==='sub-remove'){rows=[];val=false;}
     else if(k!=='sub-visibility')return;
     if(!canvas)return;
     cancelAnimationFrame(frame);visible=!!val;canvas.hidden=!visible;last=-1;canvas.shown='';draw();
    };
    window.trackState=()=>({visible,text:visible?canvas.shown:''});
   })();";
  async Task StartRoomVideo(Entry ep,int run){
   if(!live||!Regex.IsMatch(ep.Id??"", @"\A[1-9][0-9]{0,14}\z"))throw new IOException("直播间编号无效");
   string origin=ep.Room==Huya?HuyaOrigin:YyOrigin;
   systemVideo=true;
   Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
   var player=preview=new SiteParser(tv,Get<Grid>("mediaHost"));
   await player.Start(origin);
   if(closed||generation!=run)return;
   var core=player.web.CoreWebView2;
   Get<TextBlock>("sourceName").Text=ep.Room+" · 官网直播";
   opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   var ready=opened.Task;
   core.Navigate(origin+"/"+ep.Id);
   var monitor=ReadPreview(player,run,ep,room:true);
   await Task.WhenAny(ready,monitor,Task.Delay(15000));
   if(closed||generation!=run)return;
   if(!ready.IsCompleted)throw new IOException("直播间加载超时");
   await ready;
   if(testingDeck){
    Log("官网直播 "+ep.Room+" 主窗 "+width+"x"+height);
    using(var image=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,ep.Room+"-room.jpg")))
     await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Jpeg,image);
   }
  }
  // Keep at most two muted candidates active, replacing failed or stalled streams.
  // The winner stays in this WebView, so a single-use stream is never reopened.
  async Task<int> FirstStationFrame(SiteParser player,Entry[] stations,int run,string[] errors,bool[] hls,int timeout){
   var page=player.web;
   string urls=new JavaScriptSerializer().Serialize(stations.Select(e=>e.Url).ToArray());
   await page.ExecuteScriptAsync(@"document.body.style='margin:0;background:black';
    const urls="+urls+@",probes=[];
    function addProbe(){
     const v=document.createElement('video');
     v.muted=true;v.autoplay=true;
     v.style='position:absolute;inset:0;width:100%;height:100%;object-fit:contain;opacity:0';
     document.body.appendChild(v);
     v.src=urls[probes.length];probes.push(v);
    }
    function dropProbe(v){
     v.pause();v.removeAttribute('src');v.load();v.remove();v.retired=true;
    }
    addProbe();addProbe();void 0");
   var timer=System.Diagnostics.Stopwatch.StartNew();
   var retried=new bool[stations.Length];
   var started=new long[stations.Length];
   int launched=2;
   while(!closed&&generation==run){
    var sample=page.ExecuteScriptAsync("probes.map(v=>v.retired?-2:v.error||v.ended?-1:v.videoWidth&&v.readyState>=2&&v.currentTime>0.25&&!v.paused?1:0)");
    if(await Task.WhenAny(sample,Task.Delay(1800))!=sample)throw new IOException("直播组件无响应");
    if(closed||generation!=run)throw new OperationCanceledException();
    var states=new JavaScriptSerializer().Deserialize<int[]>(await sample);
    int winner=Array.IndexOf(states,1);
    if(winner>=0){
     await page.ExecuteScriptAsync(@"const video=probes["+winner+@"];
      for(const v of probes)if(v!==video&&!v.retired)dropProbe(v);
      const holder=document.createElement('div');holder.id='direct';
      document.body.appendChild(holder);holder.appendChild(video);video.style.opacity='1';
      "+SystemComments+"void 0");
     return winner;
    }
    if(states.Length!=launched)throw new IOException("直播试播状态不一致");
    bool pending=false;
    for(int i=0;i<states.Length;i++){
     if(states[i]==-2)continue;
     long age=timer.ElapsedMilliseconds-started[i];
     if(states[i]==0&&age<(launched<stations.Length?5500:timeout)){pending=true;continue;}
     if(states[i]==-1&&hls[i]&&!retried[i]&&errors[i]==null&&age<timeout){
      pending=retried[i]=true;
      await page.ExecuteScriptAsync("probes["+i+"].crossOrigin='anonymous';probes["+i+"].load()");
      continue;
     }
     bool more=launched<stations.Length;
     await page.ExecuteScriptAsync("dropProbe(probes["+i+"]);"+(more?"addProbe();":""));
     if(more){pending=true;started[launched++]=timer.ElapsedMilliseconds;}
    }
    if(!pending)break;
    await Task.Delay(125);
   }
   throw new NoStationFrame();
  }
  async Task StartSystemVideo(Entry ep,string url,int run,string agent,string referer,Entry[] stations,int timeout,Task warm){
   if(!Media(url)&&!(testingDeck&&tv.headerFixture!=null&&url==tv.headerFixture))throw new IOException("系统视频地址无效");
   Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
   var player=preview=new SiteParser(tv,audioOnly?null:Get<Grid>("mediaHost"));
   await player.Start(SystemOrigin);
   if(closed||generation!=run)return;
   var core=player.web.CoreWebView2;
   core.Settings.AreDefaultContextMenusEnabled=false;
   core.Settings.AreBrowserAcceleratorKeysEnabled=false;
   core.Settings.AreDevToolsEnabled=false;
   if(Webm(ep))BindLocalWebm(player,url,ep.LocalFile,run);
   // Apply only the supported media headers to this URL, including later range requests.
   var headers=new PlaybackHeaders();
   var media=stations==null?new[]{new Uri(url)}:stations.Select(e=>new Uri(e.Url)).ToArray();
   var expected=media.ToArray();
   var reported=new bool[media.Length];
   var errors=new string[media.Length];
   var hls=media.Select(u=>Hls(u.AbsoluteUri)).ToArray();
   core.WebResourceResponseReceived+=(sender,e)=>{
    if(player.closed||generation!=run||closed)return;
    Uri target;
    if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out target))return;
    int index=Array.IndexOf(expected,target);
    if(index<0)return;
    int code=e.Response.StatusCode;
    var type=e.Response.Headers.Contains("Content-Type")?e.Response.Headers.GetHeader("Content-Type").Split(';')[0]:"";
    if(Hls(target.AbsoluteUri)||type.EndsWith("mpegurl",StringComparison.OrdinalIgnoreCase))hls[index]=true;
    if(testingDeck&&!reported[index]){
     reported[index]=true;
     Log("系统视频响应 "+target.IdnHost+" "+code+" "+(Regex.IsMatch(type,@"^[a-zA-Z0-9.+/-]{1,70}$")?type:""));
    }
    if(code>=300&&code<400&&e.Response.Headers.Contains("Location")){
     Uri next;
     if(Uri.TryCreate(target,e.Response.Headers.GetHeader("Location"),out next)&&Media(next.AbsoluteUri)){
      expected[index]=next;reported[index]=false;
      if(testingDeck)Log("系统视频重定向 "+next.Scheme+" "+next.IdnHost+" HLS="+Hls(next.AbsoluteUri));
     }
    }
    if(code>=400&&code<=599){
     errors[index]=StreamFailure(code);
     if(!Webm(ep)&&(stations==null||stations[index]==stationWinner))streamError=errors[index];
    }
   };
   headers.Set("User-Agent",agent);headers.Set("Referer",referer);
   if(headers.Agent!=null||headers.Referer!=null){
    core.AddWebResourceRequestedFilter("*",Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.Media);
    core.WebResourceRequested+=(sender,args)=>{
     if(player.closed||generation!=run)return;
     Uri target;
     if(!Uri.TryCreate(args.Request.Uri,UriKind.Absolute,out target)||!media.Contains(target))return;
     if(headers.Agent!=null)args.Request.Headers.SetHeader("User-Agent",headers.Agent);
     if(headers.Referer!=null)args.Request.Headers.SetHeader("Referer",headers.Referer);
    };
   }
   var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   core.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
   core.Navigate("about:blank");
   if(await Task.WhenAny(loaded.Task,Task.Delay(5000))!=loaded.Task||!await loaded.Task)throw new IOException("系统视频组件未加载");
   if(closed||generation!=run)return;
   bool anonymous=ep.Site!=null&&ep.Site.Key=="糯米";
   if(stations!=null){
    int selected=await FirstStationFrame(player,stations,run,errors,hls,timeout);
    if(closed||generation!=run)return;
    stationWinner=ep=stations[selected];
   }else await player.web.ExecuteScriptAsync(@"document.body.style='margin:0;background:black';
    const holder=document.createElement('div');holder.id='direct';document.body.appendChild(holder);
    const video=document.createElement('video');video.style='width:100%;height:100%;object-fit:contain';
    video.muted=true;video.autoplay=true;holder.appendChild(video);
    "+SystemComments+@"
    "+(anonymous?"video.crossOrigin='anonymous';":"")+@"
    video.src="+new JavaScriptSerializer().Serialize(url)+";void 0");
   if(closed||generation!=run)return;
   Get<TextBlock>("sourceName").Text=(audioOnly?"系统音频 · ":"系统视频 · ")+Get<TextBlock>("sourceName").Text;
   var ready=opened.Task;
   var monitor=ReadPreview(player,run,ep,true,stations==null&&!anonymous&&(NativeHls(ep)||(live||ep.Site!=null&&ep.Site.Api!=null)&&Hls(url)));
   var finished=await WaitForDecoder(ready,monitor,timeout,warm);
   if(closed||generation!=run)return;
   if(finished==warm&&!ready.IsCompleted)throw new IOException("首选线路加载较慢，已找到同集备用线路");
   if(!ready.IsCompleted)throw new IOException(streamError??"系统视频加载超时，可尝试完整版");
   await ready;
  }
  readonly List<object[]> previewCommands=new List<object[]>();
  static bool PreviewManifest(Catalog site,string url){
   if(Gz(site))return GzManifest(url);
   if(!Wencai(site)||!Hls(url))return false;
   var uri=new Uri(url);
   return uri.Scheme=="https"&&uri.IsDefaultPort&&uri.Fragment==""&&Regex.IsMatch(uri.IdnHost,@"\Appvod[0-9]{1,4}\.zyxsuntech\.com\z");
  }
  static bool PreviewAddress(string url,Entry ep){
   if(Gz(ep.Site))return url.Split('?')[0]==GzRoot+ep.PlayId.Split('?')[0];
   return Wencai(ep.Site)&&url==WcRoot+ep.PlayId;
  }
  public bool TestWebsiteOnly;
  static async Task<string> GzCurrentManifest(SiteParser page,Entry ep){
   if(!await PreviewCurrent(page,ep))return null;
   try{
    var read=page.web.ExecuteScriptAsync(@"(()=>{
     const urls=new Set(performance.getEntriesByType('resource')
      .filter(r=>r.startTime>=(window.tvGzStart||0)&&r.name.startsWith('https://wjm.eny7kg.com/')&&new URL(r.name).pathname.endsWith('.m3u8'))
      .map(r=>r.name));
     return urls.size===1?[...urls][0]:null;
    })()");
    if(await Task.WhenAny(read,Task.Delay(600))!=read)return null;
    var url=new JavaScriptSerializer().Deserialize<string>(await read);
    return GzManifest(url)?url:null;
   }catch(Exception){return null;}
  }
  static async Task<byte[]> GzPlaylist(string url){
   using(var limit=new CancellationTokenSource(2600)){
    try{
     var data=await ReadVodPlaylist(url,GzRoot+"/",limit.Token);
     return CompleteVodPlaylist(data)?data:null;
    }catch(Exception){return null;}
   }
  }
  static async Task<bool> PreviewCurrent(SiteParser page,Entry ep){
   if(page.closed||!PreviewAddress(page.web.CoreWebView2.Source,ep))return false;
   try{
    var number=Gz(ep.Site)&&ep.PlayId.Contains("?")?ep.PlayId.Split('=')[1]:"";
    var check=page.web.ExecuteScriptAsync(@"(()=>{
     const number="+new JavaScriptSerializer().Serialize(number)+@";
     if(number&&document.querySelector('.episode.select .episode-label')?.textContent.trim()!==number)return false;
     const v=document.querySelector('.xgplayer video');
     return !!v&&v.readyState>=1&&v.videoWidth>0&&v.duration>0&&!v.paused&&!v.mediaKeys&&!v.srcObject&&v.currentSrc.startsWith('blob:')&&!document.body.innerText.includes('试看');
    })()");
    return await Task.WhenAny(check,Task.Delay(900))==check&&await check=="true"&&!page.closed&&PreviewAddress(page.web.CoreWebView2.Source,ep);
   }catch(Exception){return false;}
  }
  async Task StartPreview(Entry ep,int run,bool allowReuse=true){
   bool wasu=Wasu(ep.Site),gz=Gz(ep.Site),wc=Wencai(ep.Site),pd=Pd(ep.Site);
   if(pd){
    if(ep.PlayId==null||ep.PlayId.Split('#').Length!=2||!PdPath(ep.PlayId.Split('#')[0])||!Regex.IsMatch(ep.PlayId,@"#[0-9]{1,4}\z"))throw new IOException("无效片帝分集");
   }else if(wc){
    if(!Regex.IsMatch(ep.PlayId,@"\A/vod/play/[0-9]{1,11}/sid/[0-9]{1,12}\z"))throw new IOException("无效文采分集地址");
   }else if(gz){
    if(!Regex.IsMatch(ep.PlayId,@"\A/videoDetail/[0-9]{1,12}(?:\?episode=[1-9][0-9]{0,4})?\z"))throw new IOException("无效瓜子地址");
   }else if(wasu){
    if(ep.OfficialSeconds<=0||!Regex.IsMatch(ep.PlayId,@"\A/(?:teleplay-detail/96[23]/\d+/\d+|movie-detail/961/\d+)\z"))throw new IOException("无效华数地址");
   }else if(!Regex.IsMatch(ep.PlayId,@"\A/video/[a-f0-9]{32}\.html\?num=[0-9]{1,5}\z"))throw new IOException("无效试看地址");
   var host=Get<Grid>("mediaHost");
   Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
   var reused=gz&&allowReuse?await tv.TakeGzDetail(ep,host,()=>closed||generation!=run):null;
   if(closed||generation!=run){if(reused!=null)reused.Close();return;}
   var player=preview=reused??new SiteParser(tv,host);
   var origin=pd?PdRoot:wc?WcRoot:gz?GzRoot:wasu?WasuRoot:MddRoot;
   if(reused==null)await player.Start(origin);
   else if(testingDeck)Log("瓜子复用详情页 "+ep.Title);
   if(closed||generation!=run)return;
   string manifest=null;
   Task<byte[]> playlist=null;
   bool nativePreview=(wc||gz)&&!HasMpv&&!(testingDeck&&TestWebsiteOnly);
   if(nativePreview)player.web.CoreWebView2.WebResourceResponseReceived+=(s,e)=>{
    if(closed||generation!=run||player.closed||e.Response.StatusCode!=200||!PreviewManifest(ep.Site,e.Request.Uri))return;
    if(!PreviewAddress(player.web.CoreWebView2.Source,ep))return;
    if(manifest!=null&&manifest!=e.Request.Uri)CancelPreviewTrial();
    manifest=e.Request.Uri;
    playlist=WebPlaylist(e.Response);
    if(testingDeck)Log(ep.Site.Name+"官网清单 "+new Uri(manifest).IdnHost);
   };
   Get<TextBlock>("sourceName").Text=pd?"片帝  ·  官网播放":wc?"文采  ·  官网播放":gz?"瓜子  ·  官网播放":wasu?"花生  ·  华数 TV 官网":"粤迷  ·  官网试看";
   opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   if(reused==null)player.web.CoreWebView2.Navigate(origin+(pd?"/":ep.PlayId));
   var ready=opened.Task;
   var monitor=ReadPreview(player,run,ep);
   await Task.WhenAny(ready,monitor,Task.Delay(reused==null?18000:8000));
   if(closed||generation!=run)return;
   if(reused!=null&&ready.Status!=TaskStatus.RanToCompletion){
    Stop();await StartPreview(ep,++generation,false);return;
   }
   if(!ready.IsCompleted&&pd&&testingDeck){
    var diag=player.web.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('.art-video-player video');return [location.pathname.startsWith('/player/'),document.querySelector('[data-directory-episode].movie-button-primary')?.title,document.querySelector('[data-directory-episode]')?.title,v?.readyState,v?.currentTime,v?.paused,v?.error?.code]})()");
    if(await Task.WhenAny(diag,Task.Delay(1000))==diag)Log("片帝加载状态 "+await diag);
   }
   if(!ready.IsCompleted)throw new IOException(pd?"片帝官网未能播放所选分集":wc?"文采官网未能播放所选分集":gz?"瓜子官网未能播放所选分集":wasu?"华数官网未能播放所选分集":"埋堆堆未开放此集试看或加载超时");
   await ready;
   if(reused!=null)tv.gzDetailPlays++;
   if(testingDeck){
    if(!player.web.IsVisible||Window.GetWindow(player.web)!=win||player.web.ActualWidth<240)throw new Exception("官网播放器未嵌入");
    if(pd&&ep.Title!="正片"){
     var active=await player.web.ExecuteScriptAsync(@"(()=>{const a=document.querySelector('[data-directory-episode].movie-button-primary');return a?.title||a?.innerText.trim()||'';})()");
     var title=new JavaScriptSerializer().Deserialize<string>(active);
     if(title!=ep.Title)throw new IOException("片帝当前选集不匹配");
     Log("PASS 片帝播放器选集标记 "+title);
    }
    var bounds=await player.web.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('#mddMainVideo video, #videoPlay video, .art-video-player video, .xgplayer video'),r=v.getBoundingClientRect();return [innerWidth,innerHeight,r.x,r.y,r.width,r.height,v.videoWidth,v.videoHeight,document.body.innerText.includes('试看中'),v.currentSrc.startsWith('https:')?'https':v.currentSrc.startsWith('blob:')?'blob':'other',!!v.mediaKeys];})()");
    if((wc||pd)&&await player.web.ExecuteScriptAsync(@"(()=>{const r=document.querySelector('.art-video-player video,.xgplayer video').getBoundingClientRect();return Math.abs(r.x)<2&&Math.abs(r.y)<2&&Math.abs(r.width-innerWidth)<2&&Math.abs(r.height-innerHeight)<2})()")!="true")throw new IOException("官网画面未铺满 "+bounds);
    Log((pd?"片帝":wc?"文采":gz?"瓜子":wasu?"华数":"粤迷")+"可视区域 "+bounds);
   }
   if(nativePreview){
    Func<Task> prepare=async ()=>{
     if(gz){
      var currentUrl=await GzCurrentManifest(player,ep);
      if(currentUrl==null||closed||generation!=run||player.closed||manifest!=null&&manifest!=currentUrl)return;
      if(playlist==null){
       manifest=currentUrl;playlist=GzPlaylist(currentUrl);
       if(testingDeck)Log("瓜子读取当前分集清单");
      }
     }
     if(playlist==null)return;
     var task=playlist;
     var url=manifest;
     var bytes=await Task.WhenAny(task,Task.Delay(gz?2700:500))==task?await task:null;
     if(closed||generation!=run||player.closed||manifest!=url||paused||drag)return;
     if(testingDeck)Log(ep.Site.Name+"完整清单 "+(bytes==null?0:bytes.Length));
     if(bytes!=null&&await PreviewCurrent(player,ep)){
      if(closed||generation!=run||player.closed||manifest!=url)return;
      var result=await TryNativePreview(player,ep,url,bytes);
      if(testingDeck)Log(ep.Site.Name+"原生 "+result);
     }
    };
    if(testingDeck)await prepare();
    else ObservePreviewTrial(prepare());
   }
  }
  async void ObservePreviewTrial(Task trial){
   try{await trial;}
   catch(Exception){if(!closed&&engine!=null&&preview==null)clock.Text="原生播放初始化失败";}
  }
  bool simulatePreviewStall;
  TaskCompletionSource<string> blockedPreview;
  int missingSamples,blockedSamples;
  async Task ReadPreview(SiteParser player,int run,Entry ep,bool direct=false,bool retryAnonymous=false,bool room=false){
   watch.Reset();
   var timer=System.Diagnostics.Stopwatch.StartNew();
   Task pendingRecovery=null;
   bool wasu=Wasu(ep.Site),gz=Gz(ep.Site),wc=Wencai(ep.Site),pd=Pd(ep.Site);
   var serializer=new JavaScriptSerializer{MaxJsonLength=5000000};
   string selectEpisode=pd?PdSelect(ep):"";
   bool started=false,waitingForVideo=false;double? firstPosition=null;
   try{
    while(!closed&&generation==run&&!player.closed){
     var cmds=serializer.Serialize(previewCommands);previewCommands.Clear();
     // Keep one script in flight. A stalled renderer must not stop the native playback clock.
     var read=testingDeck&&blockedPreview!=null?
      (missingSamples<25?Task.FromResult("null"):blockedPreview.Task):
      player.web.ExecuteScriptAsync(@"(()=>{
      const path="+serializer.Serialize(pd?ep.PlayId.Split('#')[0]:wasu||gz||wc?ep.PlayId:"")+@";
      const pd=path.startsWith('/player/');
      "+selectEpisode+@"
      const gz=path.startsWith('/videoDetail/'),wc=path.startsWith('/vod/play/');
      if(path&&location.pathname!==path.split('?')[0])return location.href==='about:blank'?null:{moved:true};
      if(gz&&path.includes('?')){
       const selected=document.querySelector('.episode.select .episode-label');
       if(!selected)return null;
       if(Number(selected.textContent)!==Number(path.split('=')[1]))return {moved:true};
      }
      const direct="+(direct?"true":"false")+@";
      const room="+(room?serializer.Serialize("/"+ep.Id):"null")+@";
      if(room&&location.pathname.replace(/\/$/,'')!==room)return location.href==='about:blank'?null:{moved:true};
      const v=room?[...document.querySelectorAll('video')].sort((a,b)=>b.videoWidth-a.videoWidth)[0]:document.querySelector(direct?'#direct video':pd?'.art-video-player video':gz||wc?'.xgplayer video':path?'#videoPlay video':'#mddMainVideo video');
      if(!v)return;
      if(gz&&window.tvPrior&&v.currentSrc===window.tvPrior)return null;
      if(room&&v.paused&&v.currentSrc&&!v.dataset.requested){
       v.dataset.requested='1';v.muted=true;v.play().catch(()=>{});
      }
      const panel=room?v:direct?v.parentElement:pd?v.closest('.art-video-player'):gz||wc?v.closest('.xgplayer'):path?v.parentElement.parentElement.parentElement:v.closest('.player-left');
      if(!panel)return;
      if(!panel.dataset.fitted){
       Object.assign(panel.style,{position:'fixed',inset:'0',width:'100vw',height:'100vh',zIndex:100});
       if(gz||wc||pd||room){
        panel.style.setProperty('height','100vh','important');
        panel.style.setProperty('width','100vw','important');
        panel.style.setProperty('position','fixed','important');
        panel.style.setProperty('padding','0','important');
       }
       if(wc||pd||room){
        // A transformed page wrapper otherwise anchors the fixed player below the site header.
        for(let a=panel.parentElement;a;a=a.parentElement){
         const s=a.style;
         for(const key of ['transform','translate','scale','rotate','filter','backdrop-filter','perspective','contain','clip-path'])
          s.setProperty(key,'none','important');
         s.setProperty('will-change','auto','important');
         s.setProperty('overflow','visible','important');
         s.setProperty('container-type','normal','important');
        }
        panel.style.setProperty('margin','0','important');
       }
       if(room){
        panel.style.setProperty('object-fit','contain','important');
        panel.style.setProperty('background','black','important');
        for(let a=panel;a&&a!==document.body;a=a.parentElement){
         a.style.setProperty('z-index','2147483647','important');
         if(getComputedStyle(a).position==='static')a.style.setProperty('position','relative','important');
        }
       }
       document.documentElement.style.overflow='hidden';
       panel.dataset.fitted='1';
      }
      if(wc&&!v.dataset.attached)v.dataset.attached=Date.now();
      if(wc&&v.paused&&!v.dataset.requested&&Date.now()-Number(v.dataset.attached)>1100){
       const start=panel.querySelector('xg-start,.xgplayer-start');
       if(start){v.dataset.requested='1';start.click();}
      }
      if(path&&v.readyState>=2&&!v.dataset.started){
       v.dataset.started='1';if(v.paused)v.play().catch(()=>{});
      }
      // The live page can restore its own saved volume after playback starts.
      const mix=room?(window.winTvMix??={}):null;
      for(const [op,k,val] of "+cmds+@"){
       if(direct&&(op==='overlay'||op==='sub-remove'||k==='sub-visibility'))window.track(op,k,val);
       if(op==='seek'&&v.seekable.length)v.currentTime=Math.max(0,Math.min(v.duration,(val==='relative'?v.currentTime:0)+k));
       if(k==='pause'){
        if(op==='cycle'?!v.paused:val)v.pause();else v.play().catch(()=>{});
       }
       if(k==='speed')v.playbackRate=val;
       if(k==='volume'){
        const level=Math.min(1,val/100);
        if(room)mix.volume=level;else v.volume=level;
       }
       if(k==='mute'){
        const mute=op==='cycle'?!(room?(mix.muted??v.muted):v.muted):val;
        if(room)mix.muted=mute;else v.muted=mute;
       }
      }
      if(room){
       if(mix.volume!==undefined&&v.volume!==mix.volume)v.volume=mix.volume;
       if(mix.muted!==undefined&&v.muted!==mix.muted)v.muted=mix.muted;
      }
      return {track:direct&&"+(testingDeck?"true":"false")+@"?window.trackState():null,pos:v.currentTime,length:v.duration||0,paused:v.paused,muted:v.muted,width:v.videoWidth,height:v.videoHeight,end:v.ended,error:!!v.error,fit:panel.clientWidth>=innerWidth-2&&(!room||panel.clientHeight>=innerHeight-2)}
     })()");
     while(!read.IsCompleted){
      if(await Task.WhenAny(read,Task.Delay(400))==read)break;
      if(closed||generation!=run||player.closed)return;
      if(testingDeck&&blockedPreview!=null)blockedSamples++;
      pendingRecovery=CheckStallSample(pendingRecovery,run,timer.ElapsedMilliseconds,testingDeck&&simulatePreviewStall);
     }
     var result=await read;
     if(closed||generation!=run||player.closed)return;
     if(result=="null"){
      if(testingDeck&&blockedPreview!=null)missingSamples++;
     }else{
      var state=Json(result);
      if(direct&&testingDeck){
       var track=Field(state,"track");
       screenVisible=Read(track,"visible")=="True"?"yes":"no";screenText=Read(track,"text");
      }
      if(state.ContainsKey("moved")){
       if(room){player.web.CoreWebView2.IsMuted=true;throw new IOException("已离开所选直播间");}
       if(!started){await Task.Delay(180);continue;}
       player.web.CoreWebView2.IsMuted=true;
       if(length<=0||length-pos>3)throw new IOException("官网已离开当前分集");
       if(!changing&&current+1<queue.Length){current++;await Next();}
       else{player.Close();clock.Text="播放结束";}
       return;
      }
      // Wencai briefly reports an empty media element before its player attaches the stream.
      if((wc||pd)&&!started&&Convert.ToInt32(state["width"])==0){
       await Task.Delay(180);continue;
      }
      if(direct&&(bool)state["error"]&&!started&&retryAnonymous&&streamError==null){
       retryAnonymous=false;
       // A public HLS host may opt in to anonymous cross-origin media loading.
       if(testingDeck)Log("系统视频尝试匿名跨域 HLS");
       await player.web.ExecuteScriptAsync("video.crossOrigin='anonymous';video.load();");
       await Task.Delay(150);continue;
      }
      if((bool)state["error"])throw new IOException(direct?(streamError??"系统视频无法播放此格式或地址，可尝试完整版"):"官网未能播放该集");
      if((direct||room)&&!started&&Convert.ToDouble(state["pos"])<=0){await Task.Delay(150);continue;}
      bool differentVideo=wasu&&Math.Abs(Convert.ToDouble(state["length"])-ep.OfficialSeconds)>5;
      if(differentVideo||started&&!live&&Convert.ToDouble(state["length"])<=0&&!(bool)state["end"]){
       // Keep the last usable position for same-episode recovery while the media element reloads.
       if(differentVideo){player.web.CoreWebView2.IsMuted=true;waitingForVideo=true;}
       pendingRecovery=CheckStallSample(pendingRecovery,run,timer.ElapsedMilliseconds,testingDeck&&simulatePreviewStall);
       await Task.Delay(180);continue;
      }
      if(!started||waitingForVideo){
       started=true;waitingForVideo=false;
       Send("set","volume",volume.Value);Send("set","mute",muted);Send("set","speed",rates[rate]);
       if(!room)player.web.CoreWebView2.IsMuted=testingDeck;
      }else if(room&&!testingDeck&&player.web.CoreWebView2.IsMuted)player.web.CoreWebView2.IsMuted=false;
      if(!testingDeck||!simulatePreviewStall)pos=Convert.ToDouble(state["pos"]);
      length=Convert.ToDouble(state["length"]);
      width=Convert.ToInt32(state["width"]);height=Convert.ToInt32(state["height"]);
      paused=(bool)state["paused"];muted=(bool)state["muted"];
      play.Content=paused?"\uE768":"\uE769";mute.Content=muted?"\uE74F":"\uE767";
      if(live&&(bool)state["end"])throw new IOException("直播已结束");
      if((bool)state["end"]){
       player.web.CoreWebView2.IsMuted=true;
       if((direct||gz||wasu||wc||pd)&&!changing&&current+1<queue.Length){current++;await Next();}
       else if(!changing&&autoClipPage&&nextClipPage>0)await AdvanceClipPage();
       else{clock.Text=direct||gz||wasu||wc||pd?"播放结束":"试看结束";if(direct||gz||wasu||wc||pd)player.Close();}
       return;
      }
      if(live){
       resolution.Text=width+" × "+height;
       if(pos>.5&&width>0&&!paused&&(bool)state["fit"])opened.TrySetResult(true);
      }else if(length>0){
       seek.Maximum=length;if(!drag)seek.Value=pos;
       clock.Text=Stamp(pos)+" / "+Stamp(length);
       resolution.Text=width+" × "+height;
       if((audioOnly||width>0)&&!paused&&!firstPosition.HasValue)firstPosition=pos;
       if(pos>firstPosition+.5&&(audioOnly||width>0)&&!paused&&(bool)state["fit"])opened.TrySetResult(true);
      }
     }
     pendingRecovery=CheckStallSample(pendingRecovery,run,timer.ElapsedMilliseconds,testingDeck&&simulatePreviewStall);
     await Task.Delay(180);
    }
   }catch(Exception ex){
    if(generation!=run||closed)return;
    if(opened.TrySetException(ex))return;
    player.Close();clock.Text="播放中断";
   }
   if((room||direct||gz||wasu||wc||pd)&&!changing&&!closed&&generation==run)await Recover(testingDeck&&simulatePreviewStall);
  }
  public async Task VerifyWebStall(bool missing,bool moved){
   if(!testingDeck||preview==null||!CanRecover()||pos<20||paused)throw new IOException("官网停滞测试起点错误");
   var first=queue[current];double before=pos;
   var timer=System.Diagnostics.Stopwatch.StartNew();
   if(missing)blockedPreview=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
   simulatePreviewStall=true;
   try{
    if(moved){
     if(current+1>=queue.Length||!Gz(first.Site))throw new IOException("未提供后续分集");
     // A same-document path change exercises the real page monitor without loading another site.
     await preview.web.ExecuteScriptAsync("history.replaceState(null,'','/')");
    }
    await WaitFor(()=>changing||recoveries>0,moved?5000:30000,"官网停滞检测");
    if(!moved&&timer.ElapsedMilliseconds<21500)throw new IOException("官网过早换源");
    if(missing&&(missingSamples<25||blockedSamples<25))throw new IOException("未覆盖视频元素丢失和网页无响应");
    Log("PASS 官网模拟"+(moved?"中途离开分集":missing?"视频元素丢失及网页无响应":"进度停滞")+" "+timer.ElapsedMilliseconds+"ms 后触发换源");
    await WaitFor(()=>!changing&&engine!=null&&preview==null&&Math.Abs(pos-before)<3,40000,"官网换至原生播放并恢复进度");
    if(!MatchEpisode(first,queue[current]))throw new IOException("切换到了其他分集");
    double resumed=pos;await WaitFor(()=>pos>resumed+.8,6500,"换源后继续播放");
    AssertEmbedded();
    Log("PASS "+Origin(first)+" -> "+Actual+" "+first.Title+" "+Stamp(before)+" -> "+Stamp(pos));
   }finally{
    simulatePreviewStall=false;
    if(blockedPreview!=null){blockedPreview.TrySetResult("null");blockedPreview=null;}
   }
  }
 }
 async Task CheckMdd(){
  ChangeTab(true);
  nav.SelectedItem=nav.Items.Cast<Source>().Single(s=>IsMdd(s.Site));
  await WaitShelf();
  if(sections.Count!=3||!section.MoreMdd)throw new Exception("粤迷首页分类错误");
  var first=list.First();
  TurnPage(1);await WaitShelf();
  if(list.Contains(first)||page!=2)throw new Exception("粤迷翻页错误");
  SelectSection(sections.Single(s=>s.Section=="电视剧"));await WaitShelf();
  await Task.Delay(1500);Capture(w,"mdd.png");
  if(Providers("粤有诗意",false).Any(s=>IsMdd(s.Site)))throw new Exception("试看误入换源");
  query.Text="粤有诗意";Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  await WaitShelf();
  var film=list.First(x=>IsMdd(x.Site)&&x.Title.Contains("粤有诗意"));
  if(film.Versions!=null||!film.Detail.Contains("试看"))throw new Exception("试看未单独标明");
  var previous=list;
  Play(film);
  for(int i=0;i<220&&parent==null;i++)await Task.Delay(100);
  if(parent==null||!EpisodeGrid)throw new Exception("粤迷无法打开选集");
  Log("粤迷 "+list.First().Series+" "+list.Count+" 集");
  await Watch(list.First(),true);
  Back();
  if(activeDeck!=null||list!=previous||sub==null||sub.Url!="粤有诗意")throw new Exception("粤迷未返回搜索结果");
  Log("PASS 粤迷分类翻页、统一搜索、选集、主窗口官网试看及返回");
 }
}
