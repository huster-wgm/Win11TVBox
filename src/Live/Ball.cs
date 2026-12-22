using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string BallRoot = "https://www.88kanqiu.one";
    const string BallLabel = "88 看球";
    const string LiveGzLabel = "吃瓜";
    static string LiveGzId(string url)
    {
        if (!Media(url))
            return null;
        var uri = new Uri(url);
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.IdnHost != "pullgz721.qmuiw.com" || uri.Fragment != "")
            return null;
        var m = Regex.Match(uri.AbsolutePath, @"\A/live/(?:sd|hd-zh|hd-en)-([12]-[1-9][0-9]{5,11})\z");
        return m.Success ? m.Groups[1].Value : null;
    }

    static void MarkLiveGz(Entry e, string id)
    {
        e.Room = LiveGzLabel;
        e.Id = id;
        e.Detail = LiveGzLabel + "   ·   " + (id[0] == '1' ? "足球" : "篮球") + "   ·   " + id.Substring(2);
    }

    static readonly string[] ballTabs =
    {
        "当前赛事",
        "近一小时开赛",
        "足球",
        "篮球",
        "未来 24 小时",
        "未来 7 天"
    };
    static string BallHint(int group, int count)
    {
        if (group >= 4)
            return count == 0 ? ballTabs[group] + "暂无赛程" : "北京时间   ·   点击当前分类刷新，点击比赛实时检查是否开播";
        return count == 0 ? "此分类暂无直播，可查看未来 24 小时赛程" : "88 看球   ·   公开替代线路   ·   可筛选球队或赛事，部分场次暂无信号";
    }

    static int MatchSport(string league)
    {
        if (Regex.IsMatch(league, @"^(?:NBA|WNBA|CBA|WNCAA|NCAA|NBL|WCBA|FIBA)|篮球|男篮|女篮", RegexOptions.IgnoreCase))
            return 3;
        if (Regex.IsMatch(league, @"^(?:英超|英冠|西甲|意甲|德甲|法甲|欧冠|欧联|欧协联|中超|中甲|亚冠|美职联|足总杯|世预赛|荷甲|葡超|西乙|德乙|意乙|日职联|韩K联)|足球|男足|女足"))
            return 2;
        return 0;
    }

    static Entry LiveMatch(Entry scheduled, List<Entry> matches)
    {
        return matches.FirstOrDefault(x => !x.Upcoming && x.Room == BallLabel && x.Id == scheduled.Id && x.Title == scheduled.Title && x.ChannelGroup == scheduled.ChannelGroup && Math.Abs((x.MatchStart - scheduled.MatchStart).TotalHours) < 6);
    }

    static bool BallAlternative(D site)
    {
        return Read(site, "type") == "3" && Regex.IsMatch(Read(site, "api"), @"\Acsp_(LiveGz|K9580)(Guard)?\z");
    }

    static async Task<string> BallRead(string path, string referer = null, CancellationToken stop = default(CancellationToken))
    {
        for (int attempt = 0;; attempt++)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(5500);
                try
                {
                    return Encoding.UTF8.GetString(await Get(BallRoot + path, desktop, limit.Token, referer));
                }
                catch (TaskCanceledException)
                {
                    stop.ThrowIfCancellationRequested();
                    if (attempt != 0)
                        throw new IOException("88 看球响应超时，请稍后刷新");
                }
            }
        }
    }

    static async Task<List<Entry>> BallPage(int group, CancellationToken stop = default(CancellationToken))
    {
        return BallSchedule(await BallRead("/", null, stop), group, DateTime.UtcNow.AddHours(8));
    }

    // Only browsing shares a schedule. Playback and same-match checks always use BallPage.
    static async Task<List<Entry>> BrowseBall(Source src, Func<Task<string>> fetch)
    {
        int group = src.RoomGroup;
        var read = src.BallScheduleRead;
        bool force = src.RefreshSchedule;
        src.RefreshSchedule = false;
        if (read == null || read.IsCompleted && (force || DateTime.UtcNow >= src.BallScheduleUntil))
        {
            src.BallScheduleRead = read = fetch();
            src.BallScheduleUntil = DateTime.UtcNow.AddSeconds(60);
        }

        try
        {
            var html = await read;
            if (!html.Contains("list-group-item group-game-item"))
                throw new IOException("未收到 88 看球赛程，点击当前分类重试");
            return BallSchedule(html, group, DateTime.UtcNow.AddHours(8));
        }
        catch
        {
            if (read == src.BallScheduleRead)
                src.BallScheduleRead = null;
            throw;
        }
    }

    static List<Entry> UpcomingOnEntry(Source src, string html, DateTime now)
    {
        var week = BallSchedule(html, 5, now);
        if (week.Count == 0)
            return week;
        var day = week.TakeWhile(x => x.MatchStart <= now.AddDays(1)).ToList();
        src.RoomGroup = day.Count > 0 ? 4 : 5;
        return day.Count > 0 ? day : week;
    }

    static List<Entry> BallSchedule(string html, int group, DateTime now)
    {
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        string day = "";
        foreach (Match li in Regex.Matches(html, @"(?s)<li class=""list-group-item (live-list-group-time|group-game-item)"">(.*?)</li>"))
        {
            string item = li.Groups[2].Value;
            string line = RoomText(Regex.Replace(item, "<[^>]*>", " "));
            if (li.Groups[1].Value == "live-list-group-time")
            {
                day = line;
                continue;
            }

            var m = Regex.Match(line, @"^(\d\d:\d\d) (\S+) (.+?) VS (.+?) (直播中|暂无|未开始|待开赛)$");
            if (!m.Success || m.Groups[4].Value == "电视直播")
                continue;
            DateTime start;
            if (!DateTime.TryParseExact(day + " " + m.Groups[1].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
                continue;
            var elapsed = (now - start).TotalMinutes;
            bool upcoming = m.Groups[5].Value != "直播中" || elapsed < -15;
            if (group >= 4)
            {
                if (!upcoming || elapsed >= 0 || elapsed < -(group == 4 ? 1440 : 7 * 1440))
                    continue;
            }
            else
            {
                if (upcoming || elapsed > (group == 1 ? 60 : 150))
                    continue;
                if (group >= 2 && MatchSport(m.Groups[2].Value) != group)
                    continue;
            }

            string id = Regex.Match(item, @"/live/(\d{1,12})/play").Groups[1].Value;
            if (id == "" || !seen.Add(id))
                continue;
            string league = m.Groups[2].Value, title = m.Groups[3].Value + " VS " + m.Groups[4].Value;
            rows.Add(new Entry { Room = BallLabel, MatchStart = start, Upcoming = upcoming, Number = upcoming ? start.ToString("MM-dd HH:mm") : m.Groups[1].Value, ChannelGroup = league, Title = title, HomeTeam = m.Groups[3].Value, AwayTeam = m.Groups[4].Value, Detail = league + "   " + (upcoming ? start.ToString("MM-dd HH:mm") + "   点击检查是否开播" : m.Groups[1].Value), Id = id, Label = "LIVE", Url = BallRoot + "/live/" + id + "/play", UA = desktop });
        }

        return group >= 4 ? rows.OrderBy(x => x.MatchStart).ToList() : rows.OrderByDescending(x => x.MatchStart).ToList();
    }

    static readonly string[] ballHosts =
    {
        "sphscdnct.inter.71edge.com",
        "pullal-ibo.njyg56.com",
        "rrty-sound.hunbiad.cn",
        "hello.ooo0ooo.top",
        "www.rtmpcdn.com"
    };
    static List<string> BallLinks(D data)
    {
        var links = new List<string>();
        if (Read(data, "shareStatus") != "0")
            return links;
        foreach (var item in Items(data, "links"))
        {
            if (Read(item, "shareLock") != "0")
                continue;
            // The wrapper is never loaded. Only the enclosed HTTPS manifest is eligible.
            const string wrapper = "://play.88player.top/m3u8.html?url=";
            string url = Read(item, "url");
            string prefix = url.StartsWith("http:", StringComparison.Ordinal) ? "http" + wrapper : "https" + wrapper;
            if (!url.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            string target = url.Substring(prefix.Length);
            if (!target.StartsWith("https://", StringComparison.Ordinal))
                target = Uri.UnescapeDataString(target);
            Uri u;
            if (!Uri.TryCreate(target, UriKind.Absolute, out u) || u.Scheme != "https" || !u.IsDefaultPort || u.UserInfo != "" || !u.AbsolutePath.EndsWith(".m3u8") || !Media(target))
                continue;
            if (ballHosts.Contains(u.Host) && u.Fragment == "")
                links.Add(target);
        }

        return links.Distinct().OrderBy(x => Array.IndexOf(ballHosts, new Uri(x).Host)).ToList();
    }

    static List<string> RoomOrder(List<string> links, string previous)
    {
        // A refreshed query can still point to the same failing feed. Prefer another host and path.
        var last = previous == null ? null : new Uri(previous);
        var seen = new HashSet<string>();
        var ranked = new List<Tuple<int, string>>();
        foreach (var url in links)
        {
            var u = new Uri(url);
            bool same = last != null && u.Host == last.Host;
            int rank = same && u.AbsolutePath == last.AbsolutePath ? 5 : u.Host == "hello.ooo0ooo.top" || u.Host == "www.rtmpcdn.com" ? 4 : same ? 2 : seen.Add(u.Host) ? 0 : 1;
            ranked.Add(Tuple.Create(rank, url));
        }

        return ranked.OrderBy(x => x.Item1).Select(x => x.Item2).ToList();
    }

    // Probe only public manifests already accepted by BallLinks. The decoder stays single-owner.
    static bool HlsManifest(byte[] bytes)
    {
        if (bytes.Length > 1024 * 1024)
            return false;
        string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return Regex.IsMatch(text, @"\A#EXTM3U[ \t]*\r?\n") && Regex.IsMatch(text, @"(?m)^#(?:EXTINF|EXT-X-STREAM-INF):") && Regex.IsMatch(text, @"(?m)^[^#\s]");
    }

    static async Task<bool> ProbeBall(IEnumerable<string> lines, Func<string, CancellationToken, Task<byte[]>> fetch, Func<string, Task<bool>> open, Func<bool> cancelled)
    {
        var jobs = lines.Take(8).Select(url => new Func<CancellationToken, Task<List<Entry>>>(async stop =>
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                deadline.CancelAfter(2400);
                var bytes = await fetch(url, deadline.Token);
                if (deadline.IsCancellationRequested || !HlsManifest(bytes))
                    return null;
                return new List<Entry>
                {
                    new Entry
                    {
                        Url = url
                    }
                };
            }
        }));
        return await ProbeRoutes(jobs, rows =>
        {
            if (cancelled())
                throw new OperationCanceledException();
            return open(rows.Single().Url);
        }, cancelled);
    }

    static async Task CheckBallProbes()
    {
        var slow = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new List<string>();
        var valid = Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\n1.ts");
        var master = Encoding.UTF8.GetBytes("\uFEFF#EXTM3U\r\n#EXT-X-STREAM-INF:BANDWIDTH=700000\r\nmain.m3u8");
        bool ok = await ProbeBall(new[] { "slow", "html", "bad", "good", "other" }, async (line, token) =>
        {
            if (line == "slow")
            {
                using (token.Register(() => slow.TrySetCanceled()))
                    return await slow.Task;
            }

            if (line == "html")
                return Encoding.UTF8.GetBytes("<html>404</html>");
            return line == "bad" ? valid : master;
        }, line =>
        {
            opened.Add(line);
            return Task.FromResult(line == "good");
        }, () => false);
        if (!ok || !slow.Task.IsCanceled || !opened.SequenceEqual(new[] { "bad", "good" }) || HlsManifest(Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:2,\n")))
            throw new IOException("赛事并行验线错误");
        Log("PASS 慢线路取消、错误页过滤、首个解码失败后补位、主清单和媒体清单");
    }

    static async Task<List<string>> BallStreams(Entry room, CancellationToken stop = default(CancellationToken))
    {
        if (!Regex.IsMatch(room.Id, @"\A\d{1,12}\z"))
            throw new IOException("赛事编号无效");
        string payload = Read(Json(await BallRead("/live/" + room.Id + "/source", room.Url, stop)), "data");
        if (payload.Length <= 8 || payload.Length > 500000)
            throw new IOException("暂无赛事信号");
        // The public feed wraps its base64 JSON in a six-character prefix and a two-character suffix.
        return BallLinks(Json(Encoding.UTF8.GetString(Convert.FromBase64String(payload.Substring(6, payload.Length - 8)))));
    }

    static bool SameGzTime(Entry card, Entry match)
    {
        return Math.Abs((match.MatchStart - card.MatchStart.AddHours(8)).TotalMinutes) <= 15;
    }

    // Keep match metadata only. Signal URLs can expire or change between clicks.
    sealed class GzMatchIndex
    {
        public DateTime Until;
        public readonly Dictionary<string, Entry> Matches = new Dictionary<string, Entry>();
        public Entry Get(string id)
        {
            Entry match;
            return DateTime.UtcNow < Until && Matches.TryGetValue(id, out match) ? match : null;
        }

        public int Decorate(IEnumerable<Entry> rows)
        {
            int changed = 0;
            foreach (var row in rows.Where(x => x.Room == LiveGzLabel && !x.Upcoming && !x.GzTeams && x.MatchStart != default(DateTime)))
            {
                var match = Get(row.Id);
                if (match == null || String.IsNullOrWhiteSpace(match.HomeTeam) || String.IsNullOrWhiteSpace(match.AwayTeam) || !SameGzTime(row, match))
                    continue;
                row.ChannelGroup = row.HomeTeam;
                row.HomeTeam = match.HomeTeam;
                row.AwayTeam = match.AwayTeam;
                row.Title = match.HomeTeam + " VS " + match.AwayTeam;
                row.Detail += "   ·   88 看球同场   " + row.Title;
                row.GzTeams = true;
                changed++;
            }

            return changed;
        }
    }

    readonly GzMatchIndex[] gzIndex =
    {
        new GzMatchIndex(),
        new GzMatchIndex()
    };
    async Task<Tuple<Entry, List<string>>> ResolveLiveGz(Entry room, Func<bool> cancelled, CancellationToken stop)
    {
        string id = room.Id;
        var index = gzIndex[id[0] - '1'];
        var prior = index.Until;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var result = await LookupGz(index, id, () => BallPage(id[0] == '1' ? 2 : 3, stop), e => BallStreams(e, stop), () => stop.IsCancellationRequested || cancelled(), room);
        if (Environment.GetCommandLineArgs().Contains("--test"))
            Log("吃瓜同场" + (prior == index.Until ? "复用赛程" : "更新赛程") + " " + timer.ElapsedMilliseconds + "ms");
        if (InRooms && section.Room == LiveGzLabel && index.Decorate(list) > 0)
            Filter(true);
        if (result != null && room.MatchStart != default(DateTime) && !SameGzTime(room, result.Item1))
            return null;
        return result;
    }

    static async Task<Tuple<Entry, List<string>>> LookupGz(GzMatchIndex index, string id, Func<Task<List<Entry>>> schedule, Func<Entry, Task<List<string>>> lookup, Func<bool> cancelled, Entry scheduled = null)
    {
        if (cancelled())
            throw new OperationCanceledException();
        bool timed = scheduled != null && scheduled.MatchStart != default(DateTime);
        var cached = index.Get(id);
        if (timed && cached != null && !SameGzTime(scheduled, cached))
            cached = null;
        if (cached != null)
        {
            // Recheck the original public marker, including the sport and the entire match number.
            var refreshed = await FindLiveGzMatch(id, new[] { cached }, lookup, cancelled);
            if (refreshed != null)
                return refreshed;
            index.Matches.Remove(id);
        }

        var events = await schedule();
        // Apply the same time window before the 40-match cap and before requesting signal lists.
        if (timed)
            events = events.Where(e => SameGzTime(scheduled, e)).ToList();
        return await FindLiveGzMatch(id, events, lookup, cancelled, index);
    }

    static string GzMarker(List<string> lines)
    {
        string found = null;
        foreach (string line in lines)
        {
            var uri = new Uri(line);
            if (uri.IdnHost != "hello.ooo0ooo.top" || uri.Scheme != "https" || !uri.IsDefaultPort)
                continue;
            var m = Regex.Match(uri.AbsolutePath, @"\A/live/([1-9][0-9]{5,11})\.m3u8\z");
            if (!m.Success)
                continue;
            if (found != null && found != m.Groups[1].Value)
                return null;
            found = m.Groups[1].Value;
        }

        return found;
    }

    static async Task<Tuple<Entry, List<string>>> FindLiveGzMatch(string id, IEnumerable<Entry> schedule, Func<Entry, Task<List<string>>> lookup, Func<bool> cancelled, GzMatchIndex index = null)
    {
        if (!Regex.IsMatch(id ?? "", @"\A[12]-[1-9][0-9]{5,11}\z"))
            return null;
        int sport = id[0] == '1' ? 2 : 3;
        var candidates = schedule.Where(e => e.Room == BallLabel && !e.Upcoming && MatchSport(e.ChannelGroup) == sport).GroupBy(e => e.Id).Select(g => g.First()).Take(40).ToList();
        var found = new Dictionary<string, Entry>();
        Tuple<Entry, List<string>> hit = null;
        for (int n = 0; n < candidates.Count; n += 4)
        {
            if (cancelled())
                throw new OperationCanceledException();
            var batch = await Task.WhenAll(candidates.Skip(n).Take(4).Select(async match =>
            {
                try
                {
                    var lines = await lookup(match);
                    var number = GzMarker(lines);
                    if (number != null)
                        return Tuple.Create(id.Substring(0, 2) + number, match, lines);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                { /* No public signal for this match. */
                }

                return null;
            }));
            foreach (var item in batch.Where(x => x != null))
            {
                string key = item.Item1;
                if (found.ContainsKey(key))
                {
                    found[key] = null;
                    continue;
                }

                found.Add(key, item.Item2);
                if (key == id)
                    hit = Tuple.Create(item.Item2, item.Item3);
            }
        }

        if (cancelled())
            throw new OperationCanceledException();
        if (index != null)
        {
            index.Matches.Clear();
            foreach (var item in found)
                if (item.Value != null)
                    index.Matches.Add(item.Key, item.Value);
            index.Until = DateTime.UtcNow.AddSeconds(90);
        }

        return hit != null && found[id] != null ? hit : null;
    }

    static async Task CheckLiveGz()
    {
        await CheckGzStandby();
        const string input = "https://pullgz721.qmuiw.com/live/sd-2-3951446?auth_key=sample";
        const string marker = "https://hello.ooo0ooo.top/live/3951446.m3u8";
        const string prefix = "http://play.88player.top/m3u8.html?url=";
        var room = AddressEntry(input, true);
        var zh = input.Replace("sd-", "hd-zh-");
        var en = input.Replace("sd-", "hd-en-");
        var offered = new D
        {
            {
                "lines",
                new[]
                {
                    zh,
                    en,
                    input,
                    zh.Replace("sample", "new"),
                    en.Replace("3951446", "3951447"),
                    input.Replace("sd-", "hd-"),
                    zh.Replace("zh-2", "zh-1"),
                    zh.Replace(".com/", ".com.example/")
                }.Select(x => new D { { "url", x } }).ToArray()
            }
        };
        if (!GzLines(offered, room.Id).Select(x => x.Url).SequenceEqual(new[] { zh, en, input }) || !GzLines(offered, room.Id, zh).Select(x => x.Url).SequenceEqual(new[] { en, input }) || AddressEntry(en, true).Id != room.Id)
            throw new IOException("吃瓜多线匹配异常");
        Log("PASS 吃瓜解说线路顺序、同场隔离、去重和重连跳过原线路");
        var play = new D
        {
            {
                "parse",
                0
            },
            {
                "url",
                input
            },
            {
                "header",
                new D
                {
                    {
                        "Referer",
                        "https://example.org/"
                    }
                }
            }
        };
        var json = new System.Web.Script.Serialization.JavaScriptSerializer();
        var parsed = AddressEntry(json.Serialize(play), true);
        var bundle = AddressEntry("直播$" + input + "#篮球$https://example.org/b.m3u8", true);
        if (parsed == null || parsed.Id != room.Id || parsed.Room != LiveGzLabel || parsed.Referer != null || parsed.Url != input || bundle == null || bundle.Id != room.Id || bundle.DirectParts.Length != 2 || bundle.DirectParts[1].Room != null || AddressEntry(json.Serialize(play), false) != null || DirectSummary(bundle).Contains("auth_key"))
            throw new IOException("吃瓜 JSON 或片单导入错误");
        play["parse"] = 1;
        if (AddressEntry(json.Serialize(play), true) != null)
            throw new IOException("错误接受二次解析");
        Log("PASS 吃瓜直播 JSON、片单及请求头隔离");
        if (room.Room != LiveGzLabel || room.Id != "2-3951446" || AddressEntry(input, false).Room != null || LiveGzId(input.Replace(".com/", ".com.example/")) != null || LiveGzId(input.Replace("sd-2", "sd-3")) != null)
            throw new IOException("吃瓜直播链接识别错误");
        var links = BallLinks(new D { { "shareStatus", 0 }, { "links", new object[] { new D { { "shareLock", 0 }, { "url", prefix + Uri.EscapeDataString(marker) } }, new D { { "shareLock", 1 }, { "url", prefix + marker + "?locked" } }, new D { { "shareLock", 0 }, { "url", prefix + Uri.EscapeDataString(marker.Replace("https:", "http:")) } } } } });
        if (links.Single() != marker)
            throw new IOException("公开信号过滤错误");
        var events = new[]
        {
            new Entry
            {
                Room = BallLabel,
                ChannelGroup = "NCAA",
                Id = "134908"
            },
            new Entry
            {
                Room = BallLabel,
                ChannelGroup = "NCAA",
                Id = "134909"
            },
            new Entry
            {
                Room = BallLabel,
                ChannelGroup = "英超",
                Id = "3"
            },
            new Entry
            {
                Room = BallLabel,
                ChannelGroup = "NCAA",
                Id = "4",
                Upcoming = true
            }
        };
        int calls = 0;
        var hit = await FindLiveGzMatch(room.Id, events, e =>
        {
            calls++;
            return Task.FromResult(e == events[1] ? new List<string> { marker.Replace("446", "4460") } : links);
        }, () => false);
        if (calls != 2 || hit == null || hit.Item1 != events[0] || hit.Item2.Single() != marker || await FindLiveGzMatch(room.Id, events, e => Task.FromResult(links), () => false) != null)
            throw new IOException("同场编号识别错误");
        try
        {
            await FindLiveGzMatch(room.Id, events, e => Task.FromResult(links), () => true);
            throw new IOException("取消失败");
        }
        catch (OperationCanceledException)
        {
        }

        var index = new GzMatchIndex();
        int scans = 0;
        calls = 0;
        Func<Task<List<Entry>>> schedule = () =>
        {
            scans++;
            return Task.FromResult(events.ToList());
        };
        Func<Entry, Task<List<string>>> get = e =>
        {
            calls++;
            string url = e == events[0] ? marker : marker.Replace("446", "447");
            return Task.FromResult(new List<string> { url + "?v=" + calls });
        };
        var first = await LookupGz(index, room.Id, schedule, get, () => false);
        var next = await LookupGz(index, "2-3951447", schedule, get, () => false);
        if (first == null || next == null || next.Item1 != events[1] || !next.Item2.Single().EndsWith("?v=3") || scans != 1 || calls != 3)
            throw new IOException("同场索引未复用或未刷新地址");
        var now = DateTime.UtcNow;
        events[0].MatchStart = now.AddHours(8);
        events[0].HomeTeam = "甲";
        events[0].AwayTeam = "乙";
        var card = new Entry
        {
            Room = LiveGzLabel,
            Id = room.Id,
            HomeTeam = "篮球 · NCAA",
            MatchStart = now
        };
        var other = new Entry
        {
            Room = LiveGzLabel,
            Id = room.Id,
            MatchStart = now.AddHours(-1)
        };
        if (index.Decorate(new[] { card, other }) != 1 || card.Title != "甲 VS 乙" || card.MatchSeparator != "VS" || other.GzTeams || index.Decorate(new[] { card }) != 0)
            throw new IOException("同场队名或时间过滤异常");
        var stale = await LookupGz(index, room.Id, schedule, e => Task.FromResult(new List<string> { marker, marker.Replace("446", "447") }), () => false);
        if (stale != null || scans != 2 || index.Matches.Count != 0)
            throw new IOException("冲突信号没有重新查询");
        await LookupGz(index, room.Id, schedule, get, () => false);
        index.Until = DateTime.UtcNow.AddSeconds(-1);
        await LookupGz(index, room.Id, schedule, get, () => false);
        if (scans != 4)
            throw new IOException("过期同场索引没有刷新");
        Log("PASS 两场一次赛程查询，第二场单请求刷新信号；过期、冲突、队名及时差过滤");
        var crowded = Enumerable.Range(0, 45).Select(n => new Entry { Room = BallLabel, ChannelGroup = "NBA", Id = (n + 1).ToString(), MatchStart = now.AddHours(8).AddMinutes(16) }).ToList();
        var timedIndex = new GzMatchIndex
        {
            Until = DateTime.UtcNow.AddMinutes(1)
        };
        timedIndex.Matches[room.Id] = crowded[0];
        crowded.Add(events[0]);
        calls = 0;
        var timedHit = await LookupGz(timedIndex, room.Id, () => Task.FromResult(crowded), get, () => false, card);
        if (timedHit == null || timedHit.Item1 != events[0] || calls != 1)
            throw new IOException("未在同场查询前过滤时间");
        Log("PASS 吃瓜先排除错时缓存和 45 场无关比赛，仅请求 1 场公开信号");
        Log("PASS 吃瓜同场样本：直播识别、公开 HTTPS、完整编号、项目、待开赛、重复与取消");
    }

    async Task CheckSchedule()
    {
        const string sample = "<li class=\"list-group-item live-list-group-time\">2026-12-22</li>" + "<li class=\"list-group-item group-game-item\">08:00 NBA常规赛 甲 VS 乙 <a href='/live/100/play'>暂无</a></li>" + "<li class=\"list-group-item group-game-item\">07:45 英超 丙 VS 丁 <a href='/live/101/play'>直播中</a></li>";
        var now = new DateTime(2026, 12, 22, 7, 50, 0);
        var next = BallSchedule(sample, 4, now).Single();
        var live = sample.Replace("暂无", "直播中");
        if (!next.Upcoming || BallSchedule(sample, 2, now).Single().Id != "101" || BallSchedule(sample, 3, now).Any() || BallSchedule(live, 3, now).Single().Id != "100" || LiveMatch(next, BallSchedule(live, 0, now)) == null || LiveMatch(next, BallSchedule(live.Replace("甲 VS", "戊 VS"), 0, now)) != null || BallSchedule(sample, 4, now.AddDays(-1)).Single().Id != "101" || BallSchedule(sample, 4, now.AddDays(-2)).Any())
            throw new IOException("赛程分类或场次匹配错误");
        Log("PASS 模拟开赛、时间范围、队名变化与比赛编号隔离");
        var week = BallSchedule(sample, 5, now.AddDays(-6));
        if (week.Count != 2 || week[0].Id != "101" || week.Any(e => !e.Upcoming) || BallSchedule(sample, 5, now.AddDays(-8)).Any() || BallSchedule(sample.Replace("甲 VS 乙", "甲 VS 电视直播"), 5, now).Any())
            throw new IOException("七日赛程顺序、时限或频道过滤错误");
        var pending = new TaskCompletionSource<string>();
        int calls = 0;
        var src = new Source
        {
            Room = BallLabel,
            RoomGroup = 4
        };
        string today = sample.Replace("2026-12-22", DateTime.UtcNow.AddHours(8).AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Func<Task<string>> read = () =>
        {
            calls++;
            return calls == 1 ? pending.Task : Task.FromResult(today);
        };
        var day = BrowseBall(src, read);
        src.RoomGroup = 5;
        var seven = BrowseBall(src, read);
        pending.SetResult(today);
        if ((await day).Any() || (await seven).Count != 2 || (await BrowseBall(src, read)).Count != 2 || calls != 1)
            throw new IOException("并行分类未正确复用赛程");
        src.RefreshSchedule = true;
        await BrowseBall(src, read);
        src.BallScheduleUntil = DateTime.MinValue;
        try
        {
            await BrowseBall(src, () => Task.FromResult("<html></html>"));
            throw new Exception("错误页进入缓存");
        }
        catch (IOException)
        {
        }

        await BrowseBall(src, read);
        if (calls != 3 || src.RefreshSchedule)
            throw new IOException("手动刷新或异常重试失败");
        Log("PASS 七日赛程边界、并行分类共用请求、手动刷新、过期和错误恢复");
        var landing = new Source
        {
            Room = BallLabel
        };
        if (UpcomingOnEntry(landing, sample, now.AddDays(-8)).Any() || landing.RoomGroup != 0 || UpcomingOnEntry(landing, sample, now.AddDays(-6)).Count != 2 || landing.RoomGroup != 5 || UpcomingOnEntry(landing, sample, now.AddDays(-1)).Single().Id != "101" || landing.RoomGroup != 4)
            throw new IOException("赛程首页时间范围错误");
        ChangeTab(false);
        nav.SelectedItem = sources.Single(x => x.Room == BallLabel);
        for (int i = 0; i < 160 && loading; i++)
            await Task.Delay(100);
        if (loading || list.Count == 0 || list.Any(x => x.Upcoming != (section.RoomGroup >= 4)))
            throw new IOException("赛程首页分类不匹配");
        Log("PASS 赛事首页 " + ballTabs[section.RoomGroup] + " " + list.Count + " 场");
        foreach (int group in new[]
        {
            4,
            5,
            2,
            3
        }

        )
        {
            Find<System.Windows.Controls.StackPanel>("shortcuts").Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Content, ballTabs[group])).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (int i = 0; i < 160 && loading; i++)
                await Task.Delay(100);
            if (loading || section.RoomGroup != group || list.Any(x => group >= 4 ? !x.Upcoming : x.Upcoming || MatchSport(x.ChannelGroup) != group))
                throw new IOException("赛事分类切换错误");
            Log(ballTabs[group] + " " + list.Count + " 场");
            if (group >= 4)
            {
                if (liveQueue.Count != 0 || list.Count == 0 || !list.SequenceEqual(list.OrderBy(x => x.MatchStart)))
                    throw new IOException("待开赛队列错误");
                if (group == 5)
                    continue;
                await Task.Delay(300);
                Capture(w, "ball-schedule.png");
                var match = list.Last();
                Play(match);
                for (int i = 0; i < 160 && status.Text.StartsWith("正在检查"); i++)
                    await Task.Delay(100);
                if (activeDeck != null || !status.Text.Contains("暂无直播信号"))
                    throw new IOException("未开赛时状态错误 " + status.Text);
                Log("PASS 待开赛不启动播放器且不加入直播队列");
            }
        }
    }

    async Task CheckBall(bool testSwitch, bool transition = false)
    {
        await CheckBallProbes();
        var open = new D
        {
            {
                "url",
                "https://play.88player.top/m3u8.html?url=https://www.rtmpcdn.com/live.m3u8"
            },
            {
                "shareLock",
                0
            }
        };
        var sample = new D
        {
            {
                "shareStatus",
                0
            },
            {
                "links",
                new[]
                {
                    open
                }
            }
        };
        if (BallLinks(sample).Count != 1)
            throw new Exception("公开线路未识别");
        sample["shareStatus"] = 1;
        if (BallLinks(sample).Any())
            throw new Exception("非公开场次未排除");
        sample["shareStatus"] = 0;
        open["shareLock"] = 1;
        if (BallLinks(sample).Any())
            throw new Exception("非公开线路未排除");
        open["shareLock"] = 0;
        open["url"] = "https://play.88player.top/m3u8.html?url=https://www.rtmpcdn.com.invalid/test.m3u8";
        if (BallLinks(sample).Any())
            throw new Exception("意外域名未排除");
        var first = "https://rrty-sound.hunbiad.cn/a.m3u8";
        var backup = "https://pullal-ibo.njyg56.com/b.m3u8";
        var other = "https://rrty-sound.hunbiad.cn/second.m3u8";
        var sampleLinks = new List<string>
        {
            first + "?refresh=1",
            other,
            backup
        };
        if (!RoomOrder(sampleLinks, first).SequenceEqual(new[] { backup, other, sampleLinks[0] }) || !RoomOrder(sampleLinks, null).SequenceEqual(new[] { sampleLinks[0], backup, other }))
            throw new Exception("相同路径刷新参数或同站备线排序异常");
        Log("PASS 赛事公开线路、域名限制与跨站优先顺序");
        ChangeTab(false);
        nav.SelectedItem = sources.Single(x => x.Room == BallLabel);
        await WaitRoomList();
        if (list.All(e => e.Upcoming))
            throw new IOException("当前暂无直播，已显示待开赛场次，未验证实播");
        Log("赛事 " + list.Count + " " + String.Join(",", list.Take(6).Select(x => x.Title)));
        query.Text = list[0].HomeTeam;
        Filter();
        if (rows.Items.Count < 1 || rows.Items.Cast<Entry>().Any(x => !x.Title.Contains(query.Text)))
            throw new Exception("球队筛选错误");
        query.Clear();
        Filter();
        await Task.Delay(400);
        Capture(w, "ball.png");
        if (testSwitch)
        {
            var selected = list.FirstOrDefault(x => x.ChannelGroup == "英超") ?? list.First();
            var deck = new Deck(this, selected, true);
            try
            {
                await deck.Start(true);
                await deck.CheckRoomSwitch(selected);
            }
            finally
            {
                deck.Close();
            }

            return;
        }

        if (!transition)
        {
            await WatchRooms(BallLabel, list.OrderByDescending(e => e.ChannelGroup == "西甲").ToList());
            return;
        }

        var currentMatch = list.OrderByDescending(e => e.ChannelGroup == "西甲").First();
        var earlier = currentMatch.CopyWebRow();
        earlier.Upcoming = true;
        var started = LiveMatch(earlier, list);
        if (started != currentMatch)
            throw new IOException("开赛匹配失败");
        var priorQueue = liveQueue;
        try
        {
            liveQueue = new List<Entry>();
            await Watch(started, true);
            Log("PASS 模拟待开赛转直播，原窗口实播 " + started.Title);
        }
        finally
        {
            liveQueue = priorQueue;
        }
    }
}
