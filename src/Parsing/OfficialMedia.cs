using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

partial class TV
{
    static bool OfficialMedia(Catalog site)
    {
        return Wasu(site) || IsMdd(site) || Music(site) || Listening(site);
    }

    static Task ObserveAudio(SiteParser page, string origin)
    {
        return page.web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"(()=>{
 if(window!==window.top||location.origin!==" + new JavaScriptSerializer().Serialize(origin) + @")return;
 const play=HTMLMediaElement.prototype.play;
 HTMLMediaElement.prototype.play=function(...args){
   if(this instanceof HTMLAudioElement)window.tvAudio=this;
   return play.apply(this,args);
 };
})()");
    }

    static bool OfficialUrl(Catalog site, string url)
    {
        if (String.IsNullOrEmpty(url) || url.Length > 8192 || !Media(url)) return false;
        var u = new Uri(url);
        if (u.Scheme != "https" || !u.IsDefaultPort || u.Fragment.Length != 0) return false;
        if (Wasu(site)) return u.IdnHost == "pcvideo.5g.wasu.tv" && Hls(url);
        if (IsMdd(site)) return u.IdnHost == "osqnfree.mddcloud.com.cn" && u.AbsolutePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        if (Listening(site)) return u.IdnHost == "fmfm.fdhtbz.cn";
        return Music(site) && u.IdnHost.EndsWith(".1ting.com", StringComparison.Ordinal);
    }

    async Task<MediaResult> ParseOfficial(Entry ep, Func<bool> cancelled, bool test)
    {
        bool music = Music(ep.Site), book = Listening(ep.Site), wasu = Wasu(ep.Site);
        string root = music ? MusicRoot : book ? ListenRoot : wasu ? WasuRoot : MddRoot;
        var page = new SiteParser(this);
        try
        {
            if (music) await StartMusic(page, ep, cancelled);
            else if (book) await StartListening(page, ep, cancelled);
            else
            {
                if (wasu ? ep.OfficialSeconds <= 0 || !Regex.IsMatch(ep.PlayId ?? "", @"\A/(?:teleplay-detail/96[23]/\d+/\d+|movie-detail/961/\d+)\z")
                    : !IsMdd(ep.Site) || !Regex.IsMatch(ep.PlayId ?? "", @"\A/video/[a-f0-9]{32}\.html\?num=[0-9]{1,5}\z"))
                    throw new IOException("无效分集地址");
                await page.Start(root);
                page.web.CoreWebView2.WebResourceResponseReceived += (s, e) =>
                {
                    if (!page.closed && e.Request.Method == "GET" && (e.Response.StatusCode == 200 || e.Response.StatusCode == 206) &&
                        OfficialUrl(ep.Site, e.Request.Uri))
                        page.Playlist = e.Request.Uri;
                };
                page.web.CoreWebView2.Navigate(root + ep.PlayId);
            }
            var js = new JavaScriptSerializer();
            var read = @"(()=>{
 if(location.origin!==" + js.Serialize(root) + @")return null;
 " + (music || book ? "" : "if(location.pathname!==" + js.Serialize(ep.PlayId.Split('?')[0]) + ")return null;") + @"
 " + (!IsMdd(ep.Site) ? "" : "if(new URLSearchParams(location.search).get('num')!==" + js.Serialize(ep.PlayId.Split('=')[1]) + ")return null;") + @"
 " + (book ? "if((" + Deck.ActiveChapter + ")!==" + ep.ListenNumber + ")return null;" : "") + @"
 const v=" + (music || book ? "window.tvAudio||document.querySelector('audio')" : wasu ? "document.querySelector('#videoPlay video')" : "document.querySelector('#mddMainVideo video')") + @";
 if(!v||v.mediaKeys||v.srcObject||!v.currentSrc||v.readyState<2||!Number.isFinite(v.duration)||v.duration<=0)return null;
 " + (wasu ? "if(Math.abs(v.duration-" + ep.OfficialSeconds + ")>5)return null;" : "") + @"
 return v.currentSrc;
})()";
            for (int n = 0; n < 90; n++)
            {
                if (cancelled() || page.closed) throw new OperationCanceledException();
                var task = page.web.ExecuteScriptAsync(read);
                if (await Task.WhenAny(task, Task.Delay(5000)) != task) throw new IOException("官网解析无响应");
                var url = js.Deserialize<string>(await task);
                if (!String.IsNullOrEmpty(url))
                {
                    if (url.StartsWith("blob:" + root + "/", StringComparison.Ordinal) && wasu)
                        url = page.Playlist;
                    // The preview element may declare HTTP while WebView2 upgrades the same request to HTTPS.
                    if (IsMdd(ep.Site) && url.StartsWith("http://", StringComparison.Ordinal) &&
                        page.Playlist == "https://" + url.Substring(7))
                        url = page.Playlist;
                    if (test) Log("官网媒体 " + (url != null && Media(url) ? new Uri(url).IdnHost : "未返回独立地址"));
                    if (!OfficialUrl(ep.Site, url)) throw new IOException("官网未提供受支持的公开媒体地址");
                    return new MediaResult { Url = url, Agent = desktop, Referer = root + "/" };
                }
                await Task.Delay(180);
            }
            throw new IOException("官网未返回对应分集的公开媒体");
        }
        finally { page.Close(); }
    }
}
