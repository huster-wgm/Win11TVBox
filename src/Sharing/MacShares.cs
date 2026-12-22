using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Controls;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string KkMirror = "https://tv.yydsys.top/";
    const string MacShareKey = "mac-share-";
    const string MacBrowse = "mac-browse";
    bool InMacShelf
    {
        get
        {
            return sub == null && section != null && section.Category == MacBrowse;
        }
    }

    // Accept only known relative MacCMS routes. All outgoing paths are reconstructed locally.
    static List<Entry> MacShelfRows(Catalog site, string html, List<Source> tabs, string name)
    {
        var rows = new List<Entry>();
        var ids = new HashSet<string>();
        var types = new HashSet<string>();
        var links = Regex.Matches(html, @"<a\b(?<attrs>[^>]{1,1200})>(?<body>[\s\S]{0,1500}?)</a>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        foreach (Match anchor in links)
        {
            string attrs = anchor.Groups["attrs"].Value;
            string path = Regex.Match(attrs, @"(?:^|\s)href\s*=\s*[""']/([^""']{1,120})[""']", RegexOptions.IgnoreCase).Groups[1].Value;
            var route = Regex.Match(path, @"\A(?<prefix>index\.php/)?vod(?:(?:/type/id/|type/|/show/id/)(?<type>[1-9]\d{0,5})|(?<detail>/detail/id/|detail/|play/)(?<id>[1-9]\d{0,11})(?:-1-1)?)\.html\z");
            if (!route.Success)
                continue;
            string title = RoomText(Regex.Match(attrs, @"(?:^|\s)title\s*=\s*[""']([^""']{1,140})[""']", RegexOptions.IgnoreCase).Groups[1].Value);
            if (title == "")
                title = RoomText(Regex.Match(anchor.Groups["body"].Value, @"<img\b[^>]{0,900}?\salt\s*=\s*[""']([^""']{1,140})[""']", RegexOptions.IgnoreCase).Groups[1].Value);
            if (title == "")
                title = SixText(anchor.Groups["body"].Value);
            if (title == "" || title.Length > 140 || title.Any(Char.IsControl))
                continue;
            string prefix = route.Groups["prefix"].Value, type = route.Groups["type"].Value;
            if (type != "")
            {
                if (tabs == null || tabs.Count >= 25 || title.Length > 15 || !types.Add(type))
                    continue;
                var sectionPath = path.Contains("vod/") ? prefix + "vod/show/id/" + type : prefix + "vodshow/" + type;
                tabs.Add(new Source { Category = MacBrowse, Name = name, Section = title, Site = site, Url = sectionPath });
                continue;
            }

            var id = route.Groups["id"].Value;
            if (rows.Count >= 100 || !ids.Add(id))
                continue;
            string detail = prefix + (route.Groups["detail"].Value == "/detail/id/" ? "vod/detail/id/" : "voddetail/") + id + ".html";
            rows.Add(new Entry { Site = site, Title = title, FilmId = id, SharePath = detail, Label = site.Name, SeedTitle = SeedVodTitle(title, null), Detail = "网盘分享   ·   查看资源" });
        }

        return rows;
    }

    static string MacShelfPath(string category, int p)
    {
        if (category == null && p == 1)
            return "";
        if (p < 1 || p > 9999 || !Regex.IsMatch(category ?? "", @"\A(?:index\.php/)?vod(?:/show/id/|show/)[1-9]\d{0,5}\z"))
            throw new IOException("无效的网盘分类");
        return category + (category.Contains("vod/show/") ? (p == 1 ? "" : "/page/" + p) : "--------" + p + "---") + ".html";
    }

    async Task LoadMacShelf(Source src, int p, int id)
    {
        status.Text = "正在读取 " + src.Site.Name + " 网盘目录…";
        using (var batch = new CancellationTokenSource(9000))
        {
            subscriptionSearch = batch;
            try
            {
                // Only the home page may choose a mirror. Category and detail IDs belong to that host.
                List<Source> tabs = null;
                string html = null;
                Func<Source, int, CancellationToken, Task<List<Entry>>> load = async (candidate, number, stop) =>
                {
                    var site = candidate.Site;
                    if (!MacShare(site) || !site.PanRoot.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new IOException();
                    var data = await WoggFetch(site, MacShelfPath(src.Url, number), stop);
                    stop.ThrowIfCancellationRequested();
                    html = Encoding.UTF8.GetString(data);
                    tabs = src.Url == null ? new List<Source>
                    {
                        src
                    }

                    : null;
                    var cards = MacShelfRows(site, html, tabs, src.Name);
                    if (tabs != null && tabs.Count == 1 && cards.Count == 0)
                        throw new IOException("无法识别目录");
                    return cards;
                };
                var results = src.Url == null && src.Site.WoggMirrors != null ? await WoggPage(src, p, batch.Token, load) : await load(src, p, batch.Token);
                if (version != id)
                    return;
                list = results;
                if (tabs != null)
                    sections = tabs;
                Find<System.Windows.Controls.Button>("next").IsEnabled = src.Url != null && p < 9999 && list.Count > 0 && Regex.IsMatch(html, @"\shref\s*=\s*[""']/" + Regex.Escape(MacShelfPath(src.Url, p + 1)) + @"[""']", RegexOptions.IgnoreCase);
                status.Text = list.Count > 0 ? "选择片名查看网盘分享，点「搜点播」查找同名影片。" : "此页没有可识别的资源，可选择分类或搜索片名。";
            }
            catch (Exception)
            {
                if (version == id)
                    status.Text = "网盘目录暂不可用，可在右上角搜索片名。";
            }
            finally
            {
                if (subscriptionSearch == batch)
                    subscriptionSearch = null;
                if (version == id)
                {
                    loading = false;
                    Filter();
                }
            }
        }
    }

    static bool MacShare(Catalog site)
    {
        return site != null && site.Key != null && site.Key.StartsWith(MacShareKey, StringComparison.Ordinal);
    }

    static bool WoggApi(string api)
    {
        return api.Equals("csp_WoGGGuard", StringComparison.OrdinalIgnoreCase) || api.Equals("csp_WoGG", StringComparison.OrdinalIgnoreCase);
    }

    static bool WobgApi(string api)
    {
        return api.Equals("csp_Wobg", StringComparison.OrdinalIgnoreCase) || api.Equals("csp_WobgGuard", StringComparison.OrdinalIgnoreCase);
    }

    static string WoggSetting(string address)
    {
        return "wogg-" + FileKey(address) + ".txt";
    }

    static string WoggAddress(string value)
    {
        return PanEndpoint(new D { { "ext", new D { { "siteUrl", value } } } });
    }

    static string[] WoggAddresses(string text)
    {
        var values = Regex.Split((text ?? "").Trim(), @"[\s,，;；|]+");
        if (values.Length > 12)
            return new string[0];
        var urls = values.Select(WoggAddress).Distinct().ToArray();
        return urls.Length > 3 || urls.Contains(null) ? new string[0] : urls;
    }

    static bool NeedsWoggAddress(D site)
    {
        var ext = Field(site, "ext");
        return !new[]
        {
            "siteUrl",
            "siteUrls",
            "baseUrl",
            "host",
            "login",
            "searchApi"
        }.Any(k => Read(ext, k).Trim() != "") && !Read(site, "ext").Contains("$$$") && !Read(site, "ext").TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }

    static string[] WoggRoots(D site, string fallback)
    {
        var ext = Field(site, "ext");
        if (Read(ext, "login") != "" || Read(ext, "searchApi") != "")
            return new string[0];
        var fields = new List<string>();
        foreach (string key in new[]
        {
            "siteUrl",
            "siteUrls",
            "baseUrl"
        }

        )
        {
            object val;
            if (!ext.TryGetValue(key, out val) || val == null)
                continue;
            if (val is string)
            {
                if (!String.IsNullOrWhiteSpace((string)val))
                    fields.Add((string)val);
            }
            else if (val is System.Collections.IEnumerable && !(val is D))
            {
                foreach (object raw in ((System.Collections.IEnumerable)val).Cast<object>().Take(13))
                {
                    if (!(raw is string))
                        return new string[0];
                    fields.Add((string)raw);
                }
            }
            else
                return new string[0];
        }

        if (fields.Count > 0)
            return WoggAddresses(String.Join(" ", fields));
        if (Read(ext, "host") != "")
            return new string[0];
        // Legacy format contains local credential paths. Read only the separate public site field.
        var legacy = Read(site, "ext").Split(new[] { "$$$" }, StringSplitOptions.None);
        if (legacy.Length > 1)
            return WoggAddresses(legacy[1]);
        return WoggAddresses(NeedsWoggAddress(site) ? fallback : legacy[0]);
    }

    static string ShareMirror(string address, string api, D site)
    {
        bool kk = api == "csp_KkSsGuard" || api == "csp_KkSs";
        if (!kk && api != "csp_UuSsGuard" && api != "csp_UuSs")
            return null;
        var ext = Field(site, "ext");
        if (Read(ext, "siteUrl") != "")
            return PanEndpoint(site);
        if (Read(ext, "host") != "" || Read(ext, "searchApi") != "" || Read(ext, "login") != "" || Read(site, "ext").StartsWith("http"))
            return null;
        return ConfigName(address) == "饭太硬" ? (kk ? KkMirror : UcOrigin) : null;
    }

    static List<Entry> ShareTitles(Catalog site, string html)
    {
        if (site.Wogg)
        {
            var cards = MacShelfRows(site, html, null, site.Name);
            if (cards.Count == 0 && !html.Contains("mac_total") && !html.Contains("没有找到"))
                throw new IOException("未收到网盘搜索页");
            return cards;
        }

        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<h3>\s*<a\s+href=""/index\.php/vod/detail/id/([0-9]{1,12})\.html""[^>]*>([^<]{1,220})</a>\s*</h3>", RegexOptions.IgnoreCase))
        {
            string id = m.Groups[1].Value, title = RoomText(m.Groups[2].Value);
            if (title == "" || !seen.Add(id))
                continue;
            rows.Add(new Entry { Site = site, FilmId = id, Title = title, Label = site.Name, Detail = "网盘分享   ·   查看资源" });
            if (rows.Count >= 100)
                break;
        }

        if (rows.Count == 0 && !html.Contains("mac_total"))
            throw new IOException("未收到网盘搜索页");
        return rows;
    }

    static async Task<byte[]> WoggFetch(Catalog site, string path, CancellationToken stop, bool tryClassic = false)
    {
        using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, site.PanRoot + path))
        {
            req.Headers.Add("User-Agent", desktop);
            using (var response = await shareClient.SendAsync(req, stop))
            {
                if (tryClassic && response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
    }

    static Task<List<Entry>> MacSharePage(Source src, int page, CancellationToken stop)
    {
        var site = src.Site;
        if (site.WoggMirrors == null)
            return MacShareSingle(src, page, stop);
        return WoggPage(src, page, stop, MacShareSingle);
    }

    static async Task<List<Entry>> WoggPage(Source src, int page, CancellationToken stop, Func<Source, int, CancellationToken, Task<List<Entry>>> load)
    {
        var site = src.Site;
        var routes = site.WoggMirrors.OrderByDescending(x => x == site.WoggActive).ToArray();
        for (int i = 0; i < routes.Length; i++)
        {
            stop.ThrowIfCancellationRequested();
            var candidate = new Source
            {
                Site = routes[i],
                Url = src.Url
            };
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(i + 1 < routes.Length ? 3200 : 5000);
                try
                {
                    var rows = await load(candidate, page, limit.Token);
                    limit.Token.ThrowIfCancellationRequested();
                    // Results retain the exact site which issued each ID, even after a later failover.
                    site.WoggActive = candidate.Site;
                    src.MoreShares = candidate.MoreShares;
                    return rows;
                }
                catch (Exception ex)
                {
                    stop.ThrowIfCancellationRequested();
                    if (!(ex is IOException || ex is System.Net.Http.HttpRequestException || ex is OperationCanceledException))
                        throw;
                }
            }
        }

        throw new IOException("玩偶站点均未返回有效搜索页");
    }

    internal sealed class MacPaging
    {
        internal string Term, Route;
        internal int Size, Last;
    }

    static readonly string[] shareRoutes =
    {
        "vod/search/page/{1}/wd/{0}.html",
        "vod/search/wd/{0}/page/{1}.html",
        "vodsearch/---------{1}----.html?wd={0}",
        "vodsearch/{0}----------{1}---.html",
        "vodsearch/{0}---------{1}----.html",
        "vodsearch/page/{1}/wd/{0}.html",
        "vod/search.html?wd={0}&page={1}",
        "vodsearch/-------------.html?wd={0}&page={1}"
    };
    static string ShareRoute(string pattern, string term, int page)
    {
        return String.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, Uri.EscapeDataString(term), page);
    }

    // Compare against locally generated URLs. Never send a page-provided href to the client.
    static string NextShareRoute(Catalog site, string term, int page, string html)
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string prefix in new[]
        {
            "index.php/",
            ""
        }

        )
            foreach (string route in shareRoutes)
            {
                var pattern = prefix + route;
                known[new Uri(site.PanRoot + ShareRoute(pattern, term, page + 1)).AbsoluteUri] = pattern;
            }

        var root = new Uri(site.PanRoot);
        foreach (Match m in Regex.Matches(html, @"<a\b[^>]{0,800}?\shref\s*=\s*[""']([^""']{1,1200})[""']", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
        {
            var raw = WebUtility.HtmlDecode(m.Groups[1].Value);
            if (raw.Contains("\\") || raw.Contains("..") || raw.StartsWith("//") || raw.Any(Char.IsControl))
                continue;
            Uri url;
            string pattern;
            if (Uri.TryCreate(root, raw, out url) && known.TryGetValue(url.AbsoluteUri, out pattern))
                return pattern;
        }

        return null;
    }

    static void ReadSharePaging(Source src, int page, string html, List<Entry> rows)
    {
        var prior = src.Site.SharePaging;
        if (page == 1 || prior == null || prior.Term != src.Url)
            prior = new MacPaging();
        int size = page == 1 ? rows.Count : prior.Size;
        int last = prior.Last, count;
        var total = Regex.Match(html, @"mac_total[""']\s*\)\s*\.text\(\s*['""]?(\d{1,8})\b");
        if (size > 0 && Int32.TryParse(total.Groups[1].Value, out count) && count > 0)
            last = (count + size - 1) / size;
        var next = rows.Count == 0 ? null : NextShareRoute(src.Site, src.Url, page, html);
        if (next != null && last <= page)
            last = 0;
        if (next == null && size > 0 && rows.Count < size && last == 0)
            last = page;
        if (rows.Count > 0)
        {
            src.Site.SharePaging = new MacPaging
            {
                Term = src.Url,
                Route = next ?? prior.Route,
                Size = size,
                Last = last
            };
            foreach (var row in rows)
                row.LastPage = last;
        }

        src.MoreShares = HasNextPage(rows, page);
    }

    static async Task<List<Entry>> MacShareSingle(Source src, int page, CancellationToken stop)
    {
        string term = Uri.EscapeDataString(src.Url);
        string path = page == 1 ? "search.html?wd=" + term : "search/page/" + page + "/wd/" + term + ".html";
        byte[] data;
        var prior = src.Site.SharePaging;
        if (page > 1 && src.Site.Wogg && (prior == null || prior.Term != src.Url))
        {
            // A mirror first reached mid-search may use a different route and page size.
            var first = await MacShareSingle(src, 1, stop);
            stop.ThrowIfCancellationRequested();
            if (first.Count == 0 || first[0].LastPage > 0 && page > first[0].LastPage)
            {
                src.MoreShares = false;
                return new List<Entry>();
            }

            prior = src.Site.SharePaging;
        }

        if (page > 1 && prior != null && prior.Term == src.Url && prior.Route != null)
        {
            var next = ShareRoute(prior.Route, src.Url, page);
            data = src.Site.Wogg ? await WoggFetch(src.Site, next, stop) : await SharePageBytes(src.Site, next, stop);
        }
        else if (src.Site.Wogg)
        {
            string compact = "index.php/vodsearch/---------" + (page == 1 ? "" : page.ToString()) + "----.html?wd=" + term;
            data = src.Site.ClassicSearch ? null : await WoggFetch(src.Site, compact, stop, page == 1);
            if (data == null)
            {
                data = await WoggFetch(src.Site, "index.php/vod/" + path, stop);
                src.Site.ClassicSearch = true;
            }
        }
        else
            data = await SharePageBytes(src.Site, "index.php/vod/" + path, stop);
        stop.ThrowIfCancellationRequested();
        var html = Encoding.UTF8.GetString(data);
        var rows = ShareTitles(src.Site, html);
        ReadSharePaging(src, page, html, rows);
        return rows;
    }

    static List<Entry> ShareLinks(Catalog site, string html)
    {
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        string pattern = site.Wogg ? @"\s(?:data-clipboard-text|href|data-url)=[""']([^""']{1,2048})[""']" : @"\sdata-clipboard-text=""([^""]{1,2048})""";
        foreach (Match m in Regex.Matches(html, pattern, RegexOptions.IgnoreCase))
        {
            var url = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            var row = new D
            {
                {
                    "url",
                    url
                }
            };
            string label = null;
            for (int i = 0; i < panLabels.Length; i++)
                if (PanLink(row, i) != null)
                {
                    label = panLabels[i];
                    break;
                }

            if (Regex.IsMatch(url, @"\Ahttps://pan\.xunlei\.com/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z"))
                label = "迅雷";
            if (label == null || !seen.Add(url))
                continue;
            result.Add(new Entry { Site = site, Title = label + "网盘", Label = label, ShareLink = url, Detail = ManualShare(site) ? url : new Uri(url).Host + (url.Contains("?pwd=") ? "   ·   含提取码" : "") });
            if (result.Count >= 80)
                break;
        }

        return result;
    }

    static Task<List<Entry>> MacShareDetail(Entry film)
    {
        // One pending request per visible result. Keep successful details for this list only.
        var pending = film.ShareRequest;
        if (pending == null || pending.IsFaulted || pending.IsCanceled || (pending.Status == TaskStatus.RanToCompletion && pending.Result.Count == 0))
            film.ShareRequest = FetchShareDetail(film);
        return film.ShareRequest;
    }

    static async Task<List<Entry>> FetchShareDetail(Entry film)
    {
        if (!Regex.IsMatch(film.FilmId, @"\A[0-9]{1,12}\z"))
            throw new IOException("无效资源编号");
        var path = "index.php/vod/detail/id/" + film.FilmId + ".html";
        if (film.SharePath != null && new[]
        {
            path,
            "vod/detail/id/" + film.FilmId + ".html",
            "index.php/voddetail/" + film.FilmId + ".html",
            "voddetail/" + film.FilmId + ".html"
        }.Contains(film.SharePath))
            return ShareLinks(film.Site, Encoding.UTF8.GetString(await WoggFetch(film.Site, film.SharePath, CancellationToken.None)));
        if (film.Site.Wogg)
        {
            return ShareLinks(film.Site, Encoding.UTF8.GetString(await WoggFetch(film.Site, path, CancellationToken.None)));
        }

        return ShareLinks(film.Site, Encoding.UTF8.GetString(await SharePageBytes(film.Site, path, CancellationToken.None)));
    }

    async Task CheckMacShelf(bool play = false)
    {
        var demo = new Catalog
        {
            Key = MacShareKey + "demo",
            Name = "玩偶",
            Wogg = true
        };
        var tabs = new List<Source>();
        const string sample = "<a href='/vodtype/3.html'>动漫</a><a href='/vodplay/123-1-1.html' title='测试片 (2026)'>详情</a>" + "<a href='/voddetail/123.html'>重复</a><a href='//other.example/voddetail/2.html'>跨站</a><a href='/voddetail/3.html?token=x'>参数</a>";
        var single = MacShelfRows(demo, sample, tabs, demo.Name).Single();
        if (single.SharePath != "voddetail/123.html" || single.SeedTitle != "测试片" || MacShelfPath(tabs.Single().Url, 2) != "vodshow/3--------2---.html")
            throw new IOException("网盘分类路径或标题错误");
        ChangeTab(true);
        var target = VodNavigation().Single(x => x.Category == MacBrowse && x.Site.PanRoot == KkMirror);
        nav.SelectedItem = target;
        await WaitShelf();
        if (!InMacShelf || !CloudResults || sections.Count < 3 || list.Count == 0)
            throw new IOException("首页不可用 " + status.Text);
        Log("网盘首页 " + list.Count + " 项 " + String.Join(" / ", sections.Select(x => x.Section)));
        if (play)
        {
            var anime = sections.Single(x => x.Section == "动漫");
            SelectSection(anime);
            await WaitShelf();
            var catalogue = list;
            var chosen = list.First(x => x.SeedTitle == "仙逆");
            rows.ScrollIntoView(chosen);
            rows.UpdateLayout();
            var button = ShareButton(rows.ItemContainerGenerator.ContainerFromItem(chosen));
            if (button == null || !Equals(button.Tag, "seedFind"))
                throw new IOException("未显示搜点播按钮");
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (sub == null || sub.Url != "仙逆" || sub.Section != null || chosen.ShareRequest != null || sharePage != null)
                throw new IOException("片名搜索异常");
            await WaitShelf();
            await CheckSeedEpisode();
            Back();
            if (section != anime || list != catalogue || sub != null || rows.SelectedItem != chosen || chosen.ShareRequest != null)
                throw new IOException("点播返回后未恢复网盘分类");
            Log("PASS 抠搜动漫分类直搜光影《仙逆》第 2 集主窗口实播，返回原片目，全程未请求网盘详情");
            return;
        }

        SelectSection(sections.First(x => x.Url != null && x.Url.EndsWith("/1")));
        await WaitShelf();
        var first = list;
        if (first.Count == 0 || !Find<System.Windows.Controls.Button>("next").IsEnabled)
            throw new IOException("未识别下一页 " + status.Text);
        TurnPage(1);
        await WaitShelf();
        if (list.Count == 0 || page != 2 || list[0].FilmId == first[0].FilmId)
            throw new IOException("分类翻页失败");
        var entries = list;
        foreach (var film in entries.Where(x => x.SeedTitle != null).Take(4))
        {
            await OpenShare(film, playing, version);
            if (parent == null)
                continue;
            var share = list.First();
            if (parent != entries || ShareSearchTerm(share) != film.SeedTitle || ShareSearchTerm(new Entry { ShareLink = share.ShareLink }) != null)
                throw new IOException("分享与片名不匹配");
            Log("分类第 2 页 " + film.Title + " " + list.Count + " 条分享");
            Back();
            if (page != 2 || parent != null || list != entries)
                throw new IOException("分类返回位置异常");
            Log("PASS 玩偶路径样例、抠搜官网目录、翻页、分享详情、片名隔离和返回");
            return;
        }

        throw new IOException("未取得可识别的分享详情");
    }

    readonly Catalog publicWogg = new Catalog
    {
        Key = MacShareKey + "public-wogg",
        Name = "玩偶",
        PanRoot = "https://www.wogg.net/",
        Wogg = true,
        Cloud = true,
        Searchable = true,
        Changeable = false
    };
    async Task SearchWogg(Source src, int p, int id, Func<Source, int, CancellationToken, Task<List<Entry>>> load)
    {
        if (!hasWoggWeb || !SafeShareTitle(src.Url) || SeedUrl(src.Url, true) == null)
        {
            loading = false;
            Filter();
            status.Text = "玩偶仅支持按片名搜索";
            return;
        }

        var request = new Source
        {
            Site = publicWogg,
            Url = src.Url
        };
        status.Text = "正在搜索玩偶公开站点…";
        using (var batch = new CancellationTokenSource(5000))
        {
            subscriptionSearch = batch;
            try
            {
                var data = await load(request, p, batch.Token);
                batch.Token.ThrowIfCancellationRequested();
                if (version != id || sub != src || src.Section != WoggSection)
                    return;
                PrepareShareTitles(data, src.Url);
                list = data;
                Find<Button>("next").IsEnabled = request.MoreShares;
                status.Text = list.Count == 0 ? "玩偶未找到结果，可点「玩偶网页」查看原站" : "玩偶 · 选择片名查看公开分享";
            }
            catch (Exception ex)
            {
                if (version != id || sub != src || src.Section != WoggSection)
                    return;
                string reason = ex is OperationCanceledException ? "响应超时" : "暂不可用";
                if (p == 1 && autoSwitch && parent == null && sharePage == null && activeDeck == null)
                {
                    subscriptionSearch = null;
                    src.Section = null;
                    ShowList(1);
                    Find<TextBlock>("heading").Text = src.Caption + "   ·   玩偶" + reason + "，已切到影视";
                    return;
                }

                status.Text = "玩偶" + reason + "，可点「玩偶网页」查看原站";
            }
            finally
            {
                if (subscriptionSearch == batch)
                    subscriptionSearch = null;
                if (version == id && sub == src)
                {
                    loading = false;
                    Filter();
                }
            }
        }
    }

    async Task CheckPublicWogg()
    {
        ChangeTab(true);
        await WaitShelf();
        if (!hasWoggWeb)
            throw new IOException("当前配置没有玩偶手动入口");
        bool saved = autoSwitch;
        try
        {
            parent = null;
            versions = null;
            var src = sub = new Source
            {
                Category = "all",
                Section = WoggSection,
                Name = "仙逆",
                Url = "仙逆"
            };
            autoSwitch = true;
            await SearchWogg(src, 1, version, (s, p, t) => Task.FromResult(ShareTitles(s.Site, "<a href='/voddetail/17.html'>仙逆</a>")));
            if (list.Single().Site != publicWogg || list[0].FilmId != "17" || sharePage != null)
                throw new IOException("玩偶原生片单错误");
            await SearchWogg(src, 1, version, (s, p, t) => Task.FromResult(new List<Entry>()));
            if (list.Count != 0 || src.Section != WoggSection)
                throw new IOException("空结果误换源");
            autoSwitch = false;
            await SearchWogg(src, 1, version, (s, p, t) =>
            {
                throw new IOException();
            });
            if (src.Section != WoggSection)
                throw new IOException("关闭自动换源仍切换");
            autoSwitch = true;
            await SwitchIndexTab(WoggSection);
            await WaitShelf();
            if (sub != src || sharePage != null)
                throw new IOException("意外离开主窗口");
            if (src.Section == null)
            {
                await CheckSeedEpisode();
                Log("PASS 玩偶原生样例、空结果及关闭换源；原站不可用，光影第 2 集主窗口实播");
            }
            else if (src.Section == WoggSection && list.All(x => x.Site == publicWogg))
                Log("PASS 玩偶原站原生片单 " + list.Count + " 条");
            else
                throw new IOException("玩偶来源不符");
        }
        finally
        {
            autoSwitch = saved;
        }
    }

    static async Task CheckWogg()
    {
        var ext = new D
        {
            {
                "Cloud-drive",
                "tvfan/Cloud-drive.txt"
            }
        };
        var row = new D
        {
            {
                "type",
                3
            },
            {
                "key",
                "玩偶"
            },
            {
                "api",
                "csp_WoGGGuard"
            },
            {
                "ext",
                ext
            }
        };
        var sites = new List<D>
        {
            row
        };
        if (Scan(DefaultAddress, sites, "").Resources.Any() || !NeedsWoggAddress(row))
            throw new IOException("缺少玩偶站点时误启用");
        foreach (var invalid in new[]
        {
            "http://example.org/",
            "https://127.0.0.1/",
            "https://a.local/",
            "https://example.org/?id=1",
            "https://user@example.org/"
        }

        )
            if (WoggAddress(invalid) != null)
                throw new IOException("未拒绝无效站点");
        string primary = "https://example.org/";
        var mirrors = Scan(DefaultAddress, sites, primary + " " + KkMirror + " " + primary).Resources.Single();
        if (mirrors.WoggMirrors.Length != 2 || WoggAddresses(primary + " http://example.net").Length != 0 || WoggAddresses(primary + " https://a.example.org https://b.example.org https://c.example.org").Length != 0)
            throw new IOException("玩偶多站点校验失败");
        ext["siteUrls"] = new[]
        {
            primary,
            KkMirror
        };
        if (NeedsWoggAddress(row) || !WoggRoots(row, "https://example.net").SequenceEqual(new[] { primary, KkMirror }))
            throw new IOException("订阅备站顺序错误");
        ext.Remove("siteUrls");
        var mirrorQuery = new Source
        {
            Site = mirrors,
            Url = "仙逆"
        };
        int calls = 0;
        var found = await WoggPage(mirrorQuery, 1, CancellationToken.None, async (candidate, p, token) =>
        {
            calls++;
            if (candidate.Site.PanRoot == primary)
                throw new System.Net.Http.HttpRequestException("模拟首站失败");
            return await MacShareSingle(candidate, p, token);
        });
        if (calls != 2 || found.Count == 0 || found.Any(x => x.Site.PanRoot != KkMirror))
            throw new IOException("备用检索失败");
        var selected = found.First(x => x.Title.Contains("仙逆"));
        var empty = await WoggPage(mirrorQuery, 2, CancellationToken.None, (candidate, p, token) =>
        {
            calls++;
            if (candidate.Site.PanRoot != KkMirror)
                throw new IOException("翻页未复用备站");
            return Task.FromResult(new List<Entry>());
        });
        if (empty.Count != 0 || calls != 3)
            throw new IOException("空页误切换");
        mirrors.WoggActive = mirrors.WoggMirrors[0];
        if ((await ShareRows(selected)).Count == 0)
            throw new IOException("详情未绑定原站");
        using (var cancel = new CancellationTokenSource())
        {
            try
            {
                await WoggPage(mirrorQuery, 1, cancel.Token, (candidate, p, token) =>
                {
                    calls++;
                    cancel.Cancel();
                    throw new IOException("模拟取消");
                });
                throw new IOException("未取消请求");
            }
            catch (OperationCanceledException)
            {
                if (calls != 4)
                    throw new IOException("取消后仍然换站");
            }
        }

        Log("PASS 玩偶多站点模拟首站失败、抠搜兼容站检索和详情、翻页复用、空页及取消隔离");
        var site = Scan(DefaultAddress, sites, KkMirror).Resources.Single();
        if (!site.Wogg || !site.Cloud || !MacShare(site) || site.Changeable || !site.Searchable)
            throw new IOException("玩偶资源分类错误");
        ext["siteUrl"] = "https://example.org";
        if (Scan(DefaultAddress, sites, KkMirror).Resources.Single().PanRoot != "https://example.org/" || NeedsWoggAddress(row))
            throw new IOException("未优先使用订阅站点");
        ext["login"] = "required";
        if (Scan(DefaultAddress, sites, KkMirror).Resources.Any())
            throw new IOException("误接入登录站点");
        row["api"] = "csp_Wogg";
        row["ext"] = "local-file$$$https://example.org/$$$弹";
        if (Scan(DefaultAddress, sites, KkMirror).Resources.Single().PanRoot != "https://example.org/")
            throw new IOException("旧版站点识别错误");
        string html = "<a href='/index.php/vodplay/17-1-1.html' title='甲&amp;乙'><img></a><a href='/voddetail/17.html'>重复</a><a href='https://example.org/voddetail/1.html'>异站</a>";
        var card = ShareTitles(site, html).Single();
        if (card.SharePath != "index.php/voddetail/17.html" || card.Title != "甲&乙")
            throw new IOException("玩偶详情解析错误");
        var mixed = ShareTitles(site, html + @"<h3><a href=""/index.php/vod/detail/id/18.html"">丙</a></h3>" + "<a class='poster' href='/vod/detail/id/19.html'><img alt='丁'></a><a data-href='/voddetail/20.html'>无效</a>");
        if (String.Join(",", mixed.Select(x => x.Title)) != "甲&乙,丙,丁" || mixed[2].SharePath != "vod/detail/id/19.html")
            throw new IOException("混合网盘片目识别错误");
        row["api"] = "csp_WobgGuard";
        row["ext"] = new D
        {
            {
                "Cloud-drive",
                "ignored"
            }
        };
        var missing = Scan(DefaultAddress, sites, KkMirror);
        if (missing.Resources.Any() || missing.WoggWeb)
            throw new IOException("Wobg 误用了玩偶站点");
        row["api"] = "csp_Wobg";
        row["key"] = "yydsys";
        row["ext"] = "./lib/token.json$$$" + KkMirror + "$$$proxy$$$1$$$./json/wogg.json$$$WNLG";
        site = Scan("https://example.org/tv", sites, "").Resources.Single();
        if (site.PanRoot != KkMirror || !site.Wogg || site.Changeable || !site.Cloud)
            throw new IOException("Wobg 公开站点解析错误");
        Log("PASS Wobg 公开地址识别、混合片目、站点隔离");
        if (ShareLinks(site, "<a href='https://pan.quark.cn/s/test'></a><div data-url='https://pan.quark.cn/s/test'></div><a href='https://pan.quark.cn.example.org/s/test'>").Count != 1)
            throw new IOException("玩偶链接过滤错误");
        Log("PASS 玩偶配置缺省、站点优先级、旧版声明、详情路径和分享链接过滤");
        var request = new Source
        {
            Site = site,
            Url = "仙逆"
        };
        var hits = await PanPage(request, 1, CancellationToken.None);
        var links = await ShareRows(hits.First(x => x.Title.Contains("仙逆")));
        if (links.Count == 0)
            throw new IOException("兼容站点未返回分享链接");
        Log("PASS 玩偶适配器在抠搜兼容站点检索 " + hits.Count + " 条，首个匹配项含 " + links.Count + " 条分享，未验证玩偶原站");
    }

    static async Task CheckMacShares()
    {
        var sample = new Source
        {
            Site = new Catalog
            {
                PanRoot = "https://example.org/tv/",
                Wogg = true
            },
            Url = "唐"
        };
        var cards = Enumerable.Range(1, 6).Select(i => new Entry()).ToList();
        string total = "<script>$('.mac_total').text('13')</script>";
        string link = "<a href='/tv/vodsearch/唐----------2---.html'>下一页</a>";
        ReadSharePaging(sample, 1, total + link, cards);
        if (!sample.MoreShares || cards[0].LastPage != 3 || sample.Site.SharePaging.Route == null || ShareRoute(sample.Site.SharePaging.Route, "唐", 3) != "vodsearch/%E5%94%90----------3---.html")
            throw new IOException("短页或路径分页识别失败");
        ReadSharePaging(sample, 2, total, cards);
        if (!sample.MoreShares || cards[0].LastPage != 3)
            throw new IOException("第二页提前结束");
        ReadSharePaging(sample, 3, total, cards.Take(1).ToList());
        if (sample.MoreShares || cards[0].LastPage != 3)
            throw new IOException("末页条数改变总页数");
        foreach (var bad in new[]
        {
            link.Replace("/tv/", "https://other.example.org/tv/"),
            link.Replace("/tv/", "/"),
            link.Replace("唐", "其他"),
            link.Replace("2---", "3---"),
            link.Replace(".html", ".html?token=x")
        }

        )
            if (NextShareRoute(sample.Site, "唐", 1, bad) != null)
                throw new IOException("意外接受不匹配的翻页链接");
        sample.Url = "甲 乙";
        ReadSharePaging(sample, 1, "<a href='/tv/index.php/vod/search.html?wd=甲%20乙&amp;page=2'>下一页</a>", cards);
        if (cards[0].LastPage != 0 || sample.Site.SharePaging.Route != "index.php/vod/search.html?wd={0}&page={1}")
            throw new IOException("切换关键词后未识别查询参数分页");
        Log("PASS 网盘 6+6+1 条分页、关键词切换、站点路径与翻页地址校验");
        var fixture = new D
        {
            {
                "type",
                3
            },
            {
                "key",
                "样例"
            },
            {
                "api",
                "csp_UuSsGuard"
            },
            {
                "searchable",
                0
            },
            {
                "changeable",
                1
            },
            {
                "ext",
                new D
                {
                    {
                        "siteUrl",
                        "https://resource.example.org/"
                    }
                }
            }
        };
        var plan = Scan("https://example.org/tv", new List<D> { fixture });
        var item = plan.Resources.Single();
        if (!MacShare(item) || item.Searchable || !item.Cloud || item.Changeable || item.PanRoot != "https://resource.example.org/")
            throw new Exception("镜像配置映射错误");
        fixture.Remove("ext");
        if (Scan("https://example.org/tv", new List<D> { fixture }).Resources.Any())
            throw new Exception("缺少镜像时误用其他站点");
        var site = new Catalog
        {
            Key = MacShareKey + "test",
            Name = "抠搜",
            PanRoot = KkMirror,
            Cloud = true,
            Changeable = false
        };
        string a = "<h3><a href=\"/index.php/vod/detail/id/27.html\">甲</a></h3>";
        if (ShareTitles(site, a + a + a.Replace("27", "../28")).Count != 1)
            throw new Exception("网盘编号校验错误");
        var html = String.Join("", new[] { "https://pan.quark.cn/s/demo", "https://pan.quark.cn/s/demo", "https://pan.quark.cn.example.org/s/a", "https://pan.xunlei.com/s/demo?pwd=1234", "https://drive.uc.cn/s/demo?redirect=evil", "javascript:void(0)" }.Select(url => "<a data-clipboard-text=\"" + url + "\">"));
        if (ShareLinks(site, html).Count != 2)
            throw new Exception("分享链接过滤错误");
        var src = new Source
        {
            Site = site,
            Url = "唐"
        };
        var p1 = await MacSharePage(src, 1, CancellationToken.None);
        if (!src.MoreShares || site.SharePaging == null || site.SharePaging.Route == null)
            throw new IOException("抠搜未识别下一页");
        var p2 = await MacSharePage(src, 2, CancellationToken.None);
        if (p1.Count == 0 || p2.Count == 0 || p1.Select(x => x.FilmId).Intersect(p2.Select(x => x.FilmId)).Any())
            throw new Exception("网盘分页错误");
        Log("PASS 抠搜链接过滤、编号去重和两页检索 " + p1.Count + " / " + p2.Count);
        var backup = new Catalog
        {
            PanRoot = KkMirror,
            Wogg = true
        };
        var query = new Source
        {
            Site = new Catalog
            {
                WoggMirrors = new[]
                {
                    sample.Site,
                    backup
                }
            },
            Url = src.Url
        };
        var second = await WoggPage(query, 2, CancellationToken.None, (candidate, p, token) =>
        {
            if (candidate.Site != backup)
                throw new IOException("模拟翻页时首站失败");
            return MacShareSingle(candidate, p, token);
        });
        if (backup.SharePaging == null || backup.SharePaging.Size != p1.Count || !second.Select(x => x.FilmId).SequenceEqual(p2.Select(x => x.FilmId)) || second.Any(x => x.Site != backup))
            throw new IOException("中途切换镜像未正确读取第二页");
        Log("PASS 模拟第二页切换镜像，抠搜兼容站重新识别分页后匹配 " + second.Count + " 个编号");
    }
}
