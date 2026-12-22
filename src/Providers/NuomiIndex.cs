using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    const string NmMapFile = "nuomi-titles-v1.tsv";
    const string NmPagesFile = "nuomi-categories-v1.tsv";
    static readonly SemaphoreSlim nmPagesLock = new SemaphoreSlim(1, 1);
    static async Task NmPages(Catalog site, CancellationToken stop, List<Entry> added = null)
    {
        if (added == null && site.NuomiPages != null)
            return;
        await nmPagesLock.WaitAsync(stop);
        try
        {
            if (added == null && site.NuomiPages != null)
                return;
            site.NuomiPages = await Task.Run(() =>
            {
                var saved = ReadNmMap(site, CachedText(NmPagesFile, 43200));
                if (added == null)
                    return saved;
                // Rebuild minimal title records. No request URL, poster, search term or filter is persisted.
                var clean = added.Select(x => NmTitle(site, x.FilmId, x.Title, x.WorkType ?? "片目", x.Year)).Where(x => x != null).ToList();
                var merged = MergeNmMap(clean, saved);
                SaveText(NmPagesFile, WriteNmMap(merged));
                return merged;
            }, stop);
        }
        finally
        {
            nmPagesLock.Release();
        }
    }

    async Task RememberNmPage(Catalog site, List<Entry> films)
    {
        var names = films.Select(x => Canon(x.Title)).ToList();
        foreach (var key in recent.Keys.Where(x => x.StartsWith("1|") && names.Any(n => n.Contains(Canon(x.Substring(2))))).ToList())
            recent.Remove(key);
        await NmPages(site, CancellationToken.None, films);
    }

    static readonly SemaphoreSlim nmRefresh = new SemaphoreSlim(1, 1);
    static readonly Regex nmRow = new Regex(@"<a\s+href=[""']/vod-detail-id-(\d{1,12})\.html[""']\s*>\s*([^<]{1,200})</a>\s*<span>([^</]{1,30})/([^<]{0,12})</span>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    static Entry NmTitle(Catalog site, string id, string name, string genre, string year)
    {
        if (!Regex.IsMatch(id, @"\A[0-9]{1,12}\z") || String.IsNullOrWhiteSpace(name) || name.Length > 200 || Regex.IsMatch(name, @"[\x00-\x1f<>]|://") || !Regex.IsMatch(genre, @"\A[\u4e00-\u9fff]{1,12}\z"))
            return null;
        year = YearOf(year);
        return new Entry
        {
            Site = site,
            FilmId = id,
            Title = name.Trim(),
            Label = site.Name,
            Year = year,
            LastPage = 1,
            WorkType = WorkTypeOf(genre),
            Detail = genre + (year == "" ? "" : "   " + year)
        };
    }

    static List<Entry> ParseNmMap(Catalog site, string html)
    {
        var entries = new List<Entry>();
        var ids = new HashSet<string>();
        foreach (Match row in nmRow.Matches(html))
        {
            var item = NmTitle(site, row.Groups[1].Value, WebUtility.HtmlDecode(row.Groups[2].Value), row.Groups[3].Value.Trim(), row.Groups[4].Value);
            if (item != null && ids.Add(item.FilmId))
                entries.Add(item);
            if (entries.Count == 5000)
                break;
        }

        return entries;
    }

    static List<Entry> ReadNmMap(Catalog site, string text)
    {
        var entries = new List<Entry>();
        foreach (string row in (text ?? "").Split('\n').Take(5000))
        {
            var fields = row.TrimEnd('\r').Split('\t');
            if (fields.Length != 4)
                continue;
            var item = NmTitle(site, fields[0], fields[1], fields[2], fields[3]);
            if (item != null)
                entries.Add(item);
        }

        return entries;
    }

    static string WriteNmMap(IEnumerable<Entry> entries)
    {
        return String.Join("\n", entries.Select(e => String.Join("\t", e.FilmId, e.Title, e.Detail.Split(' ')[0], e.Year)));
    }

    static List<Entry> MergeNmMap(List<Entry> current, List<Entry> previous)
    {
        return current.Concat(previous).GroupBy(e => e.FilmId).Take(5000).Select(g => g.First()).ToList();
    }

    async Task CheckNmMap()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(s => s.Name == "糯米");
        await WaitShelf();
        var site = section.Site;
        if (sections.Count != NuomiTypes.Count + 1)
            throw new Exception("糯米分类不完整");
        var fixture = "<a href=\"/vod-detail-id-17.html\" >甲&amp;乙</a><span>动作片/1998</span>";
        var parsed = ParseNmMap(site, fixture + fixture + fixture.Replace("17.html", "../18.html"));
        if (parsed.Single().Title != "甲&乙" || parsed.Single().Year != "1998" || parsed.Single().WorkType != "电影")
            throw new Exception("片目解析或去重失败");
        var old = ReadNmMap(site, WriteNmMap(parsed) + "\n18\t旧片\t喜剧片\t2001\n19\t无效\t123\t2002");
        var merged = MergeNmMap(ParseNmMap(site, fixture.Replace("1998", "2000")), old);
        if (merged.Count != 2 || merged[0].Year != "2000" || merged[1].Title != "旧片")
            throw new Exception("片目更新错误");
        var remote = ParseNmMap(site, await NuomiHtml("vod-map.html"));
        if (remote.Count == 0)
            throw new Exception("糯米目录无片目");
        Log("PASS 糯米目录 " + remote.Count + " 项，编号去重、年份、缓存更新和旧片保留");
        foreach (var id in new[]
        {
            "5",
            "14",
            "15"
        }

        )
        {
            SelectSection(sections.Single(x => x.Url == id));
            await WaitShelf();
            if (!list.Any(e => e.FilmId != null) || section.Url != id || list.Any(e => e.WorkType != (id == "5" ? "电影" : "剧集")))
                throw new Exception("分类选择错误");
            Log("糯米 " + section.Section + " " + list.Count + " 项");
        }

        var first = list.Select(x => x.FilmId).ToArray();
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.All(x => first.Contains(x.FilmId)))
            throw new Exception("糯米细分类翻页错误");
        Log("PASS 糯米 " + NuomiTypes.Count + " 个分类入口，实测动作、日韩、欧美及第二页");
    }

    async Task CheckNmFilters()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(s => s.Name == "糯米");
        await WaitShelf();
        var src = sections.Single(s => s.Url == "1");
        SelectSection(src);
        await WaitShelf();
        if (src.FeedFilters == null || src.FeedFilters.Length != 3 || !Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(b => b.Content.ToString().StartsWith("筛选")))
            throw new Exception("未加载糯米筛选");
        var original = list.Select(x => x.FilmId).ToArray();
        string stale = "1|" + list[0].Title;
        recent[stale] = new SearchPage
        {
            Expires = DateTime.UtcNow.AddMinutes(1),
            Films = new List<Entry>()
        };
        foreach (string label in new[]
        {
            "2023",
            "美国",
            "评分"
        }

        )
        {
            var control = FilterMenu(src, () => ShowList(1)).Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>()).Single(x => Equals(x.Header, label));
            control.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitShelf();
            Log("糯米筛选 " + label + " " + list.Count + " 项 " + list.First().Title);
        }

        var first = list;
        if (first.Select(x => x.FilmId).SequenceEqual(original) || !src.Site.WebCache.ContainsKey("1/1?2023|美国|score") || !src.Site.WebCache["1/1"].Item2.Select(x => x.FilmId).SequenceEqual(original))
            throw new Exception("糯米筛选缓存污染");
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || first.Any(x => x.FilmId == list.First().FilmId) || !src.Site.WebCache.ContainsKey("1/2?2023|美国|score"))
            throw new Exception("糯米筛选翻页异常");
        var film = first.First();
        if (!IndexedNuomi(src.Site, null, Canon(film.Title)).Any(e => e.FilmId == film.FilmId && e.WorkType == "电影"))
            throw new Exception("筛选结果未进入电影片目");
        var menu = FilterMenu(src, () => ShowList(1));
        menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WaitShelf();
        if (page != 1 || src.FilterChoice.Count != 0 || !list.Select(x => x.FilmId).SequenceEqual(original))
            throw new Exception("糯米恢复默认筛选异常");
        if (recent.ContainsKey(stale))
            throw new Exception("旧检索缓存未失效");
        Log("PASS 糯米年份、地区、排序、翻页、缓存检索和重置");
        var saved = list;
        try
        {
            list = await ReadFilm(film);
            var deck = new Deck(this, list.First(), true);
            try
            {
                await deck.Start(true);
                if (deck.Actual != "糯米")
                    throw new Exception("糯米实际来源异常");
                Log("PASS 糯米筛选结果主窗口实播 " + film.Title);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = saved;
        }
    }

    async Task CheckNmStored()
    {
        var site = new Catalog
        {
            Key = "糯米",
            Name = "糯米"
        };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await NmPages(site, CancellationToken.None);
        var records = site.NuomiPages;
        if (records.Count == 0 || records.Count > 5000 || records.Any(x => x.Image != null || x.PlayId != null || x.Url != null || x.Site != site))
            throw new Exception("分类目录未恢复或包含非片目信息");
        var remote = ReadNmMap(site, CachedText(NmMapFile, 43200));
        var ids = new HashSet<string>(remote.Select(x => x.FilmId));
        var film = records.First(x => !ids.Contains(x.FilmId) && x.WorkType == "电影");
        long loaded = timer.ElapsedMilliseconds;
        var fresh = new Catalog
        {
            Key = "糯米",
            Name = "糯米"
        };
        var src = new Source
        {
            Category = "catalogSearch",
            Site = fresh,
            Url = film.Title
        };
        long previewAt = -1;
        Entry previewRow = null;
        timer.Restart();
        var all = await NuomiPage(src, 1, CancellationToken.None, rows =>
        {
            var hit = rows.Single(x => x.FilmId == film.FilmId);
            if (hit.Site != fresh || hit.WorkType != "电影")
                throw new Exception("预览类型错误");
            previewAt = timer.ElapsedMilliseconds;
            previewRow = hit;
            hit.Detail = "不能污染缓存";
        });
        if (previewAt < 0 || !all.Contains(previewRow) || fresh.NuomiPages.Any(x => x.Detail == "不能污染缓存"))
            throw new Exception("糯米重启后片目未保留");
        Log("PASS 糯米分类目录重载 " + records.Count + " 项 " + loaded + "ms，目录外电影 " + film.Title + " 本地首批 " + previewAt + "ms，完成 " + timer.ElapsedMilliseconds + "ms");
        var oldScope = scopeLevels;
        var saved = list;
        var oldSub = sub;
        try
        {
            scopeLevels = new Dictionary<string, int>();
            foreach (var provider in AvailableProviders("", true))
                scopeLevels[ScopeKey(provider)] = provider.Name == "糯米" ? 2 : 0;
            recent.Clear();
            sub = new Source
            {
                Name = film.Title,
                Url = film.Title,
                Category = "all"
            };
            parent = null;
            list = new List<Entry>();
            await SearchAll(sub, 1, ++version);
            var selected = list.Single(x => x.FilmId == film.FilmId && Origin(x) == "糯米");
            Play(selected);
            for (int i = 0; i < 160 && parent == null; i++)
                await Task.Delay(100);
            if (parent == null || !EpisodeGrid || list.First().PlayId == null)
                throw new Exception("糯米重载后选集失败 " + status.Text);
            var deck = new Deck(this, list.First(), true);
            try
            {
                await deck.Start(true);
            }
            finally
            {
                deck.Close();
            }

            Back();
            if (!list.Contains(selected))
                throw new Exception("糯米返回原搜索结果失败");
            Log("PASS 糯米重载后统一检索、重新选集、主窗口播放和返回");
        }
        finally
        {
            scopeLevels = oldScope;
            list = saved;
            sub = oldSub;
            parent = null;
            versions = null;
            recent.Clear();
            Filter();
        }
    }

    // This is a public title list, never a cache of episode URLs or a search history.
    static async Task LoadNmMap(Catalog site, CancellationToken stop)
    {
        if (site.NuomiMapUntil > DateTime.UtcNow)
            return;
        await nmRefresh.WaitAsync(stop);
        try
        {
            if (site.NuomiMapUntil > DateTime.UtcNow)
                return;
            string fresh = CachedText(NmMapFile, 20);
            var saved = ReadNmMap(site, fresh ?? CachedText(NmMapFile, 43200));
            if (fresh != null && saved.Count > 0)
            {
                site.NuomiMap = saved;
                site.NuomiMapUntil = DateTime.UtcNow.AddMinutes(5);
                return;
            }

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(2800);
                try
                {
                    var html = await NuomiHtml("vod-map.html", null, timeout.Token);
                    var titles = ParseNmMap(site, html);
                    stop.ThrowIfCancellationRequested();
                    if (titles.Count > 0)
                    {
                        var merged = MergeNmMap(titles, saved);
                        SaveText(NmMapFile, WriteNmMap(merged));
                        site.NuomiMap = merged;
                        site.NuomiMapUntil = DateTime.UtcNow.AddMinutes(20);
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    stop.ThrowIfCancellationRequested();
                }
                catch (HttpRequestException)
                {
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }

            site.NuomiMap = saved;
            site.NuomiMapUntil = DateTime.UtcNow.AddMinutes(1);
        }
        finally
        {
            nmRefresh.Release();
        }
    }
}
