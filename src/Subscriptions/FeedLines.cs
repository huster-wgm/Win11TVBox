using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    sealed class FeedBusy : IOException
    {
        public readonly List<Entry> Local;
        public FeedBusy(List<Entry> local, bool timeout) : base(timeout ? "搜索超时" : "搜索繁忙")
        {
            Local = local;
        }
    }

    // Keep a bounded, in-process index of catalogue metadata. A local match
    // must fetch fresh details before it can be played or used for failover.
    static void IndexFeed(Catalog site, List<Entry> films)
    {
        var rows = films.Where(x => x.Site == site && !String.IsNullOrEmpty(x.FilmId) && !String.IsNullOrWhiteSpace(x.Title)).Take(60).Select(x => new Entry { Site = site, FilmId = x.FilmId, Title = x.Title, Year = x.Year, Detail = x.Detail, Label = x.Label, Image = x.Image, WorkType = x.WorkType, ShortForm = x.ShortForm, LastPage = 1 }).ToList();
        if (rows.Count == 0)
            return;
        if (site.FeedHistory == null)
            site.FeedHistory = new Queue<Tuple<DateTime, List<Entry>>>();
        while (site.FeedHistory.Count >= 12)
            site.FeedHistory.Dequeue();
        site.FeedHistory.Enqueue(Tuple.Create(DateTime.UtcNow.AddMinutes(30), rows));
    }

    static List<Entry> LocalFeedHits(Catalog site, string term, int page)
    {
        string title = Canon(term);
        if (page != 1 || title == "")
            return new List<Entry>();
        var recent = site.FeedHistory == null ? Enumerable.Empty<Entry>() : site.FeedHistory.Reverse().Where(x => x.Item1 > DateTime.UtcNow).SelectMany(x => x.Item2);
        var home = CachedHome(site) ?? new List<Entry>();
        var ids = new HashSet<string>();
        return recent.Concat(home).Where(x => x.FilmId != null && ids.Add(x.FilmId) && Canon(x.Title).Contains(title)).OrderByDescending(x => Canon(x.Title) == title).Take(40).Select(x =>
        {
            var copy = x.CopyWebRow();
            copy.Detail = "本地片单  ·  " + x.Detail;
            copy.LastPage = 1;
            return copy;
        }).ToList();
    }

    static async Task<D> SearchFeed(Source src, int page, Func<CancellationToken, Task<D>> fetch, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var site = src.Site;
        if (site.FeedRetry <= DateTime.UtcNow)
        {
            D data = null;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                // Leave room for a local match before the aggregate search deadline.
                limit.CancelAfter(10000);
                try
                {
                    data = await fetch(limit.Token);
                }
                catch (OperationCanceledException)
                {
                    stop.ThrowIfCancellationRequested();
                }
            }

            stop.ThrowIfCancellationRequested();
            if (data != null)
            {
                string message = Read(data, "msg") + " " + Read(data, "message");
                if (Items(data, "list").Any() || !(message.Contains("服务器繁忙") || message.Contains("搜索过于频繁") || message.Contains("请求过于频繁") || message.IndexOf("too many requests", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    site.FeedRetry = DateTime.MinValue;
                    return data;
                }
            }

            site.FeedTimedOut = data == null;
            site.FeedRetry = DateTime.UtcNow.AddSeconds(site.FeedTimedOut ? 15 : 60);
        }

        throw new FeedBusy(LocalFeedHits(site, src.Url, page), site.FeedTimedOut);
    }

    async Task CheckBusyFeed()
    {
        var old = sources;
        var saved = sub;
        var oldList = list;
        var prior = parent;
        var oldVersions = versions;
        const string term = "仙逆", key = "1|" + term;
        SearchPage previous;
        recent.TryGetValue(key, out previous);
        recent.Remove(key);
        try
        {
            var site = new Catalog
            {
                Name = "虎牙资源",
                Key = "busy-test",
                Format = "1",
                Api = "https://huyazy.net/api.php/provide/vod/"
            };
            var src = new Source
            {
                Name = site.Name,
                Site = site,
                Category = "catalogSearch",
                Url = term
            };
            var data = await QueryFeed(site, "ac=detail&ids=44923");
            var films = CatalogFilms(site, data);
            AttachFeedDetails(films, data);
            if (films.Single().Title != term || films[0].Year != "2023" || films[0].NativeRow == null)
                throw new IOException("虎牙资源原站样片不匹配");
            IndexFeed(site, films);
            int calls = 0;
            Func<CancellationToken, Task<D>> busy = t =>
            {
                calls++;
                return Task.FromResult(Json("{'code':1,'msg':'服务器繁忙，请稍后搜索'}"));
            };
            try
            {
                await SearchFeed(src, 1, busy, CancellationToken.None);
                throw new IOException("未识别繁忙");
            }
            catch (FeedBusy ex)
            {
                if (ex.Local.Count != 1 || ex.Local[0].NativeRow != null)
                    throw new IOException("索引误存播放地址");
            }

            try
            {
                await SearchFeed(src, 2, busy, CancellationToken.None);
                throw new IOException("未暂停检索");
            }
            catch (FeedBusy ex)
            {
                if (ex.Local.Count != 0 || calls != 1)
                    throw new IOException("重复检索或翻页串片");
            }

            sources = new List<Source>
            {
                new Source
                {
                    Site = site,
                    Category = "catalog",
                    Name = site.Name
                }
            };
            parent = null;
            versions = null;
            list = new List<Entry>();
            loading = true;
            sub = new Source
            {
                Category = "all",
                Name = term,
                Url = term
            };
            await SearchAll(sub, 1, ++version, (s, p, t) => s.Site == site ? FeedPage(s, p, t) : Task.FromResult(new List<Entry>()));
            if (!sub.SearchSummary.Contains("搜索繁忙（本地片单）") || !list.Single().Detail.Contains("本地片单") || !scopeTiming[ScopeKey(src)].Contains("繁忙") || recent.ContainsKey(key) && recent[key].Partial == null)
                throw new IOException("繁忙来源计入完整在线结果");
            var pick = list.Single();
            var eps = await ReadFilm(pick);
            if (eps.Count < 2 || eps[0].Year != "2023")
                throw new IOException("本地匹配未重新取分集");
            Log("PASS 模拟虎牙资源搜索繁忙，跳过重复查询，统一搜索显示本地片单，原站重新取得 " + eps.Count + " 集");
            site.FeedRetry = DateTime.UtcNow.AddSeconds(-1);
            var empty = await SearchFeed(src, 1, t =>
            {
                calls++;
                return Task.FromResult(Json("{'list':[]}"));
            }, CancellationToken.None);
            if (calls != 2 || site.FeedRetry != DateTime.MinValue || Items(empty, "list").Any())
                throw new IOException("恢复后误用本地片单");
            Log("PASS 冷却到期恢复在线检索，正常空结果不替换");
            using (var cancel = new CancellationTokenSource())
            {
                try
                {
                    await SearchFeed(src, 1, t =>
                    {
                        cancel.Cancel();
                        throw new TaskCanceledException();
                    }, cancel.Token);
                    throw new IOException("忽略取消");
                }
                catch (OperationCanceledException)
                {
                    if (site.FeedRetry != DateTime.MinValue)
                        throw new IOException("取消触发冷却");
                }
            }

            try
            {
                await SearchFeed(src, 1, t =>
                {
                    throw new TaskCanceledException();
                }, CancellationToken.None);
                throw new IOException("未处理超时");
            }
            catch (FeedBusy ex)
            {
                if (ex.Message != "搜索超时" || ex.Local.Count != 1)
                    throw new IOException("超时未使用本地片单");
            }

            Log("PASS 网络超时返回本地匹配，用户取消不触发冷却");
            list = eps;
            await Watch(eps.First(x => EpisodeKey(x.Title) == "集2"), true);
            Log("PASS 虎牙资源本地片目第 2 集主窗口实播");
        }
        finally
        {
            recent.Remove(key);
            if (previous != null)
                recent[key] = previous;
            sources = old;
            sub = saved;
            parent = prior;
            versions = oldVersions;
            list = oldList;
            loading = false;
            Filter();
        }
    }

    static void GroupFeedLines(Catalog[] endpoints, string name, HashSet<string> used)
    {
        if (endpoints.Length < 2)
            return;
        string label = name;
        if (!endpoints.Any(x => x.Name == label))
            for (int i = 2; !used.Add(label); i++)
                label = name + " (" + i + ")";
        foreach (var site in endpoints)
            site.LineGroup = label;
    }

    // Some providers return posters only with ac=detail and categories only with ac=list.
    static async Task<D> LineHome(Catalog site, int page, CancellationToken stop, Action<D> preview)
    {
        string query = "ac=" + (site.Format == "0" ? "videolist" : "detail") + "&pg=" + page;
        Func<CancellationToken, Task<D>> readList = token => QueryFeed(site, "ac=list&pg=" + page, token);
        // Single JSON catalogues often include posters in the much smaller list response.
        if (site.Format == "1" && site.LineGroup == null)
        {
            var list = await readList(stop);
            if (!NeedsPosters(list))
                return list;
            readList = token => Task.FromResult(list);
        }
        else if (page > 1)
        {
            var full = await OptionalLine(token => QueryFeed(site, query, token), stop);
            stop.ThrowIfCancellationRequested();
            if (full != null && Items(full, "list").Any())
                return full;
            return await readList(stop);
        }

        return await LineHome(token => QueryFeed(site, query, token), readList, stop, preview);
    }

    static bool NeedsPosters(D data)
    {
        var movies = Items(data, "list").Where(x => Read(x, "vod_id") != "");
        return movies.Any() && !movies.Any(x => Read(x, "vod_pic").StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }

    static void FillPosters(List<Entry> cards, List<Entry> full)
    {
        var details = full.Where(x => x.FilmId != null).ToLookup(x => x.FilmId);
        foreach (var group in cards.Where(x => x.FilmId != null).GroupBy(x => x.FilmId))
        {
            if (group.Count() != 1)
                continue;
            var card = group.First();
            var matches = details[card.FilmId];
            if (matches.Count() != 1)
                continue;
            var item = matches.First();
            if (item.Site != card.Site || Canon(card.Title) != Canon(item.Title) || !SameYear(card.Year, item.Year) || !CompatibleType(card.WorkType, item.WorkType))
                continue;
            card.AddPoster(item);
        }
    }

    async Task<List<Entry>> LoadFeedHome(Source src, int p, int id)
    {
        List<Entry> preview = null;
        using (var batch = new CancellationTokenSource())
        {
            subscriptionSearch = batch;
            try
            {
                var full = await FeedPage(src, p, batch.Token, data =>
                {
                    if (version != id || parent != null)
                        return;
                    var cards = CatalogFilms(src.Site, data);
                    if (cards.Count == 0)
                        return;
                    cards.AddRange(FeedCategories(src.Site, data, false));
                    list = preview = cards;
                    loading = false;
                    if (p == 1)
                        ReadSections(src);
                    Find<Button>("next").IsEnabled = HasNextPage(cards, p);
                    status.Text = src.Site.Name + "   ·   正在补充海报，可直接选片";
                    Filter();
                });
                if (preview == null)
                    return full;
                if (version != id)
                    return null;
                FillPosters(preview, full);
                if (p == 1 && !preview.Any(x => x.TypeId != null) && full.Any(x => x.TypeId != null))
                {
                    preview.AddRange(full.Where(x => x.TypeId != null));
                    ReadSections(src);
                    if (list == preview && parent == null)
                        Shortcuts();
                }

                if (p == 1)
                    RememberHome(src.Site, preview);
                if (list == preview && parent == null)
                    status.Text = CatalogHint(src.Site);
                return null; // The visible rows and their selection are already in place.
            }
            finally
            {
                if (subscriptionSearch == batch)
                    subscriptionSearch = null;
            }
        }
    }

    static async Task<D> OptionalLine(Func<CancellationToken, Task<D>> read, CancellationToken stop)
    {
        try
        {
            return await read(stop);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static async Task<D> LineHome(Func<CancellationToken, Task<D>> readDetail, Func<CancellationToken, Task<D>> readList, CancellationToken stop, Action<D> preview = null)
    {
        using (var detailStop = CancellationTokenSource.CreateLinkedTokenSource(stop))
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            var detail = OptionalLine(readDetail, detailStop.Token);
            timeout.CancelAfter(4000);
            var categories = OptionalLine(readList, timeout.Token);
            if (await Task.WhenAny(detail, categories) == detail)
            {
                var full = await detail;
                if (full != null && Items(full, "class").Any() && Items(full, "list").Any())
                {
                    timeout.Cancel();
                    stop.ThrowIfCancellationRequested();
                    return full;
                }
            }

            var types = await categories;
            stop.ThrowIfCancellationRequested();
            if (types != null && Items(types, "list").Any() && !detail.IsCompleted)
            {
                if (NeedsPosters(types))
                {
                    if (preview != null)
                        preview(types);
                }
                else if (await Task.WhenAny(detail, Task.Delay(1000, stop)) != detail)
                {
                    detailStop.Cancel();
                    stop.ThrowIfCancellationRequested();
                    return types;
                }
            }

            var data = await detail;
            stop.ThrowIfCancellationRequested();
            if (data == null || !Items(data, "list").Any())
                return types ?? data ?? new D();
            if (types != null && Items(types, "list").Any() && !NeedsPosters(types) && NeedsPosters(data))
                return types;
            if (!Items(data, "class").Any() && types != null && types.ContainsKey("class"))
                data["class"] = types["class"];
            return data;
        }
    }

    double LineButtonWidth
    {
        get
        {
            var button = Find<Button>("feedLine");
            return button.Visibility == Visibility.Visible ? button.MaxWidth + 8 : 0;
        }
    }

    IEnumerable<Source> FeedLineSources()
    {
        if (section == null || section.Site == null || section.Site.LineGroup == null || sub != null || parent != null)
            return Enumerable.Empty<Source>();
        return sources.Where(s => s.Site != null && s.Site.LineGroup == section.Site.LineGroup);
    }

    string FeedLineName(Source source)
    {
        var site = source.Site;
        string prefix = site.LineGroup + " · ";
        if (site.Name.StartsWith(prefix, StringComparison.Ordinal))
            return site.Name.Substring(prefix.Length);
        return site.Name == site.LineGroup || site.Name.StartsWith(site.LineGroup + " (", StringComparison.Ordinal) ? new Uri(site.Api).IdnHost : site.Name;
    }

    void RefreshLineButton()
    {
        var button = Find<Button>("feedLine");
        if (!FeedLineSources().Skip(1).Any())
        {
            button.Visibility = Visibility.Collapsed;
            return;
        }

        button.Visibility = Visibility.Visible;
        button.Content = FeedLineName(section) + "  ▾";
        button.ToolTip = "选择片库线路   ·   " + new Uri(section.Site.Api).IdnHost;
    }

    ContextMenu FeedLineMenu()
    {
        var menu = new ContextMenu();
        var prior = section;
        foreach (var line in FeedLineSources())
        {
            var item = new MenuItem
            {
                Header = (menu.Items.Count + 1) + "  " + FeedLineName(line),
                IsChecked = section.Site == line.Site,
                ToolTip = new Uri(line.Site.Api).IdnHost
            };
            item.Click += (s, e) =>
            {
                if (section != prior || sub != null || parent != null || !sources.Contains(line))
                    return;
                SelectProvider(line);
            };
            menu.Items.Add(item);
        }

        return menu;
    }

    const string FyLabel = "风云 · 替代";
    static bool FyPlaceholder(string address, D site)
    {
        string api = Read(site, "api");
        var ext = Field(site, "ext");
        return ConfigName(address) == "饭太硬" && Read(site, "type") == "3" && Read(site, "key") == "风云" && (api == "csp_FyGuard" || api == "csp_Fy") && ext.Count == 2 && Read(ext, "type") == "video" && Read(ext, "name") == "Fy";
    }

    static void AddFyLines(ImportPlan plan, D site, HashSet<string> used, HashSet<string> urls)
    {
        if (!used.Add(FyLabel))
            return;
        // Independent public catalogues. Do not forward headers or credentials from the plugin declaration.
        foreach (var pair in new[]
        {
            Tuple.Create("豪华资源", "https://hhzyapi.com/api.php/provide/vod/"),
            Tuple.Create("虎牙资源", "https://huyazy.net/api.php/provide/vod/")
        }

        )
        {
            if (!urls.Add(pair.Item2))
                continue;
            string label = pair.Item1;
            for (int n = 2; !used.Add(label); n++)
                label = pair.Item1 + " (" + n + ")";
            plan.Resources.Add(new Catalog { Key = FileKey("1|" + pair.Item2), Name = label, Api = pair.Item2, Format = "1", LineGroup = FyLabel, Searchable = AllowsSearch(site), Changeable = AllowsSwitch(site) });
        }
    }

    async Task CheckFeedHome()
    {
        var bare = Json("{'class':[{'type_id':'1','type_name':'电影'}],'list':[{'vod_id':'1','vod_name':'样例'}]}");
        var rich = Json("{'list':[{'vod_id':'1','vod_name':'样例','vod_pic':'https://example.org/poster.jpg'}]}");
        if (!NeedsPosters(bare) || NeedsPosters(rich) || NeedsPosters(Json("{'list':[]}")))
            throw new IOException("片库封面判断错误");
        var merged = await LineHome(t => Task.FromResult(rich), t => Task.FromResult(bare), CancellationToken.None);
        if (merged != rich || !Items(merged, "class").Any())
            throw new IOException("补图后丢失分类");
        if (await LineHome(t =>
        {
            throw new IOException();
        }, t => Task.FromResult(bare), CancellationToken.None) != bare)
            throw new IOException("补图失败丢失列表");
        Log("PASS 保留已有海报、补图保留分类、详情失败回退列表");
        var gate = new TaskCompletionSource<D>();
        D preview = null;
        var pending = LineHome(t => gate.Task, t => Task.FromResult(bare), CancellationToken.None, d => preview = d);
        if (preview != bare || pending.IsCompleted)
            throw new IOException("慢详情阻塞片单");
        var demo = new Catalog
        {
            Name = "测试"
        };
        var original = CatalogFilms(demo, preview);
        var chosen = original.Single();
        var selector = new ListBox
        {
            ItemsSource = original,
            SelectedItem = chosen
        };
        var bound = new TextBlock();
        bound.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("SelectedItem.Image") { Source = selector });
        gate.SetResult(rich);
        var updates = CatalogFilms(demo, await pending);
        var mismatch = updates[0].CopyWebRow();
        mismatch.Title = "另一部";
        FillPosters(original, new List<Entry> { mismatch });
        FillPosters(original, new List<Entry> { updates[0], updates[0] });
        if (chosen.Image != null)
            throw new IOException("重名或重复编号误补图");
        FillPosters(original, updates);
        if (selector.SelectedItem != chosen || bound.Text != updates[0].Image || chosen != original.Single())
            throw new IOException("补图未更新原卡片");
        Log("PASS 先显示片单，迟到海报原位更新，片名冲突与重复编号隔离");
        var plan = Scan(DefaultAddress, new List<D> { new D { { "name", "独立 XML" }, { "type", 0 }, { "api", "https://api.dyttcj.com/api.php/provide/vod/?at=xml" } }, new D { { "name", "独立 JSON" }, { "type", 1 }, { "api", "https://bfzyapi.com/api.php/provide/vod/at/json/" } } });
        foreach (var site in plan.Feeds)
        {
            var src = new Source
            {
                Category = "catalog",
                Name = site.Name,
                Site = site
            };
            var first = await NativePage(src, 1);
            var next = await NativePage(src, 2);
            var films = first.Where(f => f.FilmId != null).ToList();
            int images = films.Count(f => f.Image != null), categories = first.Count(f => f.TypeId != null);
            Log(site.Name + " 首页 " + films.Count + " 海报 " + images + " 分类 " + categories + " 第二页海报 " + next.Count(f => f.Image != null));
            if (images == 0 || categories == 0 || !HasNextPage(first, 1) || !next.Any(f => f.Image != null && !films.Any(x => x.FilmId == f.FilmId)))
                throw new IOException(site.Name + " 分类、海报或翻页异常");
            if (site.Format == "0")
            {
                var pick = films.First(f => f.NativeRow != null);
                if ((await ReadFilm(pick)).Count == 0)
                    throw new IOException("未复用 XML 分集");
                Log("PASS XML 首页复用分集 " + pick.Title);
            }
        }
    }

    async Task CheckFyLines(bool startup = false)
    {
        var metadata = Json("{'class':[{'type_id':'1','type_name':'电影'}],'list':[{'vod_id':'1','vod_name':'样例','vod_pic':'https://example.org/poster.jpg'}]}");
        var cancelled = new TaskCompletionSource<bool>();
        var fallback = await LineHome(async token =>
        {
            try
            {
                await Task.Delay(10000, token);
            }
            finally
            {
                cancelled.TrySetResult(token.IsCancellationRequested);
            }

            return new D();
        }, token => Task.FromResult(metadata), CancellationToken.None);
        if (fallback != metadata || await Task.WhenAny(cancelled.Task, Task.Delay(1000)) != cancelled.Task || !await cancelled.Task)
            throw new IOException("完整列表未及时替代慢详情");
        Log("PASS 多线首页优先显示可用列表，取消超时详情");
        var demo = new D
        {
            {
                "key",
                "风云"
            },
            {
                "api",
                "csp_FyGuard"
            },
            {
                "type",
                3
            },
            {
                "ext",
                new D
                {
                    {
                        "type",
                        "video"
                    },
                    {
                        "name",
                        "Fy"
                    }
                }
            },
            {
                "searchable",
                0
            },
            {
                "changeable",
                0
            }
        };
        var sample = new List<D>
        {
            demo,
            demo
        };
        var group = Scan(DefaultAddress, sample).Resources;
        if (group.Count != 2 || group.Any(x => x.Searchable || x.Changeable) || Scan("https://example.org/", sample).Resources.Any())
            throw new IOException("多线映射隔离或权限异常");
        var rows = group.SelectMany(site => new[] { "2023", "2025", "" }.Select(year => new Entry { Site = site, Title = "同名", Year = year })).ToList();
        var editions = GroupFilms(rows, "同名");
        if (editions.Count != 4 || editions.Count(x => x.Versions != null && x.Versions.Length == 2 && x.Detail.StartsWith(x.Year) && x.Versions.All(f => f.Year == x.Year && x.Year != "")) != 2)
            throw new IOException("同名不同年份或缺少年份时发生错误合并");
        Log("PASS 同名影片按年份合并，冲突时未知年份保持独立");
        var original = sources;
        var prior = list;
        var priorSub = sub;
        var priorParent = parent;
        var priorVersions = versions;
        try
        {
            ChangeTab(true);
            nav.SelectedItem = nav.Items.Cast<Source>().Single(x => x.Name == FyLabel);
            await WaitShelf();
            var menu = FeedLineMenu();
            if (menu.Items.Count != 2 || sections.Count < 2 || !Find<Button>("feedLine").IsVisible || this.rows.Items.Cast<Entry>().Any(x => x.TypeId != null) || list.Any(x => x.Site != section.Site))
                throw new IOException("多线入口异常");
            var first = section.Site;
            int count = sections.Count - 1;
            var category = sections.First(x => x.Url != null && x.Section.Contains("动作"));
            SelectSection(category);
            await WaitShelf();
            if (list.Any(x => x.Site != first) || !FeedQuery(category, 1).Contains("&t=" + category.Url))
                throw new IOException("多线分类请求错误");
            menu = FeedLineMenu();
            ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitShelf();
            if (section.Site == first || sections.Count < 2 || sections.Any(x => x.Site != section.Site) || page != 1 || list.Any(x => x.Site != section.Site))
                throw new IOException("多线切换异常");
            Log("PASS 风云两线分类 " + count + " / " + (sections.Count - 1) + "，动作分类、切线及首页隔离");
            await Task.Delay(1000);
            Capture(w, "feed-lines.png");
            Log("PASS 风云替代双线单入口、切换、去重、配置隔离与开关");
            sources = original.Where(x => x.Name == FyLabel).ToList();
            const string term = "仙逆";
            sub = new Source
            {
                Category = "all",
                Name = term,
                Url = term
            };
            parent = null;
            loading = true;
            page = 1;
            await SearchAll(sub, 1, ++version);
            var film = list.SingleOrDefault(x => x.Title == term && x.Year == "2023" && x.Versions != null && x.Versions.Length == 2);
            if (film == null)
                throw new IOException("未同时取得两条 2023 年仙逆线路 " + status.Text);
            Log("多线检索 " + status.Text + " " + film.Detail);
            foreach (var choice in film.Versions)
            {
                list = await ReadFilm(choice);
                var ep = list.First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
                Log(choice.Site.Name + " 分集 " + list.Count);
                versions = film.Versions;
                parent = new List<Entry>
                {
                    film
                };
                if (choice == film.Versions[0])
                {
                    var player = new Deck(this, ep, true);
                    bool enabled = autoSwitch;
                    try
                    {
                        autoSwitch = true;
                        if (startup)
                        {
                            await player.Start(true, true);
                            if (!film.Versions.Any(x => x.Site.Name == player.Actual))
                                throw new IOException("首播离开了风云替代片库");
                            Log("PASS 风云替代开启自动换源后首播 " + player.Actual + " 仙逆第 2 集");
                            return;
                        }

                        await player.Start(true);
                        await player.VerifyWarmStall(film.Versions[1].Site.Name);
                    }
                    finally
                    {
                        player.Close();
                        autoSwitch = enabled;
                    }
                }
                else
                {
                    var start = (await ReadFilm(film.Versions[0])).First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
                    var listSize = list.Count;
                    list = new List<Entry>
                    {
                        start
                    };
                    var standby = new WarmRoute();
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    Log("预检同集 " + ProbeHls(start) + " / " + ProbeHls(ep) + " 已匹配 " + KnownNativeFilm(choice) + " 可用并发 " + manifestSlots.CurrentCount);
                    using (var deadline = new CancellationTokenSource(4000))
                        await PrimeRoute(start, list.ToArray(), standby, deadline.Token, async (entry, token) =>
                        {
                            byte[] data;
                            try
                            {
                                data = await standby.Probe(entry, token);
                            }
                            catch (Exception ex)
                            {
                                Log("清单失败 " + entry.Site.Name + " " + ex.GetType().Name + " " + timer.ElapsedMilliseconds + "ms");
                                throw;
                            }

                            Log("预检响应 " + entry.Site.Name + " " + data.Length + " 字节 " + HlsManifest(data));
                            return data;
                        });
                    if (!ProbeHls(start) || standby.Selected == null || standby.Selected.Site != ep.Site || standby.Selected.PlayId != ep.PlayId || standby.Pool.Length != listSize || !MatchEpisode(start, standby.Selected))
                        throw new IOException("未取得标准片库同集备用清单 " + timer.ElapsedMilliseconds + "ms");
                    Log("PASS 标准片库 " + start.Site.Name + " -> " + choice.Site.Name + " 同集预检 " + timer.ElapsedMilliseconds + "ms 完整队列 " + standby.Pool.Length);
                    var deck = new Deck(this, start, true);
                    try
                    {
                        await deck.Start(true, true, true, prepared: standby);
                        if (deck.Actual != choice.Site.Name)
                            throw new IOException("没有切换到备用源");
                        Log("PASS 模拟首线中断，" + film.Versions[0].Site.Name + " -> " + deck.Actual + " 第 2 集主窗口实播");
                    }
                    finally
                    {
                        deck.Close();
                    }
                }
            }
        }
        finally
        {
            sources = original;
            list = prior;
            sub = priorSub;
            parent = priorParent;
            versions = priorVersions;
            recent.Clear();
        }
    }
}
