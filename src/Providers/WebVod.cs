using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

partial class TV
{
    const string BtRoot = "https://www.bttwo.life", DmRoot = "https://dmbus.cc";
    static bool IsWebVod(Catalog site)
    {
        return site != null && (site.Key == "bttwoo" || site.Key == "dm84");
    }

    static string WebAttr(string html, string key)
    {
        return WebUtility.HtmlDecode(Regex.Match(html, "(?:^|\\s)" + key + "=\"([^\"]{0,2048})\"").Groups[1].Value);
    }

    static Task<string> WebText(bool bt, string path, CancellationToken stop = default(CancellationToken))
    {
        return FetchWebText((bt ? BtRoot : DmRoot) + path, bt ? "比特" : "巴士动漫", stop);
    }

    static async Task<string> FetchWebText(string url, string name, CancellationToken stop)
    {
        for (int attempt = 0;; attempt++)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url))
            {
                stop.ThrowIfCancellationRequested();
                timeout.CancelAfter(attempt == 0 ? 5500 : 6000);
                request.Headers.Add("User-Agent", desktop);
                if (attempt != 0)
                    request.Headers.ConnectionClose = true;
                System.Net.Http.HttpResponseMessage response;
                try
                {
                    response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    stop.ThrowIfCancellationRequested();
                    if (attempt == 0)
                        continue;
                    throw new IOException(name + " 片库连接超时");
                }
                catch (System.Net.Http.HttpRequestException)
                {
                    if (attempt == 0)
                        continue;
                    throw;
                }

                using (response)
                {
                    response.EnsureSuccessStatusCode();
                    return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                }
            }
        }
    }

    // Keep only parsed catalogue rows. Playback always obtains a fresh URL.
    static List<Entry> RecallWeb(Catalog site, string path)
    {
        lock (site.WebCache)
        {
            Tuple<DateTime, List<Entry>> cached;
            return site.WebCache.TryGetValue(path, out cached) && cached.Item1 > DateTime.UtcNow ? cached.Item2.Select(x => x.CopyWebRow()).ToList() : null;
        }
    }

    static List<Entry> SaveWeb(Catalog site, string path, List<Entry> entries)
    {
        if (entries.Count > 0)
            lock (site.WebCache)
            {
                if (site.WebCache.Count >= 8)
                    site.WebCache.Remove(site.WebCache.OrderBy(x => x.Value.Item1).First().Key);
                site.WebCache[path] = Tuple.Create(DateTime.UtcNow.AddMinutes(3), entries.Select(x => x.CopyWebRow()).ToList());
            }

        return entries;
    }

    static string BtCardYear(string card, bool search)
    {
        // Poster URLs contain upload dates, and synopses often mention unrelated years.
        string pattern = search ? @"<div class=""absolute top-2 left-2 [^""]{1,240}"">\s*((?:19|20)\d{2})\s*</div>" : @"<span class=""text-gray-400"">\s*((?:19|20)\d{2})\s*</span>";
        return Regex.Match(card, pattern).Groups[1].Value;
    }

    static string WebFilmYear(bool bt, string html, string title)
    {
        if (bt)
        {
            string keywords = WebAttr(Regex.Match(html, @"<meta name=""keywords""[^>]{1,2048}>").Value, "content");
            string prefix = "," + title + ",";
            return keywords.StartsWith(prefix, StringComparison.Ordinal) ? Regex.Match(keywords.Substring(prefix.Length), @"^((?:19|20)\d{2}),").Groups[1].Value : "";
        }

        return Regex.Match(html, @"<p class=""v_desc"">\s*<span class=""desc"">[^<]{0,128}</span>\s*<em class=""hr"">\|</em>\s*((?:19|20)\d{2})\s*<em").Groups[1].Value;
    }

    static async Task<List<Entry>> WebPage(Source src, int page, CancellationToken stop = default(CancellationToken))
    {
        var site = src.Site;
        bool bt = site.Key == "bttwoo", home = src.Category == "catalog", search = src.Category == "catalogSearch";
        var rows = new List<Entry>();
        string path = "/";
        if (home)
        {
            if (page != 1)
                return rows;
            var labels = bt ? new[]
            {
                "电影",
                "电视剧",
                "动漫"
            }

            : new[]
            {
                "国漫",
                "日漫",
                "欧美动漫",
                "电影"
            };
            for (int i = 0; i < labels.Length; i++)
                rows.Add(new Entry { Site = site, TypeId = (i + 1).ToString(), Title = labels[i], Label = "分类", Detail = site.Name });
        }
        else if (search)
        {
            if (bt && page != 1)
                return rows;
            string term = Uri.EscapeDataString(src.Url);
            path = bt ? "/search?q=" + term : page == 1 ? "/s----------.html?wd=" + term : "/s-" + term + "---------" + page + ".html";
        }
        else
        {
            if (!Regex.IsMatch(src.Url, bt ? "^[123]$" : "^[1-4]$"))
                throw new IOException("未识别的分类");
            path = bt ? "/filter?classify=" + src.Url + "&page=" + page : "/show-" + src.Url + "--time----" + page + ".html";
        }

        var cached = RecallWeb(site, path);
        if (cached != null)
            return cached;
        var html = await WebText(bt, path, stop).ConfigureAwait(false);
        int lastPage = home || bt && search ? 1 : 0;
        if (bt && !home && !search)
            Int32.TryParse(Regex.Match(html, @"第\s*" + page + @"\s*页\s*/\s*共\s*(\d{1,6})\s*页").Groups[1].Value, out lastPage);
        if (!bt && !home)
            Int32.TryParse(Regex.Match(html, @"href=""/(?:s-|show-)[^""]{1,1200}?-(\d{1,6})\.html"">\s*尾页").Groups[1].Value, out lastPage);
        var starts = Regex.Matches(html, bt ? (search ? "<div class=\"group relative\"" : "data-vod-id=\"[a-zA-Z0-9_-]+\"") : "<div class=\"item\"");
        var ids = new HashSet<string>();
        for (int i = 0; i < starts.Count; i++)
        {
            int from = starts[i].Index, to = i + 1 < starts.Count ? starts[i + 1].Index : html.Length;
            string card = html.Substring(from, Math.Min(to - from, bt ? 9000 : 2000));
            if (bt && Regex.IsMatch(card, @">\s*VIP\s*<"))
                continue;
            string id = Regex.Match(card, bt ? "href=\"(/play/[a-zA-Z0-9_-]+)\"" : "href=\"(/v/[0-9]+\\.html)\"").Groups[1].Value;
            if (id == "" || !ids.Add(id))
                continue;
            string title = bt ? WebAttr(card, "alt") : RoomText(Regex.Match(card, "<a class=\"title\"[^>]*>([^<]+)").Groups[1].Value);
            if (String.IsNullOrWhiteSpace(title))
                continue;
            string image = WebAttr(card, bt ? "data-src" : "data-bg");
            if (image.StartsWith("http://p.qpic.cn/"))
                image = "https" + image.Substring(4);
            string detail = RoomText(Regex.Match(card, bt ? "<span class=\"text-(?:right|text-muted)[^\"]*\">([^<]+)" : "<span class=\"desc\">([^<]+)").Groups[1].Value);
            string year = bt ? BtCardYear(card, search) : "";
            string kind = bt && !home && !search ? (src.Url == "1" ? "电影" : src.Url == "2" ? "剧集" : null) : null;
            rows.Add(new Entry { LastPage = lastPage, Site = site, Title = title.Trim(), FilmId = id, Label = site.Name, WorkType = kind, Year = year, Detail = (detail + "   " + year).Trim(), Image = image.StartsWith("https://") && Media(image) ? image : null });
        }

        if (!search && page == 1 && !rows.Any(x => x.FilmId != null))
            throw new IOException(site.Name + " 未返回片单");
        return SaveWeb(site, path, rows);
    }

    static bool WebPath(bool bt, string path, bool episode)
    {
        return Regex.IsMatch(path ?? "", bt ? @"\A/play/[a-zA-Z0-9_-]{1,128}\z" : episode ? @"\A/p/\d+-\d+-\d+\.html\z" : @"\A/v/\d+\.html\z");
    }

    static async Task<List<Entry>> WebEpisodes(Entry film, CancellationToken stop = default(CancellationToken))
    {
        bool bt = film.Site.Key == "bttwoo";
        if (!WebPath(bt, film.FilmId, false))
            throw new IOException("无效节目地址");
        var cached = RecallWeb(film.Site, film.FilmId);
        if (cached != null)
        {
            if (cached.Any(x => !SameYear(film.Year, x.Year)))
                throw new IOException("分集年份与所选影片不一致");
            return cached;
        }

        string html = await WebText(bt, film.FilmId, stop).ConfigureAwait(false);
        string year = WebFilmYear(bt, html, film.Title);
        if (!SameYear(film.Year, year))
            throw new IOException("详情年份与所选影片不一致");
        if (year == "")
            year = film.Year;
        var episodes = new List<Entry>();
        var seen = new HashSet<string>();
        string pattern = bt ? "<a href=\"(/play/[a-zA-Z0-9_-]+)\"[^<]{1,650}?data-line=\"([0-9]+)\"[^<]{0,1500}>(?:(?!</a>)[\\s\\S]){0,1300}?<span x-show=\"!isEpisodeActive[^\"]*\">([^<]{1,140})</span>" : "<a href=\"(/p/" + Regex.Match(film.FilmId, @"\d+").Value + "-([0-9]+)-[0-9]+\\.html)\">([^<]{1,140})</a>";
        foreach (Match m in Regex.Matches(html, pattern))
        {
            string id = m.Groups[1].Value, line = "线路" + m.Groups[2].Value, title = RoomText(m.Groups[3].Value);
            if (title == "" || !seen.Add(id))
                continue;
            episodes.Add(new Entry { Site = film.Site, Series = film.Title, Year = year, Label = line, Title = title, Detail = film.Title + "   ·   " + line, PlayId = id });
        }

        if (episodes.Count == 0)
            throw new IOException(film.Site.Name + " 未返回可播放的分集");
        // The last number in a URL can be a position within a line, not an episode number.
        return SaveWeb(film.Site, film.FilmId, episodes.GroupBy(e => e.Label).SelectMany(g => g.OrderBy(e =>
        {
            int n;
            return Int32.TryParse(e.Title, out n) ? n : Int32.MaxValue;
        })).ToList());
    }

    static async Task<List<Entry>> DmSearch(Source src, int page, CancellationToken stop, Action<List<Entry>> preview)
    {
        var rows = await WebPage(src, page, stop);
        var hits = rows.Where(f => Canon(f.Title) == Canon(src.Url)).Take(2).ToArray();
        if (hits.Length != 1)
            return rows;
        var film = hits[0];
        // The search page has no year. Fetch only the unique exact title and
        // reuse its episode list when the user opens the grouped card.
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(3000);
            try
            {
                var loading = WebEpisodes(film, limit.Token);
                if (!loading.IsCompleted)
                    preview(rows);
                var entries = await loading;
                limit.Token.ThrowIfCancellationRequested();
                string year = entries[0].Year;
                if (!String.IsNullOrEmpty(year))
                {
                    film.Year = year;
                    film.Detail += "   " + year;
                }
            }
            catch (IOException)
            {
            }
            catch (System.Net.Http.HttpRequestException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }

        stop.ThrowIfCancellationRequested();
        return rows;
    }

    static async Task StartWebMedia(SiteParser parser)
    {
        try
        {
            await parser.web.ExecuteScriptAsync(@"(()=>{
    const v=document.querySelector('video');
    if(v&&v.paused&&!v.dataset.started){v.dataset.started='1';v.muted=true;v.play().catch(()=>{})}
   })()");
        }
        catch (Exception)
        { /* navigation or disposal may interrupt this optional play request */
        }
    }

    sealed class WebMedia
    {
        public string Url;
        public bool Manifest;
        public byte[] Playlist;
    }

    static async Task<byte[]> WebPlaylist(Microsoft.Web.WebView2.Core.CoreWebView2WebResourceResponseView response)
    {
        const int max = 1024 * 1024;
        try
        {
            long size;
            if (response.Headers.Contains("Content-Length") && (!Int64.TryParse(response.Headers.GetHeader("Content-Length"), out size) || size <= 0 || size > max))
                return null;
            using (var input = await response.GetContentAsync())
                return await ReadWebPlaylist(input);
        }
        catch (Exception)
        {
            return null;
        } // Closing the page or an unavailable response body leaves URI playback intact.
    }

    static async Task<byte[]> ReadWebPlaylist(Stream input)
    {
        const int max = 1024 * 1024;
        using (var output = new MemoryStream())
        {
            if (input == null)
                return null;
            var block = new byte[16384];
            int n;
            while ((n = await input.ReadAsync(block, 0, block.Length)) > 0)
            {
                if (output.Length + n > max)
                    return null;
                output.Write(block, 0, n);
            }

            var bytes = output.ToArray();
            return CompleteVodPlaylist(bytes) ? bytes : null;
        }
    }

    async Task<WebMedia> WebVideo(Entry ep, Func<bool> cancelled, bool test)
    {
        var origin = ep.Site.Key == "bttwoo" ? BtRoot : DmRoot;
        if (!WebPath(origin == BtRoot, ep.PlayId, true))
            throw new IOException("无效分集地址");
        var parser = new SiteParser(this);
        try
        {
            await parser.Start(origin);
            var core = parser.web.CoreWebView2;
            var found = new TaskCompletionSource<WebMedia>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<byte[]> playlist = null;
            core.WebResourceResponseReceived += (sender, e) =>
            {
                if (parser.closed || found.Task.IsCompleted || cancelled())
                    return;
                string url = e.Request.Uri;
                if (!Media(url))
                    return;
                var u = new Uri(url);
                if (u.Scheme != "https" || !Regex.IsMatch(u.Host, @"\.(douyinbyte\.com|gtimg\.com|hhplayer\.com)$", RegexOptions.IgnoreCase))
                    return;
                var mime = e.Response.Headers.Contains("Content-Type") ? e.Response.Headers.GetHeader("Content-Type").Split(';')[0] : "";
                if (!Regex.IsMatch(mime, @"^(?:application/(?:vnd\.apple\.mpegurl|x-mpegurl)|video/mp4)$", RegexOptions.IgnoreCase) && !Regex.IsMatch(u.AbsolutePath, @"\.(m3u8|mp4)$", RegexOptions.IgnoreCase))
                    return;
                if (test)
                    Log("页面媒体 " + u.Host + " " + mime + " " + e.Response.StatusCode + " " + u.Scheme);
                if (e.Response.StatusCode == 200 || e.Response.StatusCode == 206)
                {
                    bool manifest = Hls(url) || mime.EndsWith("mpegurl", StringComparison.OrdinalIgnoreCase);
                    if (manifest && e.Response.StatusCode == 200)
                        playlist = WebPlaylist(e.Response);
                    found.TrySetResult(new WebMedia { Url = url, Manifest = manifest });
                }
            };
            core.NavigationCompleted += (sender, e) =>
            {
                if (!parser.closed && !e.IsSuccess && !cancelled())
                    found.TrySetException(new IOException("播放页加载失败 " + e.WebErrorStatus));
            };
            core.Navigate(origin + ep.PlayId);
            Task nudge = null;
            for (int n = 0; n < 36; n++)
            {
                await Task.WhenAny(found.Task, Task.Delay(400));
                if (cancelled() || parser.closed)
                    throw new OperationCanceledException();
                if (found.Task.IsCompleted)
                {
                    var media = await found.Task;
                    if (playlist != null)
                    {
                        if (await Task.WhenAny(playlist, Task.Delay(400)) == playlist)
                            media.Playlist = await playlist;
                        if (cancelled() || parser.closed)
                            throw new OperationCanceledException();
                    }

                    return media;
                }

                // A pending script during navigation must not stall the media timeout or cancellation.
                if (n % 5 == 3 && (nudge == null || nudge.IsCompleted))
                    nudge = StartWebMedia(parser);
            }

            throw new IOException("未获得播放地址");
        }
        finally
        {
            parser.Close();
        }
    }

    async Task ProbeWebVod(string key)
    {
        var site = sources.Single(x => (IsWebVod(x.Site) || Jianpian(x.Site)) && x.Site.Key == key).Site;
        var hits = await NativePage(new Source { Site = site, Category = "catalogSearch", Url = "仙逆" }, 1);
        list = await ReadFilm(hits.First(x => x.Title == "仙逆"));
        await Watch(list.First(x => EpisodeKey(x.Title) == EpisodeKey("01")), true);
        Log("PASS " + site.Name + " 原生检索、分集和第一集实播");
    }

    async Task CheckDmLines()
    {
        var site = new Catalog
        {
            Name = "样例"
        };
        var full = new Entry
        {
            Site = site,
            Title = "154",
            Year = "2023",
            Series = "仙逆",
            Label = "线路1",
            WorkType = "剧集"
        };
        var single = new Entry
        {
            Site = site,
            Title = "第154集",
            Year = "2023",
            Series = "仙逆",
            Label = "线路2",
            Single = true
        };
        var mismatch = single.CopyWebRow();
        mismatch.Title = "155";
        var movie = single.CopyWebRow();
        movie.WorkType = "电影";
        var year = single.CopyWebRow();
        year.Year = "2024";
        var other = single.CopyWebRow();
        other.Site = new Catalog
        {
            Name = "其他"
        };
        var title = single.CopyWebRow();
        title.Series = "仙逆 第二季";
        IdentifySparseEpisodes(new List<Entry> { full, single, mismatch, movie, year, other, title });
        if (!MatchEpisode(full, single) || movie.WorkType != "电影" || new[]
        {
            mismatch,
            year,
            other,
            title
        }.Any(e => e.WorkType != null || MatchEpisode(full, e)))
            throw new IOException("独立补集未隔离年份、集号、站点、片名或类型");
        Log("PASS 同页补集匹配及年份、集号、站点、片名和电影隔离");
        var saved = list;
        var original = sources;
        bool enabled = autoSwitch;
        try
        {
            autoSwitch = true;
            sources = original.Where(s => IsWebVod(s.Site)).ToList();
            var provider = Providers("仙逆", false).Single(s => s.Site.Key == "dm84");
            var film = (await NativePage(provider, 1)).First(x => x.Title == "仙逆");
            list = await ReadFilm(film);
            Log(String.Join(" / ", list.GroupBy(x => x.Label).Select(g => g.Key + " " + g.First().Title + " 至 " + g.Last().Title)));
            var start = list.First(x => x.Label == "线路2");
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true);
                deck.AssertFrames();
                deck.VerifyDmEpisode(start);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = saved;
            sources = original;
            autoSwitch = enabled;
        }
    }

    partial class Deck
    {
        public void VerifyDmEpisode(Entry initial)
        {
            var active = queue[current];
            if (!MatchEpisode(initial, active))
                throw new IOException("巴士动漫播放集号不匹配");
            Log("PASS 巴士动漫 " + initial.Title + " " + initial.Label + " 实际播放 " + Actual + " " + active.Label + " " + active.Title);
        }
    }

    async Task CheckWebVod()
    {
        const string text = "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXTINF:4,\nsegment.ts\n#EXT-X-ENDLIST\n";
        foreach (string fixture in new[]
        {
            text,
            text.Replace("#EXT-X-ENDLIST", ""),
            "<html/>",
            text + new string (' ', 1024 * 1024),
            text.Replace("#EXTINF", "#EXT-X-KEY:METHOD=NONE\n#EXTINF")
        }

        )
        {
            using (var input = new MemoryStream(Encoding.UTF8.GetBytes(fixture)))
            {
                var result = await ReadWebPlaylist(input);
                if (fixture == text ? result == null || Encoding.UTF8.GetString(result) != text : result != null)
                    throw new IOException("网页清单复用范围错误");
            }
        }

        Log("PASS 网页完整点播清单读取，排除滚动清单、网页、超限及带密钥标签的响应");
        var webSites = sources.Where(x => IsWebVod(x.Site)).ToArray();
        if (webSites.Length != 2)
            throw new Exception("缺少网页片库");
        if (BtCardYear("<img data-src=\"/uploads/2026/12/a.jpg\"><p>故事发生于1998年</p>", true) != "" || WebFilmYear(true, "<meta name=\"keywords\" content=\",另一部,2023,,中国\">", "仙逆") != "")
            throw new IOException("误用上传日期或其他片名年份");
        var editions = new List<Entry>();
        foreach (var src in webSites)
        {
            var site = src.Site;
            Log("检查 " + site.Name + " 片单和分类");
            var home = await WebPage(src, 1);
            var cat = await WebPage(new Source { Site = site, Category = "catalogCategory", Url = site.Key == "bttwoo" ? "3" : "1" }, 2);
            var search = new Source
            {
                Site = site,
                Category = "catalogSearch",
                Url = "仙逆"
            };
            var data = site.Key == "dm84" ? await DmSearch(search, 1, CancellationToken.None, rows => Log("巴士先显示 " + rows.Count + " 条")) : await WebPage(search, 1);
            var hit = data.First(x => x.Title == "仙逆");
            var episodes = await WebEpisodes(hit);
            if (hit.Year != "2023" || episodes.Any(x => x.Year != hit.Year))
                throw new IOException(site.Name + " 未匹配 2023 年版");
            if (site.Key == "bttwoo" && (!cat.Any(x => !String.IsNullOrEmpty(x.Year)) || cat[0].LastPage < 2))
                throw new IOException("比特分类年份或页数缺失");
            var wrong = hit.CopyWebRow();
            wrong.Year = "2025";
            bool rejected = false;
            try
            {
                await WebEpisodes(wrong);
            }
            catch (IOException)
            {
                rejected = true;
            }

            if (!rejected)
                throw new IOException("错年复用了分集");
            editions.Add(hit);
            if (!home.Any(x => x.TypeId != null) || cat.Count == 0 || episodes.Count < 2 || episodes.First().Title != "1")
                throw new Exception("片单检查失败");
            var mismatch = episodes.FirstOrDefault(x => x.PlayId.EndsWith("-2-1.html") && x.Title != "1");
            if (mismatch != null && MatchEpisode(episodes.First(), mismatch))
                throw new Exception("错误匹配集号");
            Log("PASS " + site.Name + " 推荐 " + home.Count(x => x.FilmId != null) + " 分类第二页 " + cat.Count + " 搜索 " + data.Count + " 分集 " + episodes.Count);
        }

        editions.Add(new Entry { Title = "仙逆", Year = "2025", FilmId = "other", Site = new Catalog { Name = "同名" } });
        var cards = GroupFilms(editions, "仙逆");
        if (cards.Count != 2 || cards.Single(x => x.Year == "2023").Versions.Length != 2)
            throw new IOException("网页片库错年合并");
        Log("PASS 比特和巴士动漫合并 2023 年版，隔离同名 2025 年版与错年分集缓存");
    }
}
