using System;
using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

partial class TV
{
    static bool ParseInBackground(Catalog site)
    {
        return Pd(site) || Wencai(site) || Gz(site);
    }

    // One private document per request. Never attach it to the video surface.
    async Task<MediaResult> ParseVideo(Entry ep, Func<bool> cancelled, bool test)
    {
        bool pd = Pd(ep.Site), gz = Gz(ep.Site);
        string id = ep.PlayId ?? "";
        if (pd ? !PdPath(id.Split('#')[0]) || !Regex.IsMatch(id, @"\A[^#]+#[0-9]{1,4}\z") :
            gz ? !Regex.IsMatch(id, @"\A/videoDetail/[0-9]{1,12}(?:\?episode=[1-9][0-9]{0,4})?\z") :
            !Wencai(ep.Site) || !Regex.IsMatch(id, @"\A/vod/play/[0-9]{1,11}/sid/[0-9]{1,12}\z"))
            throw new IOException("无效分集地址");
        var origin = pd ? PdRoot : gz ? GzRoot : WcRoot;
        var reused = TakeVideoPage(ep);
        var js = new JavaScriptSerializer();
        var script = @"(()=>{
 const path=" + js.Serialize(id.Split('#')[0]) + @";
 if(location.origin!==" + js.Serialize(origin) + @")return null;
 " + (pd ? PdSelect(ep) : "") + @"
 if(location.pathname!==path.split('?')[0])return null;
 window.tvHold=false;
 if(path.includes('?episode=')){
   const num=path.split('=')[1];
   const selected=document.querySelector('.episode.select .episode-label');
   if(!selected)return null;
   if(selected.textContent.trim()!==num){
     if(!window.tvChanged){
       const button=[...document.querySelectorAll('.episode .episode-label')].find(x=>x.textContent.trim()===num);
       if(button){
         window.tvChanged=true;
         window.tvPrior=document.querySelector('.xgplayer video')?.currentSrc;
         return 'select';
       }
       return 'open';
     }
     return null;
   }
 }
 const v=document.querySelector(path.startsWith('/player/')?'.art-video-player video':'.xgplayer video');
 if(!v||v.mediaKeys||v.srcObject||(window.tvPrior&&v.currentSrc===window.tvPrior)||document.body.innerText.includes('试看中'))return null;
 if(path.startsWith('/vod/play/')&&v.paused&&!v.currentSrc&&!v.dataset.requested){
   const start=v.closest('.xgplayer')?.querySelector('xg-start,.xgplayer-start');
   if(start&&start.getClientRects().length){v.dataset.requested='1';start.click();}
 }
 if(!v.currentSrc&&v.paused&&!v.dataset.requested&&!path.startsWith('/vod/play/')){
   v.dataset.requested='1';v.play().catch(()=>{});
 }
 if(!v.currentSrc)return null;
 return v.currentSrc;
})()";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var page = reused ?? new SiteParser(this);
        try
        {
            if (reused == null)
                await page.Start(origin);
            if (test) Log("解析路径 " + (reused == null ? "新建页面" : origin == WcRoot ? "复用预热页" : "复用分集页"));
            var core = page.web.CoreWebView2;
            bool wc = origin == WcRoot;
            if (wc)
            {
                if (test) Log("文采初始化 " + timer.ElapsedMilliseconds);
                bool episodeReady = false;
                core.NavigationStarting += (s, e) => { if (!e.Cancel) episodeReady = false; };
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image);
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Font);
                core.AddWebResourceRequestedFilter("https://*.zyxsuntech.com/*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                {
                    if (e.ResourceContext == CoreWebView2WebResourceContext.Image ||
                        e.ResourceContext == CoreWebView2WebResourceContext.Font)
                        e.Response = core.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
                    else if (episodeReady && core.Source == origin + id && e.Request.Method == "GET" && AllowedVideo(ep, e.Request.Uri))
                    {
                        page.Playlist = e.Request.Uri;
                        if (test) Log("文采清单请求 " + timer.ElapsedMilliseconds);
                    }
                };
                core.WebResourceResponseReceived += (s, e) =>
                {
                    if (e.Response.StatusCode == 200 && e.Request.Uri.StartsWith(WcRoot + "/api/mw-movie/anonymous/v2/video/episode/url?", StringComparison.Ordinal))
                    {
                        episodeReady = true;
                        if (test) Log("文采分集接口 " + timer.ElapsedMilliseconds);
                    }
                };
            }
            // A navigation invalidates scripts and manifests from the preceding document.
            ulong navigation = 0;
            bool ready = reused != null && !wc;
            core.NavigationStarting += (s, e) =>
            {
                if (e.Cancel) return;
                navigation = e.NavigationId;
                ready = false;
            };
            core.DOMContentLoaded += (s, e) =>
            {
                if (navigation == e.NavigationId) ready = true;
                if (test && wc) Log("文采 DOM " + timer.ElapsedMilliseconds);
            };
            if (reused == null || wc)
                core.Navigate(origin + (pd ? "/" : id));
            string previous = null;
            bool openedTarget = reused == null;
            while (!cancelled() && !page.closed && timer.ElapsedMilliseconds < 18000)
            {
                if (!ready)
                {
                    await Task.Delay(80);
                    continue;
                }
                var document = navigation;
                var read = page.web.ExecuteScriptAsync(script);
                while (!read.IsCompleted && navigation == document)
                {
                    if (cancelled() || page.closed || timer.ElapsedMilliseconds >= 18000)
                        throw new IOException("解析已停止或超时");
                    await Task.WhenAny(read, Task.Delay(200));
                }
                if (navigation != document || page.closed || cancelled()) continue;
                var url = js.Deserialize<string>(await read);
                if (gz && !openedTarget && url == "open")
                {
                    // A distant episode may be outside the current group of buttons.
                    openedTarget = true;
                    ready = false;
                    core.Navigate(origin + id);
                    continue;
                }
                if (gz && id.Contains("?episode=") && url == "select")
                {
                    // Clear the old manifest before dispatching the click, not after its response.
                    previous = page.Playlist;
                    page.Playlist = null;
                    var click = page.web.ExecuteScriptAsync(@"(()=>{
 const num=" + js.Serialize(id.Split('=')[1]) + @";
 const button=[...document.querySelectorAll('.episode .episode-label')].find(x=>x.textContent.trim()===num);
 if(!button)return false;
 button.click();
 return true;
})()");
                    if (await Task.WhenAny(click, Task.Delay(1500)) != click || await click != "true")
                        throw new IOException("瓜子未能选择目标分集");
                    continue;
                }
                if (!String.IsNullOrEmpty(url))
                {
                    if (url.StartsWith("blob:" + origin + "/", StringComparison.Ordinal))
                    {
                        if (page.Playlist == null || page.Playlist == previous)
                        {
                            await Task.Delay(120);
                            continue;
                        }
                        url = page.Playlist;
                    }
                    if (!AllowedVideo(ep, url))
                        throw new IOException("所选分集未提供可用的原生播放地址");
                    if (test) Log("原生媒体 " + new Uri(url).IdnHost);
                    return new MediaResult { Url = url, Agent = desktop, Referer = origin + "/" };
                }
                await Task.Delay(120);
            }
            if (cancelled() || page.closed) throw new OperationCanceledException();
            if (test)
            {
                var state = page.web.ExecuteScriptAsync(@"(()=>{
 const v=document.querySelector('.art-video-player video,.xgplayer video');
 return [document.readyState,v?.readyState,v?.paused,v?.error?.code,!!v?.currentSrc,
    document.querySelector('.episode.select .episode-label')?.textContent.trim(),
    document.querySelector('[data-directory-episode].movie-button-primary')?.title];
})()");
                if (await Task.WhenAny(state, Task.Delay(400)) == state)
                    Log("解析超时 页面、媒体状态、暂停、错误、已绑定、集号 " + await state);
            }
            throw new IOException("分集解析超时");
        }
        finally { page.Close(); }
    }

    static bool AllowedVideo(Entry ep, string url)
    {
        if (String.IsNullOrEmpty(url) || url.Length > 4096 || !Media(url))
            return false;
        if (Pd(ep.Site)) return PdMedia(url);
        if (Gz(ep.Site)) return GzManifest(url);
        return Wencai(ep.Site) && WcManifest(url);
    }

    static bool WcManifest(string url)
    {
        if (!Hls(url)) return false;
        var uri = new Uri(url);
        return uri.Scheme == "https" && uri.IsDefaultPort &&
            uri.Fragment == "" && Regex.IsMatch(uri.IdnHost, @"\Appvod[0-9]{3}\.zyxsuntech\.com\z");
    }
}
