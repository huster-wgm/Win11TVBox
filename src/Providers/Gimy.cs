using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    const string GimyRoot = "https://gimytw.cc";
    static bool Gimy(Catalog site)
    {
        return site != null && site.Key == "gimytw";
    }

    static readonly string[] gimyCategories =
    {
        "drama",
        "movie",
        "anime",
        "variety"
    };
    static readonly string[] gimyNames =
    {
        "电视剧",
        "电影",
        "动漫",
        "综艺"
    };
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int LCMapStringW(int locale, uint flags, string source, int length, [Out] char[] dest, int capacity);
    static string GimyTitle(string name)
    {
        if (name.Length == 0 || name.Length > 220)
            return "";
        var output = new char[name.Length * 2];
        int written = LCMapStringW(0x804, 0x02000000, name, name.Length, output, output.Length);
        return written > 0 ? new string (output, 0, written) : name;
    }

    static Task<string> GimyText(string path, CancellationToken stop)
    {
        return FetchWebText(GimyRoot + path, "橘猫", stop);
    }

    static async Task<List<Entry>> GimyPage(Source src, int page, CancellationToken stop)
    {
        bool search = src.Category == "catalogSearch", home = src.Category == "catalog";
        string group = home ? gimyCategories[0] : src.Url;
        if (!search && !gimyCategories.Contains(group))
            throw new IOException("橘猫分类无效");
        if (page < 1 || search && page > 1)
            return new List<Entry>();
        string path = search ? "/search?q=" + Uri.EscapeDataString(src.Url) : "/" + group + "/?country=&year=&order_by=-aired&page=" + page;
        var saved = RecallWeb(src.Site, path);
        if (saved != null)
            return saved;
        string html = await GimyText(path, stop);
        int last = !search && html.Contains("page=" + (page + 1) + "\"") ? page + 1 : page;
        var rows = new List<Entry>();
        var ids = new HashSet<string>();
        var tags = Regex.Matches(html, @"<a\s+class=""video-pic loading""[^>]{1,4096}>");
        for (int i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            var id = Regex.Match(WebAttr(tag.Value, "href"), @"\A/voddetail2/([0-9]{5,12})\.html\z").Groups[1].Value;
            string name = GimyTitle(WebAttr(tag.Value, "title").Split('/')[0].Trim());
            if (id == "" || name == "" || !ids.Add(id))
                continue;
            string year = Regex.Match(id, @"^(?:19|20)\d\d").Value;
            string kind = null, progress = "";
            if (search)
            {
                int start = tag.Index + tag.Length, end = i + 1 < tags.Count ? tags[i + 1].Index : html.Length;
                string card = html.Substring(start, Math.Min(4096, end - start));
                progress = GimyTitle(Regex.Match(card, @"狀態：</span>\s*([^<]{1,48})</li>").Groups[1].Value.Trim());
                if (progress == "无播放")
                    continue;
                string section = Regex.Match(card, @"類型：</span>\s*<a[^>]{0,256}href=""/(movie|drama|anime)0?/").Groups[1].Value;
                if (section == "movie")
                    kind = "电影";
                else if (section == "drama" || section == "anime" && Regex.IsMatch(progress, @"^第(?:[2-9]|\d{2,5})集$"))
                    kind = "剧集";
            }

            rows.Add(new Entry { Site = src.Site, FilmId = id, Title = name, Year = year, Label = src.Site.Name, LastPage = last, WorkType = kind, Image = GimyRoot + "/poster_s/" + id + ".jpg", Detail = (progress + "   " + year).Trim() });
        }

        if (home)
            for (int i = 1; i < gimyNames.Length; i++)
                rows.Add(new Entry { Site = src.Site, TypeId = gimyCategories[i], Title = gimyNames[i], Label = "分类" });
        return SaveWeb(src.Site, path, rows);
    }

    static async Task<List<Entry>> GimyEpisodes(Entry film, CancellationToken stop)
    {
        if (!Regex.IsMatch(film.FilmId ?? "", @"\A[0-9]{5,12}\z"))
            throw new IOException("橘猫影片编号无效");
        string path = "/voddetail2/" + film.FilmId + ".html";
        var saved = RecallWeb(film.Site, path);
        if (saved != null)
            return saved;
        var html = await GimyText(path, stop);
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"href=""(/eps/" + film.FilmId + @"-([a-z0-9-]{1,48})\.html)"">([^<>]{1,96})</a>"))
        {
            string link = m.Groups[1].Value;
            if (!seen.Add(link))
                continue;
            rows.Add(new Entry { Site = film.Site, Series = film.Title, Year = film.Year, WorkType = film.WorkType, PlayId = link, Label = "橘猫多线", Detail = film.Title, UA = desktop, Referer = GimyRoot + "/", Title = GimyTitle(WebUtility.HtmlDecode(m.Groups[3].Value).Trim()) });
        }

        if (rows.All(x => Regex.IsMatch(x.Title, @"^第?[0-9]{1,6}[集期]?$")))
            rows = rows.OrderBy(x => Int32.Parse(Regex.Match(x.Title, @"\d+").Value)).ToList();
        return SaveWeb(film.Site, path, rows);
    }

    // A simple one-variant master has already been fetched. Keep complex playlists intact.
    static string SingleHlsVariant(string url, byte[] bytes)
    {
        if (!HlsManifest(bytes))
            return null;
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x != "").ToArray();
        var streams = lines.Where(x => x.StartsWith("#EXT-X-STREAM-INF:")).ToArray();
        if (streams.Length != 1 || lines.Any(x => x.StartsWith("#EXT") && x != "#EXTM3U" && x != streams[0] && !x.StartsWith("#EXT-X-VERSION:")))
            return url;
        var paths = lines.Where(x => !x.StartsWith("#")).ToArray();
        if (paths.Length != 1 || lines.Last() != paths[0] || paths[0].Contains("{$"))
            return url;
        var origin = new Uri(url);
        Uri child;
        if (!Uri.TryCreate(origin, paths[0], out child) || child.Scheme != "https" || child.IdnHost != origin.IdnHost || !child.IsDefaultPort || child.UserInfo != "" || child.Fragment != "" || !Hls(child.AbsoluteUri))
            return url;
        return child.AbsoluteUri;
    }

    sealed class VodTrack
    {
        public string Url;
        public byte[] Playlist;
    }

    static async Task<byte[]> ReadVodPlaylist(string url, string referer, CancellationToken stop, string agent = desktop)
    {
        using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url))
        {
            if (agent != null && !req.Headers.UserAgent.TryParseAdd(agent))
                return null;
            if (referer != null)
                req.Headers.Referrer = new Uri(referer);
            using (var response = await feedProbe.SendAsync(req, stop))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
    }

    static bool CompleteVodPlaylist(byte[] bytes)
    {
        if (!HlsManifest(bytes))
            return false;
        string text = Encoding.UTF8.GetString(bytes);
        return Regex.IsMatch(text, @"(?m)^#EXT-X-ENDLIST[ \t]*\r?$") && text.Contains("#EXTINF:") && !text.Contains("#EXT-X-STREAM-INF:") && !text.Contains("#EXT-X-KEY:") && !text.Contains("#EXT-X-SESSION-KEY:");
    }

    // Only follow the site's numeric player frames and publicly declared HTTPS playlists.
    static async Task<VodTrack> GimyLine(string frame, CancellationToken stop, bool test)
    {
        string host = "gimytw.cc";
        for (int attempt = 0; attempt < 2 && !stop.IsCancellationRequested; attempt++)
        {
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timer.CancelAfter(4200);
                try
                {
                    string html = await GimyText(frame, timer.Token);
                    string url = Regex.Match(html, @"\bvar\s+url\s*=\s*['""](https://[^'""\s]{1,2048})['""]").Groups[1].Value;
                    if (!Hls(url))
                        return null;
                    host = new Uri(url).Host;
                    if (!Regex.IsMatch(host, @"\.(?:qqqrst|suonizy-youku|gsuus|bfvvs|jisuzyv|rstu\d+|feifei-play|cdnlz\d+|lzcdn\d+)\.com$"))
                        return null;
                    var bytes = await ReadVodPlaylist(url, GimyRoot + "/", timer.Token);
                    var resolved = SingleHlsVariant(url, bytes);
                    if (resolved == null)
                        return null;
                    if (url != resolved)
                    {
                        if (test)
                            Log("橘猫已定位同站单画质播放清单 " + host);
                        bytes = await ReadVodPlaylist(resolved, GimyRoot + "/", timer.Token);
                        if (bytes == null || !HlsManifest(bytes))
                            return null;
                    }

                    return new VodTrack
                    {
                        Url = resolved,
                        Playlist = bytes != null && CompleteVodPlaylist(bytes) ? bytes : null
                    };
                }
                catch (IOException)
                {
                    return null;
                }
                catch (System.Net.Http.HttpRequestException ex)
                {
                    var status = Regex.Match(ex.Message, @"\b[45]\d\d\b").Value;
                    if (test && !stop.IsCancellationRequested)
                        Log("橘猫线路请求失败 " + host + " " + status);
                    if (status.StartsWith("4"))
                        return null;
                }
                catch (OperationCanceledException)
                {
                    if (test && !stop.IsCancellationRequested)
                        Log("橘猫线路请求超时 " + host);
                }
            }
        }

        return null;
    }

    static string GimyPath(string url)
    {
        return new Uri(url).GetLeftPart(UriPartial.Path);
    }

    static async Task PlayGimy(Entry ep, Func<bool> cancelled, bool test, Func<string, byte[], Task> open, string previous = null)
    {
        if (!Regex.IsMatch(ep.PlayId ?? "", @"\A/eps/[0-9]{5,12}-[a-z0-9-]{1,48}\.html\z"))
            throw new IOException("橘猫分集地址无效");
        using (var limit = new CancellationTokenSource(11000))
        {
            try
            {
                var html = await GimyText(ep.PlayId, limit.Token);
                var frames = new Queue<string>(Regex.Matches(html, @"(?:src|href)=""(/_watch/[0-9]{1,12})""").Cast<Match>().Select(x => x.Groups[1].Value).Distinct().Take(12));
                var running = new List<Task<VodTrack>>();
                var tried = new HashSet<string>();
                while (frames.Count > 0 || running.Count > 0)
                {
                    if (cancelled())
                        throw new OperationCanceledException();
                    if (limit.IsCancellationRequested)
                        frames.Clear();
                    if (running.Count == 0 && frames.Count == 0)
                        break;
                    while (running.Count < 3 && frames.Count > 0)
                        running.Add(GimyLine(frames.Dequeue(), limit.Token, test));
                    var ready = await Task.WhenAny(running);
                    running.Remove(ready);
                    var track = await ready;
                    string url = track == null ? null : track.Url;
                    if (cancelled())
                        throw new OperationCanceledException();
                    if (url != null && GimyPath(url) != previous && tried.Add(GimyPath(url)))
                    {
                        if (test)
                            Log("橘猫站内线路 " + new Uri(url).Host);
                        try
                        {
                            await open(url, track.Playlist);
                            return;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception error)
                        {
                            if (test)
                                Log("橘猫站内线路失败 " + error.Message);
                            if (tried.Count >= 3)
                                throw;
                        }
                    }
                }

                throw new IOException("橘猫本集无可用播放线路");
            }
            finally
            {
                limit.Cancel();
            }
        }
    }

    partial class Deck
    {
        string lastGimy;
        public async Task VerifyGimyResume()
        {
            var path = lastGimy;
            var episode = queue[current];
            double before = pos;
            if (path == null || before < 5 || !CanRecover())
                throw new IOException("剧迷续播起点无效");
            await Recover(true);
            if (path == lastGimy || queue[current] != episode)
                throw new IOException("未切换到剧迷同集备用线路 " + clock.Text);
            await WaitFor(() => Math.Abs(pos - before) < 3, 15000, "剧迷恢复进度");
            double resumed = pos;
            await WaitFor(() => pos > resumed + .8 && pos < before + 6, 10000, "剧迷换线后继续播放");
            AssertEmbedded();
            Log("PASS 剧迷同集续播 " + new Uri(path).Host + " -> " + new Uri(lastGimy).Host + " " + Stamp(before) + " -> " + Stamp(pos));
        }
    }

    async Task CheckGimyRoute(bool resume = false)
    {
        var original = sources;
        var saved = list;
        var prior = sub;
        var oldParent = parent;
        var oldVersions = versions;
        try
        {
            var gimy = sources.Single(x => Gimy(x.Site));
            ChangeTab(true);
            nav.SelectedItem = gimy;
            await WaitShelf();
            if (sections.Count != 4 || list.All(x => x.FilmId == null))
                throw new IOException("橘猫分类显示异常");
            await Task.Delay(2400);
            Capture(w, "gimy.png");
            const string term = "凡人修仙传";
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
            var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == term || x.Title == term + "2025").ToList();
            Log("橘猫换源检索 " + String.Join("、", hits.Select(x => Origin(x) + x.Year)) + " " + status.Text);
            var series = hits.Single(x => x.Site == gimy.Site && x.Year == "2025");
            var gy = hits.First(x => Origin(x) == "光影" && x.Year == series.Year && x.Title == term + "2025");
            if (SameWork(gy.Title, gy.Year, term, "2020") || SameWork(gy.Title, gy.Year, term, "") || !SameWork(gy.Title, gy.Year, term, series.Year))
                throw new IOException("橘猫同名年份判断异常");
            var start = (await ReadFilm(gy)).First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
            var target = (await ReadFilm(series)).Single(x => MatchEpisode(start, x));
            string rejected = null;
            await PlayGimy(target, () => false, true, (url, playlist) =>
            {
                if (rejected == null)
                {
                    rejected = url;
                    throw new IOException("模拟首条线路无法出画");
                }

                if (url == rejected)
                    throw new IOException("重复播放失败地址");
                return Task.FromResult(true);
            });
            Log("PASS 橘猫首条线路失败后返回不同的有效播放列表");
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                gimy
            };
            versions = null;
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != "橘猫")
                    throw new IOException("未切换到橘猫");
                Log("PASS 光影中断 -> 橘猫，凡人修仙传 2025 第 2 集主窗口实播");
                if (resume)
                    await deck.VerifyGimyResume();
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

    static string GimyBase(Catalog site, string name)
    {
        return Gimy(site) ? Regex.Replace(name ?? "", @"(?<=\S)\s+第(?:一|1)季$", "") : name;
    }

    // Keep original provider titles for detail requests. Only join a unique
    // first-season listing to a single, independently dated series card.
    static void JoinGimySeason(List<Entry> cards)
    {
        var aliases = cards.Where(x => Gimy(x.Site) && x.WorkType == "剧集" && x.Versions == null && GimyBase(x.Site, x.Title) != x.Title && Regex.IsMatch(x.Year ?? "", @"^(19|20)\d\d$")).GroupBy(x => new { Title = Canon(GimyBase(x.Site, x.Title)), x.Year }).ToList();
        foreach (var group in aliases)
        {
            if (group.Key.Title.Length < 2 || group.Count() != 1)
                continue;
            var season = group.Single();
            var matches = cards.Where(x => Canon(x.Title) == group.Key.Title && x.WorkType != "电影" && !x.ShortForm && (x.FilmId != null || x.LibPath != null) && !IsMdd(x.Site) && (x.Versions ?? new[] { x }).Any(v => v.Year == season.Year)).Take(2).ToList();
            if (matches.Count != 1)
                continue;
            var card = matches[0];
            var versions = card.Versions ?? new[]
            {
                card
            };
            if (versions.Any(v => Gimy(v.Site) || v.WorkType == "电影" || !SameYear(v.Year, season.Year)))
                continue;
            var merged = card.CopyWebRow();
            merged.Versions = versions.Concat(new[] { season }).ToArray();
            merged.Detail = season.Year + "   ·   " + merged.Versions.Length + " 个来源  ·  " + String.Join("、", merged.Versions.Select(Origin));
            cards[cards.IndexOf(card)] = merged;
            cards.Remove(season);
        }
    }

    static bool GimyAlias(Entry first, Catalog other, string name, string year)
    {
        if (first.Single || first.ShortForm || first.FeedSound || first.WorkType == "电影" || !Regex.IsMatch(first.Year ?? "", @"^(19|20)\d\d$") || year != first.Year || !Regex.IsMatch(EpisodeKey(first.Title), @"^集[1-9]\d*$") || Gimy(first.Site) == Gimy(other))
            return false;
        string left = GimyBase(first.Site, first.Series), right = GimyBase(other, name);
        return (left != first.Series || right != name) && Canon(left).Length >= 2 && Canon(left) == Canon(right);
    }

    async Task CheckGimyCards()
    {
        var gm = Providers("仙逆", true).Single(x => Gimy(x.Site));
        var gy = Providers("仙逆", true).Single(x => x.Name == "光影");
        var results = await Task.WhenAll(SearchProvider(gm, 1, CancellationToken.None), SearchProvider(gy, 1, CancellationToken.None));
        var season = results[0].Single(x => x.Title == "仙逆 第一季" && x.Year == "2023");
        var show = results[1].Single(x => x.Title == "仙逆" && x.Year == "2023");
        if (season.WorkType != "剧集" || results[0].Any(x => x.Detail.Contains("无播放")))
            throw new IOException("剧迷搜索状态识别失败");
        var merged = GroupFilms(results.SelectMany(x => x).ToList(), "仙逆").First();
        if (merged.Title != "仙逆" || !merged.PosterDetail.Contains("2023") || merged.Versions == null || !merged.Versions.SequenceEqual(new[] { show, season }) || season.Title != "仙逆 第一季" || show.Versions != null)
            throw new IOException("首季未合并或污染原片目");
        foreach (string change in new[]
        {
            "第二季",
            "电影",
            "年份缺失",
            "错年",
            "短剧",
            "重名"
        }

        )
        {
            var copy = show.CopyWebRow();
            var other = season.CopyWebRow();
            if (change == "第二季")
                other.Title = "仙逆 第二季";
            if (change == "电影")
                copy.WorkType = "电影";
            if (change == "年份缺失")
                copy.Year = "";
            if (change == "错年")
                copy.Year = "2024";
            if (change == "短剧")
                copy.ShortForm = true;
            var rows = new List<Entry>
            {
                copy,
                other
            };
            if (change == "重名")
                rows.Add(copy.CopyWebRow());
            if (GroupFilms(rows, "仙逆").Count != rows.Count)
                throw new IOException("剧迷首季误合并 " + change);
        }

        var episodes = await ReadFilm(merged.Versions[1]);
        if (!episodes.Any(x => x.Series == season.Title && EpisodeKey(x.Title) == "集2"))
            throw new IOException("合并后无法选集");
        Log("PASS 光影和剧迷首季合并、同名隔离、跳过无播放片目、保留原名及选集 " + episodes.Count + " 集");
    }

    async Task CheckGimySeason()
    {
        const string master = "https://example.org/master.m3u8";
        string simple = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=700000\nvideo/main.m3u8\n";
        const string media = "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6,\nsegment.ts\n";
        const string vod = media + "#EXT-X-ENDLIST\n";
        if (!CompleteVodPlaylist(Encoding.UTF8.GetBytes(vod)) || CompleteVodPlaylist(Encoding.UTF8.GetBytes(media)) || CompleteVodPlaylist(Encoding.UTF8.GetBytes(simple)) || CompleteVodPlaylist(Encoding.UTF8.GetBytes(vod.Replace("#EXTINF:", "#EXT-X-KEY:METHOD=NONE\n#EXTINF:"))))
            throw new IOException("点播清单复用范围异常");
        Log("PASS 剧迷仅复用完整点播清单，排除滚动清单、主清单和带密钥标签的清单");
        if (SingleHlsVariant(master, Encoding.UTF8.GetBytes(simple)) != "https://example.org/video/main.m3u8" || SingleHlsVariant(master, Encoding.UTF8.GetBytes(simple + simple.Substring(8))) != master || SingleHlsVariant(master, Encoding.UTF8.GetBytes(simple.Replace("video/", "https://other.example/"))) != master || SingleHlsVariant(master, Encoding.UTF8.GetBytes("no playlist")) != null)
            throw new IOException("单画质清单解析错误");
        var saved = sources;
        var previous = list;
        var enabled = autoSwitch;
        try
        {
            autoSwitch = true;
            var gy = Providers("仙逆", false).Single(x => x.Name == "光影");
            var gm = sources.Single(x => Gimy(x.Site));
            var parts = await Equivalent(gy, "仙逆", "2023", () => false);
            var start = parts.First(x => EpisodeKey(x.Title) == "集2");
            var other = new Entry
            {
                Site = gm.Site,
                Series = "仙逆 第一季",
                Title = "第02集",
                Year = "2023"
            };
            if (!MatchEpisode(start, other) || !MatchEpisode(other, start))
                throw new IOException("第一季未命中");
            foreach (var name in new[]
            {
                "仙逆 第二季",
                "仙逆 年番1",
                "仙逆剧场版"
            }

            )
            {
                var bad = other.CopyWebRow();
                bad.Series = name;
                if (MatchEpisode(start, bad))
                    throw new IOException("跨季误配");
            }

            foreach (var year in new[]
            {
                "",
                "2024"
            }

            )
            {
                var bad = other.CopyWebRow();
                bad.Year = year;
                if (MatchEpisode(start, bad))
                    throw new IOException("错年误配");
            }

            Log("PASS 单画质清单、跨站与多画质保留、季名双向识别和年份隔离");
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                gm
            };
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != gm.Name)
                    throw new IOException("未切换到剧迷");
                Log("PASS 光影中断 -> 剧迷 仙逆 第一季 第 2 集主窗口实播");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = saved;
            list = previous;
            autoSwitch = enabled;
        }
    }

    async Task CheckGimy()
    {
        var src = sources.Single(x => Gimy(x.Site));
        var home = await NativePage(src, 1);
        var next = await NativePage(src, 2);
        if (!HasNextPage(home, 1) || home.First().FilmId == next.First().FilmId || home.Count(x => x.TypeId != null) != 3)
            throw new IOException("橘猫分类翻页失败");
        Log("PASS 橘猫分类及翻页 " + next.Count(x => x.FilmId != null));
        var clock = Stopwatch.StartNew();
        var results = await NativePage(new Source { Category = "catalogSearch", Site = src.Site, Url = "仙逆" }, 1);
        Log("橘猫搜索 " + results.Count + " 项 " + clock.ElapsedMilliseconds + "ms");
        var film = results.First(x => x.Title == "仙逆 第一季" && x.Year == "2023");
        clock.Restart();
        list = await ReadFilm(film);
        Log("橘猫分集 " + list.Count + " 集 " + clock.ElapsedMilliseconds + "ms");
        if (list.Count < 100 || EpisodeKey(list[1].Title) != EpisodeKey("2"))
            throw new IOException("橘猫分集顺序异常");
        await Watch(list[1], true);
        Log("PASS 橘猫原窗实播 " + film.Title + " " + list[1].Title);
    }
}
