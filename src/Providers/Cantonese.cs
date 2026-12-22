using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

partial class TV
{
    const string MddRoot = "https://www.mddcloud.com.cn";
    const string MddHint = "埋堆堆官网试看   ·   搜索覆盖精选、电视剧和综艺在列的片目，播放范围由原站决定";
    static bool IsMdd(Catalog site)
    {
        return site != null && site.Key == "mdd-preview";
    }

    static readonly Dictionary<string, string> mddTabs = new Dictionary<string, string>
    {
        {
            "/",
            "精选"
        },
        {
            "/tab/820fb1eaf0f411e78c9a246e967656d2",
            "电视剧"
        },
        {
            "/tab/ff8080816775403b01677d06c9e00d36",
            "综艺"
        }
    };
    static async Task<List<Entry>> MddListing(Catalog site, string path, CancellationToken stop = default(CancellationToken))
    {
        if (!mddTabs.ContainsKey(path))
            throw new IOException("未知的粤迷分类");
        Tuple<DateTime, List<Entry>> cached;
        if (site.WebCache.TryGetValue(path, out cached) && cached.Item1 > DateTime.UtcNow)
            return cached.Item2;
        var html = Encoding.UTF8.GetString(await Get(MddRoot + path, desktop, stop));
        var films = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a title=""([^""]{1,180})""[^>]*href=""/video/([a-f0-9]{32})\.html[^""]*""[^>]*>(.*?)</a>", RegexOptions.Singleline))
        {
            string id = m.Groups[2].Value, inner = m.Groups[3].Value;
            if (!inner.Contains("data-src=") || !seen.Add(id))
                continue;
            var title = RoomText(m.Groups[1].Value);
            var score = Regex.Match(title, @"\s+([0-9]\.[0-9])$");
            if (score.Success)
                title = title.Substring(0, score.Index);
            var cover = WebAttr(inner, "data-src");
            if (!Regex.IsMatch(cover, @"^https?://(?:qiniufile\.mddcloud\.com\.cn/prod/image|(?:live|test)-1254361794\.file\.myqcloud\.com/images)/[\w%./-]+\.(?:png|jpe?g)$", RegexOptions.IgnoreCase))
                cover = null;
            else
                cover = "https://" + new Uri(cover).Host + new Uri(cover).AbsolutePath;
            var status = RoomText(Regex.Match(inner, @"<span[^>]*>([^<]{1,30})</span>").Groups[1].Value);
            films.Add(new Entry { Site = site, FilmId = id, Title = title, Label = site.Name, Image = cover, Detail = "官网试看   " + status + (score.Success ? "   " + score.Groups[1].Value + " 分" : "") });
        }

        if (films.Count == 0)
            throw new IOException("埋堆堆未返回片目");
        site.WebCache[path] = Tuple.Create(DateTime.UtcNow.AddMinutes(10), films);
        return films;
    }

    static async Task<List<Entry>> MddPage(Source src, int p, CancellationToken stop = default(CancellationToken))
    {
        if (p != 1 && src.Category == "catalogSearch")
            return new List<Entry>();
        if (src.Category == "catalogSearch")
        {
            var pages = await Task.WhenAll(mddTabs.Keys.Select(async path =>
            {
                try
                {
                    return await MddListing(src.Site, path, stop);
                }
                catch (Exception)
                {
                    stop.ThrowIfCancellationRequested();
                    return null;
                }
            }));
            if (pages.All(x => x == null))
                throw new IOException("粤迷片目暂不可用");
            var term = Canon(src.Url);
            return pages.Where(x => x != null).SelectMany(x => x).Where(x => Canon(x.Title).Contains(term)).GroupBy(x => x.FilmId).Select(g => g.First().CopyWebRow()).ToList();
        }

        bool home = src.Category == "catalog";
        var all = await MddListing(src.Site, home ? "/" : src.Url, stop);
        src.MoreMdd = p * PosterCount < all.Count;
        var result = all.Skip((p - 1) * PosterCount).Take(PosterCount).ToList();
        if (home)
            foreach (var tab in mddTabs.Where(x => x.Key != "/"))
                result.Add(new Entry { Site = src.Site, TypeId = tab.Key, Title = tab.Value, Label = "分类", Detail = "官网试看" });
        return result;
    }

