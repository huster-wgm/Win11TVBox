using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    async Task<List<Entry>> ReadFilm(Entry film, CancellationToken stop = default(CancellationToken))
    {
        var data = film.Site != null ? await NativeEpisodes(film, stop) : await LibPage(film.LibPath, film, stop);
        if (data.Count == 0)
            throw new Exception("没有可用分集");
        foreach (var g in data.GroupBy(e => e.Label))
        {
            int n = g.Count();
            string kind = film.WorkType;
            if (kind == null && n > 1 && g.All(e => Regex.IsMatch(EpisodeKey(e.Title), @"^集\d+$")))
                kind = "剧集";
            foreach (var e in g)
            {
                e.WorkType = e.WorkType ?? kind;
                e.Single = n == 1;
                if (e.Series == "")
                    e.Series = film.Title;
            }
        }

        IdentifySparseEpisodes(data);
        MarkSeriesLines(data);
        return data;
    }

    // Only combine numbered tracks returned together by the same detail request.
    static void MarkSeriesLines(List<Entry> data)
    {
        object set = new object ();
        bool multi = data.Select(x => x.Label).Distinct().Skip(1).Any();
        foreach (var e in data)
            e.EpisodeSet = multi && e.WorkType == "剧集" && !e.ShortForm && !e.FeedSound && !String.IsNullOrWhiteSpace(e.Series) && (e.PlayId != null || e.LibPath != null) ? set : null;
    }

    static int SeriesNumber(Entry e)
    {
        string key = EpisodeKey(e.Title);
        return Regex.IsMatch(key, @"\A集[1-9][0-9]{0,4}\z") ? Int32.Parse(key.Substring(1)) : 0;
    }

    static Entry[] CompleteSeriesQueue(Entry active, Entry[] line, Entry[] pool, bool enabled)
    {
        if (!enabled || active.EpisodeSet == null || line.Length == 0 || !line.Contains(active))
            return line;
        Func<Entry, bool> same = e => e.EpisodeSet == active.EpisodeSet && e.Site == active.Site && e.Series == active.Series && e.Year == active.Year && e.WorkType == "剧集";
        var ordered = new SortedDictionary<int, Entry>();
        int last = 0;
        foreach (var e in line)
        {
            if (!same(e))
                return line;
            int n = SeriesNumber(e);
            if (n <= last)
                return line; // Keep specials, duplicates and custom order unchanged.
            ordered.Add(n, e);
            last = n;
        }

        foreach (var group in pool.Where(e => same(e) && e.Label != active.Label).GroupBy(e => e.Label))
        {
            var numbers = group.GroupBy(SeriesNumber).Where(g => g.Key > 0).ToArray();
            if (numbers.Any(g => g.Count() != 1))
                continue;
            foreach (var g in numbers)
                if (!ordered.ContainsKey(g.Key))
                    ordered.Add(g.Key, g.First());
        }

        if (ordered.Count == line.Length)
            return line;
        int low = SeriesNumber(line[0]), high = last;
        while (ordered.ContainsKey(low - 1))
            low--;
        while (ordered.ContainsKey(high + 1))
            high++;
        return ordered.Where(x => x.Key >= low && x.Key <= high).Select(x => x.Value).ToArray();
    }

    // A second line on the same detail page can contain just one replacement episode.
    // Require corroboration from a numbered series on that page, never a search result.
    static void IdentifySparseEpisodes(List<Entry> rows)
    {
        if (!rows.Any(x => x.Single && x.WorkType == null && x.Site != null))
            return;
        var series = rows.Where(x => !x.Single && x.WorkType == "剧集" && !x.ShortForm && !x.FeedSound && x.Site != null).ToLookup(x => EpisodeKey(x.Title));
        foreach (var item in rows.Where(x => x.Single && x.WorkType == null && !x.ShortForm && !x.FeedSound && x.Site != null))
        {
            string key = EpisodeKey(item.Title);
            if (!Regex.IsMatch(key, @"\A集[1-9][0-9]{0,4}\z") || String.IsNullOrEmpty(item.Series))
                continue;
            if (series[key].Any(x => x.Site == item.Site && x.Label != item.Label && x.Series == item.Series && x.Year == item.Year))
                item.WorkType = "剧集";
        }
    }

    async Task<List<Entry>> Equivalent(Source src, string title, string year, Func<bool> cancel, Entry known = null, CancellationToken stop = default(CancellationToken), string workType = null, Entry episode = null)
    {
        List<Entry> results;
        try
        {
            if (known == null && Pd(src.Site) && !String.IsNullOrEmpty(year) &&
                (PdSaved(src.Site, false) == null || PdSaved(src.Site, true) == null))
                known = await PdPublicTitle(src.Site, title, year, stop);
            results = known != null ? new List<Entry>
            {
                known
            }

            : await SearchProvider(src, 1, stop);
        }
        catch (FeedBusy ex)
        {
            results = ex.Local;
        }

        var hits = results.Where(f => !f.ShortForm && CompatibleType(workType, f.WorkType) && SameWork(f.Title, f.Year, title, year)).ToArray();
        if (hits.Length == 0 && episode != null)
        {
            var aliases = results.Where(f => !f.ShortForm && f.WorkType != "电影" && GimyAlias(episode, f.Site, f.Title, f.Year)).Take(2).ToArray();
            if (aliases.Length != 1 || cancel())
                return null;
            var episodes = await ReadFilm(aliases[0], stop);
            return episodes.Any(x => MatchEpisode(episode, x)) ? episodes : null;
        }

        if ((Gz(src.Site) || Pd(src.Site)) && year != "")
            hits = hits.Where(f => f.Year == year).ToArray();
        if (hits.Length > 3 || hits.Length > 1 && year == "")
            return null;
        var matches = new List<List<Entry>>();
        foreach (var f in hits.Take(3))
        {
            if (cancel())
                throw new OperationCanceledException();
            List<Entry> a;
            try
            {
                a = await ReadFilm(f, stop);
            }
            catch (LibDiskOnlyException)
            {
                continue;
            }

            if (!a[0].ShortForm && CompatibleType(workType, a[0].WorkType) && SameWork(a[0].Series, a[0].Year, title, year))
                matches.Add(a);
        }

        return matches.Count == 1 ? matches[0] : null;
    }

    // Probe metadata concurrently on the UI context. Only one candidate may own the player.
    static async Task<bool> ProbeRoutes<T>(IEnumerable<Func<CancellationToken, Task<T>>> requests, Func<T, Task<bool>> accept, Func<bool> cancel, Func<T, double> cost = null)
        where T : class
    {
        using (var batch = new CancellationTokenSource())
        {
            var token = batch.Token;
            var pending = new List<Task<T>>();
            var jobs = new Queue<Func<CancellationToken, Task<T>>>(requests);
            Func<Func<CancellationToken, Task<T>>, Task<T>> probe = async job =>
            {
                try
                {
                    return await job(token);
                }
                catch (Exception)
                {
                    return null;
                }
            };
            try
            {
                while (jobs.Count > 0 || pending.Count > 0)
                {
                    if (cancel())
                        throw new OperationCanceledException();
                    while (jobs.Count > 0 && pending.Count < 4 && !pending.Any(t => t.IsCompleted))
                        pending.Add(probe(jobs.Dequeue()));
                    var ready = Task.WhenAny(pending);
                    while (!ready.IsCompleted)
                    {
                        await Task.WhenAny(ready, Task.Delay(150));
                        if (cancel())
                            throw new OperationCanceledException();
                    }

                    var done = await ready;
                    // Give already-running faster sources a bounded chance, never wait for a whole batch.
                    if (cost != null && done.Result != null && pending.Count > 1)
                    {
                        if (cost(done.Result) > StartupHistory.Neutral || pending.IndexOf(done) > 0)
                        {
                            var remaining = pending.Where(t => !t.IsCompleted).ToArray();
                            if (remaining.Length > 0) await Task.WhenAny(Task.WhenAny(remaining), Task.Delay(180, token));
                        }
                        if (cancel()) throw new OperationCanceledException();
                        done = pending.Where(t => t.IsCompleted && t.Result != null).OrderBy(t => cost(t.Result)).First();
                    }
                    pending.Remove(done);
                    var rows = await done;
                    if (rows != null && await accept(rows))
                        return true;
                }

                return false;
            }
            finally
            {
                batch.Cancel();
            }
        }
    }

    IEnumerable<Func<CancellationToken, Task<List<Entry>>>> AlternativeJobs(Entry original, string title, Entry[] grouped, Func<bool> cancel, Func<Source, bool> include = null)
    {
        // A Guazi short drama with a placeholder year can share its title with a series.
        if (original.ShortForm || ShortDrama(original.Site) || Gz(original.Site) && String.IsNullOrEmpty(original.Year))
            yield break;
        var search = WithoutReleaseYear(title, original.Year);
        if (original.PlayId != null)
            search = GimyBase(original.Site, search);
        var plans = Providers(search, false).Where(s => s.Name != Origin(original) && (include == null || include(s))).Select(s => new { Provider = s, Known = (grouped ?? new Entry[0]).FirstOrDefault(f => f.Site == s.Site && Origin(f) == s.Name && CompatibleType(original.WorkType, f.WorkType) && (SameWork(f.Title, f.Year, title, original.Year) || original.PlayId != null && GimyAlias(original, f.Site, f.Title, f.Year))) }).OrderBy(x => StartupCost(x.Provider)).ThenByDescending(x => x.Known != null).ThenByDescending(x => x.Known != null && KnownNativeFilm(x.Known)).ToArray();
        foreach (var x in plans)
            yield return stop => Equivalent(x.Provider, title, original.Year, () => stop.IsCancellationRequested || cancel(), x.Known, stop, original.WorkType, original.PlayId == null ? null : original);
    }

    async Task<List<Entry>> OpenFilm(Entry film, Func<bool> cancel)
    {
        try
        {
            return await ReadFilm(film);
        }
        catch (Exception)
        {
            if (!autoSwitch || cancel() || IsMdd(film.Site) || Listening(film.Site) || Music(film.Site))
                throw;
        }

        status.Text = "原来源暂无分集，正在并行查找其他来源…";
        List<Entry> found = null;
        if (await ProbeRoutes(AlternativeJobs(film, film.Title, film.Versions, cancel), rows =>
        {
            found = rows;
            return Task.FromResult(true);
        }, cancel))
            return found;
        throw new Exception("没有找到匹配的分集，请手动选择其他影片。");
    }

    static readonly Dictionary<string, string> StationNames = new Dictionary<string, string>
    {
        {
            "1",
            "综合"
        },
        {
            "2",
            "财经"
        },
        {
            "3",
            "综艺"
        },
        {
            "4",
            "中文国际"
        },
        {
            "5",
            "体育"
        },
        {
            "5+",
            "体育赛事"
        },
        {
            "6",
            "电影"
        },
        {
            "7",
            "国防军事"
        },
        {
            "8",
            "电视剧"
        },
        {
            "9",
            "纪录"
        },
        {
            "10",
            "科教"
        },
        {
            "11",
            "戏曲"
        },
        {
            "12",
            "社会与法"
        },
        {
            "13",
            "新闻"
        },
        {
            "14",
            "少儿"
        },
        {
            "15",
            "音乐"
        },
        {
            "16",
            "奥林匹克"
        },
        {
            "17",
            "农业农村"
        }
    };
    static string StationId(string title)
    {
        string s = Canon(title).Replace('＋', '+');
        var cctv = Regex.Match(s, @"^CCTV-?([0-9]+\+?)(.*)$");
        if (cctv.Success)
        {
            string number = cctv.Groups[1].Value, suffix = cctv.Groups[2].Value, name;
            if (StationNames.TryGetValue(number, out name) && (suffix == "" || suffix == name || suffix == "-" + name))
                return "CCTV" + number;
            return "";
        }

        return Regex.IsMatch(s, @"^[\u4e00-\u9fff]{2,8}卫视$") ? s : "";
    }

    static bool SameStation(Entry first, Entry candidate)
    {
        if (candidate.Label != "LIVE" || candidate.Room != null || first.Room != null)
            return false;
        var station = StationId(first.Title);
        if (station != "")
            return station == StationId(candidate.Title);
        return first.PlaylistSource == candidate.PlaylistSource && first.ChannelGroup == candidate.ChannelGroup && Canon(first.Title) != "" && Canon(first.Title) == Canon(candidate.Title);
    }

    static Entry CachedStation(Entry first)
    {
        var src = first.PlaylistSource;
        if (src == null || src.InlineChannels || src.Channels == null || src.ChannelsUntil <= DateTime.UtcNow || first.Room != null || !Media(first.Url) || String.IsNullOrEmpty(new Uri(first.Url).Query))
            return null;
        string path = new Uri(first.Url).GetLeftPart(UriPartial.Path);
        var matches = src.Channels.Where(e => e.PlaylistSource == src && first.ChannelGroup == e.ChannelGroup && first.UA == e.UA && first.Referer == e.Referer && SameStation(first, e) && new Uri(e.Url).GetLeftPart(UriPartial.Path) == path).Take(2).ToArray();
        return matches.Length == 1 && matches[0].Url != first.Url ? matches[0] : null;
    }

    static List<Entry> UpdatedStation(Entry first, List<Entry> entries)
    {
        var path = new Uri(first.Url).GetLeftPart(UriPartial.Path);
        return entries.Where(e => e.PlaylistSource == first.PlaylistSource && e.ChannelGroup == first.ChannelGroup && SameStation(first, e) && PlaybackKey(e) != PlaybackKey(first)).OrderByDescending(e => new Uri(e.Url).GetLeftPart(UriPartial.Path) == path).ToList();
    }

    static async Task<List<Entry>> RefreshStation(Entry first, CancellationToken stop)
    {
        var source = first.PlaylistSource;
        var now = DateTime.UtcNow;
        if (source.Channels != null && source.ChannelsUntil > now)
        {
            var cached = UpdatedStation(first, source.Channels);
            if (source.NextStationRefresh > now || cached.Count > 0 && !source.Channels.Any(e => e.Url == first.Url && e.UA == first.UA && e.Referer == first.Referer))
                return cached;
        }

        if (source.NextStationRefresh > now)
            return new List<Entry>();
        source.NextStationRefresh = now.AddSeconds(30);
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            deadline.CancelAfter(6500);
            try
            {
                var fresh = await ReadChannels(source, null, deadline.Token, true);
                return UpdatedStation(first, fresh);
            }
            catch (OperationCanceledException)
            {
                if (stop.IsCancellationRequested)
                    source.NextStationRefresh = DateTime.MinValue;
                throw;
            }
        }
    }

    async Task<Entry> AlternateStation(Entry first, Func<Entry[], Task<Entry>> choose, Func<bool> cancel)
    {
        var source = first.PlaylistSource;
        if (source == null || first.Room != null || String.IsNullOrWhiteSpace(first.Title))
            return null;
        var jobs = new List<Func<CancellationToken, Task<List<Entry>>>>();
        if (!source.InlineChannels && Media(source.Url) && Media(first.Url))
            jobs.Add(stop => RefreshStation(first, stop));
        if (StationId(first.Title) != "")
        {
            foreach (var other in ChannelFeeds(source).Where(s => s != source).OrderBy(x => startup.Cost(LiveKey(x))))
                jobs.Add(async stop => (await ReadChannels(other, null, stop)).Where(e => SameStation(first, e)).ToList());
        }

        if (jobs.Count == 0)
            return null;
        status.Text = "正在刷新直播列表，查找 " + first.Title;
        Entry selected = null;
        await ProbeRoutes(jobs, async channels =>
        {
            selected = await choose(channels.ToArray());
            return selected != null;
        }, cancel, channels => StartupCost(channels.FirstOrDefault()));
        return selected;
    }

    sealed class WarmRoute
    {
        public Entry Selected;
        public Entry[] Pool;
        // Owned by one playback attempt. Never store signed playlists on catalogue rows.
        readonly Dictionary<string, Tuple<DateTime, VodTrack>> playlists = new Dictionary<string, Tuple<DateTime, VodTrack>>();
        public bool Trace;
        public async Task<byte[]> Probe(Entry ep, CancellationToken stop)
        {
            if (!Trace)
                return await ReadManifest(ep, stop, this);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string result = "失败";
            try
            {
                var data = await ReadManifest(ep, stop, this);
                result = HlsManifest(data) ? "有效" : "无效";
                return data;
            }
            catch (Exception ex)
            {
                result = ex.GetType().Name + " " + System.Text.RegularExpressions.Regex.Match(ex.Message, @"\b[45]\d\d\b").Value;
                throw;
            }
            finally
            {
                Log("预检 " + Origin(ep) + " " + ep.Label + " " + result + " " + timer.ElapsedMilliseconds + "ms");
            }
        }

        public async Task<byte[]> Verify(string key, string url, Uri response, byte[] bytes, Func<string, Task<byte[]>> fetchChild, CancellationToken stop)
        {
            if (response == null || response.AbsoluteUri != new Uri(url).AbsoluteUri || !ExtraEndpoint(url))
                return bytes;
            var child = SingleHlsVariant(url, bytes);
            if (child == null)
                return bytes;
            if (child != url)
            {
                if (!ExtraEndpoint(child))
                    return bytes;
                if (Trace)
                    Log("预检同站子清单 " + new Uri(child).IdnHost);
                stop.ThrowIfCancellationRequested();
                bytes = await fetchChild(child);
                stop.ThrowIfCancellationRequested();
                if (bytes == null || !HlsManifest(bytes))
                    return new byte[0];
            }

            bool complete = CompleteVodPlaylist(bytes);
            if (!complete && child == url)
                return bytes;
            lock (playlists)
            {
                if (playlists.Count >= 4)
                    playlists.Remove(playlists.OrderBy(p => p.Value.Item1).First().Key);
                playlists[key] = Tuple.Create(DateTime.UtcNow.AddSeconds(12), new VodTrack { Url = child, Playlist = complete ? bytes : null });
            }

            return bytes;
        }

        public VodTrack Take(string url, string agent, string referer)
        {
            string key = HlsKey(url, agent, referer);
            lock (playlists)
            {
                Tuple<DateTime, VodTrack> item;
                if (!playlists.TryGetValue(key, out item))
                    return null;
                playlists.Remove(key);
                return item.Item1 > DateTime.UtcNow ? item.Item2 : null;
            }
        }
    }

    static bool NativeHls(Entry ep)
    {
        return ep.Site != null && ep.Site.Api == null && !ep.ShortForm && ep.Label != "LIVE" && (ep.Site.Key == "光影" || ep.Site.Key == "热播" || ep.Site.Key == "奶酪" || ep.Site.Key == "韩迷" || ep.Site.Key == "糯米" || Jianpian(ep.Site)) && Hls(ep.PlayId);
    }

    static bool StandardFeed(Catalog site)
    {
        return site != null && site.Api != null && (site.Format == "0" || site.Format == "1");
    }

    static string FeedHls(Entry ep, PlaybackHeaders headers)
    {
        if (!StandardFeed(ep.Site) || ep.PlayId == null || !FeedMedia(ep.PlayId))
            return null;
        headers.Agent = ep.UA;
        headers.Referer = ep.Referer;
        string url = FeedStream(ep, headers);
        return Hls(url) ? url : null;
    }

    static bool ProbeHls(Entry ep)
    {
        if (NativeHls(ep))
            return true;
        if (ep.ShortForm || ep.Label == "LIVE" || ShortDrama(ep.Site) || !StandardFeed(ep.Site))
            return false;
        var url = FeedHls(ep, new PlaybackHeaders());
        return url != null && ExtraEndpoint(url);
    }

    // A feed may specify its own HTTP headers. Never send those on to a redirect.
    static readonly System.Net.Http.HttpClient feedProbe = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate })
    {
        MaxResponseContentBufferSize = 1024 * 1024
    };
    static async Task<byte[]> ReadManifest(Entry ep, CancellationToken stop, WarmRoute batch)
    {
        bool native = NativeHls(ep);
        if (native && (ep.UA != null || ep.Referer != null))
            return await Get(ep.PlayId, ep.UA ?? mobile, stop, ep.Referer);
        var headers = new PlaybackHeaders();
        var path = native ? ep.PlayId : FeedHls(ep, headers);
        if (path == null || !native && !ExtraEndpoint(path))
            return new byte[0];
        string key = HlsKey(path, headers.Agent, headers.Referer);
        using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, path))
        {
            if (!req.Headers.UserAgent.TryParseAdd(headers.Agent ?? mobile))
                return new byte[0];
            if (headers.Referer != null)
                req.Headers.Referrer = new Uri(headers.Referer);
            using (var response = await (native ? http : feedProbe).SendAsync(req, stop))
            {
                if (batch.Trace)
                    Log("预检主清单 " + new Uri(path).IdnHost + " HTTP " + (int)response.StatusCode);
                if (!response.IsSuccessStatusCode)
                    return new byte[0];
                var bytes = await response.Content.ReadAsByteArrayAsync();
                if (!stop.IsCancellationRequested && (int)response.StatusCode == 200)
                    return await batch.Verify(key, path, response.RequestMessage.RequestUri, bytes, child => ReadVodPlaylist(child, headers.Referer, stop, headers.Agent ?? mobile), stop);
                return bytes;
            }
        }
    }

    // Different catalogues can publish the very same stream. Keep query and request headers distinct.
    static string HlsKey(string url, string agent, string referer)
    {
        return "hls\n" + new Uri(url).AbsoluteUri + "\n" + agent + "\n" + referer;
    }

    static string PlaybackKey(Entry ep)
    {
        if (NativeHls(ep))
            return HlsKey(ep.PlayId, ep.UA, ep.Referer);
        var headers = new PlaybackHeaders();
        var path = FeedHls(ep, headers);
        if (path != null)
            return HlsKey(path, headers.Agent, headers.Referer);
        return Origin(ep) + "|" + ep.Label + "|" + (ep.PlayId ?? ep.LibPath ?? ep.Url) + (ep.Label == "LIVE" ? "\n" + ep.UA + "\n" + ep.Referer : "");
    }

    // One budget across all catalogues, including multi-line results for a single title.
    static readonly SemaphoreSlim manifestSlots = new SemaphoreSlim(4, 4);
    static async Task<Entry> FindManifest(Entry first, Entry[] pool, HashSet<string> seen, Func<Entry, CancellationToken, Task<byte[]>> fetch, CancellationToken stop, Func<bool> cancel, bool background = false)
    {
        var candidates = pool.Where(x => MatchEpisode(first, x) && ProbeHls(x)).GroupBy(PlaybackKey).Select(g => g.First()).Take(16).ToArray();
        Entry selected = null;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            // The parent token bounds startup to 4s and stalled playback to 7.5s.
            // Keep the shorter foreground budget and rotate large batches promptly.
            limit.CancelAfter(background ? 7500 : 2400);
            var jobs = candidates.Select(ep => new Func<CancellationToken, Task<Entry>>(async batch =>
            {
                using (var request = CancellationTokenSource.CreateLinkedTokenSource(batch, limit.Token))
                {
                    await manifestSlots.WaitAsync(request.Token);
                    try
                    {
                        lock (seen)
                            if (!seen.Add(PlaybackKey(ep)))
                                return null;
                        if (candidates.Length > 4)
                            request.CancelAfter(background ? 1600 : 1100);
                        var data = await fetch(ep, request.Token);
                        return !request.IsCancellationRequested && HlsManifest(data) ? ep : null;
                    }
                    finally
                    {
                        manifestSlots.Release();
                    }
                }
            }));
            try
            {
                await ProbeRoutes(jobs, ep =>
                {
                    selected = ep;
                    return Task.FromResult(true);
                }, () => limit.IsCancellationRequested || cancel());
            }
            catch (OperationCanceledException)
            {
                if (stop.IsCancellationRequested || cancel())
                    throw;
            }
        }

        stop.ThrowIfCancellationRequested();
        return selected;
    }

    static bool KnownNativeFilm(Entry film)
    {
        if (StandardFeed(film.Site))
            return !ShortDrama(film.Site) && !String.IsNullOrWhiteSpace(film.FilmId) && ExtraEndpoint(film.Site.Api);
        if (film.Site == null || film.Site.Api != null)
            return false;
        return Jianpian(film.Site) || film.Site.Key == "糯米" ? Regex.IsMatch(film.FilmId ?? "", @"\A[1-9][0-9]{0,11}\z") : Regex.IsMatch(film.FilmId ?? "", @"\A(gy|nl|hj|ff|lz):[0-9]+\z");
    }

    // Race metadata and manifests, but serialize decoder access. Keep unverified routes for a final retry.
    async Task<WarmRoute> ProbeEpisodes(Entry first, IEnumerable<Func<CancellationToken, Task<List<Entry>>>> jobs, Func<Entry, CancellationToken, Task<byte[]>> fetch, Func<Entry, Task<bool>> attempt, Func<bool> cancel, HashSet<string> attempted = null)
    {
        var deferred = new List<WarmRoute>();
        var checkedUrls = attempted == null ? new HashSet<string>() : new HashSet<string>(attempted);
        WarmRoute winner = null;
        var plans = jobs.ToArray();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var checks = plans.Select(job => new Func<CancellationToken, Task<WarmRoute>>(async stop =>
        {
            var rows = await job(stop);
            if (rows == null)
                return null;
            stop.ThrowIfCancellationRequested();
            var pool = rows.ToArray();
            var candidate = rows.FirstOrDefault(x => MatchEpisode(first, x));
            if (candidate == null)
                return null;
            bool hls = ProbeHls(candidate);
            // A cached web episode can arrive synchronously. Give direct manifests a short head start.
            if (!hls && plans.Length > 1 && StartupCost(candidate) >= StartupHistory.Neutral && (Pd(candidate.Site) || Gz(candidate.Site) || Wencai(candidate.Site) || IsWebVod(candidate.Site) || candidate.LibPath != null))
            {
                var delay = 500 - (int)elapsed.ElapsedMilliseconds;
                if (delay > 0)
                    await Task.Delay(delay, stop);
            }

            var pick = hls ? await FindManifest(first, pool, checkedUrls, fetch, stop, cancel) : candidate;
            return new WarmRoute
            {
                Selected = pick,
                Pool = pool
            };
        }));
        await ProbeRoutes(checks, async route =>
        {
            if (cancel())
                throw new OperationCanceledException();
            if (route.Selected != null && await attempt(route.Selected))
            {
                winner = route;
                return true;
            }

            foreach (var ep in route.Pool.Where(x => MatchEpisode(first, x)).Take(3))
                if (ep != route.Selected)
                    deferred.Add(new WarmRoute { Selected = ep, Pool = route.Pool });
            return false;
        }, cancel, route => StartupCost(route.Selected));
        if (winner != null)
            return winner;
        foreach (var route in deferred.OrderBy(x => StartupCost(x.Selected)))
        {
            if (cancel())
                throw new OperationCanceledException();
            if (await attempt(route.Selected))
                return route;
        }

        return null;
    }

    // Only preflight known, same-episode alternatives. The foreground decoder keeps ownership.
    async Task PrimeRoute(Entry first, Entry[] local, WarmRoute ready, CancellationToken stop, Func<Entry, CancellationToken, Task<byte[]>> fetch)
    {
        if (stop.IsCancellationRequested)
            return;
        var jobs = new List<Func<CancellationToken, Task<WarmRoute>>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (ProbeHls(first))
            seen.Add(PlaybackKey(first));
        Func<Entry[], CancellationToken, Task<WarmRoute>> check = async (pool, token) =>
        {
            var pick = await FindManifest(first, pool, seen, fetch, token, () => false, true);
            return pick == null ? null : new WarmRoute
            {
                Selected = pick,
                Pool = pool
            };
        };
        if (local.Any(x => x != first && MatchEpisode(first, x) && ProbeHls(x)))
            jobs.Add(token => check(local, token));
        if (parent != null && versions != null && !String.IsNullOrEmpty(first.Year))
        {
            foreach (var src in Providers(first.Series, false).Where(x => x.Site != null && x.Site != first.Site))
            {
                var known = versions.FirstOrDefault(x => x.Site == src.Site && !x.ShortForm && x.Year == first.Year && SameWork(first.Series, first.Year, x.Title, x.Year) && KnownNativeFilm(x));
                if (known == null)
                    continue;
                jobs.Add(async token =>
                {
                    var rows = await Equivalent(src, first.Series, first.Year, () => token.IsCancellationRequested, known, token, first.WorkType);
                    return rows == null ? null : await check(rows.ToArray(), token);
                });
                // Keep four requests active, filling freed slots until the shared deadline.
                if (jobs.Count == 16)
                    break;
            }
        }

        await ProbeRoutes(jobs, rows =>
        {
            if (stop.IsCancellationRequested)
                return Task.FromResult(false);
            ready.Selected = rows.Selected;
            ready.Pool = rows.Pool;
            return Task.FromResult(true);
        }, () => stop.IsCancellationRequested, route => StartupCost(route.Selected));
    }

    static async Task<Task> WaitForDecoder(Task playback, Task reading, int timeout, Task warm)
    {
        using (var stop = new CancellationTokenSource())
        {
            var deadline = Task.Delay(timeout, stop.Token);
            var finished = await Task.WhenAny(playback, reading, deadline, warm ?? deadline);
            stop.Cancel();
            return finished;
        }
    }

    async Task<Task> WaitForMedia(Entry ep, Entry[] pool, WarmRoute standby, Task playback, Task reading, int timeout)
    {
        using (var stop = new CancellationTokenSource())
        {
            var warm = standby == null ? null : WarmDeadline(ep, pool, standby, stop.Token);
            try
            {
                return await WaitForDecoder(playback, reading, timeout, warm);
            }
            finally
            {
                stop.Cancel();
            }
        }
    }

    async Task WarmDeadline(Entry ep, Entry[] pool, WarmRoute ready, CancellationToken stop)
    {
        try
        {
            await Task.Delay(3500, stop);
            var minimum = Task.Delay(4500, stop);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(4000);
                await PrimeRoute(ep, pool, ready, limit.Token, ready.Probe);
            }

            if (ready.Selected != null)
            {
                await minimum;
                return;
            }
        }
        catch (Exception)
        {
        }

        // No validated manifest: leave the ordinary player deadline unchanged.
        if (!stop.IsCancellationRequested)
            await Task.Delay(Timeout.Infinite, stop);
    }

    async Task<Entry> TryRoutes(Entry first, Entry[] local, Func<Entry, Task> open, Func<bool> cancel, bool allow, Action<Entry[]> changeQueue, WarmRoute ready = null, Func<Entry[], Task<Entry>> race = null)
    {
        Exception last = null;
        var tried = new HashSet<string>();
        int count = 0;
        Func<Entry, string> key = PlaybackKey;
        Func<Entry, Task<bool>> attempt = async candidate =>
        {
            if (cancel())
                throw new OperationCanceledException();
            if (!tried.Add(key(candidate)))
                return false;
            count++;
            status.Text = (count == 1 ? "正在打开 " : "播放失败，正在切换到 ") + Origin(candidate) + "   " + candidate.Title;
            try
            {
                await open(candidate);
                return true;
            }
            catch (OperationCanceledException)
            {
                if (cancel())
                    throw;
                last = new Exception("请求超时");
            }
            catch (Exception ex)
            {
                last = ex;
            }

            return false;
        };
        var preferred = allow && first.Label == "LIVE" && !first.DirectInput ? CachedStation(first) : null;
        if (preferred != null && await attempt(preferred))
            return preferred;
        if (await attempt(first))
            return first;
        if (cancel())
            throw new OperationCanceledException();
        if (!allow || first.Room != null)
            throw last;
        if (Replay(first.Site))
        {
            Entry backup = null;
            try
            {
                backup = await ReplayBackup(first, cancel);
            }
            catch (OperationCanceledException)
            {
                if (cancel())
                    throw;
            }

            if (backup != null && await attempt(backup))
                return backup;
            throw last;
        }

        // Pushed URLs must never enter the subscription or station search paths.
        if (first.DirectInput)
        {
            if (first.DirectRoutes == null)
                throw last;
            foreach (var ep in first.DirectRoutes)
                if (ep != first && await attempt(ep))
                {
                    changeQueue(ep.DirectParts);
                    return ep;
                }

            throw new Exception("片单内 " + count + " 条同集线路均无法播放。" + last.Message);
        }

        if (first.Series == "" && first.Label != "LIVE")
            throw last;
        if (first.FeedSound)
        {
            // Audio may retry the same track on this album, never a same-named movie.
            var lines = local.Where(e => e.FeedSound && e.Site == first.Site && e.Series == first.Series && e.Year == first.Year && e.Title == first.Title).ToLookup(e => e.Label);
            if (lines[first.Label].Count() != 1 || String.IsNullOrWhiteSpace(first.Title) || first.Title == "正片")
                throw last;
            foreach (var track in lines.Where(g => g.Key != first.Label && g.Count() == 1).Select(g => g.Single()).Take(3))
                if (await attempt(track))
                {
                    changeQueue(local);
                    return track;
                }

            throw last;
        }

        if (first.ShortForm || ShortDrama(first.Site))
        {
            var alternateShort = await SwitchShort(first, local, attempt, cancel, changeQueue);
            if (alternateShort != null)
                return alternateShort;
            throw new Exception("没有可用的同年、同集数短剧备线。" + last.Message);
        }

        if (ready != null && ready.Selected != null && await attempt(ready.Selected))
        {
            changeQueue(ready.Pool);
            return ready.Selected;
        }

        if (first.Label == "LIVE")
        {
            Func<Entry[], Task<Entry>> choose = async rows =>
            {
                var candidates = rows.Where(e => !tried.Contains(key(e))).GroupBy(key).Select(g => g.First()).OrderBy(StartupCost).Take(4).ToList();
                while (candidates.Count > 0)
                {
                    if (cancel())
                        throw new OperationCanceledException();
                    var a = candidates[0];
                    candidates.RemoveAt(0);
                    if (race != null && Media(a.Url))
                    {
                        var batch = new[]
                        {
                            a
                        }.Concat(candidates.Where(e => Media(e.Url) && a.UA == e.UA && a.Referer == e.Referer)).GroupBy(e => new Uri(e.Url)).Select(g => g.First()).ToArray();
                        if (batch.Length > 1)
                        {
                            status.Text = "正在检查 " + first.Title + " 的直播备线…";
                            try
                            {
                                var winner = await race(batch);
                                if (cancel())
                                    throw new OperationCanceledException();
                                if (batch.Contains(winner))
                                    return winner;
                                // A completed batch tested every address. Do not repeat its timeouts.
                                foreach (var row in batch)
                                {
                                    tried.Add(key(row));
                                    candidates.Remove(row);
                                }

                                count += batch.Length;
                                last = new Exception("直播备线未能出画");
                                continue;
                            }
                            catch (Exception)
                            {
                                if (cancel())
                                    throw new OperationCanceledException();
                            }
                        // An initialization error is not evidence against the streams themselves.
                        }
                    }

                    if (await attempt(a))
                        return a;
                }

                return null;
            };
            var nearby = await choose(local.Where(e => e != first && SameStation(first, e)).ToArray());
            if (nearby != null)
            {
                changeQueue(local);
                return nearby;
            }

            var alternate = await AlternateStation(first, choose, cancel);
            if (alternate != null)
                return alternate;
        }
        else
        {
            var batch = ready ?? new WarmRoute();
            var nearby = local.Where(e => e != first && MatchEpisode(first, e)).OrderBy(StartupCost).ToArray();
            // Try quick, already identified editions before retrying a poorly performing provider.
            var grouped = parent == null ? null : versions;
            var early = new HashSet<string>();
            if (nearby.Length != 0 && grouped != null && StartupCost(nearby[0]) > StartupHistory.Neutral)
            {
                foreach (var film in grouped.Where(x => KnownNativeFilm(x) && StartupCost(x) < StartupHistory.Neutral))
                    early.Add(Origin(film));
                if (early.Count > 0)
                {
                    var quick = AlternativeJobs(first, first.Series, grouped, cancel, s => early.Contains(s.Name));
                    var backup = await ProbeEpisodes(first, quick, batch.Probe, attempt, cancel, tried);
                    if (backup != null)
                    {
                        changeQueue(backup.Pool);
                        return backup.Selected;
                    }
                }
            }
            if (nearby.Length > 4 && nearby.All(ProbeHls))
            {
                var pick = await FindManifest(first, nearby, new HashSet<string>(tried), batch.Probe, CancellationToken.None, cancel);
                if (pick != null && await attempt(pick))
                {
                    changeQueue(local);
                    return pick;
                }
            }

            foreach (var alt in nearby.Take(4))
            {
                if (await attempt(alt))
                {
                    changeQueue(local);
                    return alt;
                }
            }

            status.Text = "正在并行查找同名分集…";
            var jobs = AlternativeJobs(first, first.Series, grouped, cancel, s => !early.Contains(s.Name));
            var winner = await ProbeEpisodes(first, jobs, batch.Probe, attempt, cancel, tried);
            if (winner != null)
            {
                changeQueue(winner.Pool);
                return winner.Selected;
            }
        }

        throw new Exception("已尝试 " + count + " 条匹配线路。" + last.Message);
    }
}
