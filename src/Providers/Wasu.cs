using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string WasuRoot = "https://www.wasu.cn";
    const string WasuApi = "https://mcspapp.5g.wasu.tv/bvradio_app/hzhs/";
    const string WasuHint = "花生 · 华数 TV 公开替代   ·   仅列出官网标为免费的分集，播放权限以官网为准";
    static bool Wasu(Catalog site)
    {
        return site != null && site.Key == "wasu";
    }

    static async Task<D> WasuJson(string url, CancellationToken stop)
    {
        var bytes = await Get(url, desktop, stop).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        var json = Json(Encoding.UTF8.GetString(bytes));
        if (Read(json, "code") != "200")
            throw new IOException("华数 TV 暂未返回片目");
        return json;
    }

    static IEnumerable<D> WasuCards(D data)
    {
        foreach (var block in Items(data, "data"))
        {
            foreach (var row in Items(block, "manualList"))
                yield return row;
            foreach (var nested in Items(block, "childModels"))
                foreach (var row in Items(nested, "manualList"))
                    yield return row;
        }
    }

    static bool WasuFree(D item)
    {
        return Read(item, "fee") == "0" && Regex.IsMatch(Read(item, "vodId"), @"\A[1-9]\d{0,11}\z");
    }

    static async Task<List<Entry>> WasuPage(Source src, int page, CancellationToken stop)
    {
        bool search = src.Category == "catalogSearch", home = src.Category == "catalog";
        bool movies = !search && src.Url == "free-movies";
        var mode = home || movies ? "1033" : src.Url;
        if (!search && mode != "1033" && mode != "1034" && mode != "1037")
            throw new IOException("华数 TV 分类无效");
        string url = search ? "https://ups.5g.wasu.tv/rmp-user-suggest/1000101/hzhs/searchServlet?functionName=getServiceAndNewsSearch&keyword=" + Uri.EscapeDataString(src.Url) + "&pageSize=10&page=" + page + "&siteId=1000101" : WasuApi + "recommendServlet?functionName=getRecommond&modeId=" + mode + "&page=1&pageSize=10&siteId=1000101&platform=web";
        var site = src.Site;
        var cacheKey = movies ? url + "#free-movies" : url;
        var all = RecallWeb(site, cacheKey);
        if (all == null)
        {
            var data = await WasuJson(url, stop).ConfigureAwait(false);
            var seen = new HashSet<string>();
            all = new List<Entry>();
            foreach (var row in search ? Items(Field(data, "data"), "videoDataList") : WasuCards(data))
            {
                string id = search ? Read(row, "nodeId") + "," + Read(row, "newsId") : Read(row, "id");
                if (!Regex.IsMatch(id, @"\A96[123],[1-9][0-9]{0,11}\z"))
                    continue;
                if (search && !Items(row, "vodList").Any(WasuFree))
                    continue;
                // Only list free-package movie cards; WasuEpisodes also verifies each video's fee.
                if (movies && (Read(row, "clickType") != "3" || !id.StartsWith("961,") || Read(row, "packageType") != "-1"))
                    continue;
                if (!movies && !search && (Read(row, "clickType") != "4" || id.StartsWith("961,")))
                    continue;
                string title = RoomText(Read(row, "title")), pic = Read(row, "pPic");
                if (title == "" || !seen.Add(id))
                    continue;
                string note = search ? "免费 " + Items(row, "vodList").Count(WasuFree) + " 集" : "查看免费集";
                all.Add(new Entry { Site = site, FilmId = id, Title = title, Label = site.Name, Year = YearOf(Read(row, "yearTag")), Detail = RoomText(Read(row, "episodeDesc")) + "  ·  " + note, Image = pic.StartsWith("https://mcsppic.5g.wasu.tv/cms/") ? pic : null });
            }

            if (!search && all.Count == 0)
                throw new IOException("华数 TV 未返回推荐片目");
            SaveWeb(site, cacheKey, all);
        }

        if (search)
            return all;
        src.MoreWasu = page * PosterCount < all.Count;
        var result = all.Skip((page - 1) * PosterCount).Take(PosterCount).ToList();
        if (home)
        {
            result.Add(new Entry { Site = site, TypeId = "free-movies", Title = "免费电影", Label = "分类", Detail = site.Name });
            result.Add(new Entry { Site = site, TypeId = "1034", Title = "电视剧", Label = "分类", Detail = site.Name });
            result.Add(new Entry { Site = site, TypeId = "1037", Title = "少儿", Label = "分类", Detail = site.Name });
        }

        return result;
    }

    static async Task<List<Entry>> WasuEpisodes(Entry film, CancellationToken stop)
    {
        if (!Regex.IsMatch(film.FilmId ?? "", @"\A96[123],[1-9][0-9]{0,11}\z"))
            throw new IOException("无效华数编号");
        string[] ids = film.FilmId.Split(',');
        var data = Field(await WasuJson(WasuApi + "newsServlet?functionName=getCurrentNews&newsId=" + ids[1] + "&nodeId=" + ids[0], stop).ConfigureAwait(false), "data");
        var title = RoomText(Read(data, "title"));
        var year = YearOf(Read(data, "yearTag"));
        if (Read(data, "newsId") != ids[1] || Read(data, "nodeId") != ids[0] || Canon(title) != Canon(film.Title) || !SameYear(film.Year, year))
            throw new IOException("华数 TV 返回的节目与片目不一致");
        bool movie = ids[0] == "961";
        var rows = new List<Entry>();
        // The official player enforces media permissions. The catalogue may omit isDrm.
        foreach (var row in Items(data, "vodList").Where(WasuFree))
        {
            int number, seconds;
            if (!Int32.TryParse(Read(row, "second"), out seconds) || seconds <= 0)
                continue;
            if (!Int32.TryParse(Read(row, "episode"), out number) || number < 1)
            {
                if (!movie)
                    continue;
                number = 1;
            }

            rows.Add(new Entry { Site = film.Site, Title = movie ? "正片" : "第" + number + "集", Series = title, Label = "华数官网", Year = year, Detail = "官网免费   ·   " + title, OfficialSeconds = seconds, PlayId = (movie ? "/movie-detail/" : "/teleplay-detail/") + ids[0] + "/" + ids[1] + (movie ? "" : "/" + Read(row, "vodId")) });
        }

        if (rows.Count == 0)
            throw new IOException("华数 TV 暂无公开免费分集");
        return rows.GroupBy(e => e.PlayId).Select(g => g.First()).ToList();
    }

    async Task CheckWasu()
    {
        ChangeTab(true);
        var provider = nav.Items.Cast<Source>().Single(x => Wasu(x.Site));
        nav.SelectedItem = provider;
        await WaitShelf();
        if (sections.Count != 4 || list.Count == 0)
            throw new Exception("华数推荐页错误 " + status.Text);
        SelectSection(sections.Single(x => x.Section == "免费电影"));
        await WaitShelf();
        if (list.Any(f => !f.FilmId.StartsWith("961,")))
            throw new IOException("华数电影分类混入非电影");
        var movies = await WasuEpisodes(list.First(), CancellationToken.None);
        Log("华数免费电影 " + list.Count + " 部，首部 " + movies.First().Series);
        SelectSection(sections.Single(x => x.Section == "少儿"));
        await WaitShelf();
        if (list.Count == 0 || !section.MoreWasu)
            throw new Exception("华数分类错误 " + status.Text);
        var first = list.First().FilmId;
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.Count == 0 || first == list.First().FilmId)
            throw new Exception("华数翻页错误");
        await Task.Delay(2100);
        Capture(w, "wasu.png");
        const string title = "蓝猫健康特攻队";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var hits = await NativePage(new Source { Site = provider.Site, Category = "catalogSearch", Url = "蓝猫" }, 1);
        Log("华数 搜索 " + hits.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        if (!hits.Any(x => x.Title == title))
            throw new IOException("华数未返回测试片目");
        query.Text = "蓝猫";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        var previous = list;
        var film = list.SelectMany(x => x.Versions ?? new[] { x }).First(x => x.Site == provider.Site && x.Title == title);
        if (!Providers(title, false).Any(x => Wasu(x.Site)))
            throw new Exception("华数换源配置错误");
        timer.Restart();
        Play(film);
        for (int i = 0; i < 180 && parent == null; i++)
            await Task.Delay(100);
        if (parent != previous || !EpisodeGrid || list.First().Site != provider.Site)
            throw new IOException("华数选集未打开 " + status.Text);
        Log("华数 " + title + " 免费分集 " + list.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        if (list.Any(x => x.OfficialSeconds <= 0) || WasuFree(new D { { "fee", 1 }, { "vodId", "123" } }) || WasuFree(new D { { "vodId", "123" } }))
            throw new Exception("应排除收费和权限未知的分集");
        await Watch(list.Single(x => x.Title == "第2集"), true);
        Back();
        if (activeDeck != null || list != previous || sub == null || sub.Url != "蓝猫")
            throw new IOException("华数未返回原搜索页");
        Log("PASS 华数分类、翻页、统一搜索、免费分集和主窗口 libmpv 实播及返回");
    }

    async Task CheckWasuRoute()
    {
        var original = sources;
        try
        {
            var provider = sources.Single(x => Wasu(x.Site));
            const string title = "带刀女捕快";
            sub = new Source
            {
                Category = "all",
                Name = title,
                Url = title
            };
            loading = true;
            await SearchAll(sub, 1, ++version);
            var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => Canon(x.Title) == title).ToList();
            Log("华数同名 " + String.Join("、", hits.Select(x => Origin(x) + x.Year)));
            var episodes = await ReadFilm(hits.Single(x => Wasu(x.Site)));
            var target = episodes.First(x => EpisodeKey(x.Title) == EpisodeKey("1"));
            Entry start = null;
            foreach (var match in hits.Where(x => x.Site != null && !Wasu(x.Site) && SameYear(x.Year, target.Year)).OrderByDescending(x => Origin(x) == "光影"))
            {
                try
                {
                    start = (await ReadFilm(match)).FirstOrDefault(x => MatchEpisode(x, target));
                }
                catch (IOException)
                {
                    continue;
                }

                if (start != null)
                    break;
            }

            if (start == null)
                throw new IOException("未找到同年份同集的测试来源");
            start.PlayId = "forced-failure";
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                provider
            };
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true);
                if (deck.Actual != provider.Name)
                    throw new IOException("未切换到华数");
                Log("PASS " + Origin(start) + " -> " + deck.Actual + " " + title + " 第1集");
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
