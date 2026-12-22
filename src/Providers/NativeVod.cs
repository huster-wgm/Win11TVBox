using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Net.Http;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    // The two public Rebo lines have independent catalogues and numeric IDs.
    // Never pass one catalogue's ID to another, even for an identical title.
    static string BuiltinApi(string line)
    {
        string host = line == "hj" ? "api.yzzy-api.com" : line == "nl" ? "api.dyttcj.com" : line == "gy" ? "bfzyapi.com" : line == "lz" ? "cj.lziapi.com" : line == "ff" ? "api.ffzyapi.com" : null;
        if (host == null)
            throw new Exception("未知线路");
        return "https://" + host + (line == "hj" ? "/inc/apijson.php" : "/api.php/provide/vod/");
    }

    static async Task<D> Feed(string line, string query, CancellationToken stop = default(CancellationToken))
    {
        var bytes = await Get(BuiltinApi(line) + "?" + query, "Mozilla/5.0", stop).ConfigureAwait(false);
        var data = Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        if (!data.ContainsKey("list"))
            throw new Exception("片库未返回列表");
        return data;
    }

    static async Task<D> OptionalFeed(string line, string query, CancellationToken stop = default(CancellationToken))
    {
        try
        {
            return await Feed(line, query, stop);
        }
        catch (Exception ex)
        {
            stop.ThrowIfCancellationRequested();
            if (Environment.GetCommandLineArgs().Contains("--test"))
                Log(line + " " + ex.Message);
            return null;
        }
    }

    static List<Entry> NativeCards(Catalog site, D data, string line, Task<D> other = null)
    {
        var films = CatalogFilms(site, data);
        var byId = Items(data, "list").ToLookup(x => Read(x, "vod_id"));
        foreach (var film in films)
        {
            var row = byId[film.FilmId].First();
            if (Read(row, "vod_play_url") != "")
                film.NativeRow = row;
            film.FilmId = line + ":" + film.FilmId;
            film.OtherFeed = other;
        }

        return films;
    }

    static int ReboPages(D data)
    {
        int pages;
        return data != null && Int32.TryParse(Read(data, "pagecount"), out pages) ? Math.Max(1, pages) : 0;
    }

    static List<Entry> ReboRows(Catalog site, D data, string line, Task<D> other, int page)
    {
        if (data == null || ReboPages(data) > 0 && page > ReboPages(data))
            return new List<Entry>();
        var rows = NativeCards(site, data, line, other);
        foreach (var group in rows.GroupBy(x => Canon(x.Title) + "\n" + x.Year).Where(g => g.Count() > 1))
            foreach (var row in group)
                row.AmbiguousFeedTitle = true;
        return rows;
    }

    static List<Entry> JoinRebo(List<Entry> first, List<Entry> second, int pages)
    {
        // Keep the same row object under the selection when the other catalogue arrives.
        Func<Entry, string> key = f => Canon(f.Title) + "\n" + f.Year;
        var left = first.ToLookup(key);
        var right = second.ToLookup(key);
        var merged = new List<Entry>(first);
        foreach (var film in second)
        {
            string k = key(film);
            if (!film.ShortForm && !String.IsNullOrEmpty(film.Year) && Canon(film.Title) != "" && left[k].Count() == 1 && !left[k].First().ShortForm && CompatibleType(film.WorkType, left[k].First().WorkType) && right[k].Count() == 1)
                continue;
            merged.Add(film);
        }

        foreach (var film in merged)
            film.LastPage = pages;
        return merged;
    }

    static async Task<List<Entry>> ReboSearch(Source src, int page, CancellationToken stop, Action<List<Entry>> preview = null)
    {
        string query = "ac=detail&pg=" + page + "&wd=" + Uri.EscapeDataString(src.Url);
        var ff = OptionalFeed("ff", query, stop);
        var lz = OptionalFeed("lz", query, stop);
        var early = await Task.WhenAny(ff, lz);
        var late = early == ff ? lz : ff;
        var a = await early;
        stop.ThrowIfCancellationRequested();
        var first = ReboRows(src.Site, a, early == ff ? "ff" : "lz", late, page);
        if (first.Count > 0 && !late.IsCompleted)
        {
            if (preview != null)
                preview(first);
            // A single-episode failover should not wait for the slower catalogue.
            else if (first.Any(x => Canon(x.Title) == Canon(src.Url)) && await Task.WhenAny(late, Task.Delay(450, stop)) != late)
            {
                stop.ThrowIfCancellationRequested();
                return first;
            }
        }

        var b = await late;
        stop.ThrowIfCancellationRequested();
        if (a == null && b == null)
            throw new Exception("热播片库暂不可用");
        var second = ReboRows(src.Site, b, late == ff ? "ff" : "lz", early, page);
        int p1 = ReboPages(a), p2 = ReboPages(b);
        return JoinRebo(first, second, p1 == 0 || p2 == 0 ? 0 : Math.Max(p1, p2));
    }

    static bool HjCategory(D row)
    {
        return Regex.IsMatch(Read(row, "type_id"), @"^(5|6|7|8|9|10|11|14|20|64|67)$");
    }

    static bool HjProduction(D row)
    {
        return Read(row, "type_id") == "14" || HjCategory(row) && Read(row, "vod_area").Contains("韩国");
    }

    // The compact response lacks production area and year. Do not publish
    // candidates until the ID lookup confirms the same films on the same page.
    static async Task<D> HjById(string query, Func<string, CancellationToken, Task<D>> read, CancellationToken stop)
    {
        var page = await read("ac=list&" + query, stop);
        if (page == null || !page.ContainsKey("list") || page["list"] == null || page["list"] is string)
            return null;
        var candidates = Items(page, "list").Where(HjCategory).ToList();
        var ids = candidates.Select(x => Read(x, "vod_id")).ToArray();
        if (ids.Length > 40 || ids.Distinct().Count() != ids.Length || ids.Any(id => !Regex.IsMatch(id, @"\A[0-9]{1,16}\z")))
            return null;
        var result = new D(page);
        if (ids.Length == 0)
        {
            result["list"] = new D[0];
            return result;
        }

        var detail = await read("ac=detail&ids=" + String.Join(",", ids), stop);
        if (detail == null)
            return null;
        var byId = Items(detail, "list").ToLookup(x => Read(x, "vod_id"));
        var rows = new List<D>();
        foreach (var film in candidates)
        {
            var hits = byId[Read(film, "vod_id")];
            if (hits.Count() != 1)
                return null;
            var row = hits.First();
            if (Canon(Read(film, "vod_name")) == "" || Canon(Read(row, "vod_name")) != Canon(Read(film, "vod_name")) || Read(row, "type_id") != Read(film, "type_id") || Read(row, "type_id") != "14" && Read(row, "vod_area") == "")
                return null;
            rows.Add(row);
        }

        result["list"] = rows.ToArray();
        return result;
    }

    static async Task<D> HjSearch(string query, Func<string, CancellationToken, Task<D>> read, CancellationToken stop)
    {
        using (var batch = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            try
            {
                var direct = OptionalLine(t => read("ac=detail&" + query, t), batch.Token);
                if (await Task.WhenAny(direct, Task.Delay(1500, batch.Token)) == direct)
                {
                    stop.ThrowIfCancellationRequested();
                    var ready = await direct;
                    if (ready != null)
                        return ready;
                }

                stop.ThrowIfCancellationRequested();
                var backup = OptionalLine(t => HjById(query, read, t), batch.Token);
                var first = await Task.WhenAny(direct, backup);
                var data = await first;
                if (data == null)
                    data = await (first == direct ? backup : direct);
                stop.ThrowIfCancellationRequested();
                return data;
            }
            finally
            {
                batch.Cancel();
            }
        }
    }

    async Task CheckHjSearch(bool playback)
    {
        var compact = Json("{'pagecount':5,'list':[{'vod_id':'1','type_id':'14','vod_name':'样例'},{'vod_id':'2','type_id':'10','vod_name':'同名'},{'vod_id':'3','type_id':'66'}]}");
        var details = Json("{'list':[{'vod_id':'2','type_id':'10','vod_name':'同名','vod_area':'美国'},{'vod_id':'1','type_id':'14','vod_name':'样例'}]}");
        int calls = 0;
        var fast = await HjSearch("pg=1", (q, t) =>
        {
            calls++;
            return Task.FromResult(details);
        }, CancellationToken.None);
        if (fast != details || calls != 1)
            throw new Exception("韩迷快请求重复查询");
        CancellationToken slow = CancellationToken.None;
        var fallback = await HjSearch("pg=2&wd=x", async (q, t) =>
        {
            if (q == "ac=detail&pg=2&wd=x")
            {
                slow = t;
                await Task.Delay(5500, t);
                return null;
            }

            if (q == "ac=list&pg=2&wd=x")
                return compact;
            return q == "ac=detail&ids=1,2" ? details : null;
        }, CancellationToken.None);
        if (!slow.IsCancellationRequested || fallback == null || Read(fallback, "pagecount") != "5" || Read(Items(fallback, "list").Where(HjProduction).Single(), "vod_id") != "1")
            throw new Exception("韩迷备用查询分页、地区过滤或取消失败");
        var wrong = Json("{'list':[{'vod_id':'1','type_id':'14','vod_name':'别名'},{'vod_id':'2','type_id':'10','vod_name':'同名'}]}");
        if (await HjById("pg=1", (q, t) => Task.FromResult(q.StartsWith("ac=list") ? compact : wrong), CancellationToken.None) != null)
            throw new Exception("编号相同片名不同仍接受详情");
        calls = 0;
        var empty = await HjSearch("pg=1", (q, t) =>
        {
            calls++;
            if (q.StartsWith("ac=detail"))
                throw new HttpRequestException();
            return Task.FromResult(Json("{'list':[{'type_id':'66','vod_id':'3'}]}"));
        }, CancellationToken.None);
        if (calls != 2 || empty == null || Items(empty, "list").Any())
            throw new Exception("非韩迷分类不应触发额外详情请求");
        Log("PASS 韩迷正常请求只发一次，慢请求按编号补查、取消、分页和地区隔离");
        var hj = Providers("寄生虫", true).Single(x => x.Name == "韩迷");
        var gy = Providers("寄生虫", true).Single(x => x.Name == "光影");
        var real = await HjById("pg=1&wd=" + Uri.EscapeDataString(hj.Url), (q, t) => Feed("hj", q, t), CancellationToken.None);
        real["list"] = Items(real, "list").Where(HjProduction).ToArray();
        var korean = NativeCards(hj.Site, real, "hj").Single(x => x.Title == "寄生虫(2019)");
        var film = (await NativePage(gy, 1)).Single(x => x.Title == "寄生虫" && x.Year == "2019");
        var unknown = film.CopyWebRow();
        unknown.Year = "";
        var other = film.CopyWebRow();
        other.Year = "2025";
        var cards = GroupFilms(new List<Entry> { film, korean, unknown, other }, gy.Url);
        if (cards.Count != 3 || cards[0].Versions == null || !cards[0].Versions.SequenceEqual(new[] { film, korean }) || !SameWork("寄生虫（2019）", "2019", film.Title, film.Year) || SameWork("寄生虫(2018)", "2019", film.Title, film.Year))
            throw new Exception("括号年份分组异常");
        var from = (await ReadFilm(film)).First();
        var to = (await ReadFilm(korean)).First();
        if (!MatchEpisode(from, to))
            throw new Exception("同年电影未匹配 " + from.Title + " / " + to.Title);
        Log("PASS 韩迷备用查询 " + korean.Title + " 与光影同年电影分组，保留原名、分集及未知年份隔离");
        if (!playback)
            return;
        var original = sources;
        var saved = list;
        var selected = versions;
        bool enabled = autoSwitch;
        try
        {
            sources = original.Where(x => x.Site == hj.Site || x.Site == gy.Site).ToList();
            autoSwitch = true;
            versions = cards[0].Versions;
            from.PlayId = "forced-failure";
            list = new List<Entry>
            {
                from
            };
            var deck = new Deck(this, from, true);
            try
            {
                await deck.Start(true, true);
                if (deck.Actual != hj.Name)
                    throw new Exception("电影未切换至韩迷");
                Log("PASS 光影 " + from.Title + " 中断后切换到韩迷 " + to.Title + " 主窗口播放");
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
            versions = selected;
            autoSwitch = enabled;
        }
    }

    async Task<List<Entry>> NativePage(Source src, int page, CancellationToken stop = default(CancellationToken))
    {
        if (Pd(src.Site))
            return await PdPage(src, page, stop);
        if (Wencai(src.Site))
            return await WcPage(src, page, stop);
        if (Gimy(src.Site))
            return await GimyPage(src, page, stop);
        if (Gz(src.Site))
            return await GzPage(src, page, stop);
        if (Replay(src.Site))
            return await ReplayPage(src, page, stop);
        if (Music(src.Site))
            return await MusicPage(src);
        if (Wasu(src.Site))
            return await WasuPage(src, page, stop);
        if (Jianpian(src.Site))
            return await JpPage(src, page, stop);
        if (IsMdd(src.Site))
            return await MddPage(src, page, stop);
        if (Listening(src.Site))
            return await ListenPage(src, page);
        if (IsWebVod(src.Site))
            return await WebPage(src, page, stop);
        if (src.Site.Key == SixKey)
            return await SixPage(src, page, stop);
        if (src.Site.Api != null)
            return await FeedPage(src, page, stop);
        if (src.Site.Key == "糯米")
            return await NuomiPage(src, page, stop);
        var site = src.Site;
        bool search = src.Category == "catalogSearch", home = src.Category == "catalog";
        string line = site.Key == "韩迷" ? "hj" : site.Key == "奶酪" ? "nl" : site.Key == "光影" ? "gy" : "ff";
        string q = "pg=" + page;
        if (src.Category == "catalogCategory")
            q += "&t=" + Uri.EscapeDataString(src.Url);
        if (search)
            q += "&wd=" + Uri.EscapeDataString(src.Url);
        if (line == "hj" && home)
            q += "&t=14";
        var categories = home && line != "hj" ? OptionalFeed(line, "ac=list&" + q) : null;
        if (search && line == "ff")
            return await ReboSearch(src, page, stop);
        D data = search && line == "hj" ? await HjSearch(q, (query, t) => Feed("hj", query, t), stop) : await OptionalFeed(line, "ac=detail&" + q, stop);
        if (data == null && !search)
            data = await (categories ?? OptionalFeed(line, "ac=list&" + q));
        if (data == null)
            throw new Exception(site.Name + " 片库暂不可用");
        if (line == "hj")
        {
            // Only include Korean productions. The upstream feed also lists unrelated films.
            data["list"] = Items(data, "list").Where(HjProduction).ToArray();
        }

        var films = NativeCards(site, data, line);
        if (home && line == "hj")
            films.Add(new Entry { Site = site, Title = "最新韩剧", TypeId = "14", Label = "分类", Detail = site.Name });
        else if (home)
        {
            var types = await categories;
            if (types != null)
                films.AddRange(FeedCategories(site, types, true));
        }

        return films;
    }

    static bool Hls(string url)
    {
        return Media(url) && new Uri(url).AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    static readonly HttpClient playlistClient = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false });
    static string PlaylistLocation(Uri origin, int code, Uri location)
    {
        if (code == 404 || code == 410)
            throw new System.IO.IOException("播放清单已失效 (HTTP " + code + ")");
        if (code >= 200 && code < 300)
            return origin.AbsoluteUri;
        Uri target;
        if ((code == 301 || code == 302 || code == 303 || code == 307 || code == 308) && location != null && Uri.TryCreate(origin, location, out target) && Hls(target.AbsoluteUri) && ExtraEndpoint(target.AbsoluteUri))
            return target.AbsoluteUri;
        return null;
    }

    // Read only the initial response headers. Let the decoder fetch the redirected playlist once.
    static async Task<string> PlaylistTarget(string url)
    {
        if (!Hls(url) || !ExtraEndpoint(url))
            return url;
        using (var limit = new CancellationTokenSource(1400))
        using (var req = new HttpRequestMessage(HttpMethod.Get, url))
        {
            req.Headers.UserAgent.ParseAdd(mobile);
            try
            {
                using (var reply = await playlistClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false))
                    return PlaylistLocation(req.RequestUri, (int)reply.StatusCode, reply.Headers.Location);
            }
            catch (OperationCanceledException)
            {
            }
            catch (HttpRequestException)
            {
            }
        }

        return null;
    }

    async Task<List<Entry>> NativeEpisodes(Entry film, CancellationToken stop = default(CancellationToken))
    {
        if (Music(film.Site))
            return await MusicAlbum(film);
        if (Pd(film.Site))
            return await PdEpisodes(film, stop);
        if (Wencai(film.Site))
            return await WcEpisodes(film, stop);
        if (Gimy(film.Site))
            return await GimyEpisodes(film, stop);
        if (Gz(film.Site))
            return await GzEpisodes(film, stop);
        if (Wasu(film.Site))
            return await WasuEpisodes(film, stop);
        if (Jianpian(film.Site))
            return await JpEpisodes(film, stop);
        if (IsMdd(film.Site))
            return await MddEpisodes(film, stop);
        if (Listening(film.Site))
            return await ListenEpisodes(film);
        if (IsWebVod(film.Site))
            return await WebEpisodes(film, stop);
        if (film.Site.Api != null)
            return await FeedEpisodes(film, stop);
        if (film.Site.Key == "糯米")
            return await NuomiEpisodes(film, stop);
        var id = Regex.Match(film.FilmId ?? "", @"^(gy|nl|hj|ff|lz):([0-9]+)$");
        if (!id.Success)
            throw new Exception("影片编号错误");
        string line = id.Groups[1].Value, number = id.Groups[2].Value;
        var row = film.NativeRow;
        if (row == null)
            row = Items(await Feed(line, "ac=detail&ids=" + number, stop), "list").FirstOrDefault(x => Read(x, "vod_id") == number);
        if (row == null || Canon(Read(row, "vod_name")) != Canon(film.Title) || !SameYear(film.Year, YearOf(Read(row, "vod_year"))))
            throw new Exception("片库详情不匹配");
        var entries = ParseEpisodes(film, row).Where(x => Hls(x.PlayId)).ToList();
        foreach (var ep in entries)
            ep.Label = line == "hj" ? "云播资源" : line == "gy" || line == "nl" ? "专线" : line;
        if ((line == "ff" || line == "lz") && !film.AmbiguousFeedTitle && !film.ShortForm && !Read(row, "type_name").Contains("短剧"))
        {
            // Bound the wait for the optional second line when a playable line is present.
            var second = ExtraLine(film, line == "lz" ? "ff" : "lz", YearOf(Read(row, "vod_year")), stop);
            int wait = entries.Count == 0 ? 6000 : line == "lz" ? 2600 : 500;
            if (await Task.WhenAny(second, Task.Delay(wait, stop)) == second)
                entries.AddRange(await second);
            stop.ThrowIfCancellationRequested();
        }

        return entries.OrderBy(x => x.Label == "lz" ? 1 : 0).ToList();
    }

    async Task CheckRebo()
    {
        var src = AvailableProviders("星际", true).Single(x => x.Site != null && x.Site.Key == "热播");
        var a = new Entry
        {
            Title = "同名",
            Year = "2023",
            FilmId = "lz:2"
        };
        var b = new Entry
        {
            Title = "同名",
            Year = "2023",
            FilmId = "ff:7"
        };
        var c = new Entry
        {
            Title = "同名",
            Year = "2024",
            FilmId = "ff:2"
        };
        var d = new Entry
        {
            Title = "同名",
            Year = "2023",
            ShortForm = true
        };
        var left = new List<Entry>
        {
            a
        };
        var joined = JoinRebo(left, new List<Entry> { b, c }, 3);
        if (!joined.SequenceEqual(new[] { a, c }) || HasNextPage(joined, 3) || !HasNextPage(joined, 2) || JoinRebo(left, new List<Entry> { d }, 2).Count != 2 || JoinRebo(left, new List<Entry> { b, b }, 2).Count != 3)
            throw new Exception("热播重名或页码处理错误");
        var slow = new TaskCompletionSource<D>();
        var exact = new D
        {
            {
                "list",
                new[]
                {
                    new D
                    {
                        {
                            "vod_name",
                            "同名"
                        },
                        {
                            "vod_year",
                            "2023"
                        }
                    },
                    new D
                    {
                        {
                            "vod_name",
                            "同名"
                        },
                        {
                            "vod_year",
                            "2024"
                        }
                    }
                }
            }
        };
        int retries = 0;
        Func<CancellationToken, Task<D>> lookup = t =>
        {
            retries++;
            return Task.FromResult(exact);
        };
        Func<D, bool> match = x => Read(x, "vod_name") == a.Title && Read(x, "vod_year") == a.Year;
        if ((await ReboMatches(slow.Task, lookup, match, CancellationToken.None)).Count != 1 || slow.Task.IsCompleted || (await ReboMatches(Task.FromResult(exact), lookup, match, CancellationToken.None)).Count != 1 || retries != 1)
            throw new Exception("热播慢片库补查或已完成结果复用失败");
        Log("PASS 热播慢查询补位、同名年份区分、复用已完成请求");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        List<Entry> preview = null;
        var films = await ReboSearch(src, 1, CancellationToken.None, rows =>
        {
            preview = rows;
            Log("热播首批 " + rows.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        });
        int ff = films.Count(x => x.FilmId.StartsWith("ff:")), lz = films.Count - ff;
        if (ff == 0 || lz == 0 || !HasNextPage(films, 1) || preview != null && preview.Any(x => !films.Contains(x)))
            throw new Exception("热播未合并双片库");
        Log("热播星际 ff " + ff + " 项 lz " + lz + " 项 共 " + films.Count + " 项 " + films[0].LastPage + " 页 " + timer.ElapsedMilliseconds + "ms");
        foreach (var prefix in new[]
        {
            "ff:",
            "lz:"
        }

        )
        {
            var film = films.First(x => x.FilmId.StartsWith(prefix) && x.NativeRow != null);
            var eps = await ReadFilm(film);
            if (!eps.Any(x => x.Label + ":" == prefix && Canon(x.Series) == Canon(film.Title)))
                throw new Exception("分集线路错误");
            Log("PASS " + prefix + film.Title + " " + eps.Count + " 集");
        }

        var later = await ReboSearch(src, 3, CancellationToken.None, x =>
        {
        });
        var target = later.First(x => x.FilmId.StartsWith("lz:") && x.Title == "星际之门：宇宙第一季" && x.Year == "2009");
        list = await ReadFilm(target);
        if (!list.Any(x => x.Label == "lz") || list[0].Label != "ff" || list.Any(x => x.Year != target.Year || x.Series != target.Title))
            throw new Exception("跨页精确匹配失败");
        await Watch(list[0], true);
        Log("PASS 热播 lz 第 3 页 " + target.Title + " 精确补查 ff 同年同名并实播");
    }

    // The broad lookup is shared with other results. Only cancel our own exact-title request.
    static async Task<List<D>> ReboMatches(Task<D> broad, Func<CancellationToken, Task<D>> exact, Func<D, bool> match, CancellationToken stop)
    {
        var pending = new List<Task<D>>
        {
            broad
        };
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(2500);
            var done = Task.Delay(Timeout.Infinite, limit.Token);
            try
            {
                await Task.WhenAny(broad, Task.Delay(450, limit.Token));
                while (!limit.IsCancellationRequested)
                {
                    foreach (var candidate in pending.Where(t => t.IsCompleted).ToArray())
                    {
                        pending.Remove(candidate);
                        if (candidate.Status != TaskStatus.RanToCompletion || candidate.Result == null)
                            continue;
                        var hits = Items(candidate.Result, "list").Where(match).ToList();
                        if (hits.Count != 0)
                            return hits;
                    }

                    if (exact != null)
                    {
                        pending.Add(exact(limit.Token));
                        exact = null;
                    }

                    if (pending.Count == 0)
                        break;
                    await Task.WhenAny(pending.Cast<Task>().Concat(new[] { done }));
                }
            }
            finally
            {
                limit.Cancel();
            }
        }

        stop.ThrowIfCancellationRequested();
        return new List<D>();
    }

    static async Task<List<Entry>> ExtraLine(Entry film, string line, string year, CancellationToken stop)
    {
        try
        {
            if (String.IsNullOrEmpty(year))
                return new List<Entry>();
            Func<D, bool> same = x => CompatibleType(film.WorkType, WorkTypeOf(Read(x, "type_name"))) && !Read(x, "type_name").Contains("短剧") && Canon(Read(x, "vod_name")) == Canon(film.Title) && year == YearOf(Read(x, "vod_year"));
            List<D> matches;
            var query = "ac=detail&wd=" + Uri.EscapeDataString(film.Title);
            if (line == "ff" && film.OtherFeed != null)
            {
                matches = await ReboMatches(film.OtherFeed, t => OptionalFeed(line, query, t), same, stop);
            }
            else
            {
                var data = await (film.OtherFeed != null && !film.OtherFeed.IsCanceled ? film.OtherFeed : OptionalFeed(line, query, stop));
                matches = data == null ? new List<D>() : Items(data, "list").Where(same).ToList();
            }

            if (matches.Count == 1)
            {
                var eps = ParseEpisodes(film, matches[0]).Where(x => Hls(x.PlayId)).ToList();
                foreach (var ep in eps)
                    ep.Label = line;
                return eps;
            }
        }
        catch (Exception)
        {
        }

        return new List<Entry>();
    }
}
