using System;
using System.Threading.Tasks;
using System.Windows.Threading;

partial class TV
{
    sealed partial class SiteParser
    {
        public string Playlist;

        // The first playlist may arrive while the episode picker is still loading.
        void ObservePlaylist(string origin)
        {
            var core = web.CoreWebView2;
            core.NavigationStarting += (s, e) => { if (!e.Cancel) Playlist = null; };
            core.WebResourceResponseReceived += (s, e) =>
            {
                if (closed || e.Request.Method != "GET" || e.Response.StatusCode != 200)
                    return;
                string url = e.Request.Uri;
                if (url.Length <= 4096 && url.IndexOf(".m3u8", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (origin == GzRoot ? GzManifest(url) : WcManifest(url)))
                    Playlist = url;
            };
        }
    }

    SiteParser videoPage;
    Catalog videoSite;
    string videoPath;
    readonly DispatcherTimer videoExpiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };

    void ClearVideoPage()
    {
        videoExpiry.Stop();
        videoExpiry.Tick -= ExpireVideoPage;
        if (videoPage != null) videoPage.Close();
        videoPage = null;
        videoSite = null;
        videoPath = null;
    }

    void ExpireVideoPage(object sender, EventArgs e) { ClearVideoPage(); }

    async Task KeepVideoPage(SiteParser page, Catalog site, string path)
    {
        try
        {
            var pause = page.web.ExecuteScriptAsync(@"(()=>{
 window.tvHold=true;
 document.addEventListener('play',e=>{if(window.tvHold&&e.target instanceof HTMLVideoElement)e.target.pause()},true);
 document.querySelectorAll('video').forEach(v=>v.pause());
 return true;
})()");
            if (await Task.WhenAny(pause, Task.Delay(350)) != pause || await pause != "true" || page.closed)
            {
                page.Close();
                return;
            }
        }
        catch (Exception)
        {
            page.Close();
            return;
        }
        StoreVideoPage(page, site, path);
    }

    void StoreVideoPage(SiteParser page, Catalog site, string path)
    {
        ClearVideoPage();
        videoPage = page;
        videoSite = site;
        videoPath = path;
        videoExpiry.Tick += ExpireVideoPage;
        videoExpiry.Start();
    }

    SiteParser TakeVideoPage(Entry ep)
    {
        if (videoPage == null || videoPage.closed || videoSite != ep.Site ||
            videoPath != (Wencai(ep.Site) ? null : ep.PlayId.Split('#', '?')[0]))
            return null;
        var page = videoPage;
        videoPage = null;
        ClearVideoPage();
        return page;
    }
}
