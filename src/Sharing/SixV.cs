using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;

partial class TV
{
    const string SixRoot = "https://www.xb6v.com";
    const string SixKey = "sixv";
    static readonly TimeSpan sixTimeout = TimeSpan.FromSeconds(1);
    static string SixText(string s)
    {
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", "")), @"\s+", " ").Trim();
    }

    static List<Entry> SixList(Catalog site, string html, bool home)
    {
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        if (home)
        {
            foreach (Match m in Regex.Matches(html, @"<option\s+value=""(/[a-z]+/)"">([^<]+)</option>", RegexOptions.IgnoreCase, sixTimeout))
            {
                if (seen.Add(m.Groups[1].Value))
                    rows.Add(new Entry { Site = site, TypeId = m.Groups[1].Value, Title = SixText(m.Groups[2].Value), Label = "分类", Detail = site.Name });
            }
        }

        // The site highlights search terms with markup inside title attributes.
        var posters = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(html, @"<a href=""(/[a-z0-9/]+\.html)"" class=""zoom""[\s\S]{0,512}?<img src=""(https://www\.66tutup\.com/[a-z0-9/._-]+)""", RegexOptions.IgnoreCase, sixTimeout))
            posters[m.Groups[1].Value] = m.Groups[2].Value;
        foreach (Match m in Regex.Matches(html, @"<h2>\s*<a href=""(/[a-z0-9/]+/\d+\.html)""[^""]*""bookmark""\s+title=""([^""]+)""", RegexOptions.IgnoreCase, sixTimeout))
        {
            string id = m.Groups[1].Value, title = SixText(m.Groups[2].Value), image;
            if (!seen.Add(id) || title == "")
                continue;
            posters.TryGetValue(id, out image);
            rows.Add(new Entry { Site = site, FilmId = id, Title = title, Label = site.Name, Detail = "资源链接", Image = image });
        }

