using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Text.RegularExpressions;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string SeedSection = "seed-web", SeedLabel = "聚剧 · 网页";
    const string WoggSection = "wogg-native", WoggLabel = "玩偶";
    bool hasSeed, hasWoggWeb;
    const string SeedPosts = "seed-posts", SeedPostsLabel = "聚剧 · 频道";
    const string SeedFeed = "https://t.me/s/seedhub_pro";
    static readonly Catalog seedCatalog = new Catalog
    {
        Key = SeedPosts,
        Name = "聚剧",
        PanRoot = SeedFeed,
        Cloud = true,
        Changeable = false
    };
    bool InSeedShelf
    {
        get
        {
            return sub == null && section != null && section.Category == SeedPosts;
        }
    }

    static IEnumerable<Source> SeedSections()
    {
        foreach (string topic in new[]
        {
            "最新",
            "电影",
            "电视剧",
            "动漫",
            "真人秀",
            "纪录片"
        }

        )
            yield return new Source
            {
                Category = SeedPosts,
                Section = topic,
                Name = SeedPostsLabel,
                Url = topic == "最新" ? "" : "#" + topic
            };
    }

    static List<Entry> SeedResults(string html, string keyword, bool browse = false)
    {
        var result = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var groups = new Dictionary<string, List<Entry>>();
        var term = Canon(keyword);
        if (!browse && term == "")
            return result;
        foreach (Match m in Regex.Matches(html, @"(?s)<div class=""tgme_widget_message_text\b[^>]*>(.*?)</div>"))
        {
            string body = m.Groups[1].Value;
            int br = body.IndexOf("<br", StringComparison.Ordinal);
            string title = RoomText(br < 0 ? body : body.Substring(0, br));
            if (title == "" || title.Length > 140)
                continue;
            if (browse)
            {
                if (keyword != "" && !Regex.IsMatch(body, ">" + Regex.Escape(keyword) + "</a>", RegexOptions.IgnoreCase))
                    continue;
            }
            else if (!Canon(title).Contains(term))
                continue;
            foreach (Match a in Regex.Matches(body, @"<a\s+href=""(https://[^""]{1,2048})"""))
            {
                var link = System.Net.WebUtility.HtmlDecode(a.Groups[1].Value);
                if (!CanPreviewShare(link) || !seen.Add(link))
                    continue;
                List<Entry> links;
                if (!groups.TryGetValue(title, out links))
                {
                    groups.Add(title, links = new List<Entry>());
                    result.Add(new Entry { Site = seedCatalog, Title = title, FilmId = title, Label = "聚剧", Year = YearOf(title), SeedTitle = SeedVodTitle(title, browse ? null : keyword) });
                }

                var host = new Uri(link).Host;
                string label = host == "pan.xunlei.com" ? "迅雷" : host == "pan.baidu.com" ? "百度" : host == "pan.quark.cn" ? "夸克" : host.EndsWith(".uc.cn") ? "UC" : "阿里";
                links.Add(new Entry { Site = seedCatalog, Title = label + "网盘", Label = label, ShareLink = link, Detail = host + (link.Contains("?pwd=") ? "   ·   含提取码" : "") });
            }
        }

        foreach (var row in result)
        {
            row.PanShares = groups[row.Title].ToArray();
            row.Detail = String.Join(" / ", row.PanShares.Select(x => x.Label).Distinct()) + "   ·   " + row.PanShares.Length + " 条分享";
        }

        result.Reverse();
        return result;
    }

    internal sealed class SeedPages
    {
        public readonly List<List<Entry>> Rows = new List<List<Entry>>();
        public string Before = "";
    }

    const string SeedOptIn = "cloud-seed-posts";
    bool IncludeSeed
    {
        get
        {
            int level;
            return hasSeed && scopeLevels.TryGetValue(SeedOptIn, out level) && level == 1;
        }
    }

    static async Task<List<Entry>> SeedPage(Source src, int p, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var pages = src.SeedCache ?? (src.SeedCache = new SeedPages());
        if (p < 1 || p > pages.Rows.Count + 1 || p > pages.Rows.Count && pages.Before == null)
            return new List<Entry>();
        if (p == pages.Rows.Count + 1)
        {
            string cursor = pages.Before;
            var data = new List<Entry>();
            for (int n = 0; n < 3 && cursor != null; n++)
            {
                var query = src.Url == "" ? "" : "?q=" + Uri.EscapeDataString(src.Url);
                var url = SeedFeed + query + (cursor == "" ? "" : (query == "" ? "?" : "&") + "before=" + cursor);
                using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url))
                {
                    req.Headers.UserAgent.ParseAdd(desktop);
                    using (var res = await shareClient.SendAsync(req, stop))
                    {
                        if (!res.IsSuccessStatusCode)
                            throw new IOException("频道暂不可用");
                        var html = Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync());
                        if (!html.Contains("tgme_channel_info") || !html.Contains("seedhub_pro"))
                            throw new IOException("频道页面无效");
                        data = SeedResults(html, src.Url, src.Category == SeedPosts);
                        var next = Regex.Match(html, @"data-before=""([1-9]\d{0,10})""").Groups[1].Value;
                        cursor = next != "" && (cursor == "" || long.Parse(next) < long.Parse(cursor)) ? next : null;
                        if (data.Count > 0)
                            break;
                    }
                }
            }

            stop.ThrowIfCancellationRequested();
            pages.Rows.Add(data);
            pages.Before = cursor;
        }

        return pages.Rows[p - 1];
    }

    async Task SearchSeed(Source src, int p, int id)
    {
        if (!hasSeed || p < 1 || src.Url == null || (src.Category != SeedPosts && String.IsNullOrWhiteSpace(src.Url)) || src.Url.Length > 100)
        {
            loading = false;
            Filter();
            return;
        }

        var pages = src.SeedCache ?? (src.SeedCache = new SeedPages());
        status.Text = "正在检索 SeedHub 公开频道…";
        using (var batch = new CancellationTokenSource(12000))
        {
            subscriptionSearch = batch;
            try
            {
                var rows = await SeedPage(src, p, batch.Token);
                if (version != id)
                    return;
                list = rows;
                Find<Button>("next").IsEnabled = p < pages.Rows.Count || pages.Before != null;
                status.Text = "SeedHub 公开频道   ·   " + (list.Count == 0 ? "本页没有匹配的网盘分享" : "选择片名查看分享链接，访问权限以网盘官网为准");
            }
            catch (Exception)
            {
                if (version == id)
                    status.Text = "聚剧频道暂不可用，请稍后重试或选择其他来源。";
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

    async Task CheckSeedShelf()
    {
        const string example = "<div class=\"tgme_widget_message_text\">测试 (2026)<br/><a href=\"?q=x\">#电影</a><a href=\"https://pan.quark.cn/s/example\">预览</a></div>";
        if (SeedResults(example, "#电影", true).Count != 1 || SeedResults(example, "#电视剧", true).Count != 0 || SeedResults(example, "").Count != 0)
            throw new IOException("聚剧分类隔离失败");
        ChangeTab(true);
        nav.SelectedItem = VodNavigation().Single(s => s.Category == SeedPosts);
        nav.ScrollIntoView(nav.SelectedItem);
        await WaitShelf();
        if (!InSeedShelf || !CloudResults || list.Count == 0 || sections.Count != 6 || !Find<Button>("next").IsEnabled)
            throw new IOException("聚剧最新片单不可用 " + status.Text);
        var latest = list;
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.Count == 0 || list == latest || section.SeedCache.Rows.Count != 2)
            throw new IOException("聚剧浏览翻页失败");
        TurnPage(-1);
        await WaitShelf();
        if (list != latest)
            throw new IOException("聚剧浏览未复用上页");
        Log("PASS 聚剧最新 " + list.Count + " 个片目，第二页 " + section.SeedCache.Rows[1].Count + " 个片目，返回缓存");
        foreach (var group in sections.Skip(1).ToArray())
        {
            SelectSection(group);
            await WaitShelf();
            if (list.Count == 0 || list.Any(x => x.Site != seedCatalog || x.PanShares.Length == 0))
                throw new IOException("聚剧" + group.Section + "没有可用分享 " + status.Text);
            Log("聚剧 " + group.Section + " " + list.Count + " 项");
        }

        await Task.Delay(180);
        Capture(w, "seed-browse.png");
        var before = list;
        var film = list[0];
        await OpenShare(film, playing, version);
        if (list.Count == 0 || parent != before || ShareSearchTerm(list[0]) == null)
            throw new IOException("频道片目未关联分享");
        var links = list;
        var selected = links[0];
        var term = ShareSearchTerm(selected);
        FindShareVod(selected);
        if (sub == null || sub.Category != "all" || sub.Section != null || sub.Url != term)
            throw new IOException("聚剧未按片名找片");
        Back();
        if (sub != null || list != links || rows.SelectedItem != selected || parent != before)
            throw new IOException("聚剧分享未恢复");
        Back();
        if (list != before || !InSeedShelf)
            throw new IOException("聚剧分类未恢复");
        query.Text = "仙逆";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (sub == null || sub.Section != SeedPosts || list.Any(x => x.Site != seedCatalog || !x.Title.Contains("仙逆")))
            throw new IOException("未限定频道搜索");
        Back();
        await WaitShelf();
        if (!InSeedShelf || list != before)
            throw new IOException("检索返回未恢复分类");
        Log("PASS 聚剧五个分类、分享、同名检索切换及两级返回、频道内检索");
    }

    async Task CheckSeedTitle()
    {
        if (SeedVodTitle("仙逆 年番3 (2026)", "仙逆") != "仙逆" || SeedVodTitle("仙逆 年番3 (2026)", "年番3") != "仙逆 年番3" || SeedVodTitle("唐砖（2018）", "唐") != "唐砖" || SeedVodTitle("唐砖 (2018)", "2018") != "2018" || SeedVodTitle("大唐 第三季 (2023)", "唐") != "大唐 第三季" || SeedVodTitle("唐砖 提取码 abcd", "唐") != null || SeedVodTitle("唐砖 https://pan.example.org/s/test", "唐") != null || SeedVodTitle("唐砖", "https://example.org") != null)
            throw new IOException("选中片名或分享参数过滤错误");
        ChangeTab(true);
        var original = sub = new Source
        {
            Category = "all",
            Section = SeedPosts,
            Name = "唐",
            Url = "唐"
        };
        parent = null;
        ShowList(1);
        await WaitShelf();
        var results = list;
        var film = results.First(x => x.Site == seedCatalog && x.Title.StartsWith("唐砖 ") && x.PanShares.Length > 0);
        rows.ScrollIntoView(film);
        rows.UpdateLayout();
        var button = ShareButton(rows.ItemContainerGenerator.ContainerFromItem(film));
        if (button == null || !Equals(button.Tag, "seedFind"))
            throw new IOException("缺少频道片目搜点播按钮");
        bool more = Find<Button>("next").IsEnabled;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sub.Url != "唐砖" || sub.Section != null || parent != null || sharePage != null)
            throw new IOException("频道直搜未生效");
        Back();
        if (list != results || sub != original || rows.SelectedItem != film || Find<Button>("next").IsEnabled != more)
            throw new IOException("频道直搜未恢复原列表或翻页");
        await OpenShare(film, playing, version);
        var links = list;
        var entry = links.First();
        if (ShareSearchTerm(entry) != "唐砖")
            throw new IOException("未使用频道选中的片名");
        rows.SelectedItem = entry;
        Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b => Equals(b.Content, "搜索同名影视")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sub.Url != "唐砖" || sub.Section != null || parent != null)
            throw new IOException("未使用选中片名切换点播");
        for (int n = 0; n < 160 && sub.Searching; n++)
            await Task.Delay(100);
        if (!list.SelectMany(x => x.Versions ?? new[] { x }).Any(x => x.Title == "唐砖" && x.Year == "2018"))
            throw new IOException("未找到对应年份点播片目");
        Back();
        if (parent != results || list != links || sub != original || rows.SelectedItem != entry)
            throw new IOException("未恢复分享行");
        Back();
        if (list != results || sub != original || sub.Url != "唐")
            throw new IOException("未恢复频道短词检索");
        Log("PASS 聚剧从「唐」选中《唐砖》匹配 2018 年点播，返回原分享行和频道关键词");
    }

    async Task CheckSeedPosts(bool direct = false)
    {
        string config = "{\"sites\":[{\"key\":\"seed\",\"api\":\"csp_SeedhubGuard\",\"type\":3,\"name\":\"聚剧\",\"searchable\":1}]}";
        if (!ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes(config)).Usable || ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes(config.Replace("able\":1", "able\":0"))).Usable)
            throw new IOException("聚剧单独订阅或搜索开关检查失败");
        const string fake = "<div class=\"tgme_widget_message_text\">仙逆<br/><a href=\"https://pan.quark.cn.example.org/s/no\">假</a><a href=\"https://pan.quark.cn/s/test\">真</a></div>";
        if (SeedResults(fake + fake, "仙逆").Single().PanShares.Length != 1 || SeedResults(fake.Replace("仙逆", "别的<br/>仙逆"), "仙逆").Count != 0)
            throw new IOException("聚剧标题筛选、去重或域名检查异常");
        ChangeTab(true);
        sub = new Source
        {
            Category = "all",
            Section = "cloud",
            Name = "仙逆",
            Url = "仙逆"
        };
        parent = null;
        var bar = new StackPanel();
        SearchTabs(bar);
        bar.Children.OfType<Button>().Single(b => (Equals(b.Content, SeedPostsLabel) || Equals(b.Content, "聚剧频道"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (!CloudResults || sub.Section != SeedPosts || list.Any(x => !x.Title.Contains("仙逆") || x.PanShares.Any(s => !CanPreviewShare(s.ShareLink))))
            throw new IOException("聚剧结果校验失败");
        var first = list;
        Log("聚剧频道 " + list.Count + " 个片目 " + list.Sum(x => x.PanShares.Length) + " 条链接 " + String.Join("、", list.SelectMany(x => x.PanShares).Select(x => x.Label).Distinct()));
        await Task.Delay(300);
        Capture(w, "seed-posts.png");
        if (Find<Button>("next").IsEnabled)
        {
            TurnPage(1);
            for (int n = 0; loading && n < 150; n++)
                await Task.Delay(100);
            if (page != 2 || sub.SeedCache.Rows.Count != 2)
                throw new IOException("聚剧翻页失败");
            TurnPage(-1);
            await WaitShelf();
            if (list != first)
                throw new IOException("聚剧返回失败");
            Log("PASS 聚剧频道翻页与返回");
        }

        await OpenShare(list[0], playing, version);
        if (parent != first || list.Count == 0 || list.Any(x => !CanPreviewShare(x.ShareLink)))
            throw new IOException("聚剧分享列表无效");
        if (direct)
        {
            await CheckShareVod(list.Last(), true);
            Back();
            if (list != first)
                throw new IOException("未恢复聚剧结果");
            return;
        }

        var entry = list.First(x => x.Label == "夸克");
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await OpenSharePreview(entry, core =>
            {
                core.IsMuted = true;
                core.NavigationCompleted += (s, e) => ready.TrySetResult(e.HttpStatusCode);
            });
            if (sharePage == null || Window.GetWindow(sharePage) != w || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled || await Task.WhenAny(ready.Task, Task.Delay(15000)) != ready.Task || ready.Task.Result != 200)
                throw new IOException("聚剧网盘官网预览不可用");
            string state = "";
            for (int n = 0; n < 32 && state == ""; n++)
            {
                await Task.Delay(250);
                state = (await sharePage.ExecuteScriptAsync(@"(()=>{
     const text=document.body?.innerText||'';
     if(/已失效|不存在|已取消|已过期|禁止访问|已被删除/.test(text))return '失效';
     if(/保存到|转存|文件名|分享文件|全部文件/.test(text))return '已显示分享内容';
     if(/提取码|访问码/.test(text))return '需要提取码';
     return '';
    })()")).Trim('"');
            }

            Log("聚剧夸克主窗口预览 HTTP 200 " + (state == "" ? "未确认可用性" : state));
            if (state != "已显示分享内容")
                throw new IOException("聚剧未确认公开分享内容");
            if (Environment.GetCommandLineArgs().Contains("网盘找片"))
                await CheckShareVod(entry);
        }
        finally
        {
            if (sharePage != null)
                CloseSharePreview();
        }

        Back();
        if (list != first)
            throw new IOException("聚剧分享返回异常");
        Log("PASS 聚剧公开频道检索、标题匹配与分享详情");
    }

    async Task CheckSeedCombined(bool webFailure = false)
    {
        if (!hasSeed || cloudSites.Length == 0)
            throw new IOException("订阅没有聚剧和网盘来源");
        var saved = scopeLevels;
        bool savedSwitch = autoSwitch;
        try
        {
            ChangeTab(true);
            scopeLevels = new Dictionary<string, int>(saved);
            scopeLevels.Remove(SeedOptIn);
            Func<Source> queryCloud = () => new Source
            {
                Category = "all",
                Section = "cloud",
                Name = "仙逆",
                Url = "仙逆"
            };
            if (IncludeSeed || Providers("仙逆", true).Any(x => x.Site == seedCatalog))
                throw new IOException("聚剧未默认隔离");
            scopeLevels[SeedOptIn] = 1;
            sub = queryCloud();
            parent = null;
            ShowList(1);
            await WaitShelf();
            var hits = list.Where(x => x.Site == seedCatalog).ToList();
            if (hits.Count == 0 || !list.Any(x => x.Site != seedCatalog) || hits.Any(x => x.PanShares == null || !x.Detail.StartsWith(SeedPostsLabel)) || Providers("仙逆", false).Any(x => x.Site == seedCatalog))
                throw new IOException("网盘与频道联合检索失败 " + status.Text);
            Log("聚剧频道 " + hits.Count + " 项，其他网盘 " + (list.Count - hits.Count) + " 项");
            var cache = sub.SeedCache;
            if (cache.Rows[0].Any(x => x.Detail.StartsWith(SeedPostsLabel)))
                throw new IOException("聚剧独立片目受污染");
            sub = queryCloud();
            ShowList(1);
            await WaitShelf();
            if (sub.SeedCache != cache || !list.Any(x => x.Site == seedCatalog))
                throw new IOException("未恢复聚剧游标");
            if (webFailure)
            {
                autoSwitch = true;
                await OpenSeed(sub.Url);
                if (sharePage != null || sub.Section != SeedPosts || !Find<Grid>("libraryView").IsVisible)
                    throw new IOException("原站未触发频道回退，请检查实际响应");
            }
            else
                await SwitchIndexTab(SeedPosts);
            await WaitShelf();
            if (list != cache.Rows[0] || sub.SeedCache != cache)
                throw new IOException("切换频道没有复用已有片目");
            if (webFailure)
            {
                var card = list.First(x => x.PanShares != null);
                await OpenShare(card, playing, version);
                if (parent != cache.Rows[0] || list.Count == 0 || list.Any(x => !CanPreviewShare(x.ShareLink)))
                    throw new IOException("频道回退详情错误");
                Log("PASS 聚剧原站失败后复用同一关键词的频道缓存，确认 " + list.Count + " 条分享");
                await CheckShareVod(list.First(), true);
                return;
            }

            await SwitchIndexTab("cloud");
            await WaitShelf();
            var film = list.First(x => x.Site == seedCatalog);
            rows.SelectedItem = film;
            rows.ScrollIntoView(film);
            await Task.Delay(350);
            Capture(w, "seed-combined.png");
            await OpenShare(film, playing, version);
            if (parent == null || list.Count == 0 || list.Any(x => !CanPreviewShare(x.ShareLink)))
                throw new IOException("频道分享详情错误");
            await CheckShareVod(list.First(), true);
            Back();
            scopeLevels.Remove(SeedOptIn);
            sub = queryCloud();
            ShowList(1);
            await WaitShelf();
            if (sub.SeedCache != null || list.Any(x => x.Site == seedCatalog))
                throw new IOException("关闭后仍在检索聚剧或沿用旧缓存");
            Log("PASS 聚剧网盘联合检索、缓存游标、跨源播放、关闭后隔离");
        }
        finally
        {
            autoSwitch = savedSwitch;
            scopeLevels = saved;
            recent.Clear();
            CloseSharePreview();
        }
    }

    static bool SeedSite(string address, D site)
    {
        var api = Read(site, "api");
        return ConfigName(address) == "饭太硬" && Read(site, "type") == "3" && Read(site, "key") == "seed" && (api == "csp_SeedhubGuard" || api == "csp_Seedhub") && AllowsSearch(site);
    }

    static string SeedUrl(string word, bool wogg = false)
    {
        if (String.IsNullOrWhiteSpace(word) || word.Length > 100 || word == "." || word == ".." || word.IndexOfAny(new[] { '/', '\\' }) >= 0 || word.Any(Char.IsControl))
            return null;
        if (wogg)
            return "https://www.wogg.net/index.php/vodsearch/-------------.html?wd=" + Uri.EscapeDataString(word);
        return "https://sidhub.cc/s/" + Uri.EscapeDataString(word) + "/?page=1";
    }

    Task OpenSeed(string word, Action<CoreWebView2> fixture = null, bool wogg = false, bool stayOnSite = false)
    {
        var url = SeedUrl(word, wogg);
        if (url == null)
        {
            status.Text = "请使用不含斜杠的片名。";
            return Task.CompletedTask;
        }

        return OpenSharePreview(new Entry { DirectInput = true, ShareLink = url, SeedQuery = word, WoggWeb = wogg }, fixture, stayOnSite);
    }

    async Task SeedMenu(Action<CoreWebView2> fixture = null)
    {
        var page = sharePage;
        var entry = previewEntry;
        if (entry == null || entry.SeedQuery == null || page == null || page.CoreWebView2 == null || !ShareNavigation(new Uri(entry.ShareLink), page.CoreWebView2.Source))
            return;
        var message = Find<TextBlock>("shareStatus");
        var button = Find<Button>("seedShares");
        var source = page.CoreWebView2.Source;
        int revision = shareRevision;
        if (button.ContextMenu != null)
        {
            button.ContextMenu.IsOpen = false;
            button.ContextMenu = null;
        }

        try
        {
            // Read visible links and copy controls without invoking the site's click handlers.
            string json = await page.ExecuteScriptAsync(@"Array.from(document.querySelectorAll('a[href],[data-clipboard-text],[data-url]')).slice(0,1500)
    .filter(a=>a.checkVisibility({opacityProperty:true,visibilityProperty:true}))
    .flatMap(a=>[a.tagName==='A'?a.href:null,a.getAttribute('data-clipboard-text'),a.getAttribute('data-url')])
    .filter(u=>typeof u==='string'&&u.length<=2048&&/^https:\/\/[^/]+\/s\//.test(u.trim()))
    .slice(0,80).map(u=>u.trim())");
            if (page != sharePage || page.CoreWebView2.Source != source || revision != shareRevision)
                return;
            var urls = (new JavaScriptSerializer().Deserialize<string[]>(json) ?? new string[0]).Where(CanPreviewShare).Distinct().Take(30).ToList();
            if (urls.Count == 0)
            {
                message.Text = "本页没有可预览的公开分享链接。请先打开影片详情，或返回其他来源。";
                return;
            }

            var menu = new ContextMenu
            {
                PlacementTarget = button,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            foreach (var url in urls)
            {
                var uri = new Uri(url);
                var item = new MenuItem
                {
                    Header = uri.Host + "   " + uri.AbsolutePath,
                    ToolTip = "在主窗口预览，按 Esc 返回当前页"
                };
                item.Click += async (s, e) =>
                {
                    if (sharePage != page || page.CoreWebView2.Source != source || revision != shareRevision)
                        return;
                    var target = AddressEntry(url, false);
                    if (target == null || target.ShareLink == null)
                        return;
                    HoldShareOrigin();
                    await OpenSharePreview(target, fixture);
                };
                menu.Items.Add(item);
            }

            button.ContextMenu = menu;
            menu.IsOpen = true;
        }
        catch (Exception)
        {
            if (sharePage == page)
                message.Text = "未能读取当前页面，请等加载完成后重试。";
        }
    }

    async Task CheckSeedEpisode()
    {
        for (int n = 0; n < 160 && sub.Searching; n++)
            await Task.Delay(100);
        var film = list.SelectMany(x => x.Versions ?? new[] { x }).First(x => x.Title == "仙逆" && x.Year == "2023" && Origin(x) == "光影");
        Play(film);
        for (int n = 0; n < 200 && parent == null; n++)
            await Task.Delay(100);
        if (parent == null)
            throw new IOException("未进入同名片选集");
        await Watch(list.First(x => EpisodeKey(x.Title) == "集2" && Origin(x) == "光影"), true);
        Back();
    }

    async Task CheckManualSites()
    {
        var old = sub;
        bool saved = autoSwitch;
        try
        {
            autoSwitch = true;
            foreach (bool wogg in new[]
            {
                true,
                false
            }

            )
            {
                string name = wogg ? "玩偶" : "聚剧";
                var src = sub = new Source
                {
                    Category = "all",
                    Section = "cloud",
                    Name = "仙逆",
                    Url = "仙逆"
                };
                var strip = new StackPanel();
                SearchTabs(strip);
                var more = strip.Children.OfType<Button>().Single(x => Equals(x.ToolTip, name + "网页选项"));
                var item = (MenuItem)more.ContextMenu.Items[0];
                if (!item.IsEnabled)
                    throw new IOException(name + "手动入口未启用");
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                for (int i = 0; i < 160 && sharePage != null && Find<TextBlock>("shareStatus").Text.StartsWith("正在"); i++)
                    await Task.Delay(100);
                await Task.Delay(500);
                if (sharePage == null || sharePage.CoreWebView2 == null || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled || Window.GetWindow(sharePage) != w || !ShareNavigation(new Uri(SeedUrl(src.Url, wogg)), sharePage.CoreWebView2.Source) || !autoSwitch || sub != src || src.Section != "cloud" || !Find<Button>("shareFind").IsVisible)
                    throw new IOException(name + "手动打开未保留网页或修改了换源开关");
                Log("PASS " + name + "手动入口保留主窗口隐私会话，" + Find<TextBlock>("shareStatus").Text);
                CloseSharePreview();
                src.Url = "提取码1234";
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                if (sharePage != null)
                    throw new IOException("旧菜单打开了新搜索");
            }
        }
        finally
        {
            CloseSharePreview();
            sub = old;
            autoSwitch = saved;
        }
    }

    async Task CheckSeedFailure(bool wogg, bool online)
    {
        ChangeTab(true);
        string name = wogg ? "玩偶" : "聚剧";
        if (wogg ? !hasWoggWeb : !hasSeed)
            throw new IOException("订阅没有" + name + "网页");
        var saved = autoSwitch;
        try
        {
            parent = null;
            versions = null;
            var src = sub = new Source
            {
                Category = "all",
                Section = "cloud",
                Name = "仙逆",
                Url = "仙逆"
            };
            Action<CoreWebView2> deny = core =>
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) => e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("denied")), 403, "Forbidden", "Content-Type: text/plain");
            };
            if (!online)
            {
                autoSwitch = false;
                var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                await OpenSeed(src.Url, core =>
                {
                    deny(core);
                    core.NavigationCompleted += (s, e) => ready.TrySetResult(e.HttpStatusCode);
                }, wogg);
                if (await Task.WhenAny(ready.Task, Task.Delay(7000)) != ready.Task || ready.Task.Result != 403 || sharePage == null || sub.Section != "cloud")
                    throw new IOException("关闭换源时未保留原站");
                autoSwitch = true;
                SeedFailure(sharePage, previewEntry, sub, version - 1, 403);
                if (sharePage == null)
                    throw new IOException("旧页面触发了新搜索");
                CloseSharePreview();
                ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                await OpenSeed(src.Url, core =>
                {
                    deny(core);
                    core.NavigationCompleted += (s, e) => ready.TrySetResult(e.HttpStatusCode);
                }, wogg, true);
                if (await Task.WhenAny(ready.Task, Task.Delay(7000)) != ready.Task || ready.Task.Result != 403 || sharePage == null || !autoSwitch || sub != src)
                    throw new IOException("手动打开没有保留验证页");
                CloseSharePreview();
                src.Url = "提取码1234";
                await OpenSeed(src.Url, deny, wogg);
                await Task.Delay(200);
                if (sharePage == null || sub.Section != "cloud")
                    throw new IOException("提取码进入统一搜索");
                CloseSharePreview();
                src.Url = "仙逆";
            }

            autoSwitch = true;
            await OpenSeed(src.Url, online ? null : deny, wogg);
            if (sharePage != null || shareOrigin != null || Find<Grid>("shareBrowser").Children.Count != 0 || sub != src || sub.Section != null || sub.Url != "仙逆" || !Find<Grid>("libraryView").IsVisible)
                throw new IOException(name + "未触发首次失败换源，需核实站点响应");
            await WaitShelf();
            await CheckSeedEpisode();
            Log("PASS " + name + (online ? "原站首次打开失败" : "模拟 403、关闭开关、旧请求及提取码隔离") + "，按原片名检索，光影第 2 集主窗口实播");
        }
        finally
        {
            autoSwitch = saved;
            CloseSharePreview();
        }
    }

    async Task CheckSeed(bool online, bool wogg = false, bool findFilm = false)
    {
        if (findFilm)
        {
            ChangeTab(true);
            await WaitShelf();
        }

        string name = wogg ? "玩偶" : "聚剧";
        if (wogg)
        {
            var row = new D
            {
                {
                    "key",
                    "玩偶"
                },
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_WoGGGuard"
                }
            };
            var sample = new List<D>
            {
                row
            };
            if (!hasWoggWeb || !Scan(DefaultAddress, sample, "").WoggWeb || Scan("https://example.org/", sample, "").WoggWeb || Scan(DefaultAddress, sample, KkMirror).WoggWeb || SeedUrl("A & B", true) != "https://www.wogg.net/index.php/vodsearch/-------------.html?wd=A%20%26%20B")
                throw new IOException("玩偶入口错误");
            row["searchable"] = 0;
            if (Scan(DefaultAddress, sample, "").WoggWeb)
                throw new IOException("玩偶搜索开关错误");
        }

        var demo = new D
        {
            {
                "key",
                "seed"
            },
            {
                "type",
                3
            },
            {
                "api",
                "csp_SeedhubGuard"
            }
        };
        if (!wogg && (!hasSeed || !Scan(DefaultAddress, new System.Collections.Generic.List<D> { demo }).Seed || SeedSite("https://example.org/tv", demo) || SeedUrl("..") != null || SeedUrl("a/b") != null || SeedUrl("A & B") != "https://sidhub.cc/s/A%20%26%20B/?page=1"))
            throw new IOException("聚剧识别或片名编码错误");
        demo["searchable"] = 0;
        if (SeedSite(DefaultAddress, demo))
            throw new IOException("未遵循搜索开关");
        var saved = sub;
        var before = list;
        bool savedSwitch = autoSwitch;
        if (online)
            autoSwitch = false;
        try
        {
            sub = new Source
            {
                Category = "all",
                Section = "cloud",
                Name = "仙逆",
                Url = "仙逆"
            };
            var bar = new StackPanel();
            SearchTabs(bar);
            if (!bar.Children.OfType<Button>().Any(x => (Equals(x.Content, wogg ? WoggLabel : SeedLabel) || Equals(x.Content, wogg ? "玩偶" : "聚剧网页"))))
                throw new IOException("缺少" + name + "入口");
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            await OpenSeed(sub.Url, core =>
            {
                core.IsMuted = true;
                core.NavigationCompleted += (s, e) => done.TrySetResult(e.HttpStatusCode);
                if (online)
                    return;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                {
                    string html = @"<!doctype html><meta charset=utf-8><a href='https://pan.quark.cn/s/demo'>夸克</a>
      <button data-clipboard-text='https://pan.quark.cn/s/demo'>重复</button>
      <button data-clipboard-text=' https://pan.baidu.com/s/test?pwd=Ab12 ' onclick='document.body.dataset.selection=1'>复制百度</button>
      <span data-url='https://pan.xunlei.com/s/sample'>迅雷</span>
      <span style='opacity:0' data-url='https://pan.xunlei.com/s/invisible'>透明</span>
      <button hidden data-clipboard-text='https://pan.baidu.com/s/hide'>隐藏</button>
      <button data-url='https://pan.quark.cn.example.org/s/spoof'>错误</button>
      <a hidden href='https://pan.quark.cn/s/hide'>隐藏</a><a href='https://pan.quark.cn.example.org/s/bad'>错误</a>
      <a href='https://sidhub.cc/s/other'>站内</a>";
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html");
                };
            }, wogg);
            if (sharePage == null || Window.GetWindow(sharePage) != w || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled || !Find<TextBlock>("shareProvider").Text.StartsWith(name))
                throw new IOException(name + "未在原窗口隔离加载");
            if (await Task.WhenAny(done.Task, Task.Delay(18000)) != done.Task)
                throw new IOException(name + "站点未响应");
            if (online)
            {
                Log(name + "网页 HTTP " + done.Task.Result);
                if (done.Task.Result == 403)
                    throw new IOException(name + "站点拒绝访问或要求验证");
                for (int i = 0; i < 16; i++)
                {
                    await Task.Delay(500);
                    if (wogg)
                    {
                        if (await sharePage.ExecuteScriptAsync(@"Array.from(document.querySelectorAll('a[href*=""voddetail""],a[href*=""vod/detail""]')).some(x=>(x.title+x.innerText).includes('仙逆'))") == "true")
                        {
                            Log("PASS 玩偶网页显示匹配片目，未验证网盘文件");
                            return;
                        }

                        continue;
                    }

                    if (await sharePage.ExecuteScriptAsync(@"Array.from(document.querySelectorAll('div.cover-container .cover,ul.movies li')).some(x=>x.innerText.includes('仙逆')||x.querySelector('img[alt*=仙逆]'))") == "true")
                    {
                        Log("PASS 聚剧网页显示匹配片目，未验证网盘文件");
                        return;
                    }
                }

                throw new IOException("未显示匹配片目，可能需要网站验证");
            }

            if (!Find<Button>("shareFind").IsVisible || ShareSearchTerm(previewEntry) != sub.Url)
                throw new IOException("网页同名影视入口错误");
            var originalPage = sharePage;
            await originalPage.ExecuteScriptAsync("document.body.dataset.selection='test'");
            var opened = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<CoreWebView2> shareFixture = core =>
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                {
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("<html>Test</html>")), 200, "OK", "Content-Type: text/html");
                };
                core.NavigationCompleted += (s, e) => opened.TrySetResult(e.HttpStatusCode);
            };
            await SeedMenu(shareFixture);
            var button = Find<Button>("seedShares");
            if (button.ContextMenu == null || button.ContextMenu.Items.Count != 3 || !button.IsVisible || Find<Button>("shareCopy").IsVisible || !((MenuItem)button.ContextMenu.Items[2]).Header.ToString().Contains("pan.xunlei.com"))
                throw new IOException("分享识别或菜单状态错误");
            ((MenuItem)button.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (await Task.WhenAny(opened.Task, Task.Delay(8000)) != opened.Task || opened.Task.Result != 200 || sharePage == null || sharePage.CoreWebView2.Source != "https://pan.quark.cn/s/demo" || Window.GetWindow(sharePage) != w || button.IsVisible || !Find<Button>("shareCopy").IsVisible || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled)
                throw new IOException("未在原窗口切换到隔离网盘预览");
            if (shareOrigin != originalPage || originalPage.IsVisible || !Find<Button>("shareFind").IsVisible || ShareSearchTerm(previewEntry) != "仙逆" || !Find<Button>("shareReturn").Content.ToString().EndsWith(name))
                throw new IOException("网盘预览没有保留来源");
            Find<Button>("shareReturn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (shareOrigin != null || sharePage != originalPage || !originalPage.IsVisible || !button.IsVisible || await originalPage.ExecuteScriptAsync("document.body.dataset.selection==='test'") != "true" || Find<Grid>("shareBrowser").Children.Count != 1)
                throw new IOException("返回来源丢失原页面");
            opened = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            await SeedMenu(shareFixture);
            ((MenuItem)button.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (await Task.WhenAny(opened.Task, Task.Delay(8000)) != opened.Task || opened.Task.Result != 200 || new Uri(sharePage.CoreWebView2.Source).Host != "pan.baidu.com" || ShareSearchTerm(previewEntry) != "仙逆" || Find<Button>("shareFind").ToolTip.ToString().Contains("pwd="))
                throw new IOException("切换备用分享或原片名隔离错误");
            if (findFilm)
            {
                Find<Button>("shareFind").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (sharePage != null || shareOrigin != null || Find<Grid>("shareBrowser").Children.Count != 0 || sub.Url != "仙逆" || sub.Section != null || parent != null)
                    throw new IOException("预览同名搜索未释放两页或片名不匹配");
                await CheckSeedEpisode();
                Log("PASS " + name + "样例切换备用分享后按原片名检索，光影第 2 集主窗口实播");
                return;
            }

            CloseSharePreview();
            if (shareOrigin != null || Find<Grid>("shareBrowser").Children.Count != 0 || sharePage != null || list != before || !Find<Grid>("libraryView").IsVisible || button.IsVisible)
                throw new IOException("返回错误");
            Log("PASS " + name + "入口、同名影视、搜索开关、地址编码、隐私窗口、可见分享筛选、去重、夸克返回原详情、换百度分享及双页释放（本地样例）");
        }
        finally
        {
            autoSwitch = savedSwitch;
            CloseSharePreview();
            sub = saved;
        }
    }
}
