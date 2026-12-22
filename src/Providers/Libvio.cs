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
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string lib = "https://www.libvio.pw";
    void AddLib(List<D> sites)
    {
        if (!sites.Any(IsLibSite))
            return;
        int i = 0;
        foreach (var c in new[]
        {
            "0最近更新",
            "1电影",
            "2剧集",
            "4番剧",
            "3综艺",
            "15日韩",
            "16欧美"
        }

        )
        {
            var n = Regex.Match(c, "^[0-9]+").Value;
            sources.Insert(i++, new Source { Category = "lib", Name = "立播", Section = c.Substring(n.Length), Url = n });
        }
    }

    bool OnLib
    {
        get
        {
            return nav.SelectedItem is Source && ((Source)nav.SelectedItem).Category == "lib";
        }
    }

    // Keep the parser in the main visual tree without a second top-level HWND.
    sealed class SiteParser
    {
        Panel host;
        readonly Window main;
        public readonly WebView2 web = new WebView2
        {
            Width = 1120,
            Height = 760,
            Focusable = false,
            IsHitTestVisible = false
        };
        public bool closed;
        public SiteParser(TV tv, Grid visible = null)
        {
            host = (Panel)visible ?? tv.Find<Canvas>("siteHost");
            main = tv.w;
            if (visible == null)
                Canvas.SetLeft(web, -1200);
            else
            {
                web.Width = web.Height = Double.NaN;
            }

            host.Children.Add(web);
            main.Closed += OnClosed;
        }

        void OnClosed(object sender, EventArgs e)
        {
            Close();
        }

        public void ShowIn(Grid target)
        {
            if (closed || !(host is Canvas))
                throw new InvalidOperationException();
            host.Children.Remove(web);
            host = target;
            web.Width = web.Height = Double.NaN;
            host.Children.Add(web);
        }

        public void Close()
        {
            if (closed)
                return;
            closed = true;
            main.Closed -= OnClosed;
            host.Children.Remove(web);
            web.Dispose();
        }

        public async Task Start(string origin = lib)
        {
            bool system = origin == SystemOrigin;
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTVBox", system ? "SystemVideo" : origin == PdRoot ? "PianDi" : origin == WcRoot ? "Wencai" : origin == GzRoot ? "Gz360" : origin == MusicRoot ? "Music" : origin == WasuRoot ? "Wasu" : origin == MddRoot ? "Mdd" : origin == ListenRoot ? "Listen" : origin == lib ? "Libvio" : origin == BtRoot ? "Bttwoo" : origin == DmRoot ? "Dm84" : origin == HuyaOrigin ? "Huya" : origin == YyOrigin ? "YY" : "Douyu"));
            if (closed)
                throw new OperationCanceledException();
            if (system || origin == GzRoot || origin == WcRoot || origin == PdRoot)
            {
                var options = env.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                await web.EnsureCoreWebView2Async(env, options);
            }
            else
                await web.EnsureCoreWebView2Async(env);
            if (closed)
                throw new OperationCanceledException();
            var core = web.CoreWebView2;
            core.IsMuted = true;
            core.LaunchingExternalUriScheme += (s, e) => e.Cancel = true;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.NewWindowRequested += (s, e) => e.Handled = true;
            core.DownloadStarting += (s, e) => e.Cancel = true;
            core.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (s, e) =>
            {
                if (system ? e.Uri != "about:blank" : !e.Uri.StartsWith(origin + "/", StringComparison.OrdinalIgnoreCase))
                    e.Cancel = true;
            };
        }
    }

    const string collect = @"(()=>{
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
 const years=[...document.querySelectorAll('.vod-eyebrow > .vod-eyebrow__item')].map(x=>x.textContent.trim()).filter(x=>/^(19|20)\d{2}$/.test(x));
 return {path:location.pathname,titles,episodes,years:years.join('|'),last:pages?.[1]||'',disks:!!document.querySelector('.netdisk-cta'),ready:document.title.includes('LIBVIO')&&document.readyState!='loading'};
 })()";
    // Cache only the listing. The signed media URL is always requested during playback.
    sealed class LibSnapshot
    {
        public DateTime Until;
        public List<Entry> Items;
    }

    Dictionary<string, LibSnapshot> libPages = new Dictionary<string, LibSnapshot>();
    readonly HashSet<string> refreshLib = new HashSet<string>();
    static string LibYear(string value)
    {
        var years = (value ?? "").Split('|').Distinct().ToArray();
        return years.Length == 1 && Regex.IsMatch(years[0], @"\A(?:19|20)[0-9]{2}\z") ? years[0] : "";
    }

    static void ConfirmLibYear(Entry film, string year)
    {
        if (String.IsNullOrEmpty(year))
            return;
        if (!SameYear(film.Year, year))
            throw new IOException("立播详情年份不匹配，请重新选择版本。");
        film.Year = year;
    }

    List<Entry> LibYears(List<Entry> entries, Entry film)
    {
        if (film != null)
        {
            if (entries.Count > 0)
                ConfirmLibYear(film, entries[0].Year);
            return entries;
        }

        foreach (var card in entries)
        {
            LibSnapshot detail;
            if (libPages.TryGetValue(card.LibPath, out detail) && detail.Until > DateTime.UtcNow && detail.Items.Count > 0)
                card.Year = detail.Items[0].Year;
        }

        return entries;
    }

    void ResetLibPages()
    {
        libPages = new Dictionary<string, LibSnapshot>();
        refreshLib.Clear();
        foreach (var src in sources.Where(x => x.Category == "lib"))
            refreshLib.Add(LibAddress(src, 1));
    }

    static string LibShelfKey(string path)
    {
        return Regex.IsMatch(path, @"\A/(?:type/(?:[1-4]|15|16)\.html)?\z") ? "lib-home-v1-" + FileKey(lib + path) : null;
    }

    static List<Entry> ReadLibShelf(string key)
    {
        var text = CachedText(key, 10);
        if (text == null)
            return null;
        try
        {
            var result = new List<Entry>();
            foreach (var row in Items(Json(text), "items").Take(320))
            {
                string url = Read(row, "path"), title = Read(row, "title"), pic = Read(row, "pic");
                int last;
                if (!Regex.IsMatch(url, @"\A/detail/[0-9]{1,12}\.html\z") || title == "" || !Int32.TryParse(Read(row, "last"), out last))
                    return null;
                result.Add(new Entry { Title = title, Label = "立播", LibPath = url, LastPage = last, Detail = Read(row, "detail"), Image = pic.StartsWith("https://img.meituan.net/", StringComparison.Ordinal) && Media(pic) ? pic : null });
            }

            return result.Count == 0 ? null : result;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    async Task<List<Entry>> LibPage(string path, Entry film = null, CancellationToken stop = default(CancellationToken))
    {
        stop.ThrowIfCancellationRequested();
        var pages = libPages;
        string key = film == null ? LibShelfKey(path) : null;
        LibSnapshot snapshot;
        if (pages.TryGetValue(path, out snapshot) && snapshot.Until > DateTime.UtcNow)
            return LibYears(snapshot.Items.Select(x => x.CopyWebRow()).ToList(), film);
        if (key != null && !refreshLib.Contains(path))
        {
            var cached = ReadLibShelf(key);
            if (cached != null)
                return LibYears(cached, null);
        }

        var entries = await FetchLibPage(path, film, stop);
        stop.ThrowIfCancellationRequested();
        if (entries.Count == 0 || pages != libPages)
            return entries;
        if (key != null)
        {
            refreshLib.Remove(path);
            var items = entries.Select(x => new { path = x.LibPath, title = x.Title, detail = x.Detail, pic = x.Image, last = x.LastPage }).ToArray();
            if (items.Length <= 320)
                try
                {
                    SaveText(key, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { items }));
                }
                catch (InvalidOperationException)
                {
                }
        }

        if (pages.Count >= 32)
            pages.Remove(pages.OrderBy(x => x.Value.Until).First().Key);
        pages[path] = new LibSnapshot
        {
            Until = DateTime.UtcNow.AddMinutes(3),
            Items = entries.Select(x => x.CopyWebRow()).ToList()
        };
        return LibYears(entries, film);
    }

    async Task<List<Entry>> FetchLibPage(string path, Entry film, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var window = new SiteParser(this);
        try
        {
            await window.Start();
            stop.ThrowIfCancellationRequested();
            window.web.CoreWebView2.Navigate(lib + path);
            for (int i = 0; i < 65 && !window.closed; i++)
            {
                await Task.Delay(300, stop);
                var json = await window.web.ExecuteScriptAsync(collect);
                if (json == "null")
                    continue;
                var obj = Json(json);
                if (Read(obj, "path") != path.Split('?')[0] || Read(obj, "ready") != "True")
                    continue;
                stop.ThrowIfCancellationRequested();
                string year = film == null ? "" : LibYear(Read(obj, "years"));
                int lastPage;
                Int32.TryParse(Read(obj, "last"), out lastPage);
                if (path == "/")
                    lastPage = 1;
                var entries = new List<Entry>();
                var seen = new HashSet<string>();
                foreach (var x in Items(obj, film == null ? "titles" : "episodes"))
                {
                    string url = Read(x, "path"), name = Read(x, "title"), line = Read(x, "detail"), pic = Read(x, "pic");
                    if (!Regex.IsMatch(url, film == null ? @"^/detail/\d+\.html$" : @"^/w/\d+-\d+-\d+\.html$") || !seen.Add(url))
                        continue;
                    entries.Add(new Entry { LastPage = lastPage, Title = name, Label = film == null ? "立播" : line, Detail = film == null ? line : film.Title + "   ·   " + line, LibPath = url, Image = film == null && pic.StartsWith("https://img.meituan.net/") ? pic : null });
                }

                if (film != null)
                {
                    ConfirmLibYear(film, year);
                    foreach (var ep in entries)
                        ep.Year = year;
                }

                if (film != null && Read(obj, "disks") == "True")
                {
                    if (entries.Count == 0)
                    {
                        if (i <= 9)
                            continue;
                        throw new LibDiskOnlyException();
                    }

                    if (IncludeCloudSources)
                        foreach (var ep in entries)
                            ep.LibDiskPage = path;
                }

                if (entries.Count > 0 || i > 9)
                {
                    // Prefer the direct BD line while retaining other lines for manual and automatic retries.
                    return film == null ? entries : entries.OrderBy(x => x.Label == "BD播放" ? 0 : 1).ToList();
                }
            }

            throw new Exception("立播页面未就绪，请稍后重试。");
        }
        finally
        {
            if (!window.closed)
                window.Close();
        }
    }

    sealed class LibDiskOnlyException : IOException
    {
        internal LibDiskOnlyException() : base("立播仅提供网盘资源，已跳过。")
        {
        }
    }

    static string LibAddress(Source src, int p)
    {
        if (src.Category == "libquery")
        {
            var term = Uri.EscapeDataString(src.Url);
            return p == 1 ? "/search/-------------.html?wd=" + term : "/search/" + term + "----------" + p + "---.html";
        }

        return src.Url == "0" ? "/" : "/type/" + src.Url + (p == 1 ? "" : "-" + p) + ".html";
    }

    const string sample = @"(()=>{
 const f=[...document.querySelectorAll('iframe')].find(x=>x.getAttribute('src')?.startsWith('/vid/'));
 const d=f?.contentDocument;if(!d)return {stage:f?'frame':'page'};
 const b=d.querySelector('#tap-play,#lv-init-play');
 const v=d.querySelector('video');
 // The first visible button can precede the page's click handler.
 if((!v||!v.currentSrc)&&b&&b.offsetWidth&&!b.disabled){
  if(!b.dataset.started){b.dataset.started=String(Date.now());b.click();}
  else if(!v&&!b.dataset.retried&&Date.now()-Number(b.dataset.started)>(d.readyState=='complete'?900:5000)){
   b.dataset.retried='1';b.click();
  }
 }
 if(!v)return {stage:b?'control':'no-video'};
 return {url:v.currentSrc,stage:v.currentSrc.startsWith('https://')?'https':v.error?'video-error':'loading'};
 })()";
    static bool LibBd5(Entry ep, string url)
    {
        if (ep.LibPath == null || ep.Label != "BD5播放" || !Media(url))
            return false;
        var u = new Uri(url);
        return u.Scheme == "https" && u.IsDefaultPort && (u.IdnHost == "v.libvio.tw" || u.IdnHost == "v.libvio.org");
    }

    async Task<string> StreamFor(Entry ep, Func<bool> cancelled, bool test, Action<string> trace)
    {
        string phase = "";
        var win = new SiteParser(this);
        try
        {
            await win.Start();
            if (trace != null)
                trace("网页初始化");
            var core = win.web.CoreWebView2;
            if (ep.Label == "BD5播放")
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Media);
                core.WebResourceRequested += (s, e) =>
                {
                    if (!win.closed && LibBd5(ep, e.Request.Uri))
                    {
                        if (trace != null)
                            trace("网页媒体请求");
                        e.Response = core.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
                    }
                };
            }

            core.Navigate(lib + ep.LibPath);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 16000)
            {
                await Task.Delay(timer.ElapsedMilliseconds < 4000 ? 100 : 250);
                if (win.closed || cancelled())
                    throw new OperationCanceledException();
                var json = await win.web.ExecuteScriptAsync(sample);
                if (json == "null")
                    continue;
                var data = Json(json);
                if (test && phase != Read(data, "stage"))
                {
                    phase = Read(data, "stage");
                    if (trace != null)
                        trace("页面 " + phase);
                }

                var url = Read(data, "url");
                if (url.StartsWith("https://") && Media(url))
                {
                    if (test)
                        Log("立播媒体 " + new Uri(url).IdnHost);
                    return url;
                }
            }

            throw new Exception("立播没有返回可播放的视频地址，请切换线路。");
        }
        finally
        {
            if (!win.closed)
                win.Close();
        }
    }

    async Task CheckLibShares()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().First(x => x.Category == "lib");
        await WaitShelf();
        var film = (await Load(new Source { Category = "libquery", Url = "信号" }, 1)).First(x => x.Title == "第二个信号");
        var tracks = await ReadFilm(film);
        if (tracks.Any(x => x.LibDiskPage != film.LibPath) || tracks.First().Label != "BD播放")
            throw new IOException("立播详情链接或站内优先级错误");
        var grouped = new Entry
        {
            Title = film.Title,
            Versions = new[]
            {
                new Entry
                {
                    Title = film.Title
                },
                film
            }
        };
        if (grouped.LibWebsitePath != film.LibPath)
            throw new IOException("聚合片目丢失立播");
        var original = list;
        var oldParent = parent;
        try
        {
            list = new List<Entry>
            {
                film
            };
            Filter();
            Adjust();
            rows.UpdateLayout();
            await Task.Delay(200);
            var open = ShareButton(rows.ItemContainerGenerator.ContainerFromIndex(0));
            if (open == null || !Equals(open.Tag, "libWebsite"))
                throw new IOException("海报缺少立播入口");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 120; i++)
            {
                await Task.Delay(150);
                if (sharePage != null && sharePage.CoreWebView2 != null && await sharePage.ExecuteScriptAsync("!!document.querySelector('.netdisk-cta')") == "true")
                    break;
                if (i == 119)
                    throw new IOException("立播官网未显示网盘入口 " + Find<TextBlock>("shareStatus").Text);
            }

            var page = sharePage;
            if (Window.GetWindow(page) != w || !page.CoreWebView2.Profile.IsInPrivateModeEnabled || Find<Button>("shareCopy").IsVisible)
                throw new IOException("立播详情未在主窗口隐私会话内");
            const string url = "https://pan.quark.cn/s/example";
            if (OpenLibShare(page, url, false) || OpenLibShare(page, "https://pan.quark.cn.invalid/s/example", true))
                throw new IOException("误接受自动跨站或非网盘地址");
            if (!OpenLibShare(page, url, true, core =>
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) => e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(), 200, "OK", "Content-Type: text/html");
            }))
                throw new IOException("未接受网盘样例");
            for (int i = 0; i < 80 && (sharePage == page || sharePage == null || sharePage.CoreWebView2 == null); i++)
                await Task.Delay(100);
            if (shareOrigin != page || sharePage == null || sharePage == page || Window.GetWindow(sharePage) != w || previewEntry.ShareLink != url || !Equals(Find<Button>("shareReturn").Content, "‹  返回立播"))
                throw new IOException("网盘预览或返回入口错误");
            ReturnFromShare();
            if (sharePage != page || shareOrigin != null)
                throw new IOException("未恢复立播官网");
            ReturnFromShare();
            if (rows.SelectedItem != film || sharePage != null)
                throw new IOException("未恢复立播海报选择");
            parent = list;
            list = tracks;
            Filter();
            Adjust();
            rows.SelectedIndex = rows.Items.Count - 1;
            var selected = rows.SelectedItem;
            if (selected == null)
                throw new IOException("未选中立播分集");
            var button = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, "立播网盘"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (sharePage == null)
                throw new IOException("立播网盘按钮未打开预览");
            CloseSharePreview();
            if (rows.SelectedItem != selected || list != tracks)
                throw new IOException("打开网盘丢失选集位置");
            Log("PASS 立播真实详情网盘入口、聚合片目、站内优先、模拟分享双层返回和跨站限制，未转存文件");
        }
        finally
        {
            CloseSharePreview();
            list = original;
            parent = oldParent;
            Filter();
        }
    }

    async Task CheckLibCache()
    {
        if (LibYear("2023|2023") != "2023" || LibYear("2023|2024") != "" || LibYear("更新 2026-12-22") != "" || LibYear("8.3") != "")
            throw new IOException("立播年份提取错误");
        if (LibShelfKey("/search/-------------.html?wd=测试") != null || LibShelfKey("/detail/1.html") != null || LibShelfKey("/type/1-2.html") != null)
            throw new IOException("立播缓存范围错误");
        var src = sources.Single(x => x.Category == "lib" && x.Url == "1");
        string path = LibAddress(src, 1);
        ResetLibPages();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var films = await Load(src, 1);
        if (films.Count == 0 || refreshLib.Contains(path))
            throw new IOException("立播刷新失败");
        long cold = timer.ElapsedMilliseconds;
        libPages.Clear();
        timer.Restart();
        var pending = Load(src, 1);
        if (!pending.IsCompleted)
            throw new IOException("立播本地分类缓存未生效");
        var restored = await pending;
        if (!films.Select(x => x.LibPath).SequenceEqual(restored.Select(x => x.LibPath)) || films[0].LastPage != restored[0].LastPage || films[0].Title != restored[0].Title)
            throw new IOException("立播分类恢复不符");
        Log("PASS 立播电影分类 " + films.Count + " 项，首次 " + cold + "ms，清空内存后 " + timer.ElapsedMilliseconds + "ms");
        var search = new Source
        {
            Category = "libquery",
            Url = "信号"
        };
        var first = await Load(search, 1);
        var selected = first.First(x => x.Title == "第二个信号");
        var tracks = await ReadFilm(selected);
        if (LibYear(selected.Year) == "" || tracks.Any(e => e.Year != selected.Year))
            throw new IOException("立播分集缺少详情年份");
        var wrong = tracks[0].CopyWebRow();
        wrong.Year = selected.Year == "2020" ? "2021" : "2020";
        if (MatchEpisode(tracks[0], wrong))
            throw new IOException("立播同名错年分集误配");
        var different = selected.CopyWebRow();
        different.Year = wrong.Year;
        bool rejected = false;
        try
        {
            await ReadFilm(different);
        }
        catch (IOException)
        {
            rejected = true;
        }

        if (!rejected || different.Year != wrong.Year)
            throw new IOException("立播错年片目复用详情");
        Log("PASS 立播详情 " + selected.Title + " " + selected.Year + " 年，分集继承年份，排除同名异年版本");
        selected.Detail = "changed";
        tracks[0].Series = "changed";
        timer.Restart();
        var again = Load(search, 1);
        if (!again.IsCompleted)
            throw new IOException("立播重复打开搜索页");
        var copy = (await again).First(x => x.Title == "第二个信号");
        if (copy.Year != selected.Year)
            throw new IOException("立播缓存搜索未继承详情年份");
        copy.Year = "";
        var episodes = ReadFilm(copy);
        if (!episodes.IsCompleted || copy.Year != selected.Year || copy.Detail == "changed" || episodes.Result.First().Series != "第二个信号" || !tracks.Select(x => x.LibPath).SequenceEqual(episodes.Result.Select(x => x.LibPath)) || Find<Canvas>("siteHost").Children.Count != 0)
            throw new IOException("立播分集复用或副本隔离错误");
        Log("PASS 立播复用搜索和 " + tracks.Count + " 条分集 " + timer.ElapsedMilliseconds + "ms，未创建网页或复用媒体地址");
    }

    static void CheckSeriesGaps()
    {
        Func<string, string, Entry> item = (n, label) => new Entry
        {
            Title = n,
            Series = "样例",
            Year = "2025",
            Label = label,
            WorkType = "剧集",
            PlayId = label + n
        };
        var line = new[]
        {
            item("第01集", "A"),
            item("第03集", "A")
        };
        var extra = new[]
        {
            item("01", "B"),
            item("02", "B"),
            item("03", "B"),
            item("04", "B")
        };
        var wrong = item("05", "B");
        wrong.Year = "2024";
        var other = item("06", "B");
        other.Series = "另一部";
        var duplicate = item("07", "C");
        var rows = line.Concat(extra).Concat(new[] { wrong, other, duplicate, item("第07集", "C"), item("番外", "B"), item("2026", "B") }).ToList();
        MarkSeriesLines(rows);
        rows.Add(item("08", "D"));
        var pool = rows.ToArray();
        var full = CompleteSeriesQueue(line[0], line, pool, true);
        if (!full.SequenceEqual(new[] { line[0], extra[1], line[1], extra[3] }) || CompleteSeriesQueue(line[0], line, pool, false) != line || CompleteSeriesQueue(line[0], line.Reverse().ToArray(), pool, true).Length != 2 || !extra[1].QueueText.Contains("B"))
            throw new IOException("分集补齐或线路隔离错误");
        Log("PASS 缺集补位、保留首选、同集去重、片名年份及详情页隔离、关闭自动换源");
    }

    async Task CheckLibSwitch(bool checkNext = false)
    {
        CheckSeriesGaps();
        var saved = sources;
        var prior = list;
        var oldParent = parent;
        bool enabled = autoSwitch;
        try
        {
            sources = saved.Where(s => s.Category == "lib").ToList();
            parent = null;
            autoSwitch = true;
            const string title = "第二个信号";
            var provider = Providers(title, false).Single(x => x.Category == "libquery");
            var hits = await SearchProvider(provider, 1, CancellationToken.None);
            var film = hits.Single(x => x.Title == title);
            var unknown = film.CopyWebRow();
            unknown.Year = "";
            if (await Equivalent(provider, title, "2016", () => false, unknown) != null || unknown.Year != "2026")
                throw new IOException("立播详情未排除错年来源");
            Log("PASS 立播同名候选从详情确认 2026 年，拒绝匹配 2016 年");
            var first = new Entry
            {
                Site = new Catalog
                {
                    Key = "test-lib",
                    Name = "模拟失效源"
                },
                PlayId = "offline",
                Title = "第02集",
                Series = title,
                Year = "2026",
                WorkType = "剧集",
                Label = "测试"
            };
            list = new List<Entry>
            {
                first
            };
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true, true, true);
                await deck.VerifyLibSwitch(first, checkNext);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = saved;
            list = prior;
            parent = oldParent;
            autoSwitch = enabled;
        }
    }

    partial class Deck
    {
        public async Task VerifyLibSwitch(Entry first, bool checkNext)
        {
            var ep = queue[current];
            var line = pool.Where(e => e.Label == ep.Label).ToArray();
            if (Actual != "立播" || ep.Year != first.Year || !MatchEpisode(first, ep) || queue.Length < 2 || !queue.Where(e => e.Label == ep.Label).SequenceEqual(line) || queue.Any(e => e.Year != ep.Year || e.Series != first.Series || e.Site != ep.Site) || queue.Select(SeriesNumber).Distinct().Count() != queue.Length)
                throw new IOException("立播同年选集或队列错误");
            AssertEmbedded();
            if (!DecoderActive || width <= 0 || height <= 0 || pos <= 0)
                throw new IOException("立播内嵌播放未出画");
            Log("PASS 模拟首选线路中断，立播 " + ep.Year + " " + ep.Series + " " + ep.Title + " " + ep.Label + " 主窗口实播，原线路 " + line.Length + " 集，队列 " + queue.Length + " 集");
            if (!checkNext)
                return;
            int at = Array.FindIndex(queue, x => x.Label != ep.Label);
            if (at < 0 || line.Any(x => MatchEpisode(x, queue[at])))
                throw new IOException("当前片目未出现可补齐的集数");
            var target = queue[at];
            await Switch(at);
            if (queue[current] != target || episodes.SelectedItem != target || !DecoderActive || width <= 0)
                throw new IOException("补集未出画 " + clock.Text + " " + tv.status.Text);
            double before = pos;
            await WaitFor(() => pos > before + .8, 12000, "补集连续播放");
            AssertEmbedded();
            Log("PASS 立播缺集 " + target.Title + " 由 " + target.Label + " 补齐，主窗口连续出画 " + width + "x" + height);
        }
    }

    async Task CheckLibPlayer(bool native = false, bool bd5 = false)
    {
        var fixture = new Entry
        {
            LibPath = "/w/1-2-3.html",
            Label = "BD5播放"
        };
        if (!LibBd5(fixture, "https://v.libvio.tw/a") || !LibBd5(fixture, "https://v.libvio.org/a") || new[]
        {
            "https://v.libvio.tw.example.org/a",
            "http://v.libvio.tw/a",
            "https://v.libvio.org:8800/a"
        }.Any(url => LibBd5(fixture, url)))
            throw new IOException("BD5 地址范围错误");
        var hits = await Load(new Source { Category = "libquery", Url = "信号" }, 1);
        var film = hits.FirstOrDefault(x => x.Title == "第二个信号") ?? hits.First();
        Log("立播搜索 " + hits.Count + " 项 " + film.Title);
        list = await ReadFilm(film);
        if (list.Count == 0)
            throw new Exception("立播无分集");
        Exception last = null;
        string line = bd5 ? "BD5播放" : native ? "BD播放" : null;
        if (line != null && !list.Any(x => x.Label == line))
            throw new IOException("没有立播线路 " + line);
        foreach (var ep in list.Where(x => line == null || x.Label == line).GroupBy(e => e.Label).Select(g => bd5 ? g.Last() : g.First()).Take(3))
        {
            Log("立播实播 " + ep.Label + " " + ep.Title);
            var deck = new Deck(this, ep, true);
            try
            {
                await deck.Start(true);
                if (native)
                    deck.AssertFrames();
                last = null;
                break;
            }
            catch (Exception err)
            {
                last = err;
            }
            finally
            {
                deck.Close();
            }
        }

        if (last != null)
            throw last;
        if (Find<Canvas>("siteHost").Children.Count != 0)
            throw new Exception("解析组件未释放");
        Log("PASS 立播主窗口解析和实播");
    }
}
