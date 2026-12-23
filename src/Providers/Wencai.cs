using System;
using Microsoft.Web.WebView2.Core;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    const string WcRoot = "https://www.hellorlgzf7sn.com";
    static bool Wencai(Catalog site)
    {
        return site != null && site.Key == "jpys-web";
    }

    static readonly string[] wcTypes =
    {
        "1",
        "2",
        "3",
        "4",
        "88"
    };
    static readonly string[] wcNames =
    {
        "电影",
        "电视剧",
        "综艺",
        "动漫",
        "短剧"
    };
    static Task<string> WcText(string path, CancellationToken stop)
    {
        return FetchWebText(WcRoot + path, "文采", stop);
    }

    static string WcImage(string url)
    {
        return Regex.IsMatch(url ?? "", @"\Ahttps://obs\.3688baihuo\.com/upload/(?:movie|vod)/[a-zA-Z0-9_./-]+\.(?:webp|jpg|jpeg|png)\z") ? url : null;
    }

    List<Entry> WcCards(Catalog site, string html, int page)
    {
        // Only immutable shared chunks from the site's public catalogue. No episode preselection.
        wcChunks = Regex.Matches(html, @"<script src=""(/_next/static/chunks/[a-z0-9-]{1,90}\.js)""")
            .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().Take(36).ToArray();
        // Card links define membership. The initial HTML shows a placeholder until hydration.
        // Read only the corresponding public poster metadata, never evaluate page scripts.
        var posters = new Dictionary<string, string>();
        string plain = html.Replace("\\\"", "\"");
        foreach (Match m in Regex.Matches(plain, @"""vodId"":([0-9]{1,11}),[^{}]{1,1000}?""vodPic"":""([^""]{1,512})"""))
            posters[m.Groups[1].Value] = WcImage(m.Groups[2].Value);
        int last;
        if (!Int32.TryParse(Regex.Match(plain, @"""totalPage"":(\d{1,6})").Groups[1].Value, out last))
            last = page;
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a class=""content-card"" href=""/detail/([0-9]{1,11})"">"))
        {
            string id = m.Groups[1].Value;
            int end = html.IndexOf("</a>", m.Index, StringComparison.Ordinal);
            if (end <= m.Index || end - m.Index > 45000 || !seen.Add(id))
                continue;
            string block = html.Substring(m.Index, end - m.Index);
            string name = WebAttr(block, "alt").Trim();
            if (name.Length == 0 || name.Length > 200)
                continue;
            string year = Regex.Match(block, @"上映时间：(?:<!-- -->)?((?:19|20)\d{2})").Groups[1].Value;
            string remarks = Regex.Match(block, @"class=""remarks"">([^<]{1,50})").Groups[1].Value;
            string pic;
            posters.TryGetValue(id, out pic);
            rows.Add(new Entry { Site = site, FilmId = id, Title = name, Image = pic, Year = year, Label = site.Name, Detail = remarks + "  " + year, LastPage = last });
        }

        return rows;
    }

    // Search pagination is an in-page control, while categories have ordinary page links.
    async Task<List<Entry>> WcSearchPage(Catalog site, string path, int page, CancellationToken stop)
    {
        var parser = new SiteParser(this);
        try
        {
            await parser.Start(WcRoot);
            stop.ThrowIfCancellationRequested();
            var web = parser.web;
            web.CoreWebView2.Navigate(WcRoot + path);
            for (int i = 0; i < 75; i++)
            {
                await Task.Delay(160, stop);
                string data = await web.ExecuteScriptAsync(@"(()=>{
     const page=" + page + @",nav=document.querySelector('.pagination-wrapper');
     const first=document.querySelector('a.content-card');
     if(!nav||!first||!first.querySelector('img')?.src.includes('/upload/'))return null;
     const active=Number(nav.querySelector('a.active')?.innerText);
     if(active!==page){
      const links=[...nav.querySelectorAll('a')];
      const a=links.find(x=>Number(x.innerText)===page)||links.find(x=>Number(x.innerText)===active+1);
      if(a&&!nav.dataset.wait&&first.querySelector('img').src.indexOf('site_logo')<0){
       nav.dataset.wait='1';window.wcLast=first.pathname;a.click();setTimeout(()=>delete nav.dataset.wait,750);
      }
      return null;
     }
     if(first.pathname===window.wcLast)return null;
     return {more:[...nav.querySelectorAll('a')].some(x=>Number(x.innerText)>page),
      rows:[...document.querySelectorAll('a.content-card')].map(a=>({path:a.pathname,title:a.querySelector('img')?.alt||'',pic:a.querySelector('img')?.src.split('?')[0]||'',year:a.innerText.match(/上映时间：(\d{4})/)?.[1]||'',note:a.querySelector('.remarks')?.innerText||''}))};
    })()");
                if (data == "null")
                    continue;
                var doc = Json(data);
                var rows = new List<Entry>();
                foreach (var item in Items(doc, "rows"))
                {
                    var id = Regex.Match(Read(item, "path"), @"\A/detail/([0-9]{1,11})\z").Groups[1].Value;
                    if (id == "" || Read(item, "title") == "")
                        continue;
                    rows.Add(new Entry { Site = site, FilmId = id, Title = Read(item, "title"), Image = WcImage(Read(item, "pic")), Year = Read(item, "year"), Detail = Read(item, "note") + "  " + Read(item, "year"), Label = site.Name, LastPage = Read(doc, "more") == "True" ? page + 1 : page });
                }

                if (rows.Count > 0)
                    return rows;
            }

            throw new IOException("文采检索翻页超时");
        }
        finally
        {
            parser.Close();
        }
    }

    async Task<List<Entry>> WcPage(Source src, int page, CancellationToken stop)
    {
        bool search = src.Category == "catalogSearch", home = src.Category == "catalog";
        string type = home ? wcTypes[0] : src.Url;
        if (page < 1 || !search && !wcTypes.Contains(type))
            throw new IOException("文采分类无效");
        string path = search ? "/vod/search/" + Uri.EscapeDataString(src.Url) : "/vod/show/id/" + type + (page == 1 ? "" : "/page/" + page);
        string key = path + "#" + page;
        var cached = RecallWeb(src.Site, key);
        if (cached != null)
            return cached;
        var rows = search && page > 1 ? await WcSearchPage(src.Site, path, page, stop) : WcCards(src.Site, await WcText(path, stop), page);
        if (!search && rows.Count == 0)
            throw new IOException("文采分类暂无片目");
        if (home)
            for (int i = 1; i < wcTypes.Length; i++)
                rows.Add(new Entry { Site = src.Site, TypeId = wcTypes[i], Title = wcNames[i], Label = "分类" });
        return SaveWeb(src.Site, key, rows);
    }

    string[] wcChunks;
    async void WarmWc(Catalog site)
    {
        var chunks = wcChunks;
        if (chunks == null || chunks.Length == 0 || videoPage != null || !w.Dispatcher.CheckAccess()) return;
        SiteParser view = null;
        try
        {
            view = new SiteParser(this);
            await view.Start(WcRoot);
            if (view.closed || videoPage != null) return;
            var core = view.web.CoreWebView2;
            const string warm = WcRoot + "/wintvbox-preload";
            var html = Encoding.UTF8.GetBytes("<!doctype html>" + String.Concat(chunks.Select(path =>
                "<link rel=preload as=script href='" + path + "'>")));
            core.AddWebResourceRequestedFilter(warm, CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += (s, e) =>
            {
                if (e.Request.Uri == warm)
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(html), 200, "OK",
                        "Content-Type: text/html\r\nCache-Control: no-store");
            };
            core.Navigate(warm);
            StoreVideoPage(view, site, null);
        }
        catch (Exception) { /* Optional warm-up must not interrupt the catalogue. */ }
        finally { if (view != null && videoPage != view) view.Close(); }
    }

    async Task<List<Entry>> WcEpisodes(Entry film, CancellationToken stop)
    {
        if (!Regex.IsMatch(film.FilmId ?? "", @"\A[0-9]{1,11}\z"))
            throw new IOException("文采编号无效");
        // Do not start a browser for speculative automatic source probes.
        if (!stop.CanBeCanceled) WarmWc(film.Site);
        string path = "/detail/" + film.FilmId;
        var cached = RecallWeb(film.Site, path);
        if (cached != null)
            return cached;
        var html = await WcText(path, stop);
        var seen = new HashSet<string>();
        var rows = new List<Entry>();
        foreach (Match m in Regex.Matches(html, @"<a href=""(/vod/play/" + film.FilmId + @"/sid/[0-9]{1,12})"">([^<>]{1,80})</a>"))
        {
            string link = m.Groups[1].Value, label = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            if (label == "" || !seen.Add(link))
                continue;
            rows.Add(new Entry { Site = film.Site, Series = film.Title, Year = film.Year, PlayId = link, Label = "文采官网", Detail = film.Title, Title = Regex.IsMatch(label, @"^\d+$") ? "第" + label + "集" : label });
        }

        return SaveWeb(film.Site, path, rows);
    }

    async Task CheckWcRoute()
    {
        var original = sources;
        var saved = list;
        var prior = sub;
        var oldParent = parent;
        var oldVersions = versions;
        try
        {
            var wc = sources.Single(x => Wencai(x.Site));
            ChangeTab(true);
            nav.SelectedItem = wc;
            await WaitShelf();
            if (sections.Count != wcTypes.Length || list.All(x => x.FilmId == null))
                throw new IOException("文采分类异常");
            var first = list.First(x => x.FilmId != null).FilmId;
            TurnPage(1);
            await WaitShelf();
            if (page != 2 || list.First().FilmId == first)
                throw new IOException("文采分类翻页失败");
            await Task.Delay(3200);
            Capture(w, "wencai.png");
            Log("PASS 文采分类 " + sections.Count + " 项，第二页 " + list.Count(x => x.FilmId != null) + " 部");
            const string term = "仙逆";
            var provider = new Source
            {
                Category = "catalogSearch",
                Url = term,
                Site = wc.Site
            };
            var second = await NativePage(provider, 2);
            if (second.Count < 1 || second.First().Title == term)
                throw new IOException("文采检索翻页失败");
            Log("PASS 文采检索第二页 " + second.Count + " 项 " + second[0].Title);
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
            var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == term).ToList();
            Log("文采换源检索 " + String.Join("、", hits.Select(x => Origin(x) + x.Year)) + " " + status.Text);
            var anime = hits.Single(x => x.Site == wc.Site && x.Year == "2023");
            var gy = hits.First(x => Origin(x) == "光影" && x.Year == anime.Year);
            var start = (await ReadFilm(gy)).First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                wc
            };
            versions = null;
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != "文采")
                    throw new IOException("未切换到文采");
                Log("PASS 光影中断 -> 文采，仙逆 2023 第 2 集主窗口实播");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = original;
            list = saved;
            sub = prior;
            parent = oldParent;
            versions = oldVersions;
        }
    }

    async Task CheckWencai()
    {
        var source = sources.Single(x => Wencai(x.Site));
        var timer = Stopwatch.StartNew();
        var src = new Source
        {
            Category = "catalogSearch",
            Url = "仙逆",
            Site = source.Site
        };
        var data = await NativePage(src, 1);
        Log("文采检索 " + timer.ElapsedMilliseconds + "ms " + data.Count + " 项 海报 " + data.Count(x => x.Image != null));
        var film = data.Single(x => x.Title == "仙逆" && x.Year == "2023");
        timer.Restart();
        list = await ReadFilm(film);
        Log("文采分集 " + timer.ElapsedMilliseconds + "ms " + list.Count + " 集");
        if (list.Count < 100 || EpisodeKey(list[1].Title) != EpisodeKey("2"))
            throw new IOException("文采分集异常");
        await Watch(list[1], true);
        Log("PASS 文采官网检索、选集和主窗口第 2 集实播");
    }
}