        return rows;
    }

    internal sealed class SixCache
    {
        public readonly Dictionary<string, SixCursor> Pages = new Dictionary<string, SixCursor>();
        public readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        public DateTime Retry, LastSearch;
    }

    sealed class SixWait : Exception
    {
        public SixWait(DateTime retry) : base("新6V 限制搜索频率，请在 " + retry.ToLocalTime().ToString("HH:mm:ss") + " 后重试")
        {
        }
    }

    internal sealed class SixCursor
    {
        public List<Entry> First;
        public string Id;
        public int Last;
        public DateTime Until;
    }

    // Read only the numeric cursor and page numbers. Never follow an arbitrary result link.
    static SixCursor SixPagination(string html, string word, int page, string expected = null)
    {
        var result = new SixCursor
        {
            Last = page,
            Until = DateTime.UtcNow.AddMinutes(3)
        };
        var nav = Regex.Match(html, @"<div\s+class=['""]pagination['""]>([\s\S]{0,32768}?)</div>", RegexOptions.IgnoreCase, sixTimeout);
        if (!nav.Success)
        {
            if (page > 1)
                throw new System.IO.IOException("新6V 搜索页已失效");
            return result;
        }

        var block = WebUtility.HtmlDecode(nav.Groups[1].Value);
        if (page > 1)
        {
            var title = Regex.Match(html, @"<meta\s+name=""keywords""\s+content=""高级搜索\s+([^""]+)""", RegexOptions.IgnoreCase, sixTimeout);
            if (!String.Equals(WebUtility.HtmlDecode(title.Groups[1].Value).Trim(), word, StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(block, @"</a>\s*<b>" + page + @"</b>", RegexOptions.IgnoreCase, sixTimeout))
                throw new System.IO.IOException("新6V 返回了不同的搜索词或页码");
        }

        foreach (Match m in Regex.Matches(block, @"<a\s+href=['""]/e/search/result/index\.php\?page=([0-9]{1,4})&searchid=([1-9][0-9]{0,14})['""]", RegexOptions.IgnoreCase, sixTimeout))
        {
            string id = m.Groups[2].Value;
            if ((expected != null && expected != id) || (result.Id != null && result.Id != id))
                throw new System.IO.IOException("新6V 搜索编号不一致");
            result.Id = id;
            result.Last = Math.Max(result.Last, Int32.Parse(m.Groups[1].Value) + 1);
        }

        if (page > 1 && result.Id == null)
            throw new System.IO.IOException("新6V 搜索编号缺失");
        return result;
    }

    static int SixInterval(string html)
    {
        var match = Regex.Match(html, @"搜索时间间隔为\s*([1-9][0-9]{0,3})\s*秒", RegexOptions.None, sixTimeout);
        return match.Success ? Int32.Parse(match.Groups[1].Value) : 0;
    }

    static async Task<SixCursor> SixStart(Source src, CancellationToken stop)
    {
        var state = src.Site.SixSearch ?? (src.Site.SixSearch = new SixCache());
        await state.Gate.WaitAsync(stop);
        try
        {
            SixCursor cached;
            if (state.Pages.TryGetValue(src.Url, out cached) && cached.Until > DateTime.UtcNow)
                return cached;
            if (state.Retry > DateTime.UtcNow)
                throw new SixWait(state.Retry);
            string html;
            using (var request = new HttpRequestMessage(HttpMethod.Post, SixRoot + "/e/search/so.php"))
            {
                request.Headers.ExpectContinue = false;
                request.Headers.Add("User-Agent", desktop);
                request.Headers.Referrer = new Uri(SixRoot);
                request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { { "show", "title" }, { "tempid", "1" }, { "tbname", "article" }, { "mid", "1" }, { "dopost", "search" }, { "keyboard", src.Url }, { "submit", "" } });
                using (var response = await http.SendAsync(request, stop))
                {
                    response.EnsureSuccessStatusCode();
                    html = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
                }
            }

            stop.ThrowIfCancellationRequested();
            int delay = SixInterval(html);
            if (delay > 0)
            {
                var until = state.LastSearch.AddSeconds(delay);
                state.Retry = until > DateTime.UtcNow ? until : DateTime.UtcNow.AddSeconds(delay);
                throw new SixWait(state.Retry);
            }

            if (html.Contains("信息提示") && !html.Contains("没有搜索到"))
                throw new System.IO.IOException("新6V 未返回搜索结果页");
            var info = SixPagination(html, src.Url, 1);
            info.First = SixList(src.Site, html, false);
            foreach (var film in info.First)
                film.LastPage = info.Last;
            state.LastSearch = DateTime.UtcNow;
            if (state.Pages.Count >= 12)
                state.Pages.Remove(state.Pages.OrderBy(x => x.Value.Until).First().Key);
            state.Pages[src.Url] = info;
            return info;
        }
        finally
        {
            state.Gate.Release();
        }
    }

    static async Task<List<Entry>> SixPage(Source src, int page, CancellationToken stop = default(CancellationToken))
    {
        if (page < 1 || page > 9999)
            throw new ArgumentOutOfRangeException("page");
        string html;
        if (src.Category == "catalogSearch")
        {
            stop.ThrowIfCancellationRequested();
            var cursor = await SixStart(src, stop);
            if (page == 1)
                return cursor.First.Select(x => x.CopyWebRow()).ToList();
            if (cursor.Id == null || cursor.Last < page)
                return new List<Entry>();
            var url = SixRoot + "/e/search/result/index.php?page=" + (page - 1) + "&searchid=" + cursor.Id;
            html = Encoding.UTF8.GetString(await Get(url, desktop, stop, SixRoot + "/"));
            stop.ThrowIfCancellationRequested();
            var info = SixPagination(html, src.Url, page, cursor.Id);
            var hits = SixList(src.Site, html, false);
            foreach (var film in hits)
                film.LastPage = info.Last;
            return hits;
        }
        else
        {
            var path = src.Category == "catalog" ? "/" : src.Url;
            if (!Regex.IsMatch(path, @"^/(?:[a-z]+/)?$"))
                throw new Exception("新6V 分类地址无效");
            html = Encoding.UTF8.GetString(await Get(SixRoot + path + (page == 1 ? "" : "index_" + page + ".html"), desktop, stop));
        }

        return SixList(src.Site, html, src.Category == "catalog");
    }

    static List<Entry> SixLinks(Entry film, string html)
    {
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a\b[^>]*?\bhref=['""]([^'""]+)['""][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, sixTimeout))
        {
            var link = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (link.Length > 4096 || Regex.IsMatch(link, @"[\x00-\x1f]") || !seen.Add(link))
                continue;
            string kind;
            if (Regex.IsMatch(link, @"\Amagnet:\?xt=urn:btih:(?:[A-F0-9]{40}|[A-Z2-7]{32})(?:&[^#\s]*)?\z", RegexOptions.IgnoreCase))
                kind = "磁力";
            else if (Regex.IsMatch(link, @"\Aed2k://\|file\|[^|]+\|\d+\|[a-fA-F0-9]{32}\|/\z"))
                kind = "电驴";
            else if (ShareUrl("mmshare://" + link) != null)
                kind = "网盘";
            else
                continue;
            var title = SixText(m.Groups[2].Value);
            if (title == "" || title.Contains("://") || title.StartsWith("magnet:"))
                title = film.Title;
            result.Add(new Entry { Site = film.Site, Label = kind, Title = title, Detail = "新6V  ·  点击复制链接", ShareLink = link });
        }

        return result;
    }

    static async Task<List<Entry>> SixDetail(Entry film)
    {
        if (!Regex.IsMatch(film.FilmId, @"\A/[a-z0-9/]+/\d+\.html\z"))
            throw new Exception("新6V 详情地址无效");
        return SixLinks(film, Encoding.UTF8.GetString(await Get(SixRoot + film.FilmId, desktop)));
    }

    static async Task<int> ProbeSix()
    {
        var site = new Catalog
        {
            Key = SixKey,
            Name = "新6V",
            Cloud = true
        };
        try
        {
            var hits = await SixPage(new Source { Site = site, Category = "catalogSearch", Url = "星际穿越" }, 1);
            var film = hits.FirstOrDefault(x => x.Title.StartsWith("星际穿越"));
            if (film == null)
                return 2;
            var links = await SixDetail(film);
            if (!links.Any(x => x.Label == "磁力"))
                return 3;
            return 0;
        }
        catch (TaskCanceledException)
        {
            return 4;
        }
        catch (Exception)
        {
            return 5;
        }
    }

    async Task CheckSixPages()
    {
        const string term = "唐";
        var site = cloudSites.Single(x => x.Key == SixKey);
        var prior = cloudSites;
        var levels = scopeLevels;
        try
        {
            if (SixInterval("系统限制的搜索时间间隔为 60 秒,请稍后再搜索") != 60 || SixInterval("影片时长 60 秒") != 0)
                throw new Exception("限频识别错误");
            var fake = "<div class='pagination'><a href=\"https://bad.example/e/search/result/index.php?page=4&amp;searchid=123\">5</a></div>";
            if (SixPagination(fake, term, 1).Id != null)
                throw new Exception("接受了站外分页");
            bool refused = false;
            try
            {
                SixPagination("<meta name=\"keywords\" content=\"高级搜索 其他\"><div class='pagination'><a href=\"/e/search/result/index.php?page=0&amp;searchid=123\">1</a><b>2</b></div>", term, 2, "123");
            }
            catch (System.IO.IOException)
            {
                refused = true;
            }

            if (!refused)
                throw new Exception("未拒绝不同关键词");
            ChangeTab(true);
            recent.Clear();
            parent = null;
            scopeLevels = new Dictionary<string, int>(levels);
            scopeLevels.Remove(SeedOptIn);
            cloudSites = new[]
            {
                site
            };
            sub = new Source
            {
                Category = "all",
                Name = term,
                Url = term,
                Section = "cloud"
            };
            ShowList(1);
            await WaitShelf();
            var cursor = site.SixSearch.Pages[term];
            if (cursor.Last < 2 || list.Count == 0)
                throw new Exception("新6V 未返回分页 " + status.Text);
            var memory = site.SixSearch;
            var savedRetry = memory.Retry;
            try
            {
                memory.Retry = DateTime.UtcNow.AddMinutes(1);
                var again = await SixPage(new Source { Site = site, Category = "catalogSearch", Url = term }, 1);
                if (again.Count != list.Count || again[0] == list[0] || again[0].Detail != cursor.First[0].Detail)
                    throw new Exception("复用搜索结果时污染首页");
                bool gated = false;
                try
                {
                    await SixPage(new Source { Site = site, Category = "catalogSearch", Url = "不同搜索词" }, 1);
                }
                catch (SixWait)
                {
                    gated = true;
                }

                if (!gated)
                    throw new Exception("未阻止重复提交");
            }
            finally
            {
                memory.Retry = savedRetry;
            }

            var ids = new HashSet<string>();
            for (int n = 1; n <= Math.Min(cursor.Last, 10); n++)
            {
                if (n > 1)
                {
                    TurnPage(1);
                    await WaitShelf();
                }

                if (page != n || list.Count == 0 || list.Any(x => x.Site != site || x.PlayId != null || !ids.Add(x.FilmId)) || Find<System.Windows.Controls.Button>("next").IsEnabled != (n < cursor.Last) || site.SixSearch.Pages[term] != cursor)
                    throw new Exception("新6V 重复页、空页或翻页按钮错误 " + n + " " + status.Text);
                Log("新6V 第 " + n + " / " + cursor.Last + " 页 " + list.Count + " 项");
                if (n == 2)
                {
                    var priorPage = list;
                    var film = list.First();
                    rows.SelectedItem = film;
                    await OpenShare(film, ++playing, version);
                    if (parent != priorPage || list.Count == 0 || list.Any(e => e.PlayId != null || e.Url != null || e.ShareLink == null))
                        throw new Exception("第二页详情失败");
                    Back();
                    if (page != 2 || list != priorPage || rows.SelectedItem != film)
                        throw new Exception("第二页返回位置错误");
                }
            }

            int from = page;
            TurnPage(-1);
            await WaitShelf();
            if (page != from - 1 || !status.Text.Contains("本地缓存"))
                throw new Exception("未复用上一页");
            Log("PASS 新6V 搜索 " + ids.Count + " 项，页码、去重、第二页详情、选中位置、末页及缓存返回");
        }
        finally
        {
            cloudSites = prior;
            scopeLevels = levels;
            recent.Clear();
            sub = null;
            parent = null;
        }
    }

    async Task CheckSix()
    {
        var src = sources.Single(s => s.Site != null && s.Site.Key == SixKey);
        if (Providers("测试", true).Any(x => x.Site == src.Site) || !cloudSites.Contains(src.Site))
            throw new Exception("资源搜索范围错误");
        var homeRows = await SixPage(src, 1);
        var category = homeRows.First(x => x.TypeId != null);
        var second = await SixPage(new Source { Site = src.Site, Category = "catalogCategory", Url = category.TypeId }, 2);
        Log("新6V 分类 " + homeRows.Count(x => x.TypeId != null) + " 推荐 " + homeRows.Count(x => x.FilmId != null) + " " + category.Title + "第 2 页 " + second.Count);
        if (second.Count == 0 || !homeRows.Any(x => x.FilmId != null))
            throw new Exception("新6V 列表不完整");
        Log("新6V 正在检索");
        var hits = await NativePage(new Source { Site = src.Site, Url = "星际穿越", Category = "catalogSearch" }, 1);
        Log("新6V 检索返回 " + hits.Count + " 项，正在读取详情");
        var film = hits.First(x => x.Title.StartsWith("星际穿越"));
        var links = await ShareRows(film);
        if (!links.Any(x => x.Label == "磁力") || links.Any(x => x.PlayId != null || x.Url != null))
            throw new Exception("新6V 资源识别失败");
        Log("PASS 新6V 检索 " + hits.Count + " 项，首项 " + String.Join("、", links.GroupBy(x => x.Label).Select(g => g.Key + g.Count())));
    }
}
