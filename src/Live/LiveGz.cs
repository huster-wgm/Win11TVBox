using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    static readonly string[] gzTabs =
    {
        "足球",
        "篮球",
        "热门赛事"
    };
    // A single playback request owns the standby metadata. Never start a second
    // decoder or share the signal addresses with another match or player.
    sealed class GzStandby : IDisposable
    {
        readonly Func<CancellationToken, Task<Tuple<Entry, List<string>>>> lookup;
        readonly Func<bool> cancelled;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Stopwatch age = new Stopwatch();
        Task<Tuple<Entry, List<string>>> pending;
        Exception failure;
        bool disposed;
        public GzStandby(Func<CancellationToken, Task<Tuple<Entry, List<string>>>> read, Func<bool> cancel, bool prepare)
        {
            lookup = read;
            cancelled = cancel;
            if (prepare && !cancelled())
                pending = Read();
        }

        async Task<Tuple<Entry, List<string>>> Read()
        {
            failure = null;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                limit.CancelAfter(6000);
                try
                {
                    var result = await lookup(limit.Token);
                    limit.Token.ThrowIfCancellationRequested();
                    return result;
                }
                catch (Exception ex)
                {
                    failure = ex;
                    return null;
                }
                finally
                {
                    age.Restart();
                }
            }
        }

        public async Task<Tuple<Entry, List<string>>> Take()
        {
            if (disposed || cancelled())
                throw new OperationCanceledException();
            if (pending == null || age.ElapsedMilliseconds >= 10000 || failure != null && pending.IsCompleted)
                pending = Read();
            var result = await pending;
            if (disposed || cancelled())
                throw new OperationCanceledException();
            if (failure != null)
                throw new IOException(failure is OperationCanceledException ? "同场信号查询超时" : "同场信号查询失败", failure);
            return result;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            stop.Cancel();
            stop.Dispose();
        }
    }

    static async Task CheckGzStandby()
    {
        int calls = 0;
        bool disabled = true;
        var ready = new TaskCompletionSource<Tuple<Entry, List<string>>>();
        var result = Tuple.Create(new Entry { Id = "123456" }, new List<string>());
        Func<CancellationToken, Task<Tuple<Entry, List<string>>>> read = token =>
        {
            calls++;
            token.Register(() => ready.TrySetCanceled());
            return ready.Task;
        };
        using (var off = new GzStandby(read, () => disabled, true))
        {
            try
            {
                await off.Take();
                throw new IOException("关闭换源后仍使用备线");
            }
            catch (OperationCanceledException)
            {
            }

            if (calls != 0)
                throw new IOException("关闭换源后仍请求备线");
        }

        disabled = false;
        using (var active = new GzStandby(read, () => disabled, true))
        {
            if (calls != 1)
                throw new IOException("原站加载时未开始核对");
            var take = active.Take();
            if (calls != 1 || take.IsCompleted)
                throw new IOException("未等待进行中的核对");
            ready.SetResult(result);
            if (await take != result || calls != 1)
                throw new IOException("未复用核对结果");
        }

        ready = new TaskCompletionSource<Tuple<Entry, List<string>>>();
        using (var direct = new GzStandby(read, () => disabled, false))
        {
            if (calls != 1)
                throw new IOException("直链提前请求备线");
            var take = direct.Take();
            direct.Dispose();
            try
            {
                await take;
                throw new IOException("关闭播放器仍取得备线");
            }
            catch (OperationCanceledException)
            {
            }

            if (!ready.Task.IsCanceled || calls != 2)
                throw new IOException("未取消备线请求");
        }

        int attempts = 0;
        using (var retry = new GzStandby(token =>
        {
            if (++attempts == 1)
                throw new IOException("模拟预查询中断");
            return Task.FromResult(result);
        }, () => false, true))
        {
            if (await retry.Take() != result || attempts != 2)
                throw new IOException("预查询失败后未正常核对");
        }

        Log("PASS 吃瓜并行核对、单次查询、直链按需请求、关闭换源与退出取消");
    }

    static bool GzSite(D site)
    {
        return Read(site, "type") == "3" && Read(site, "key") == "吃瓜" && Read(site, "api") == "csp_LiveGzGuard";
    }

    static readonly SemaphoreSlim gzGate = new SemaphoreSlim(1, 1);
    static Process gzWorker;
    static readonly Stopwatch gzIdle = new Stopwatch();
    static void CloseGzWorker()
    {
        var worker = gzWorker;
        gzWorker = null;
        gzIdle.Reset();
        if (worker == null)
            return;
        using (worker)
        {
            try
            {
                if (!worker.HasExited)
                    worker.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    static Process StartGzWorker()
    {
        var folder = PluginPackage.Folder;
        var info = new ProcessStartInfo(Path.Combine(folder, "node.exe"), "LiveGz.cjs")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardError = true
        };
        info.EnvironmentVariables.Remove("NODE_OPTIONS");
        info.EnvironmentVariables.Remove("NODE_PATH");
        var worker = Process.Start(info);
        worker.BeginErrorReadLine();
        return worker;
    }

    static async Task<D> GzRequest(string key, Func<bool> cancelled)
    {
        if (!Regex.IsMatch(key, @"\A(?:1-hot|[12]-(?:0|[1-9]\d{5,11}))\z"))
            throw new IOException("吃瓜赛事编号无效");
        await PluginPackage.Require();
        while (!await gzGate.WaitAsync(80))
            if (cancelled())
                throw new OperationCanceledException();
        try
        {
            if (cancelled())
                throw new OperationCanceledException();
            // Leave a margin before the worker's own 30-second idle deadline.
            if (gzWorker != null && (gzWorker.HasExited || gzIdle.ElapsedMilliseconds >= 25000))
                CloseGzWorker();
            if (gzWorker == null)
                gzWorker = StartGzWorker();
            return await RunGzWorker(gzWorker, key, cancelled);
        }
        finally
        {
            gzGate.Release();
        }
    }

    sealed class GzUnavailable : IOException
    {
        public GzUnavailable(string message) : base(message)
        {
        }
    }

    static async Task<D> RunGzWorker(Process worker, string key, Func<bool> cancelled)
    {
        bool complete = false;
        try
        {
            var request = Encoding.ASCII.GetBytes(key + "\n");
            worker.StandardInput.BaseStream.Write(request, 0, request.Length);
            worker.StandardInput.BaseStream.Flush();
            var read = worker.StandardOutput.ReadLineAsync();
            var timer = Stopwatch.StartNew();
            while (!read.IsCompleted)
            {
                if (cancelled())
                    throw new OperationCanceledException();
                if (timer.ElapsedMilliseconds > 18000)
                    throw new GzUnavailable("吃瓜响应超时");
                await Task.WhenAny(read, Task.Delay(80));
            }

            if (cancelled())
                throw new OperationCanceledException();
            var line = await read;
            if (String.IsNullOrEmpty(line) || line.Length > 65536)
                throw new GzUnavailable("吃瓜未返回有效数据");
            var reply = Json(line);
            var result = Field(reply, "result");
            if (Read(reply, "key") != key || !result.ContainsKey(key.EndsWith("-0") || key == "1-hot" ? "list" : "lines"))
                throw new GzUnavailable("吃瓜返回了其他赛事的数据");
            complete = true;
            gzIdle.Restart();
            return result;
        }
        catch (GzUnavailable)
        {
            throw;
        }
        catch (IOException)
        {
            throw new GzUnavailable("吃瓜连接中断");
        }
        finally
        {
            if (!complete)
                CloseGzWorker();
        }
    }

    static List<Entry> GzCards(D result, DateTime now)
    {
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var item in Items(result, "list"))
        {
            var id = Read(item, "id");
            long seconds;
            if (!Regex.IsMatch(id, @"\A[12]-[1-9]\d{5,11}\z") || !long.TryParse(Read(item, "time"), out seconds) || seconds < 1 || seconds > 4102444800 || !seen.Add(id))
                continue;
            var start = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
            if (start < now.AddMinutes(-150) || start > now.AddHours(48))
                continue;
            var sport = id[0] == '1' ? "足球" : "篮球";
            var name = RoomText(Read(item, "name"));
            var prefix = Regex.Match(name, @"^\[([^\[\]]{1,32})\]\s*");
            var league = prefix.Groups[1].Value;
            var teams = Regex.Match(name.Substring(prefix.Length), @"^(.{1,64}?) VS (.{1,64})$");
            var title = sport + " · " + (league == "" ? "赛事" : league);
            var number = "场次 " + id.Substring(2);
            var time = start.AddHours(8).ToString("MM-dd HH:mm");
            var card = new Entry
            {
                Room = LiveGzLabel,
                Id = id,
                Label = "LIVE",
                MatchStart = start,
                Upcoming = start > now,
                Number = time,
                Title = title + "   " + number,
                HomeTeam = title,
                AwayTeam = number,
                ChannelGroup = "吃瓜",
                Detail = time + "   " + title + "   " + number
            };
            if (teams.Success)
            {
                card.GzTeams = true;
                card.ChannelGroup = title;
                card.HomeTeam = teams.Groups[1].Value;
                card.AwayTeam = teams.Groups[2].Value;
                card.Title = teams.Value;
                card.Detail += "   " + card.Title;
            }

            rows.Add(card);
        }

        return rows.OrderBy(x => x.Upcoming).ThenBy(x => Math.Abs((x.MatchStart - now).TotalSeconds)).ToList();
    }

    static string GzHint(Source src, int count)
    {
        return count == 0 ? "吃瓜暂无近期赛事" : "吃瓜   ·   " + src.ScheduleNote + "北京时间   ·   点击当前分类刷新，已开赛场次可能暂无信号";
    }

    static string ScheduleText(D result)
    {
        var rows = Items(result, "list").Take(100).Select(x => new { id = Read(x, "id"), time = Read(x, "time"), name = Read(x, "name") });
        return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { list = rows });
    }

    static List<Entry> SavedSchedule(string file, int minutes, int group)
    {
        var text = CachedText(file, minutes);
        if (text == null || text.Length > 65536)
            return null;
        try
        {
            var cards = GzCards(Json(text), DateTime.UtcNow);
            if (cards.Count > 0 && cards.Count <= 100 && cards.All(x => group == 2 || x.Id[0] == '1' + group))
                return cards;
        }
        catch (Exception)
        {
        }

        return null;
    }

    static async Task<List<Entry>> ReadSchedule(Source src, string file, bool force, Func<Task<D>> fetch, Func<bool> stale)
    {
        int group = src.RoomGroup;
        src.ScheduleNote = "";
        var cards = force ? null : SavedSchedule(file, 5, group);
        if (cards != null)
        {
            src.ScheduleNote = "本地赛程   ·   ";
            return cards;
        }

        D result;
        try
        {
            result = await fetch();
        }
        catch (GzUnavailable)
        {
            if (stale())
                throw new OperationCanceledException();
            cards = SavedSchedule(file, 30, group);
            if (cards == null)
                throw;
            src.ScheduleNote = "刷新失败，显示半小时内的本地赛程   ·   ";
            return cards;
        }

        if (stale())
            throw new OperationCanceledException();
        cards = GzCards(result, DateTime.UtcNow);
        SaveText(file, ScheduleText(result));
        return cards;
    }

    async Task<List<Entry>> GzPage(Source src)
    {
        int request = version;
        string key = new[]
        {
            "1-0",
            "2-0",
            "1-hot"
        }[src.RoomGroup];
        bool force = src.RefreshSchedule;
        src.RefreshSchedule = false;
        Func<bool> stale = () => request != version;
        var cards = await ReadSchedule(src, "livegz-" + key + ".json", force, () => GzRequest(key, stale), stale);
        if (autoSwitch)
            foreach (var index in gzIndex)
                index.Decorate(cards);
        return cards;
    }

    CancellationTokenSource gzNames;
    CancellationTokenSource signalScan;
    void CancelSignals()
    {
        if (signalScan == null)
            return;
        signalScan.Cancel();
        signalScan = null;
        if (InRooms)
        {
            status.Text = "已停止检查信号";
            Shortcuts();
        }
    }

    static async Task<bool> ProbeMatch(Entry match, CancellationToken stop)
    {
        if (match.Upcoming)
            return false;
        if (match.Room == BallLabel)
        {
            var links = await BallStreams(match, stop);
            return await ProbeBall(RoomOrder(links, null), (link, t) => Get(link, match.UA, t, match.Url), link => Task.FromResult(true), () => stop.IsCancellationRequested);
        }

        if (match.Room != LiveGzLabel)
            return false;
        var offers = await GzRequest(match.Id, () => stop.IsCancellationRequested);
        foreach (var line in GzLines(offers, match.Id))
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                if (HlsManifest(await Get(line.Url, line.UA ?? desktop, stop)))
                    return true;
            }
            catch (System.Net.Http.HttpRequestException)
            { /* Other commentary tracks may still be live. */
            }
        }

        return false;
    }

    async Task ScanSignals(Func<Entry, CancellationToken, Task<bool>> probe)
    {
        if (signalScan != null || gzNames != null || !InRooms || loading)
            return;
        var games = rows.Items.OfType<Entry>().Where(x => !x.Upcoming && (x.Room == LiveGzLabel || x.Room == BallLabel)).OrderBy(x => x.SignalChecked).Take(8).ToList();
        if (games.Count == 0)
        {
            status.Text = "当前筛选中没有已开赛的比赛";
            return;
        }

        int id = version, ready = 0, tested = 0;
        var snapshot = list;
        using (var scan = signalScan = new CancellationTokenSource(30000))
        {
            Func<bool> stale = () => signalScan != scan || version != id || list != snapshot || activeDeck != null || !InRooms;
            try
            {
                Shortcuts();
                foreach (var game in games)
                {
                    if (stale() || scan.IsCancellationRequested)
                        break;
                    status.Text = "正在检查 " + (tested + 1) + " / " + games.Count + "    " + game.Title;
                    string state;
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(scan.Token))
                    {
                        limit.CancelAfter(5000);
                        try
                        {
                            bool ok = await probe(game, limit.Token);
                            limit.Token.ThrowIfCancellationRequested();
                            state = ok ? "清单正常" : "未见清单";
                            if (ok)
                                ready++;
                        }
                        catch (OperationCanceledException)
                        {
                            state = "检查超时";
                        }
                        catch (Exception)
                        {
                            state = "检查失败";
                        }
                    }

                    if (stale() || scan.IsCancellationRequested)
                        break;
                    game.ReportSignal(DateTime.UtcNow.AddHours(8).ToString("HH:mm") + "  " + state);
                    tested++;
                }

                if (!stale())
                    status.Text = "已检查 " + tested + " 场，" + ready + " 场取得原站播放清单。" + (section.Room == LiveGzLabel && autoSwitch ? "点击播放时还会核对同场备线。" : "实际出画以播放为准。");
            }
            finally
            {
                if (signalScan == scan)
                {
                    signalScan = null;
                    if (InRooms && activeDeck == null)
                        Shortcuts();
                }
            }
        }
    }

    void GzNamesButton(StackPanel strip)
    {
        if (!autoSwitch || loading || !list.Any(x => x.Room == LiveGzLabel && !x.Upcoming && !x.GzTeams))
            return;
        var button = new Button
        {
            Content = gzNames == null ? "核对队名" : "核对中…",
            IsEnabled = gzNames == null && signalScan == null,
            FontSize = 13,
            ToolTip = "查询 88 看球已开赛场次，按项目、编号和开赛时间核对双方队名"
        };
        button.Click += async (s, e) => await UpdateGzNames();
        strip.Children.Add(button);
    }

    async Task UpdateGzNames()
    {
        if (gzNames != null || !autoSwitch || !InRooms || section.Room != LiveGzLabel)
            return;
        var cards = list;
        int request = version;
        Func<bool> stale = () => version != request || list != cards || !autoSwitch || activeDeck != null || !InRooms || section.Room != LiveGzLabel;
        using (var limit = gzNames = new CancellationTokenSource(9000))
        {
            try
            {
                Shortcuts();
                status.Text = "正在核对 88 看球同场队名…";
                var games = await BallPage(0, limit.Token);
                foreach (var group in cards.Where(x => !x.Upcoming && !x.GzTeams).GroupBy(x => x.Id[0]))
                {
                    if (stale())
                        return;
                    var candidates = games.Where(g => group.Any(x => SameGzTime(x, g)));
                    var index = new GzMatchIndex();
                    await FindLiveGzMatch(group.First().Id, candidates, e => BallStreams(e, limit.Token), () => stale() || limit.IsCancellationRequested, index);
                    if (stale())
                        return;
                    if (index.Decorate(cards) > 0)
                    {
                        gzIndex[group.Key - '1'] = index;
                        Filter(true);
                    }
                }

                if (!stale())
                    status.Text = "已开赛场次中 " + cards.Count(x => x.GzTeams && !x.Upcoming) + " 场可按队名搜索，其余保留场次编号";
            }
            catch (Exception)
            {
                if (!stale())
                    status.Text = "队名核对未完成，请稍后重试";
            }
            finally
            {
                gzNames = null;
                if (InRooms && section.Room == LiveGzLabel)
                    Shortcuts();
            }
        }
    }

    sealed class GzLine
    {
        public string Url, UA, Name;
    }

    static List<GzLine> GzLines(D result, string id, string previous = null)
    {
        var lines = new List<GzLine>();
        var paths = new HashSet<string>();
        if (previous != null && LiveGzId(previous) == id)
            paths.Add(new Uri(previous).AbsolutePath);
        foreach (var item in Items(result, "lines"))
        {
            string url = Read(item, "url");
            if (String.IsNullOrEmpty(id) || url == null || url.Length > 4096 || LiveGzId(url) != id)
                continue;
            string path = new Uri(url).AbsolutePath;
            if (!paths.Add(path))
                continue;
            var headers = new PlaybackHeaders();
            headers.Set("User-Agent", Read(item, "ua"));
            lines.Add(new GzLine { Url = url, UA = headers.Agent, Name = path.Contains("hd-zh-") ? "中文解说" : path.Contains("hd-en-") ? "英文解说" : "赛场原声" });
        }

        return lines;
    }

    static async Task CheckGzReuse()
    {
        CloseGzWorker();
        var timer = Stopwatch.StartNew();
        var football = await GzRequest("1-0", () => false);
        long first = timer.ElapsedMilliseconds;
        var worker = gzWorker;
        timer.Restart();
        var basketball = await GzRequest("2-0", () => false);
        long second = timer.ElapsedMilliseconds;
        if (worker != gzWorker || worker.HasExited || !Items(football, "list").Any() || !Items(basketball, "list").Any() || Items(football, "list").Any(x => !Read(x, "id").StartsWith("1-")) || Items(basketball, "list").Any(x => !Read(x, "id").StartsWith("2-")))
            throw new IOException("赛程进程复用或项目隔离错误");
        Log("PASS 吃瓜同一进程实测 足球 " + first + "ms，篮球 " + second + "ms");
        int polls = 0;
        var interrupted = GzRequest("1-hot", () => ++polls > 1);
        var fresh = GzRequest("1-0", () => false);
        try
        {
            await interrupted;
            throw new IOException("取消未生效");
        }
        catch (OperationCanceledException)
        {
        }

        var result = await fresh;
        if (gzWorker == worker || !Items(result, "list").Any() || Items(result, "list").Any(x => !Read(x, "id").StartsWith("1-")))
            throw new IOException("取消请求后新进程数据异常");
        Log("PASS 取消热门赛事请求后新进程返回足球赛程");
        worker = gzWorker;
        for (int n = 0; n < 340 && !worker.HasExited; n++)
            await Task.Delay(100);
        if (!worker.HasExited || worker.ExitCode != 0)
            throw new IOException("空闲进程未正常退出");
        if (!Items(await GzRequest("2-0", () => false), "list").Any() || gzWorker == worker)
            throw new IOException("未能重新启动适配器");
        Log("PASS 吃瓜后台空闲退出和按需重新启动");
    }

    async Task CheckGzCache()
    {
        string file = "test-gz-" + Guid.NewGuid().ToString("N") + ".json", path = Path.Combine(cachePath, file);
        var src = new Source
        {
            RoomGroup = 1
        };
        var now = DateTime.UtcNow;
        var row = new D
        {
            {
                "name",
                "[NBA] 甲 VS 乙"
            },
            {
                "id",
                "2-123456"
            },
            {
                "url",
                "https://example.org/private"
            },
            {
                "time",
                (long)(now.AddMinutes(20) - new DateTime(1970, 1, 1)).TotalSeconds
            }
        };
        var data = new D
        {
            {
                "list",
                new object[]
                {
                    row
                }
            }
        };
        Func<Task<D>> unavailable = () =>
        {
            throw new GzUnavailable("模拟赛程超时");
        };
        try
        {
            await ReadSchedule(src, file, false, () => Task.FromResult(data), () => false);
            var timer = Stopwatch.StartNew();
            var card = (await ReadSchedule(src, file, false, () =>
            {
                throw new Exception("缓存命中仍发起请求");
            }, () => false)).Single();
            if (!card.Upcoming || !card.GzTeams || card.AwayTeam != "乙" || card.ChannelGroup != "篮球 · NBA" || card.Url != null || File.ReadAllText(path).Contains("private") || SavedSchedule(file, 5, 0) != null)
                throw new IOException("赛程缓存内容错误");
            Log("PASS 吃瓜本地赛程 " + timer.ElapsedMilliseconds + "ms，保留联赛、对阵、开赛时间，隔离项目和播放地址");
            await ReadSchedule(src, file, true, unavailable, () => false);
            if (!src.ScheduleNote.Contains("刷新失败"))
                throw new IOException("强制刷新未回退");
            File.SetLastWriteTimeUtc(path, now.AddMinutes(-8));
            await ReadSchedule(src, file, false, unavailable, () => false);
            if (!src.ScheduleNote.Contains("刷新失败"))
                throw new IOException("过期赛程未回退");
            File.SetLastWriteTimeUtc(path, now.AddMinutes(-31));
            try
            {
                await ReadSchedule(src, file, false, unavailable, () => false);
                throw new IOException("使用过期赛程");
            }
            catch (GzUnavailable)
            {
            }

            try
            {
                await ReadSchedule(src, file, true, () => Task.FromResult(data), () => true);
                throw new IOException("取消后仍写入");
            }
            catch (OperationCanceledException)
            {
            }

            if (SavedSchedule(file, 30, 1) != null)
                throw new IOException("取消后覆盖缓存");
            Log("PASS 吃瓜强制刷新、超时回退、半小时过期、取消保护");
        }
        finally
        {
            File.Delete(path);
        }
    }

    async Task CheckSignals(bool live)
    {
        if (!GzSite(PluginSite(Json("{'key':'吃瓜','api':'csp_LiveGz','type':3}"))))
            throw new IOException("吃瓜别名未识别");
        ChangeTab(false);
        nav.SelectedItem = sources.Single(x => x.Room == (live ? LiveGzLabel : BallLabel));
        if (live)
        {
            section.RoomGroup = 1;
            ShowList(1);
            await WaitShelf();
            if (!list.Any(x => !x.Upcoming))
                throw new IOException("暂无已开赛篮球场次");
            await ScanSignals(ProbeMatch);
            if (!list.Any(x => x.SignalChecked != default(DateTime)) || list.Any(x => x.Url != null || x.Upcoming && x.SignalChecked != default(DateTime)) || activeDeck != null)
                throw new IOException("场次检查状态或地址留存错误");
            Log("PASS 吃瓜原站清单检查 " + status.Text);
            foreach (var game in list.Where(x => x.SignalChecked != default(DateTime)))
                Log(game.Title + " " + game.MatchState);
            Capture(w, "sports-signals.png");
            return;
        }

        ++version;
        loading = false;
        list = Enumerable.Range(0, 12).Select(i => new Entry { Title = "联赛 " + i, Id = i.ToString(), Room = BallLabel, HomeTeam = "甲", AwayTeam = "乙", ChannelGroup = "联赛", Upcoming = i == 0, Detail = "测试" }).ToList();
        Filter();
        if (!Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(x => Equals(x.Content, "检查信号")))
            throw new IOException("缺少赛事信号按钮");
        var checkedIds = new List<string>();
        await ScanSignals((game, t) =>
        {
            checkedIds.Add(game.Id);
            return Task.FromResult(game.Id == "1");
        });
        if (checkedIds.Count != 8 || checkedIds.Contains("0") || !list[1].MatchState.Contains("清单正常") || !list[2].MatchState.Contains("未见清单") || activeDeck != null)
            throw new IOException("检查误开播放器、数量或信号状态异常");
        query.Text = "联赛 1";
        var waiting = ScanSignals(async (game, t) =>
        {
            if (game.Id != "10")
                throw new IOException("筛选或未测优先异常");
            await Task.Delay(5000, t);
            return true;
        });
        if (waiting.IsCompleted)
            throw new IOException("检查没有进入等待");
        query.Clear();
        await waiting;
        if (signalScan != null || list[10].SignalChecked != default(DateTime))
            throw new IOException("取消后迟到信号覆盖");
        await CheckBallProbes();
        Log("PASS 赛事卡片检查上限、跳过待赛、筛选、未测优先、取消与无播放器启动");
    }

    async Task CheckGzNames()
    {
        var now = DateTime.UtcNow;
        var sample = GzCards(new D { { "list", new object[] { new D { { "name", "[NBA] 甲 VS 乙" }, { "id", "2-123456" }, { "time", (long)(now.AddMinutes(20) - new DateTime(1970, 1, 1)).TotalSeconds } } } } }, now).Single();
        if (!sample.GzTeams || !sample.Upcoming || sample.AwayTeam != "乙" || sample.ChannelGroup != "篮球 · NBA")
            throw new IOException("原始标题识别失败");
        ChangeTab(false);
        nav.SelectedItem = sources.Single(x => x.Room == LiveGzLabel);
        section.RoomGroup = 1;
        ShowList(1);
        await WaitShelf();
        Func<Button> find = () => Find<StackPanel>("shortcuts").Children.OfType<Button>().SingleOrDefault(b => Equals(b.Content, "核对队名"));
        bool saved = autoSwitch;
        try
        {
            autoSwitch = false;
            Shortcuts();
            if (find() != null)
                throw new IOException("关闭自动换源仍提供队名查询");
            autoSwitch = true;
            Shortcuts();
            var button = find();
            if (button == null)
                throw new IOException("没有可核对场次 " + status.Text);
            var timer = Stopwatch.StartNew();
            button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; gzNames != null && i < 120; i++)
                await Task.Delay(100);
            var game = list.FirstOrDefault(x => x.GzTeams && x.Detail.Contains("88 看球同场"));
            if (gzNames != null || game == null)
                throw new IOException("没有匹配的比赛 " + status.Text);
            query.Text = game.HomeTeam;
            Filter();
            if (!rows.Items.Contains(game) || !liveQueue.Contains(game) || activeDeck != null || game.Url != null)
                throw new IOException("队名过滤或播放状态错误");
            Log("PASS 吃瓜队名核对 " + list.Count(x => x.GzTeams) + " 场 " + timer.ElapsedMilliseconds + "ms，筛选 " + game.Title + "，未启动播放");
        }
        finally
        {
            autoSwitch = saved;
            query.Clear();
            Shortcuts();
        }
    }

    async Task CheckGzSwitch()
    {
        ChangeTab(false);
        var src = sources.Single(x => x.Room == LiveGzLabel);
        nav.SelectedItem = src;
        Find<System.Windows.Controls.StackPanel>("shortcuts").Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Content, gzTabs[1])).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await WaitShelf();
        var index = gzIndex[1];
        index.Until = DateTime.MinValue;
        var games = list.Where(e => !e.Upcoming && e.Detail.Contains("· NBA")).ToList();
        if (games.Count < 2)
            throw new IOException("需要两场同期 NBA 赛事进行换场验证");
        var saved = autoSwitch;
        try
        {
            autoSwitch = true;
            await Watch(games[0], true);
            var next = games.Skip(1).First(e => e.GzTeams && index.Get(e.Id) != null);
            var until = index.Until;
            query.Text = next.HomeTeam;
            Filter();
            if (!rows.Items.Contains(next) || !liveQueue.Contains(next) || activeDeck != null)
                throw new IOException("按队名筛选失败");
            var timer = Stopwatch.StartNew();
            await Watch(next, true);
            if (index.Until != until || activeDeck != null || !rows.Items.Contains(next))
                throw new IOException("换场重查赛程或返回异常");
            Log("PASS 按队名筛选后换场主窗口实播、返回并复用赛程。含连续画面检查 " + timer.ElapsedMilliseconds + "ms");
        }
        finally
        {
            autoSwitch = saved;
            query.Clear();
        }
    }

    async Task CheckGzPage(bool playback = false)
    {
        ChangeTab(false);
        var source = sources.Single(x => x.Room == LiveGzLabel);
        source.RefreshSchedule = true;
        nav.SelectedItem = source;
        int count = 0;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                section.RefreshSchedule = true;
                section.RoomGroup = i;
                ShowList(1);
            }

            for (int j = 0; j < 210 && loading; j++)
                await Task.Delay(100);
            if (loading || list.Any(e => e.Room != LiveGzLabel || e.Url != null) || rows.Items.Count != list.Count || status.Text.StartsWith("列表加载失败"))
                throw new IOException("吃瓜列表加载异常 " + status.Text);
            if (source.ScheduleNote != "")
                throw new IOException("未取得实时赛程 " + status.Text);
            count += list.Count;
            Log("吃瓜 " + gzTabs[i] + " " + list.Count + " 场，其中已开赛 " + list.Count(e => !e.Upcoming));
            if (liveQueue.Any(e => e.Upcoming) || liveQueue.Count != list.Count(e => !e.Upcoming))
                throw new IOException("吃瓜播放队列不符");
            var future = list.FirstOrDefault(e => e.MatchStart > DateTime.UtcNow.AddMinutes(1));
            if (future != null)
            {
                Play(future);
                if (activeDeck != null || !status.Text.Contains("预计"))
                    throw new IOException("待开赛误播放");
            }

            if (i == 2)
                continue;
            if (playback)
            {
                // A listed match can have no signal. Try a bounded sample of distinct fixtures.
                var candidates = list.Where(e => !e.Upcoming).OrderByDescending(e => e.GzTeams)
                    .ThenByDescending(e => e.Detail.Contains("· NBA")).ThenByDescending(e => e.MatchStart)
                    .GroupBy(e => e.Id).Select(g => g.First()).Take(3).ToArray();
                foreach (var live in candidates)
                {
                    try
                    {
                        var deck = new Deck(this, live, true);
                        try
                        {
                            await deck.Start(true);
                            Log("PASS 吃瓜赛事入口主窗口出画，实际来源 " + deck.Actual + "，已核对队名 " + list.Count(x => x.GzTeams) + " 场");
                        }
                        finally
                        {
                            deck.Close();
                        }

                        return;
                    }
                    catch (Exception ex)
                    {
                        Log(gzTabs[i] + " 实播未通过 " + ex.GetType().Name);
                        if (activeDeck != null)
                            throw new IOException("播放失败未恢复列表");
                    }
                }

                continue;
            }

            foreach (var entry in list.Where(e => !e.Upcoming).Take(3))
            {
                var lines = GzLines(await GzRequest(entry.Id, () => false), entry.Id);
                if (lines.Count == 0)
                    continue;
                Log("PASS 吃瓜原插件返回同项目、同编号的直播地址 " + lines.Count + " 条");
                foreach (var line in lines)
                {
                    try
                    {
                        var manifest = await Get(line.Url, line.UA ?? desktop);
                        if (HlsManifest(manifest))
                        {
                            await Watch(entry, true);
                            break;
                        }
                        else
                            Log("吃瓜原站未返回 HLS 清单");
                    }
                    catch (Exception ex)
                    {
                        Log("吃瓜原站 " + line.Name + " 试播失败 " + ex.GetType().Name);
                    }
                }

                break;
            }
        }

        if (playback)
            throw new IOException("未验证到可播的吃瓜赛事");
        if (count == 0)
            throw new IOException("暂无可核对的吃瓜赛事");
        Log("PASS 吃瓜原插件赛程已加载到主窗口，信号结果单列");
    }
}
