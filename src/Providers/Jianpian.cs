using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string JpKey = "jianpian";
    const string JpRoot = "https://fan123.zxfmj.com";
    static bool Jianpian(Catalog site)
    {
        return site != null && site.Key == JpKey;
    }

    static string JpYear(D item)
    {
        var direct = YearOf(Read(item, "year"));
        if (direct != "")
            return direct;
        var years = Items(item, "years").Select(x => YearOf(Read(x, "year"))).Where(x => x != "").Distinct().Take(2).ToArray();
        return years.Length == 1 ? years[0] : "";
    }

    static async Task<D> JpRequest(string path, CancellationToken stop)
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            timeout.CancelAfter(10000);
            var bytes = await Get(JpRoot + path, desktop, timeout.Token).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            var doc = Json(Encoding.UTF8.GetString(bytes));
            if (Read(doc, "code") != "1" || !doc.ContainsKey("data"))
                throw new IOException("荐片未返回可用数据");
            return doc;
        }
    }

    static async Task<List<Entry>> JpPage(Source src, int page, CancellationToken stop)
    {
        bool home = src.Category == "catalog", search = src.Category == "catalogSearch";
        string category = home ? "0" : src.Url;
        if (!home && !search && !Regex.IsMatch(category ?? "", @"\A[1-4]\z"))
            throw new IOException("荐片分类无效");
        var path = search ? "/api/v2/search/videoV2?key=" + Uri.EscapeDataString(src.Url) + "&category_id=88&page=" + page + "&pageSize=20" : "/api/crumb/list?fcate_pid=" + category + "&area=0&year=0&type=0&sort=hot&page=" + page + "&category_id=";
        var site = src.Site;
        stop.ThrowIfCancellationRequested();
        var cached = home ? null : RecallWeb(site, path);
        if (cached != null)
            return cached;
        var doc = await JpRequest(path, stop).ConfigureAwait(false);
        var rows = new List<Entry>();
        var ids = new HashSet<string>();
        foreach (var item in Items(doc, "data"))
        {
            var id = Read(item, "id");
            string title = RoomText(Read(item, "title")), pic = Read(item, search ? "thumbnail" : "path");
            if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,11}\z") || title == "" || !ids.Add(id))
                continue;
            // The short-video collection uses a different ID namespace.
            if (pic.IndexOf("/upload/short", StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            if (pic.StartsWith("/r2_test/upload/video/", StringComparison.Ordinal))
                pic = pic.Substring(8);
            var poster = Regex.IsMatch(pic, @"\A/upload/video/[a-zA-Z0-9_/-]+\.(?:jpeg|jpg|webp|png)\z", RegexOptions.IgnoreCase) ? "https://img.cqkgy.com" + pic : null;
            var score = Read(item, "score");
            rows.Add(new Entry { Site = site, Title = title, FilmId = id, Image = poster, Year = JpYear(item), Label = site.Name, Detail = (search ? "多线" : RoomText(Read(item, "mask"))) + (Regex.IsMatch(score, @"^[1-9](?:\.\d)?$") ? "   " + score + " 分" : "") });
        }

        if (home)
        {
            if (rows.Count == 0)
                throw new IOException("荐片未返回推荐片目");
            int i = 0;
            foreach (var label in new[]
            {
                "电影",
                "电视剧",
                "动漫",
                "综艺"
            }

            )
                rows.Add(new Entry { Site = site, TypeId = (++i).ToString(), Title = label, Label = "分类", Detail = site.Name });
            return rows;
        }

        return SaveWeb(site, path, rows);
    }

    static async Task<List<Entry>> JpEpisodes(Entry film, CancellationToken stop)
    {
        if (!Regex.IsMatch(film.FilmId ?? "", @"\A[1-9][0-9]{0,11}\z"))
            throw new IOException("荐片编号无效");
        var row = Field(await JpRequest("/api/video/detailv2?id=" + film.FilmId, stop).ConfigureAwait(false), "data");
        string title = RoomText(Read(row, "title")), year = JpYear(row);
        if (Read(row, "id") != film.FilmId || Canon(title) != Canon(film.Title) || !SameYear(year, film.Year))
            throw new IOException("荐片详情与所选片目不一致");
        var result = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Items(row, "source_list_source"))
        {
            string flag = RoomText(Read(line, "name"));
            if (flag == "" || flag == "LIVE")
                continue;
            foreach (var item in Items(line, "source_list"))
            {
                var url = Read(item, "url").Trim();
                if (!Hls(url) || !seen.Add(url))
                    continue;
                var name = RoomText(Read(item, "source_name"));
                if (name == "")
                    name = RoomText(Read(item, "weight"));
                if (name == "")
                    name = "正片";
                result.Add(new Entry { Site = film.Site, Title = name, Series = title, Year = year, Label = flag, Detail = title + "   ·   " + flag, PlayId = url });
            }
        }

        if (result.Count == 0)
            throw new IOException("荐片没有提供可直接播放的 HLS 线路");
        // Preserve episode order inside each line. Try the verified public HLS lines first.
        var preferred = new[]
        {
            "高清线路2",
            "高清线路4",
            "高清线路3"
        };
        return result.OrderBy(x =>
        {
            int i = Array.IndexOf(preferred, x.Label);
            if (i >= 0)
                return i;
            return x.Label.Contains("VIP") || x.Label == "LZ线路" ? 4 : 3;
        }).ToList();
    }

    static async Task CheckLongLineup()
    {
        if (JpYear(Json("{'years':[{'year':'2023'}]}")) != "2023" || JpYear(Json("{'years':[{'year':'2023'},{'year':'2024'}]}")) != "" || JpYear(Json("{'year':'2025','years':[]}")) != "2025")
            throw new IOException("荐片年份识别错误");
        var site = new Catalog
        {
            Key = JpKey,
            Name = "荐片"
        };
        var rows = Enumerable.Range(1, 15).Select(i => new Entry { Site = site, PlayId = "https://example.org/" + i + ".m3u8", Label = "线路" + i, Series = "样例", Title = "第01集", Year = "2023" }).ToArray();
        var initial = rows[0];
        var nm = new Entry
        {
            Site = new Catalog
            {
                Key = "糯米"
            },
            FilmId = "1234"
        };
        if (!KnownNativeFilm(nm) || !KnownNativeFilm(new Entry { Site = site, FilmId = "89" }) || KnownNativeFilm(new Entry { Site = site, FilmId = "../89" }))
            throw new IOException("多线片库编号范围错误");
        var fetched = new HashSet<string>();
        int current = 0, peak = 0;
        var pick = await FindManifest(initial, rows, new HashSet<string> { PlaybackKey(initial) }, async (ep, token) =>
        {
            fetched.Add(ep.Label);
            peak = Math.Max(peak, ++current);
            try
            {
                await Task.Delay(ep == rows[1] ? Timeout.Infinite : 10, token);
                return Encoding.UTF8.GetBytes(ep == rows.Last() ? "#EXTM3U\n#EXTINF:5,\n1.ts" : "<html>404</html>");
            }
            finally
            {
                current--;
            }
        }, CancellationToken.None, () => false);
        await Task.Yield();
        if (pick != rows.Last() || fetched.Count != 14 || peak != 4 || current != 0 || fetched.Contains(initial.Label))
            throw new IOException("多线清单未选中末条、限流错误或慢请求未取消");
        Log("PASS 15 条同集线路命中末条，跳过失败地址、取消慢请求、并发上限 4");
    }

    async Task CheckJpNative()
    {
        var old = list;
        bool enabled = autoSwitch;
        try
        {
            autoSwitch = true;
            var site = sources.Single(x => Jianpian(x.Site)).Site;
            var hits = await NativePage(new Source { Site = site, Category = "catalogSearch", Url = "仙逆" }, 1);
            var film = hits.First(x => x.Title == "仙逆" && x.Year == "2023");
            list = await ReadFilm(film);
            var first = list.First(x => EpisodeKey(x.Title) == EpisodeKey("1"));
            int count = list.Count(x => NativeHls(x) && MatchEpisode(first, x));
            if (count < 6)
                throw new IOException("荐片同集线路不足");
            first.PlayId = "forced-failure";
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true, true);
                deck.AssertJpSelection(first);
                Log("PASS 荐片 仙逆 同集 " + count + " 条线路，模拟首选失败，Windows 原生播放和队列");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = old;
            autoSwitch = enabled;
        }
    }

    partial class Deck
    {
        public void AssertJpSelection(Entry first)
        {
            AssertFrames();
            var active = queue[current];
            if (active.Site != first.Site || active.Label == first.Label || !MatchEpisode(first, active) || episodes.SelectedItem != active || !queue.SequenceEqual(pool.Where(x => x.Site == active.Site && x.Label == active.Label)))
                throw new IOException("荐片同集或队列未跟随线路切换");
        }
    }

    async Task CheckJp()
    {
        var original = sources;
        var jp = original.Single(x => Jianpian(x.Site));
        ChangeTab(true);
        nav.SelectedItem = jp;
        await WaitShelf();
        if (sections.Count != 5 || !list.Any(x => x.FilmId != null))
            throw new IOException("荐片首页未加载");
        SelectSection(sections.Single(x => x.Section == "动漫"));
        await WaitShelf();
        var ids = list.Select(x => x.FilmId).ToArray();
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.Count == 0 || ids.SequenceEqual(list.Select(x => x.FilmId)))
            throw new IOException("荐片分类翻页失败");
        await Task.Delay(4200);
        Capture(w, "jianpian.png");
        Log("PASS 荐片推荐、分类和动漫翻页 " + ids.Length + " / " + list.Count);
        const string title = "仙逆";
        try
        {
            sub = new Source
            {
                Category = "all",
                Name = title,
                Url = title
            };
            loading = true;
            await SearchAll(sub, 1, ++version);
            var hits = list.SelectMany(f => f.Versions ?? new[] { f }).Where(f => f.Title == title).ToList();
            Log("统一搜索 " + String.Join("、", hits.Select(Origin)));
            var film = hits.First(x => x.Site == jp.Site);
            var choices = await ReadFilm(film);
            if (choices.Select(x => x.PlayId).Distinct().Count() != choices.Count || choices.Any(x => !NativeHls(x)))
                throw new IOException("荐片原生线路校验失败");
            var first = choices.First();
            Log("荐片 " + choices.Select(x => x.Label).Distinct().Count() + " 条独立线路，首线路 " + choices.Count(x => x.Label == first.Label) + " 集");
            var other = hits.First(x => Origin(x) == "光影");
            var start = (await ReadFilm(other)).First(e => EpisodeKey(e.Title) == EpisodeKey("1"));
            if (!MatchEpisode(start, first))
                throw new IOException("同集校验失败");
            start.PlayId = "forced-failure";
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                jp
            };
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true);
                if (deck.Actual != "荐片")
                    throw new IOException("未切换到荐片");
                Log("PASS 光影 -> 荐片 仙逆 第1集 主窗口换源");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = original;
            sub = null;
        }
    }
}
