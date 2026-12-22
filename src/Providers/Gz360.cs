using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string GzRoot = "https://gz360.tv";
    static bool Gz(Catalog site)
    {
        return site != null && site.Key == "gz360";
    }

    static bool GzManifest(string url)
    {
        if (!Hls(url))
            return false;
        var uri = new Uri(url);
        return uri.Scheme == "https" && uri.IsDefaultPort && uri.Fragment == "" && uri.IdnHost == "wjm.eny7kg.com";
    }

    static readonly string[] gzGroups =
    {
        "动漫 · 冒险|5|4|50",
        "动漫 · 热血|5|4|51",
        "动漫 · 搞笑|5|4|52",
        "动漫 · 推理|5|4|54",
        "电影 · 动作|3|1|84",
        "电影 · 喜剧|3|1|66",
        "电影 · 古装|3|1|7",
        "国产剧 · 都市|4|2|16",
        "国产剧 · 古装|4|2|22",
        "国产剧 · 喜剧|4|2|20"
    };
    static string GzAddress(Source src)
    {
        if (src.Category == "catalogSearch")
            return "/searchPage?key=" + Uri.EscapeDataString(src.Url);
        var group = src.Category == "catalog" ? gzGroups[0] : gzGroups.First(x => x == src.Url);
        var a = group.Split('|');
        return "/searchPage?nav_id=" + a[1] + "&tid=" + a[2] + "&class=" + a[3] + "&type=" + Uri.EscapeDataString(a[0].Split('·')[1].Trim());
    }

    // Read visible result cards only. Search history and suggestions are not films.
    const string gzRead = @"(()=>{
 const search=new URLSearchParams(location.search).has('key');
 const cards=search?[...document.querySelectorAll('.main .cursor-pointer')].filter(x=>x.querySelector('img')&&x.parentElement.innerText.includes('上映日期')).map(x=>x.parentElement):[...document.querySelectorAll('a.video-link')];
 const list=cards.filter(x=>x.offsetWidth).map((x,i)=>{
  const parts=x.innerText.trim().split(/\n+/).map(y=>y.trim()).filter(Boolean);
  if(!search&&/^\d+(\.\d+)?$/.test(parts[0]))parts.shift();
  let date=x.innerText.match(/上映(?:日期)?：(\d{4})/);
  const img=x.querySelector('img'),kind=parts[1]?.split(' ')[0]||'';
  const link=search?img?.closest('a[href]'):x;
  return {title:parts[0],kind,year:date?date[1]:'',note:parts.find(y=>y.startsWith('更新：'))||'',pic:img?.dataset.src||img?.dataset.original||img?.src||'',path:link?.origin===location.origin?link.pathname:'',i};
 });
 const next=[...document.querySelectorAll('.main *')].find(x=>!x.children.length&&x.textContent.trim()==='下一页'&&x.offsetWidth);
 const more=!!next&&!/disabled/.test(next.className)&&!next.disabled;
 ";
    // Reuse only a completed results page. Compare both location and visible cards:
    // the site changes the URL before the preceding results have disappeared.
    static async Task<D> GzResume(SiteParser parser, string previous, string query, bool advance, CancellationToken stop)
    {
        var browser = parser.web;
        string options = new JavaScriptSerializer().Serialize(new { previous, query, advance });
        var action = browser.ExecuteScriptAsync(gzRead + @"const opt=" + options + @";
   if(location.origin!=='https://gz360.tv'||location.pathname!=='/searchPage'||!search||
      new URLSearchParams(location.search).get('key')!==opt.previous||!list.length)return false;
   window.tvPrevious=JSON.stringify(list.map(x=>[x.title,x.kind,x.year]));
   if(opt.advance){
    if(!more)return false;
    next.click();return true;
   }
   const box=document.querySelector('.search-input input'),button=document.querySelector('.search-input .van-field__right-icon img');
   if(!box||!button)return false;
   box.value=opt.query;box.dispatchEvent(new Event('input',{bubbles:true}));
   setTimeout(()=>button.click(),0);return true;
  })()");
        if (await Task.WhenAny(action, Task.Delay(650, stop)) != action || await action != "true")
            return null;
        for (int n = 0; n < 16; n++)
        {
            await Task.Delay(150, stop);
            var read = browser.ExecuteScriptAsync(gzRead + @"const opt=" + options + @";
    if(location.origin!=='https://gz360.tv'||location.pathname!=='/searchPage'||!search||
       new URLSearchParams(location.search).get('key')!==opt.query||!list.length||
       window.tvPrevious===JSON.stringify(list.map(x=>[x.title,x.kind,x.year])))return null;
    return {list,more};})()");
            if (await Task.WhenAny(read, Task.Delay(650, stop)) != read)
                return null;
            var json = await read;
            if (json != "null")
                return Json(json);
        }

        return null;
    }

    static async Task<D> GzLoad(SiteParser parser, string path, int page, CancellationToken stop)
    {
        await parser.Start(GzRoot);
        var browser = parser.web;
        // Give the off-screen category page room to load lazy posters below the first row.
        bool category = !path.StartsWith("/searchPage?key=");
        if (category)
            browser.Height = 3200;
        browser.CoreWebView2.Navigate(GzRoot + path);
        string last = null;
        for (int p = 1; p <= page; p++)
        {
            D data = null;
            int pictures = 0;
            for (int n = 0; n < 65; n++)
            {
                await Task.Delay(160, stop);
                string json = await browser.ExecuteScriptAsync(gzRead + @"return {list,more,empty:/暂无搜索结果|没有找到相关|暂无相关/.test(document.body.innerText)};})()");
                if (json == "null")
                    continue;
                var current = Json(json);
                var entries = Items(current, "list").ToList();
                if (entries.Count == 0)
                {
                    if (Read(current, "empty") == "True")
                        return current;
                    continue;
                }

                var stamp = String.Join("|", entries.Select(x => Read(x, "title") + Read(x, "kind")));
                if (stamp == last)
                    continue;
                if (category && p == page && pictures++ < 6 && entries.Any(x => !Read(x, "pic").StartsWith("https://")))
                    continue;
                data = current;
                last = stamp;
                break;
            }

            if (data == null)
                throw new IOException("瓜子官网未返回片目，请稍后再试。");
            if (p == page)
                return data;
            if (Read(data, "more") != "True")
                return new D();
            if (await browser.ExecuteScriptAsync(gzRead + "if(!more)return false;next.click();return true;})()") != "true")
                return new D();
        }

        return new D();
    }

    // One short-lived in-private search page. Copies in the result cache share NativeRow.
    int gzGeneration, gzReuseCount, gzDetailPlays;
    int gzReadyPage, gzSearchReuses;
    string gzReadyQuery;
    SiteParser gzReady;
    SiteParser gzDetail;
    string gzDetailPath;
    System.Windows.Threading.DispatcherTimer gzDetailExpiry;
    void ClearGzDetail()
    {
        if (gzDetailExpiry != null)
            gzDetailExpiry.Stop();
        if (gzDetail != null)
            gzDetail.Close();
        gzDetail = null;
        gzDetailPath = null;
        gzDetailExpiry = null;
    }

    async Task<SiteParser> TakeGzDetail(Entry ep, Grid host, Func<bool> cancelled)
    {
        if (gzDetail == null || gzDetailPath != ep.PlayId.Split('?')[0])
            return null;
        var page = gzDetail;
        gzDetail = null;
        ClearGzDetail();
        bool attached = false;
        try
        {
            var args = new JavaScriptSerializer().Serialize(new { path = ep.PlayId.Split('?')[0], title = ep.Series, number = new Uri(GzRoot + ep.PlayId).Query.Replace("?episode=", "") });
            var read = page.web.ExecuteScriptAsync(@"(()=>{
    const opt=" + args + @";
    if(location.origin!=='https://gz360.tv'||location.pathname!==opt.path||!document.title.includes(opt.title))return false;
    const v=document.querySelector('.xgplayer video');
    if(!v)return false;
    window.tvHold=false;
    if(opt.number){
     const button=[...document.querySelectorAll('.episode .episode-label')].find(e=>e.textContent.trim()===opt.number);
     if(!button)return false;
     if(!button.closest('.episode').classList.contains('select')){
      window.tvPrior=v.currentSrc;
      window.tvGzStart=performance.now();
      button.click();
      return true;
     }
    }
    v.play().catch(()=>{});return true;
   })()");
            if (await Task.WhenAny(read, Task.Delay(900)) != read || await read != "true" || cancelled())
                return null;
            page.ShowIn(host);
            attached = true;
            return page;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (!attached)
                page.Close();
        }
    }

    HashSet<D> gzRows;
    System.Windows.Threading.DispatcherTimer gzExpiry;
    void ClearGzSearch()
    {
        gzGeneration++;
        if (gzExpiry != null)
            gzExpiry.Stop();
        if (gzReady != null)
            gzReady.Close();
        gzReady = null;
        gzRows = null;
        gzExpiry = null;
        gzReadyPage = 0;
        gzReadyQuery = null;
    }

    async Task<List<Entry>> GzPage(Source src, int page, CancellationToken stop)
    {
        string path = GzAddress(src), cache = path + "#" + page;
        bool search = src.Category == "catalogSearch";
        var previous = RecallWeb(src.Site, cache);
        if (previous != null)
            return previous;
        stop.ThrowIfCancellationRequested();
        string last = gzReadyQuery;
        bool advance = page == gzReadyPage + 1 && src.Url == last;
        var warm = search && gzReady != null && !gzReady.closed && (advance || page == 1 && src.Url != last) ? gzReady : null;
        if (search)
        {
            if (warm != null)
                gzReady = null;
            ClearGzSearch();
        }

        int generation = gzGeneration;
        var parser = warm ?? new SiteParser(this);
        try
        {
            D data = null;
            if (warm != null)
            {
                try
                {
                    data = await GzResume(parser, last, src.Url, advance, stop);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                { /* A stale page can be replaced by a fresh search. */
                }

                stop.ThrowIfCancellationRequested();
                if (data == null)
                {
                    parser.Close();
                    parser = new SiteParser(this);
                }
                else
                    gzSearchReuses++;
            }

            if (data == null)
                data = await GzLoad(parser, path, page, stop);
            var list = new List<Entry>();
            foreach (var row in Items(data, "list"))
            {
                string name = Read(row, "title"), kind = Read(row, "kind"), year = Read(row, "year"), url = Read(row, "path"), pic = Read(row, "pic");
                if (name == "" || name.Length > 180)
                    continue;
                if (!Regex.IsMatch(url, @"\A/videoDetail/\d{1,12}\z"))
                {
                    if (!search)
                        continue;
                    row["query"] = path;
                    row["page"] = page;
                    url = "gz:" + name + "\n" + kind + "\n" + year + "\n" + Read(row, "i");
                }

                list.Add(new Entry { WorkType = WorkTypeOf(kind), Site = src.Site, FilmId = url, NativeRow = row, Title = name, Label = src.Name, Year = year == "1970" ? "" : year, Image = pic.StartsWith("https://") && Media(pic) ? pic : null, Detail = kind + "   " + Read(row, "note"), LastPage = Read(data, "more") == "True" ? page + 1 : page });
            }

            if (src.Category == "catalog")
                foreach (var type in gzGroups.Skip(1))
                    list.Add(new Entry { Site = src.Site, Title = type.Split('|')[0], TypeId = type, Label = "分类", Detail = "瓜子" });
            stop.ThrowIfCancellationRequested();
            var saved = SaveWeb(src.Site, cache, list);
            if (search && generation == gzGeneration && !parser.closed && list.Any(x => x.FilmId.StartsWith("gz:")))
            {
                gzReadyQuery = src.Url;
                gzReadyPage = page;
                gzRows = new HashSet<D>(list.Select(x => x.NativeRow));
                gzExpiry = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(25)
                };
                gzExpiry.Tick += (s, e) =>
                {
                    if (s == gzExpiry)
                        ClearGzSearch();
                };
                gzExpiry.Start();
                gzReady = parser;
                parser = null;
            }

            return saved;
        }
        finally
        {
            if (parser != null)
                parser.Close();
        }
    }

    static async Task<bool> GzSelect(SiteParser parser, Entry film, CancellationToken stop)
    {
        var row = film.NativeRow;
        var args = new JavaScriptSerializer().Serialize(new { title = film.Title, kind = Read(row, "kind"), year = Read(row, "year"), url = GzRoot + Read(row, "query") });
        stop.ThrowIfCancellationRequested();
        return await parser.web.ExecuteScriptAsync(gzRead + @"const target=" + args + @";
   const expected=new URL(target.url);
   if(location.origin!==expected.origin||location.pathname!==expected.pathname||
      new URLSearchParams(location.search).get('key')!==expected.searchParams.get('key'))return false;
   const hits=list.filter(x=>x.title===target.title&&x.kind===target.kind&&x.year===target.year);
   if(hits.length!==1)return false;
   cards.filter(x=>x.offsetWidth)[hits[0].i].querySelector('img').click();return true;})()") == "true";
    }

    async Task<List<Entry>> GzEpisodes(Entry film, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        string cache = "episodes:" + film.FilmId;
        var previous = RecallWeb(film.Site, cache);
        if (previous != null)
            return previous;
        SiteParser parser = null;
        try
        {
            string path = film.FilmId;
            if (path.StartsWith("gz:"))
            {
                var original = film.NativeRow;
                if (original == null)
                    throw new IOException("请刷新瓜子搜索结果。");
                string query = Read(original, "query");
                if (!query.StartsWith("/searchPage?key="))
                    throw new IOException("瓜子搜索参数错误");
                string word = Uri.UnescapeDataString(query.Substring("/searchPage?key=".Length));
                string last = gzReadyQuery;
                bool repeat = gzReady != null && word != last && Convert.ToInt32(original["page"]) == 1;
                if (gzReady != null && !gzReady.closed && (gzRows.Contains(original) || repeat))
                {
                    parser = gzReady;
                    gzReady = null;
                    ClearGzSearch();
                    bool selected = false;
                    try
                    {
                        if (!repeat || await GzResume(parser, last, word, false, stop) != null)
                        {
                            var click = GzSelect(parser, film, stop);
                            selected = await Task.WhenAny(click, Task.Delay(1200, stop)) == click && await click;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                    }

                    stop.ThrowIfCancellationRequested();
                    if (selected)
                        gzReuseCount++;
                    else
                    {
                        parser.Close();
                        parser = null;
                    }
                }

                if (parser == null)
                {
                    parser = new SiteParser(this);
                    await GzLoad(parser, query, Convert.ToInt32(original["page"]), stop);
                    if (!await GzSelect(parser, film, stop))
                        throw new IOException("瓜子详情未找到或同名匹配不唯一，请重新搜索。");
                }
            }
            else
            {
                if (!Regex.IsMatch(path, @"\A/videoDetail/\d{1,12}\z"))
                    throw new IOException("无效瓜子影片");
                parser = new SiteParser(this);
                await parser.Start(GzRoot);
                parser.web.CoreWebView2.Navigate(GzRoot + path);
            }

            for (int n = 0; n < 80; n++)
            {
                await Task.Delay(160, stop);
                string json = await parser.web.ExecuteScriptAsync(@"(()=>{
     const labels=[...document.querySelectorAll('.episode-label')];
     if(!/^\/videoDetail\/\d+$/.test(location.pathname)||!document.querySelector('.xgplayer video'))return null;
     const text=labels[0]?.parentElement.parentElement.parentElement.innerText||'';
     const ranges=[...text.matchAll(/(?:^|\n)\d+-(\d+)(?=\n|$)/g)].map(m=>+m[1]);
     return {path:location.pathname,title:document.title,count:Math.max(0,...ranges,...labels.map(x=>Number(x.textContent.trim())||0)),single:!labels.length};
    })()");
                if (json == "null")
                    continue;
                var d = Json(json);
                path = Read(d, "path");
                int count = Convert.ToInt32(d["count"]);
                if (!Read(d, "title").Contains(film.Title) || !Regex.IsMatch(path, @"\A/videoDetail/\d{1,12}\z"))
                    continue;
                bool single = (bool)d["single"];
                if (single && n < 12)
                    continue;
                if (single)
                    count = 1;
                if (count < 1 || count > 3000)
                    throw new IOException("瓜子分集编号异常");
                var result = SaveWeb(film.Site, cache, Enumerable.Range(1, count).Select(i => new Entry { Title = single ? "正片" : "第" + i + "集", Series = film.Title, Year = film.Year, Site = film.Site, Label = "瓜子官网", Detail = film.Title, PlayId = single ? path : path + "?episode=" + i }).ToList());
                // The listing remains usable even if this optional page reuse fails.
                bool held = false;
                try
                {
                    var hold = parser.web.ExecuteScriptAsync(@"(()=>{
     window.tvHold=true;
     document.addEventListener('play',e=>{if(window.tvHold&&e.target instanceof HTMLVideoElement)e.target.pause()},true);
     document.querySelector('.xgplayer video')?.pause();return true;
    })()");
                    held = await Task.WhenAny(hold, Task.Delay(600)) == hold && await hold == "true";
                }
                catch (Exception)
                {
                }

                stop.ThrowIfCancellationRequested();
                if (held && !parser.closed)
                {
                    ClearGzDetail();
                    gzDetail = parser;
                    gzDetailPath = path;
                    parser = null;
                    gzDetailExpiry = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(25)
                    };
                    gzDetailExpiry.Tick += (s, e) =>
                    {
                        if (s == gzDetailExpiry)
                            ClearGzDetail();
                    };
                    gzDetailExpiry.Start();
                }

                return result;
            }

            throw new IOException("瓜子官网未返回匹配的分集。");
        }
        finally
        {
            if (parser != null)
                parser.Close();
        }
    }

    async Task CheckGzRoute()
    {
        var original = sources;
        var saved = list;
        var prior = sub;
        try
        {
            var gz = sources.Single(x => Gz(x.Site));
            ChangeTab(true);
            nav.SelectedItem = gz;
            await WaitShelf();
            if (sections.Count != gzGroups.Length || list.All(x => x.FilmId == null))
                throw new IOException("瓜子分类异常");
            var first = list.First(x => x.FilmId != null).FilmId;
            TurnPage(1);
            await WaitShelf();
            if (page != 2 || list.First().FilmId == first)
                throw new IOException("瓜子分类翻页失败");
            var films = list.Where(x => x.FilmId != null).ToList();
            Log("瓜子分类海报 " + films.Count(x => x.Image != null) + "/" + films.Count);
            await Task.Delay(5000);
            Capture(w, "guazi.png");
            Log("PASS 瓜子官网分类 " + sections.Count + " 项，第二页 " + films.Count + " 部");
            var card = films.First();
            var episodes = await ReadFilm(card);
            Log("PASS 瓜子分类详情 " + card.Title + " " + episodes.Count + " 集");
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
            var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == term).ToList();
            Log("瓜子换源检索 " + String.Join("、", hits.Select(x => Origin(x) + x.Year)) + " " + status.Text);
            var anime = hits.Single(x => x.Site == gz.Site && x.Year == "2023");
            var gy = hits.First(x => Origin(x) == "光影" && x.Year == anime.Year);
            var start = (await ReadFilm(gy)).First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                gz
            };
            versions = null;
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != "瓜子")
                    throw new IOException("未切换到瓜子");
                Log("PASS 光影中断 -> 瓜子，仙逆 2023 第 2 集主窗口实播");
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
        }
    }

    async Task CheckWebStall(bool missing, bool moved)
    {
        var original = sources;
        var prior = list;
        var originalSwitch = autoSwitch;
        try
        {
            autoSwitch = true;
            var src = Providers("仙逆", false).Single(x => Gz(x.Site));
            var eps = await Equivalent(src, "仙逆", "2023", () => false);
            var ep = eps.Single(x => EpisodeKey(x.Title) == "集2");
            list = moved ? eps : new List<Entry>
            {
                ep
            };
            sources = original.Where(x => x.Site != null && x.Site.Key == "光影").ToList();
            var deck = new Deck(this, ep, true);
            try
            {
                await deck.Start(true);
                await deck.VerifyWebStall(missing, moved);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = original;
            list = prior;
            autoSwitch = originalSwitch;
        }
    }

    async Task CheckGzSearches()
    {
        var src = sources.Single(x => Gz(x.Site));
        var before = gzSearchReuses;
        Entry chosen = null;
        foreach (var word in new[]
        {
            "仙逆",
            "吞噬星空"
        }

        )
        {
            var timer = Stopwatch.StartNew();
            var search = new Source
            {
                Category = "catalogSearch",
                Site = src.Site,
                Name = src.Name,
                Url = word
            };
            var entries = await NativePage(search, 1);
            Log("瓜子连搜 " + word + " " + entries.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
            if (!entries.Any(x => x.Title == word))
                throw new IOException("瓜子检索结果不匹配");
            if (chosen == null)
            {
                chosen = entries.First(x => x.Title == word && x.Year == "2023");
                timer.Restart();
                var next = await NativePage(search, 2);
                if (next.Count == 0 || next.First().Title == entries.First().Title)
                    throw new IOException("瓜子翻页未更新");
                Log("瓜子第二页 " + next.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
            }
            else if (entries.Any(x => x.Title == chosen.Title))
                throw new IOException("瓜子连搜残留上个片名");
        }

        if (gzSearchReuses - before != 2)
            throw new IOException("瓜子搜索或翻页未复用页面");
        int clicks = gzReuseCount;
        var watch = Stopwatch.StartNew();
        var prior = await ReadFilm(chosen);
        if (prior.Count < 100 || prior[1].Series != chosen.Title || gzReuseCount != clicks + 1)
            throw new IOException("旧搜索片目未复用或分集错误");
        Log("PASS 瓜子连续检索、翻页和旧结果选集 " + prior.Count + " 集 " + watch.ElapsedMilliseconds + "ms");
        list = prior;
        await Watch(prior[1], true);
    }

    async Task CheckGz(bool reuse = false, int index = 1)
    {
        var src = sources.Single(x => Gz(x.Site));
        var timer = Stopwatch.StartNew();
        var results = await NativePage(new Source { Category = "catalogSearch", Site = src.Site, Name = src.Name, Url = "仙逆" }, 1);
        Log("瓜子搜索 " + results.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        var film = results.Single(x => x.Title == "仙逆" && x.Year == "2023");
        int before = gzReuseCount;
        timer.Restart();
        list = await ReadFilm(film);
        Log("瓜子选片 " + (before != gzReuseCount ? "复用搜索页" : film.FilmId.StartsWith("gz:") ? "重新加载" : "直达详情"));
        Log("瓜子官网 " + film.Title + " " + list.Count + " 集 " + timer.ElapsedMilliseconds + "ms");
        if (list.Count < 100 || EpisodeKey(list[index].Title) != EpisodeKey((index + 1).ToString()))
            throw new IOException("分集不完整");
        int starts = gzDetailPlays;
        await Watch(list[index], true);
        if (reuse && gzDetailPlays == starts)
            throw new IOException("瓜子未复用详情页出画");
        Log("PASS 瓜子官网检索、同名区分、分集、" + list[index].Title + "主窗口实播和控制");
    }
}
