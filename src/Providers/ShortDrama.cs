using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string ShortLabel = "短剧 · 替代";
    static bool ShortDrama(Catalog site)
    {
        return site != null && site.ShortType != null;
    }

    static Catalog ShortSource(bool searchable)
    {
        return new Catalog
        {
            Key = "short-360",
            ShortType = "46",
            Name = "短剧 · 360",
            Api = "https://360zy.com/api.php/provide/vod",
            Format = "1",
            Searchable = searchable,
            Changeable = false
        };
    }

    static IEnumerable<Source> ShortSections(Catalog primary)
    {
        yield return new Source
        {
            Name = ShortLabel,
            Section = "360 合集",
            Category = "catalog",
            Site = primary
        };
        foreach (var item in ShortLines())
            yield return item;
    }

    static IEnumerable<Source> ShortLines()
    {
        foreach (var line in new[]
        {
            Tuple.Create("ff", "非凡", "api.ffzyapi.com", "36"),
            Tuple.Create("nl", "电影天堂", "api.dyttcj.com", "36"),
            Tuple.Create("gy", "暴风", "bfzyapi.com", "58")
        }

        )
        {
            // These endpoints already participate in global searches as 热播, 奶酪 and 光影.
            var site = new Catalog
            {
                Key = "short-" + line.Item1,
                Name = "短剧 · " + line.Item2,
                ShortType = line.Item4,
                Api = "https://" + line.Item3 + "/api.php/provide/vod/",
                Format = "1",
                Searchable = false,
                Changeable = false
            };
            yield return new Source
            {
                Name = ShortLabel,
                Section = line.Item2,
                Category = "catalogShort",
                Site = site
            };
        }
    }

    static string ShortLine(Entry ep)
    {
        if (!ep.ShortForm || ep.Site == null || !Hls(ep.PlayId) || String.IsNullOrWhiteSpace(ep.Series) || ep.Series.Length > 100 || YearOf(ep.Year) == "" || YearOf(ep.Year) != ep.Year)
            return null;
        switch (ep.Site.Key)
        {
            case "short-ff":
                return "ff";
            case "short-nl":
                return "nl";
            case "short-gy":
                return "gy";
            case "光影":
                return "gy";
            case "奶酪":
                return "nl";
            case "热播":
                return ep.Label == "ff" ? "ff" : null;
            default:
                return null;
        }
    }

    // Compilations and split/merged episodes do not have a reliable cross-site timeline.
    static bool ShortSequence(Entry first, Entry[] rows)
    {
        if (rows.Length < 2 || rows.Length > 1000)
            return false;
        var ids = new HashSet<string>();
        for (int i = 0; i < rows.Length; i++)
        {
            var ep = rows[i];
            if (!ep.ShortForm || ep.Year != first.Year || Canon(ep.Series) != Canon(first.Series) || !Hls(ep.PlayId) || !ids.Add(ep.PlayId) || EpisodeKey(ep.Title) != "集" + (i + 1))
                return false;
        }

        return true;
    }

    static int ShortCount(Entry first, Entry[] pool)
    {
        if (ShortLine(first) == null)
            return 0;
        var rows = pool.Where(e => e.Site == first.Site && e.Label == first.Label).ToArray();
        return rows.Contains(first) && ShortSequence(first, rows) ? rows.Length : 0;
    }

    static bool SwitchableSeries(Entry first, Entry[] pool)
    {
        return !first.ShortForm && !ShortDrama(first.Site) || ShortCount(first, pool) > 0;
    }

    IEnumerable<Func<CancellationToken, Task<Entry[]>>> ShortJobs(Entry first, int count)
    {
        var source = ShortLine(first);
        if (source == null || count < 2)
            yield break;
        var allowed = Providers(first.Series, false).Where(x => x.Site != null).Select(x => x.Site.Key).ToArray();
        foreach (var target in ShortLines().OrderBy(StartupCost))
        {
            string line = target.Site.Key.Substring(6);
            if (line == source || !allowed.Contains(line == "ff" ? "热播" : line == "nl" ? "奶酪" : "光影"))
                continue;
            yield return async stop =>
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    deadline.CancelAfter(4500);
                    var data = await Feed(line, "ac=detail&pg=1&t=" + target.Site.ShortType + "&wd=" + Uri.EscapeDataString(first.Series), deadline.Token);
                    var hits = ShortCards(target.Site, data).Where(f => Canon(f.Title) == Canon(first.Series) && f.Year == first.Year).ToArray();
                    if (hits.Length != 1 || ReboPages(data) > 1)
                        return null;
                    var entries = await FeedEpisodes(hits[0], deadline.Token);
                    var groups = entries.GroupBy(e => e.Label).Select(g => g.ToArray()).Where(rows => rows.Length == count && ShortSequence(first, rows)).ToArray();
                    return groups.Length == 1 ? groups[0] : null;
                }
            };
        }
    }

    async Task<Entry> SwitchShort(Entry first, Entry[] pool, Func<Entry, Task<bool>> attempt, Func<bool> cancel, Action<Entry[]> changeQueue)
    {
        int count = ShortCount(first, pool);
        if (count == 0)
            return null;
        status.Text = "正在核对同名短剧的年份、集数和分集编号…";
        Entry selected = null;
        await ProbeRoutes(ShortJobs(first, count), async rows =>
        {
            var same = rows.Single(x => EpisodeKey(x.Title) == EpisodeKey(first.Title));
            if (same.PlayId == first.PlayId || !await attempt(same))
                return false;
            changeQueue(rows);
            selected = same;
            return true;
        }, cancel, rows => StartupCost(rows.FirstOrDefault()));
        return selected;
    }

    static bool ShortRow(D row, string type = "46")
    {
        return row != null && Read(row, "type_id") == type && Read(row, "type_name").Contains("短剧") && Regex.IsMatch(Read(row, "vod_id"), @"\A[0-9]{1,12}\z") && !String.IsNullOrWhiteSpace(Read(row, "vod_name"));
    }

    static List<Entry> ShortCards(Catalog site, D data)
    {
        var byId = Items(data, "list").Where(x => ShortRow(x, site.ShortType)).GroupBy(x => Read(x, "vod_id")).ToDictionary(g => g.Key, g => g.First());
        var filtered = new D(data);
        filtered["list"] = byId.Values;
        var cards = CatalogFilms(site, filtered);
        foreach (var film in cards)
        {
            film.NativeRow = byId[film.FilmId];
            var count = ParseEpisodes(film, film.NativeRow).Where(x => FeedMedia(x.PlayId)).Select(x => EpisodeKey(x.Title)).Distinct().Count();
            film.Detail = ((count > 1 ? count + " 集可选" : Read(film.NativeRow, "vod_remarks")) + "  " + film.Year).Trim();
        }

        return cards;
    }

    async Task CheckShortSwitch(bool stall = false)
    {
        var saved = scopeLevels;
        var previous = list;
        bool enabled = autoSwitch;
        try
        {
            scopeLevels = new Dictionary<string, int>(saved);
            var src = ShortLines().First();
            var a = new Entry
            {
                Title = "第01集",
                Site = src.Site,
                Series = "测试",
                Year = "2026",
                ShortForm = true,
                PlayId = "https://example.org/a.m3u8"
            };
            var b = new Entry
            {
                Title = "第2集",
                Site = src.Site,
                Series = a.Series,
                Year = a.Year,
                ShortForm = true,
                PlayId = "https://example.org/b.m3u8"
            };
            var pair = new[]
            {
                a,
                b
            };
            if (ShortCount(b, pair) != 2 || ShortCount(a, new[] { a }) != 0 || ShortCount(a, new[] { a, b, b }) != 0)
                throw new IOException("分集序列错误");
            foreach (var title in new[]
            {
                "合集",
                "第3集",
                "下集",
                "第01集"
            }

            )
            {
                b.Title = title;
                if (ShortCount(a, pair) != 0)
                    throw new IOException("误匹配 " + title);
            }

            b.Title = "第02集";
            b.ShortForm = false;
            if (ShortCount(a, pair) != 0)
                throw new IOException("混入正片");
            b.ShortForm = true;
            b.Year = "2025";
            if (ShortCount(a, pair) != 0)
                throw new IOException("混入其他年份");
            b.Year = a.Year;
            b.Series = "测试第二季";
            if (ShortCount(a, pair) != 0)
                throw new IOException("混入其他季");
            scopeLevels["site-奶酪"] = 1;
            scopeLevels["site-光影"] = 0;
            if (ShortJobs(a, 2).Any())
                throw new IOException("短剧忽略了来源权限");
            scopeLevels["site-奶酪"] = 2;
            autoSwitch = true;
            if (ShortJobs(a, 2).Count() != 1)
                throw new IOException("奶酪不可用");
            Log("PASS 短剧合集、缺集、重复、电影、年份、季数和换源权限隔离");
            var ff = await NativePage(src, 1);
            var nl = await NativePage(ShortLines().ElementAt(1), 1);
            foreach (var film in ff.Where(f => nl.Count(x => x.Title == f.Title && x.Year == f.Year) == 1))
            {
                if (stall)
                    list = await ReadFilm(film);
                else
                {
                    scopeLevels["site-热播"] = 2;
                    var provider = Providers(film.Title, false).Single(x => x.Name == "奶酪");
                    var matches = (await SearchProvider(provider, 1, CancellationToken.None)).Where(f => f.Title == film.Title && f.Year == film.Year && f.ShortForm).ToArray();
                    if (matches.Length != 1)
                        continue;
                    list = await ReadFilm(matches[0]);
                }

                var start = list.FirstOrDefault(e => EpisodeKey(e.Title) == "集2");
                if (start == null || ShortCount(start, list.ToArray()) == 0)
                    continue;
                Log("短剧换源 " + film.Title + " " + film.Year + " " + list.Count + " 集");
                var deck = new Deck(this, start, true);
                try
                {
                    if (stall)
                    {
                        await deck.Start(true);
                        if (deck.Actual != "短剧 · 非凡")
                            throw new IOException("非凡未出画");
                        await deck.VerifyStall();
                    }
                    else
                        await deck.Start(true, true, true);
                    if (deck.Actual != (stall ? "短剧 · 电影天堂" : "短剧 · 非凡"))
                        throw new IOException("短剧未切至预期来源");
                    deck.VerifyShortQueue(list.Count, stall ? "short-nl" : "short-ff");
                    Log("PASS " + Origin(start) + " -> " + deck.Actual + " 第 2 集主窗口实播，完整队列 " + list.Count + " 集");
                    return;
                }
                finally
                {
                    deck.Close();
                }
            }

            throw new IOException("近期暂无两站同名的分集短剧");
        }
        finally
        {
            scopeLevels = saved;
            list = previous;
            autoSwitch = enabled;
        }
    }

    partial class Deck
    {
        public void VerifyShortQueue(int count, string site)
        {
            if (current != 1 || queue.Length != count || !ShortSequence(queue[current], queue) || queue.Any(x => x.Site.Key != site))
                throw new IOException("换源后集号或队列错误");
            AssertEmbedded();
        }
    }

    async Task CheckShortSeries()
    {
        var sd = new Catalog
        {
            Key = "片库A",
            Name = "片库A"
        };
        var series = new Entry
        {
            ShortForm = true,
            Site = sd,
            Year = "2026",
            Title = "同名"
        };
        var movie = new Entry
        {
            Site = new Catalog
            {
                Key = "片库B",
                Name = "片库B"
            },
            Year = "2026",
            Title = "同名"
        };
        var other = new Entry
        {
            ShortForm = true,
            Site = movie.Site,
            Year = "2026",
            Title = "同名"
        };
        var cards = GroupFilms(new List<Entry> { series, movie, other }, "同名");
        if (cards.Count != 2 || !cards.Contains(movie) || cards.Single(x => x.ShortForm).Versions.Length != 2)
            throw new IOException("短剧与电影未隔离");
        Log("PASS 同名同年短剧与电影独立分组");
        ChangeTab(true);
        nav.SelectedItem = sources.Single(x => x.Site != null && x.Site.Key == "short-360");
        for (int n = 0; loading && n < 190; n++)
            await Task.Delay(100);
        if (sections.Count != 4 || sections.Skip(1).Any(x => x.Site.Searchable || x.Site.Changeable))
            throw new IOException("短剧分类或权限异常");
        foreach (var choice in sections.Skip(1).ToArray())
        {
            SelectSection(choice);
            await WaitShelf();
            if (list.Any(x => !ShortRow(x.NativeRow, choice.Site.ShortType)))
                throw new IOException("混入非短剧节目");
            var film = list.First(x => x.Detail.Contains("集可选"));
            var eps = await ReadFilm(film);
            Log(choice.Section + " " + list.Count + " 项 " + film.Title + " " + eps.Count + " 集");
            if (eps.Count < 2 || eps.Any(x => !x.ShortForm || x.Site != choice.Site || !FeedMedia(x.PlayId)))
                throw new IOException("短剧集数或媒体地址异常");
            if (choice.Section == "非凡")
            {
                await Task.Delay(1200);
                Capture(w, "short-series.png");
                TurnPage(1);
                await WaitShelf();
                if (page != 2 || list.Any(x => x.FilmId == film.FilmId))
                    throw new IOException("短剧翻页异常");
                TurnPage(-1);
                await WaitShelf();
                if (!list.Any(x => x.FilmId == film.FilmId))
                    throw new IOException("短剧返回第一页异常");
                film = list.First(x => x.FilmId == film.FilmId);
            }

            Play(film);
            for (int n = 0; n < 100 && parent == null; n++)
                await Task.Delay(100);
            if (parent == null || list.Count != eps.Count)
                throw new IOException("短剧选集异常");
            await Watch(list.First(x => EpisodeKey(x.Title) == "集2"), true);
            Back();
            if (section != choice || page != 1 || parent != null)
                throw new IOException("未回到短剧列表");
            Log("PASS " + choice.Section + " 短剧第 2 集实播与返回");
        }
    }

    async Task CheckShortDrama()
    {
        var src = sources.Single(x => ShortDrama(x.Site) && x.Site.Key == "short-360");
        var example = new D
        {
            {
                "vod_id",
                7
            },
            {
                "type_id",
                46
            },
            {
                "type_name",
                "爽文短剧"
            },
            {
                "vod_name",
                "样片"
            }
        };
        var invalid = new D(example);
        invalid["type_id"] = 1;
        invalid["type_name"] = "电影";
        invalid["vod_name"] = "同编号电影";
        var mixed = new D
        {
            {
                "list",
                new[]
                {
                    invalid,
                    example,
                    example
                }
            }
        };
        if (ShortCards(src.Site, mixed).Single().Title != "样片")
            throw new IOException("分类隔离和去重异常");
        var off = Scan("https://www.xn--sss604efuw.cc/tv", new List<D> { new D { { "key", "AiDj" }, { "api", "csp_AiDj" }, { "type", 3 }, { "searchable", 0 }, { "changeable", 1 } } });
        if (off.Mapped != 0 || off.Unsupported != 1 || off.Resources.Count != 1 || off.Resources[0].Searchable || off.Resources[0].Changeable)
            throw new IOException("AI 剧替代标记或搜索开关异常");
        if (!Providers("测试", true).Any(x => x.Site == src.Site) || Providers("测试", false).Any(x => x.Site == src.Site))
            throw new IOException("短剧搜索、换源范围异常");
        ChangeTab(true);
        nav.SelectedItem = src;
        await WaitShelf();
        if (list.Count == 0 || !HasNextPage(list, 1))
            throw new IOException("短剧首页异常");
        var first = list.First();
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.Count == 0 || list.First().FilmId == first.FilmId || list.Any(x => !ShortRow(x.NativeRow)))
            throw new IOException("短剧分页或分类异常");
        await Task.Delay(6700);
        Capture(w, "short-drama.png");
        Log("PASS 360 短剧分类翻页，第二页 " + list.Count + " 项");
        var timer = Stopwatch.StartNew();
        var matches = await NativePage(new Source { Category = "catalogSearch", Site = src.Site, Url = first.Title }, 1);
        var target = matches.First(x => x.FilmId == first.FilmId && x.Title == first.Title);
        Log("360 短剧搜索 " + timer.ElapsedMilliseconds + "ms " + target.Title);
        var other = new Entry
        {
            Title = target.Title,
            Year = target.Year,
            Site = new Catalog
            {
                Key = "test",
                Name = "同名电视剧"
            }
        };
        if (GroupFilms(new List<Entry> { target, other }, target.Title).Count != 2)
            throw new IOException("同名短剧与影视错误合并");
        var prior = sub;
        try
        {
            sub = new Source
            {
                Category = "all",
                Name = first.Title,
                Url = first.Title
            };
            loading = true;
            page = 1;
            await SearchAll(sub, 1, ++version);
            if (!list.Any(x => ShortDrama(x.Site) && x.FilmId == target.FilmId && x.Versions == null))
                throw new IOException("短剧未独立显示在统一搜索中");
            Log("PASS 短剧独立显示，" + status.Text);
        }
        finally
        {
            sub = prior;
        }

        var disk = target.CopyWebRow();
        disk.NativeRow = null;
        var fresh = await ReadFilm(disk);
        list = await ReadFilm(target);
        if (list.Count != fresh.Count || list[0].Title != fresh[0].Title)
            throw new IOException("短剧详情不一致");
        await Watch(list[0], true);
        Log("PASS 360 短剧搜索、同名隔离、缓存详情和主窗口实播 " + target.Title + " " + list[0].Title);
    }
}