    static int[] MddNumbers(string html, string path)
    {
        // Restrict episode links to the selected title, including links with a tabUuid.
        string pattern = Regex.Escape(path) + @"\?(?:tabUuid=[0-9a-f]{32}&)?num=(\d{1,5})(?=[\s""'&<]|$)";
        return Regex.Matches(System.Net.WebUtility.HtmlDecode(html), pattern, RegexOptions.IgnoreCase)
            .Cast<Match>().Select(m => Int32.Parse(m.Groups[1].Value))
            .Where(n => n > 0).Distinct().OrderBy(n => n).ToArray();
    }

    static async Task<List<Entry>> MddEpisodes(Entry film, CancellationToken stop)
    {
        if (!Regex.IsMatch(film.FilmId, @"\A[a-f0-9]{32}\z"))
            throw new IOException("片目编号无效");
        var path = "/video/" + film.FilmId + ".html";
        var html = Encoding.UTF8.GetString(await Get(MddRoot + path, desktop, stop, MddRoot + "/"));
        var numbers = MddNumbers(html, path);
        // The site's episode page can carry the directory when the landing page does not.
        if (numbers.Length == 0)
        {
            html = Encoding.UTF8.GetString(await Get(MddRoot + path + "?num=1", desktop, stop, MddRoot + path));
            numbers = MddNumbers(html, path);
        }
        var title = RoomText(Regex.Match(html, @"<title>([^<]+?)第\d*集-埋堆堆").Groups[1].Value);
        var result = numbers.Select(n => new Entry { Site = film.Site, Series = title == "" ? film.Title : title, Title = "第" + n + "集", Label = "官网试看", PlayId = path + "?num=" + n, Detail = "埋堆堆 · 试看范围以官网为准" }).ToList();
        if (result.Count == 0)
            throw new IOException("官网暂未列出可选分集");
        return result;
    }

    async Task CheckMdd()
    {
        const string samplePath = "/video/0123456789abcdef0123456789abcdef.html";
        var fixture = samplePath + "?num=3</li><a href=\"" + samplePath +
            "?tabUuid=abcdef0123456789abcdef0123456789&amp;num=1\">" +
            samplePath + "?num=1</li>/video/other.html?num=2</li>" + samplePath + "?num=123456</li>";
        if (!MddNumbers(fixture, samplePath).SequenceEqual(new[] { 1, 3 }))
            throw new IOException("粤迷分集去重或片目隔离错误");
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(s => IsMdd(s.Site));
        await WaitShelf();
        if (sections.Count != 3 || !section.MoreMdd)
            throw new Exception("粤迷首页分类错误");
        var first = list.First(x => x.FilmId != null);
        TurnPage(1);
        await WaitShelf();
        if (list.Contains(first) || page != 2)
            throw new Exception("粤迷翻页错误");
        SelectSection(sections.Single(s => s.Section == "电视剧"));
        await WaitShelf();
        await Task.Delay(1500);
        Capture(w, "mdd.png");
        // The preview catalogue rotates. Test a title currently on the shelf.
        string sample = first.Title;
        if (Providers(sample, false).Any(s => IsMdd(s.Site)))
            throw new Exception("试看误入换源");
        query.Text = sample;
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        var film = list.First(x => IsMdd(x.Site) && x.FilmId == first.FilmId);
        if (film.Versions != null || !film.Detail.Contains("试看"))
            throw new Exception("试看未单独标明");
        var previous = list;
        Play(film);
        for (int i = 0; i < 220 && parent == null; i++)
            await Task.Delay(100);
        if (parent == null || !EpisodeGrid)
            throw new Exception("粤迷无法打开选集 " + sample + " " + status.Text);
        Log("粤迷 " + list.First().Series + " " + list.Count + " 集");
        await Watch(list.First(), true);
        Back();
        if (activeDeck != null || list != previous || sub == null || sub.Url != sample)
            throw new Exception("粤迷未返回搜索结果");
        Log("PASS 粤迷分类翻页、统一搜索、选集、主窗口 libmpv 试看及返回");
    }
}
