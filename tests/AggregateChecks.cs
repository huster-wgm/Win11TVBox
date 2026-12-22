using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    async Task CheckStationRefresh()
    {
        var src = sources.Single(s => s.Name == "直播   Supprise");
        var saved = list;
        var prior = liveQueue;
        bool enabled = autoSwitch;
        try
        {
            var actual = await Load(src, 1);
            var original = actual.First(x => x.Title == "新闻频道" && x.ChannelGroup.Contains("河南"));
            var stale = original.CopyWebRow();
            stale.Url = "https://example.invalid/expired.m3u8";
            var other = original.CopyWebRow();
            other.ChannelGroup = "其他地区";
            var room = original.CopyWebRow();
            room.Room = Huya;
            if (UpdatedStation(stale, new List<Entry> { stale, room, other, original }).Single() != original)
                throw new Exception("刷新混入同名其他分组或直播间");
            src.Channels = new List<Entry>
            {
                stale
            };
            src.ChannelsUntil = DateTime.UtcNow.AddMinutes(2);
            src.NextStationRefresh = DateTime.MinValue;
            list = liveQueue = new List<Entry>
            {
                actual.First(x => x.Title == "河南卫视"),
                stale,
                other
            };
            autoSwitch = false;
            var off = new Deck(this, stale, true);
            try
            {
                bool failed = false;
                try
                {
                    await off.Start(true, true, true);
                }
                catch (Exception)
                {
                    failed = true;
                }

                if (!failed || src.NextStationRefresh != DateTime.MinValue)
                    throw new Exception("关闭换源时仍刷新");
            }
            finally
            {
                off.Close();
            }

            autoSwitch = true;
            var deck = new Deck(this, stale, true);
            try
            {
                await deck.Start(true, true, true);
                var fresh = src.Channels.First(x => SameStation(stale, x));
                if (fresh.Url == stale.Url || deck.Actual != Origin(fresh))
                    throw new Exception("未从原列表取回新地址");
                deck.VerifyRefreshedStation(stale);
                var updated = src.Channels;
                var next = await RefreshStation(stale, CancellationToken.None);
                if (updated != src.Channels || !next.Contains(fresh))
                    throw new Exception("没有复用最新列表");
                var reopened = fresh.CopyWebRow();
                reopened.Url = new Uri(fresh.Url).GetLeftPart(UriPartial.Path) + "?expired=1";
                foreach (bool allow in new[]
                {
                    true,
                    false
                }

                )
                {
                    var pick = await TryRoutes(reopened, list.ToArray(), e => Task.FromResult(true), () => false, allow, _ =>
                    {
                    });
                    if (pick != (allow ? fresh : reopened))
                        throw new Exception("重开频道时未遵循地址缓存或换源开关");
                }

                reopened.ChannelGroup = "其他地区";
                if (CachedStation(reopened) != null)
                    throw new Exception("缓存跨区域匹配");
                Log("PASS 重开同频道优先使用唯一同路径新地址，关闭换源时保留原选择");
                Log("PASS 河南新闻频道模拟地址失效，重读原列表、复用缓存、隔离同名地方台及关闭换源保护");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = saved;
            liveQueue = prior;
            autoSwitch = enabled;
        }
    }

    async Task CheckStations(bool native = false)
    {
        var from = sources.Single(s => s.Name == "直播   Kimentanm");
        var to = sources.Single(s => s.Name == "直播   Supprise");
        var a = new Entry
        {
            Title = "新闻频道",
            ChannelGroup = "甲",
            Label = "LIVE",
            PlaylistSource = from
        };
        var b = new Entry
        {
            Title = "新闻频道",
            ChannelGroup = "乙",
            Label = "LIVE",
            PlaylistSource = from
        };
        if (SameStation(a, b) || StationId("CCTV-5") == StationId("CCTV5+") || StationId("CCTV-13") != StationId("CCTV13"))
            throw new Exception("频道识别错误");
        b.ChannelGroup = a.ChannelGroup;
        b.PlaylistSource = to;
        if (SameStation(a, b))
            throw new Exception("同名地方台跨列表误配");
        foreach (var pair in StationNames)
        {
            a.Title = "CCTV-" + pair.Key;
            b.Title = "CCTV" + pair.Key + pair.Value;
            if (!SameStation(a, b))
                throw new Exception("频道别名未匹配 " + b.Title);
        }

        foreach (var title in new[]
        {
            "CCTV4美洲",
            "CCTV4欧洲",
            "CCTV4K",
            "CCTV8K",
            "CCTV16(4K)",
            "CCTV5体育赛事",
            "CCTV5+体育",
            "CCTV13综合"
        }

        )
            if (StationId(title) != "")
                throw new Exception("频道版本误配 " + title);
        var exact = new ChannelSearch
        {
            Term = "CCTV1"
        };
        exact.Add(new[] { "CCTV1综合", "CCTV-1", "CCTV10", "CCTV13新闻", "CCTV17" }.Select(t => new Entry { Title = t, Url = t, PlaylistSource = from }));
        if (exact.Hits.Count != 2 || exact.Visible().Count != 1)
            throw new Exception("央视编号检索错误");
        Log("PASS 央视 18 组别名、频道版本隔离和编号精确检索");
        var original = sources;
        var saved = list;
        var savedQueue = liveQueue;
        try
        {
            sources = new List<Source>
            {
                from,
                to
            };
            list = await Load(from, 1);
            liveQueue = null;
            var first = list.First(e => e.Title == "河南卫视");
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true, true, true);
                if (native)
                    deck.AssertFrames();
                if (deck.Actual == Origin(first) || String.IsNullOrEmpty(deck.Actual))
                    throw new Exception("未跨直播列表");
                Log("PASS 河南卫视 Kimentanm 模拟中断 -> Supprise 主窗口实播 " + deck.Actual);
                if (native)
                {
                    bool savedAuto = autoSwitch;
                    try
                    {
                        autoSwitch = false;
                        await deck.VerifyManualStation();
                    }
                    finally
                    {
                        autoSwitch = savedAuto;
                    }
                }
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
            liveQueue = savedQueue;
        }
    }

    async Task CheckSearchPages()
    {
        const string term = "神";
        var saved = sources;
        var oldSub = sub;
        var oldList = list;
        var oldParent = parent;
        var oldVersions = versions;
        int oldPage = page;
        bool oldAuto = autoSwitch;
        var dm = sources.Single(s => s.Site != null && s.Site.Key == "dm84");
        var libSource = sources.First(s => s.Category == "lib");
        try
        {
            autoSwitch = false;
            parent = null;
            versions = null;
            sources = new List<Source>
            {
                dm,
                libSource
            };
            sub = new Source
            {
                Name = term,
                Url = term,
                Category = "all"
            };
            var seen = new HashSet<string>();
            for (int p = 1; p <= 2; p++)
            {
                recent.Remove(p + "|" + term);
                page = p;
                loading = true;
                list = new List<Entry>();
                await SearchAll(sub, p, ++version, (src, n, stop) => src.Category == "search" ? Task.FromResult(new List<Entry>()) : SearchProvider(src, n, stop));
                var cards = list.SelectMany(x => x.Versions ?? new[] { x }).ToArray();
                foreach (string provider in new[]
                {
                    dm.Name,
                    "立播"
                }

                )
                {
                    var matches = cards.Where(x => Origin(x) == provider).ToList();
                    if (matches.Count == 0 || matches.First().LastPage < 2 || matches.All(x => seen.Contains(x.FilmId ?? x.LibPath)))
                        throw new Exception(provider + " 未返回唯一分页或总页数 " + matches.Count + " / " + (matches.Count > 0 ? matches[0].LastPage : 0));
                    foreach (var film in matches)
                        seen.Add(film.FilmId ?? film.LibPath);
                    Log(provider + " 第 " + p + " / " + matches[0].LastPage + " 页 " + matches.Count + " 项");
                }

                if (!Find<Button>("next").IsEnabled)
                    throw new Exception("第二页不可用");
            }

            var selected = list.First(x => x.Site == dm.Site && x.Versions == null);
            var second = list;
            Play(selected);
            for (int n = 0; n < 300 && parent == null; n++)
                await Task.Delay(50);
            if (parent == null || list.Count == 0 || list[0].Series != selected.Title)
                throw new Exception("第二页选集失败");
            Back();
            if (list != second || page != 2 || rows.SelectedItem != selected)
                throw new Exception("第二页返回位置错误");
            Log("PASS 立播和巴士动漫统一检索翻页、第二页选集与返回");
            for (int p = 1; p <= 2; p++)
            {
                recent.Remove(p + "|" + term);
                int called = 0;
                await SearchAll(sub, p, ++version, (src, n, stop) =>
                {
                    called++;
                    return Task.FromResult(new List<Entry> { new Entry { Title = src.Name, Detail = "", FilmId = src.Name, LastPage = src.Site == dm.Site ? 2 : 1 } });
                });
                if (called != (p == 1 ? 3 : 1) || Find<Button>("next").IsEnabled != (p == 1))
                    throw new Exception("已结束的来源仍在请求");
            }

            await SearchAll(sub, 2, ++version);
            if (Find<Button>("next").IsEnabled || list.Count != 1)
                throw new Exception("缓存未保留尾页状态");
            Log("PASS 末页停用翻页，其他来源继续，缓存命中不重复请求");
        }
        finally
        {
            recent.Remove("1|" + term);
            recent.Remove("2|" + term);
            sources = saved;
            sub = oldSub;
            list = oldList;
            parent = oldParent;
            versions = oldVersions;
            page = oldPage;
            autoSwitch = oldAuto;
            loading = false;
            Filter();
            Adjust();
        }
    }

    async Task CheckLateResults()
    {
        var original = sources;
        var previous = sub;
        var saved = list;
        var previousParent = parent;
        var originalVersions = versions;
        var a = new Catalog
        {
            Name = "先到",
            Key = "test-a"
        };
        var b = new Catalog
        {
            Name = "后到",
            Key = "test-b"
        };
        const string term = "分批返回测试", key = "1|" + term;
        Func<Catalog, Entry> item = site => new Entry
        {
            Site = site,
            Title = term,
            Year = "2025",
            Detail = "测试",
            FilmId = "gy:1",
            NativeRow = new Dictionary<string, object>
            {
                {
                    "vod_name",
                    term
                },
                {
                    "vod_year",
                    "2025"
                },
                {
                    "vod_play_url",
                    "01$https://example.org/1.m3u8#02$https://example.org/2.m3u8"
                }
            }
        };
        try
        {
            sources = new List<Source>
            {
                new Source
                {
                    Site = a,
                    Category = "catalog"
                },
                new Source
                {
                    Site = b,
                    Category = "catalog"
                }
            };
            for (int pass = 0; pass < 5; pass++)
            {
                recent.Remove(key);
                parent = null;
                versions = null;
                query.Clear();
                var first = item(a);
                var later = item(b);
                var gate = new TaskCompletionSource<List<Entry>>();
                CancellationToken token = CancellationToken.None;
                sub = new Source
                {
                    Url = term,
                    Name = term,
                    Category = "all"
                };
                list = new List<Entry>();
                loading = true;
                var pending = SearchAll(sub, 1, ++version, (s, p, t) =>
                {
                    if (s.Site == b)
                    {
                        token = t;
                        return gate.Task;
                    }

                    return Task.FromResult(s.Site == a ? new List<Entry> { first } : new List<Entry>());
                });
                if (list.Single() != first || pending.IsCompleted)
                    throw new Exception("首个来源被慢源阻塞");
                if (pass >= 3)
                {
                    page = 1;
                    ResetIndex();
                    indexedTerm = term;
                    indexExpires = DateTime.UtcNow.AddMinutes(1);
                    indexRequest = Task.FromResult(CzTitles("1|" + term + "|||"));
                    try
                    {
                        var batch = subscriptionSearch;
                        await SwitchIndexTab(CzSection);
                        await SwitchIndexTab(null);
                        if (list.Single() != first || subscriptionSearch != batch || token.IsCancellationRequested)
                            throw new Exception("切换片目打断原检索");
                        await SwitchIndexTab(CzSection);
                        var title = list.Single();
                        rows.SelectedItem = title;
                        if (title.IndexMatch != first)
                            throw new Exception("缺少首批同名匹配");
                        if (pass == 4)
                        {
                            Play(title);
                            for (int n = 0; n < 50 && parent == null; n++)
                                await Task.Delay(20);
                            if (parent == null || list.Count != 2)
                                throw new Exception("未进入片目选集");
                        }

                        var prior = list;
                        gate.SetResult(new List<Entry> { later });
                        await pending;
                        if (list != prior || title.IndexMatch.Versions == null || !title.IndexMatch.Versions.Contains(later) || pass == 4 && (versions == null || !versions.Contains(later)))
                            throw new Exception("片目后到线路覆盖选集或未合并");
                        if (pass == 4)
                            Back();
                        if (!InIndex || rows.SelectedItem != title || Find<Button>("next").IsEnabled)
                            throw new Exception("片目选择或翻页状态丢失");
                        await SwitchIndexTab(null);
                        if (list.Count != 1 || list[0] != title.IndexMatch || loading)
                            throw new Exception("未复用后台影视结果");
                        Log("PASS 厂长标签往返复用同一批次，" + (pass == 3 ? "片目补齐后到源" : "选集时补齐后到源并保留返回焦点"));
                    }
                    finally
                    {
                        ResetIndex();
                        gate.TrySetResult(new List<Entry>());
                    }

                    continue;
                }

                if (pass == 2)
                {
                    ++version;
                    subscriptionSearch.Cancel();
                    var replacement = list = new List<Entry>
                    {
                        new Entry
                        {
                            Title = "新查询"
                        }
                    };
                    gate.SetResult(new List<Entry> { later });
                    await pending;
                    if (!token.IsCancellationRequested || list != replacement || recent[key].Partial.ContainsKey(b.Name) || recent[key].Partial[a.Name].Single() != first)
                        throw new Exception("取消前结果未保留或迟到结果写入缓存");
                    int retried = 0;
                    var retryGate = new TaskCompletionSource<List<Entry>>();
                    var again = SearchAll(sub, 1, ++version, (s, p, t) =>
                    {
                        retried++;
                        return retryGate.Task;
                    });
                    bool immediate = list.Count == 1 && list[0] == first && !again.IsCompleted;
                    retryGate.SetResult(new List<Entry> { later });
                    await again;
                    if (!immediate || retried != 1 || recent[key].Partial != null || list.Single().Versions.Length != 2)
                        throw new Exception("提前离开后重复查询或未补齐");
                    Log("PASS 新查询取消旧批次，迟到结果隔离，返回立即显示已完成来源，仅补查未完成来源");
                    continue;
                }

                Play(first);
                for (int i = 0; i < 50 && parent == null; i++)
                    await Task.Delay(20);
                if (parent == null || list.Count != 2 || !EpisodeGrid)
                    throw new Exception("未打开先到源分集");
                var episodes = list;
                var message = status.Text;
                if (pass == 1)
                    Back();
                gate.SetResult(new List<Entry> { later });
                await pending;
                if (pass == 0)
                {
                    if (list != episodes || status.Text != message || versions == null || !versions.Contains(later) || !Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(x => Equals(x.ToolTip, "选择同名来源")))
                        throw new Exception("后到源未加入选集页或分集被覆盖");
                    Back();
                }

                var card = list.Single();
                if (rows.SelectedItem != card || card.Versions == null || card.Versions.Length != 2 || loading || recent[key].Films != list)
                    throw new Exception("返回时结果或焦点丢失");
                int calls = 0;
                await SearchAll(sub, 1, ++version, (s, p, t) =>
                {
                    calls++;
                    throw new Exception();
                });
                if (calls != 0 || list.Single() != card)
                    throw new Exception("缓存未复用");
                if (pass == 1)
                {
                    var titles = list = CzTitles("1|" + term + "|||");
                    sub.Section = CzSection;
                    await SearchAll(sub, 1, ++version, (s, p, t) =>
                    {
                        calls++;
                        throw new Exception();
                    });
                    if (calls != 0 || list != titles || sub.IndexVideos.Single() != card || MatchTitles(titles, sub.IndexVideos).Single().IndexMatch != card)
                        throw new Exception("厂长重搜缓存误覆盖片目或重复请求");
                    Log("PASS 厂长页内缓存命中只更新候选，零重复检索");
                }

                Log(pass == 0 ? "PASS 选集时补齐同名来源并保留分集，返回复用结果" : "PASS 提前返回继续接收结果，重新分组保留选中项");
            }

            recent.Remove(key);
            parent = null;
            versions = null;
            sub = new Source
            {
                Url = term,
                Name = term,
                Category = "all"
            };
            await SearchAll(sub, 1, ++version, null, (s, preview) =>
            {
                if (s.Site != b)
                    return Task.FromResult(s.Site == a ? new List<Entry> { item(a) } : new List<Entry>());
                preview(new List<Entry> { item(b) });
                throw new TimeoutException();
            });
            if (list.Single().Versions.Length != 2 || !sub.SearchSummary.Contains("部分结果  " + b.Name) || !scopeTiming[ScopeKey(sources[1])].Contains("部分结果") || recent[key].Partial.ContainsKey(b.Name))
                throw new Exception("部分结果被误报为失败或写入完整缓存");
            int previewRetries = 0;
            await SearchAll(sub, 1, ++version, null, (s, preview) =>
            {
                previewRetries++;
                preview(new List<Entry> { item(b) });
                return Task.FromResult(new List<Entry>());
            });
            if (previewRetries != 1 || list.Single().Site != a || list.Single().Versions != null || sub.SearchSummary.Contains("部分结果"))
                throw new Exception("重试未撤回空结果的预览");
            Log("PASS 部分结果保留、状态提示、仅重试未完成来源和撤回空预览");
            recent.Remove(key);
            sources.Add(new Source { Category = "catalog", Site = new Catalog { Name = "丙", Key = "test-c" } });
            sources.Add(new Source { Category = "catalog", Site = new Catalog { Name = "丁", Key = "test-d" } });
            sub = new Source
            {
                Url = term,
                Name = term,
                Category = "all"
            };
            var ok = item(a);
            await SearchAll(sub, 1, ++version, (s, p, t) =>
            {
                if (s.Site != a)
                    throw new TimeoutException();
                return Task.FromResult(new List<Entry> { ok });
            });
            var expiry = recent[key].Expires;
            int retries = 0;
            await SearchAll(sub, 1, ++version, (s, p, t) =>
            {
                retries++;
                throw new TimeoutException();
            });
            if (list.Single() != ok || retries < 3 || retries != Providers(term, true).Count() - 1 || recent[key].Expires != expiry)
                throw new Exception("多个源未响应后未复用有效结果，或延长了有效期");
            recent[key].Expires = DateTime.UtcNow.AddSeconds(-1);
            int fresh = 0;
            await SearchAll(sub, 1, ++version, (s, p, t) =>
            {
                fresh++;
                return Task.FromResult(new List<Entry>());
            });
            if (fresh != retries + 1 || list.Count != 0 || recent.ContainsKey(key))
                throw new Exception("过期片目未更新");
            Log("PASS 多源超时只重试缺失来源，缓存到期重新查询全部来源");
        }
        finally
        {
            recent.Remove(key);
            sources = original;
            sub = previous;
            parent = previousParent;
            list = saved;
            versions = originalVersions;
            loading = false;
            Filter();
            Adjust();
        }
    }

    async Task CheckStationRaces()
    {
        Func<int, Entry> channel = n => new Entry
        {
            Label = "LIVE",
            Title = "CCTV-5",
            Url = "https://example.org/live/" + n,
            UA = "Player"
        };
        var first = channel(0);
        var bad = channel(1);
        bad.Title = "CCTV5+";
        var a = channel(2);
        var b = channel(3);
        var c = channel(4);
        var other = channel(2);
        other.UA = "Other";
        var pool = new[]
        {
            first,
            bad,
            a,
            channel(2),
            other,
            b,
            c
        };
        int calls = 0, batches = 0;
        Func<Entry, Task> open = e =>
        {
            calls++;
            if (e == other)
                return Task.FromResult(true);
            throw new Exception("模拟中断");
        };
        Entry[] actual = null;
        Func<Entry[], Task<Entry>> choose = rows =>
        {
            batches++;
            actual = rows;
            return Task.FromResult(b);
        };
        bool stopped = false;
        try
        {
            await TryRoutes(first, pool, open, () => false, false, _ =>
            {
            }, null, choose);
        }
        catch (Exception ex)
        {
            stopped = ex.Message == "模拟中断";
        }

        if (!stopped || calls != 1 || batches != 0)
            throw new Exception("关闭自动换源时试播了备线");
        var selected = await TryRoutes(first, pool, open, () => false, true, _ =>
        {
        }, null, choose);
        if (selected != b || batches != 1 || calls != 2 || !actual.SequenceEqual(new[] { a, b, c }))
            throw new Exception("并行直播频道、地址、请求参数隔离异常");
        selected = await TryRoutes(first, pool, open, () => false, true, _ =>
        {
        }, null, rows => Task.FromResult<Entry>(null));
        if (selected != other || calls != 4)
            throw new Exception("未保留独立参数或重复尝试失败地址");
        bool cancel = false;
        try
        {
            await TryRoutes(first, pool, open, () => cancel, true, _ =>
            {
            }, null, rows =>
            {
                cancel = true;
                return Task.FromResult(a);
            });
            throw new Exception("已取消的直播试播仍被选中");
        }
        catch (OperationCanceledException)
        {
        }

        Log("PASS 直播备线去重、同台和请求头隔离、关闭自动换源、失败补位和取消");
    }

    async Task CheckProbes()
    {
        await CheckLongLineup();
        await CheckStationRaces();
        int started = 0, accepted = 0;
        var fifth = new TaskCompletionSource<bool>();
        var gates = Enumerable.Range(0, 6).Select(_ => new TaskCompletionSource<List<Entry>>()).ToArray();
        var jobs = gates.Select(g => new Func<CancellationToken, Task<List<Entry>>>(token =>
        {
            token.Register(() => g.TrySetCanceled());
            if (++started == 5)
                fifth.SetResult(true);
            return g.Task;
        })).ToArray();
        var run = ProbeRoutes(jobs, rows => Task.FromResult(++accepted == 2), () => false);
        if (started != 4)
            throw new Exception("未限制并发");
        gates[2].SetResult(new List<Entry>());
        await Task.WhenAny(fifth.Task, Task.Delay(2000));
        if (started != 5 || accepted != 1)
            throw new Exception("未补充备用来源");
        gates[4].SetResult(new List<Entry>());
        if (await Task.WhenAny(run, Task.Delay(1000)) != run || !await run || !gates[0].Task.IsCanceled || started != 5)
            throw new Exception("慢源阻塞换源或成功后未停止");
        bool cancel = false;
        var pending = ProbeRoutes(jobs.Skip(5), rows =>
        {
            accepted++;
            return Task.FromResult(true);
        }, () => cancel);
        cancel = true;
        try
        {
            await pending;
            throw new Exception("取消未生效");
        }
        catch (OperationCanceledException)
        {
        }

        if (accepted != 2 || !gates[5].Task.IsCanceled)
            throw new Exception("取消后仍在换源");
        Log("PASS 4 路并发、慢源未返回时完成切换、失败补位、成功及返回后取消");
        var original = sources;
        var oldParent = parent;
        var oldVersions = versions;
        bool saved = autoSwitch;
        try
        {
            autoSwitch = true;
            var site = new Catalog
            {
                Name = "本地样例",
                Key = "test"
            };
            sources = new List<Source>
            {
                new Source
                {
                    Name = site.Name,
                    Site = site,
                    Category = "catalog"
                }
            };
            var backup = new Entry
            {
                Site = site,
                Title = "换源样例",
                Year = "2025",
                FilmId = "gy:1",
                NativeRow = new Dictionary<string, object>
                {
                    {
                        "vod_name",
                        "换源样例"
                    },
                    {
                        "vod_year",
                        "2025"
                    },
                    {
                        "vod_play_url",
                        "01$https://example.org/1.m3u8#02$https://example.org/2.m3u8"
                    }
                }
            };
            var failed = new Entry
            {
                Site = new Catalog
                {
                    Name = "失败样例",
                    Key = "test"
                },
                Title = backup.Title,
                Year = backup.Year,
                FilmId = "invalid",
                Versions = new[]
                {
                    backup
                }
            };
            var eps = await OpenFilm(failed, () => false);
            if (eps.Count != 2 || eps[0].Site != site)
                throw new Exception("分集未复用聚合条目");
            parent = new List<Entry>
            {
                failed
            };
            versions = failed.Versions;
            var first = new Entry
            {
                Site = failed.Site,
                Series = failed.Title,
                Year = failed.Year,
                Title = "第2集"
            };
            Entry[] queue = null;
            var active = await TryRoutes(first, new[] { first }, e =>
            {
                if (e == first)
                    throw new Exception("forced");
                return Task.FromResult(true);
            }, () => false, true, q => queue = q);
            if (active.Site != site || active.Title != "02" || queue == null || queue.Length != 2)
                throw new Exception("备用集数或播放列表错误");
            site.Key = "光影";
            failed.Site.Key = "热播";
            first.PlayId = "https://example.org/first.m3u8";
            var broken = new Entry
            {
                Site = first.Site,
                Title = "02",
                Series = first.Series,
                Year = first.Year,
                PlayId = "https://example.org/error.m3u8"
            };
            var wrong = new Entry
            {
                Site = first.Site,
                Title = "02",
                Series = first.Series,
                Year = "1999",
                PlayId = "https://example.org/wrong.m3u8"
            };
            var local = new[]
            {
                first,
                wrong,
                broken
            };
            var ready = new WarmRoute();
            int checks = 0;
            await PrimeRoute(first, local, ready, CancellationToken.None, (ep, token) =>
            {
                checks++;
                return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep == broken ? "<html>error</html>" : "#EXTM3U\n#EXTINF:5,\n1.ts"));
            });
            if (checks != 2 || ready.Selected == null || ready.Selected.Site != site || ready.Selected.Title != "02" || ready.Pool.Length != 2)
                throw new Exception("同集清单筛选失败");
            int opens = 0;
            active = await TryRoutes(first, local, e =>
            {
                opens++;
                if (e == first)
                    throw new Exception("forced");
                return Task.FromResult(true);
            }, () => false, true, q => queue = q, ready);
            if (opens != 2 || active != ready.Selected || queue != ready.Pool)
                throw new Exception("未优先使用预检的分集队列");
            var slow = new TaskCompletionSource<byte[]>();
            var groups = new[]
            {
                new[]
                {
                    first
                },
                new[]
                {
                    wrong,
                    broken
                },
                eps.ToArray()
            }.Select(group => new Func<CancellationToken, Task<List<Entry>>>(t => Task.FromResult(group.ToList()))).ToArray();
            checks = opens = 0;
            var winner = await ProbeEpisodes(first, groups, (ep, t) =>
            {
                checks++;
                if (ep == first)
                {
                    t.Register(() => slow.TrySetCanceled());
                    return slow.Task;
                }

                return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep == broken ? "<html>error</html>" : "#EXTM3U\n#EXTINF:5,\n1.ts"));
            }, e =>
            {
                opens++;
                return Task.FromResult(true);
            }, () => false);
            if (winner == null || winner.Selected != eps[1] || winner.Pool.Length != 2 || checks != 3 || opens != 1 || !slow.Task.IsCanceled)
                throw new Exception("慢清单阻塞换源或重复打开");
            winner = await ProbeEpisodes(first, groups.Skip(1), (ep, t) => Task.FromResult(new byte[0]), e => Task.FromResult(e == eps[1]), () => false);
            if (winner == null || winner.Selected != eps[1])
                throw new Exception("清单预检失败后未保留原线路");
            Log("PASS 跨源清单并行检查、取消慢请求、单次打开与预检失败回退");
            var duplicate = new Entry
            {
                Site = new Catalog
                {
                    Key = "糯米",
                    Name = "糯米"
                },
                Series = first.Series,
                Title = first.Title,
                Year = first.Year,
                Label = "线路2",
                PlayId = first.PlayId
            };
            var different = new Entry
            {
                Site = duplicate.Site,
                Series = first.Series,
                Title = first.Title,
                Year = first.Year,
                Label = "线路2",
                PlayId = first.PlayId,
                Referer = "https://example.org/"
            };
            var repeated = new[]
            {
                first,
                duplicate,
                different
            };
            var declared = new Entry
            {
                Site = new Catalog
                {
                    Key = "external",
                    Api = "https://example.org/api",
                    Format = "1"
                },
                PlayId = first.PlayId
            };
            if (PlaybackKey(declared) != PlaybackKey(first))
                throw new Exception("标准片库未识别共享线路");
            declared.PlayId += "?v=2";
            if (PlaybackKey(declared) == PlaybackKey(first))
                throw new Exception("忽略了清单查询参数");
            declared.PlayId = first.PlayId + "|User-Agent=Second";
            if (PlaybackKey(declared) == PlaybackKey(first))
                throw new Exception("忽略了清单请求头");
            opens = 0;
            active = await TryRoutes(first, repeated, e =>
            {
                opens++;
                if (e != different)
                    throw new Exception("HTTP 404");
                return Task.FromResult(true);
            }, () => false, true, q => queue = q);
            if (active != different || opens != 2 || queue != repeated)
                throw new Exception("同地址去重或请求头区分错误");
            checks = opens = 0;
            var batch = new[]
            {
                new Func<CancellationToken, Task<List<Entry>>>(t => Task.FromResult(repeated.ToList()))
            };
            winner = await ProbeEpisodes(first, batch, (ep, t) =>
            {
                checks++;
                return Task.FromResult(System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:5,\n1.ts"));
            }, e =>
            {
                opens++;
                return Task.FromResult(true);
            }, () => false, new HashSet<string> { PlaybackKey(first) });
            if (winner == null || winner.Selected != different || checks != 1 || opens != 1)
                throw new Exception("同地址重复检查");
            Log("PASS 不同片库共享 HLS 地址只检查和打开一次，独立请求头仍可重试");
            declared.Title = first.Title;
            declared.Year = first.Year;
            declared.Series = first.Series;
            declared.Site.Referer = "https://example.org/";
            var header = new PlaybackHeaders();
            if (!ProbeHls(declared) || FeedHls(declared, header) != first.PlayId || header.Agent != "Second" || header.Referer != declared.Site.Referer)
                throw new Exception("订阅清单请求参数不一致");
            declared.Site.Format = "4";
            if (ProbeHls(declared))
                throw new Exception("T4 不可直接检查");
            declared.Site.Format = "0";
            var insecure = declared.CopyWebRow();
            insecure.PlayId = "http://example.org/live.m3u8";
            if (ProbeHls(insecure) || !ProbeHls(declared))
                throw new Exception("订阅清单范围错误");
            var page = first.CopyWebRow();
            page.Site = new Catalog
            {
                Key = PdKey
            };
            var routes = new[]
            {
                page,
                declared
            }.Select(x => new Func<CancellationToken, Task<List<Entry>>>(t => Task.FromResult(new List<Entry> { x })));
            opens = checks = 0;
            winner = await ProbeEpisodes(first, routes, async (ep, t) =>
            {
                checks++;
                await Task.Delay(40, t);
                return System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\n2.ts");
            }, e =>
            {
                opens++;
                return Task.FromResult(true);
            }, () => false);
            if (winner == null || winner.Selected != declared || opens != 1 || checks != 1)
                throw new Exception("网页抢占了已就绪的订阅线路");
            winner = await ProbeEpisodes(first, routes, (ep, t) => Task.FromResult(new byte[0]), e => Task.FromResult(true), () => false);
            if (winner == null || winner.Selected != page)
                throw new Exception("订阅清单无效时未保留网页线路");
            Log("PASS XML、JSON 订阅清单范围和请求头，直链优先，失败后保留官网");
            var backups = Enumerable.Range(1, 6).Select(n =>
            {
                var feed = new Catalog
                {
                    Key = "fixture" + n,
                    Name = "样例" + n,
                    Format = "1",
                    Api = "https://example.org/api/" + n,
                    Changeable = n != 5
                };
                return new Entry
                {
                    FilmId = "1",
                    Site = feed,
                    Title = first.Series,
                    Year = first.Year,
                    NativeRow = new Dictionary<string, object>
                    {
                        {
                            "vod_id",
                            "1"
                        },
                        {
                            "vod_name",
                            first.Series
                        },
                        {
                            "vod_year",
                            first.Year
                        },
                        {
                            "vod_play_url",
                            "01$https://example.org/1.m3u8#02$https://example.org/" + n + "/2.m3u8"
                        }
                    }
                };
            }).ToArray();
            versions = backups;
            sources = backups.Select(x => new Source { Site = x.Site, Name = x.Site.Name }).ToList();
            ready = new WarmRoute();
            checks = 0;
            await PrimeRoute(first, new[] { first }, ready, CancellationToken.None, (ep, t) =>
            {
                checks++;
                return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep.Site == backups[5].Site ? "#EXTM3U\n#EXTINF:3,\n2.ts" : "invalid"));
            });
            if (checks != 5 || ready.Selected == null || ready.Selected.Site != backups[5].Site || ready.Pool.Length != 2)
                throw new Exception("标准片库预检补位或换源权限错误");
            Log("PASS 前四源清单无效，跳过禁用换源的第 5 个来源，第 6 个来源补位");
            Log("PASS 同集预检跳过错年、错集和网页，优先切到其他来源完整队列");
            Log("PASS 离线复用聚合条目，分集和播放失败均切到同名片，第 2 集及完整队列一致");
        }
        finally
        {
            sources = original;
            parent = oldParent;
            versions = oldVersions;
            autoSwitch = saved;
        }
    }

    async Task CheckWarmPlayback()
    {
        const string path = "https://media.example.org/main.m3u8?id=1", referrer = "https://example.org/";
        var direct = new Uri(path);
        var fixture = new WarmRoute();
        var bytes = System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXTINF:4,\npart.ts\n#EXT-X-ENDLIST\n");
        var key = HlsKey(path, desktop, referrer);
        Func<string, Task<byte[]>> unexpected = child =>
        {
            throw new Exception("意外请求子清单");
        };
        await fixture.Verify(key, path, direct, bytes, unexpected, CancellationToken.None);
        if (fixture.Take(path, mobile, referrer) != null || fixture.Take(path, desktop, null) != null || fixture.Take(path + "2", desktop, referrer) != null || fixture.Take(path, desktop, referrer).Playlist != bytes || fixture.Take(path, desktop, referrer) != null)
            throw new Exception("预检清单未按请求隔离或重复复用");
        var master = System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=123\nv.m3u8\n");
        await fixture.Verify(key, path, new Uri(direct, "redirect.m3u8"), master, unexpected, CancellationToken.None);
        await fixture.Verify(key, path, direct, System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\npart.ts\n"), unexpected, CancellationToken.None);
        await fixture.Verify(key, path, direct, System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=123\nhttps://other.example.org/v.m3u8\n"), unexpected, CancellationToken.None);
        if (fixture.Take(path, desktop, referrer) != null)
            throw new Exception("误用跳转、滚动或跨站预检清单");
        var bad = await fixture.Verify(key, path, direct, master, child => Task.FromResult(System.Text.Encoding.UTF8.GetBytes("<html>404</html>")), CancellationToken.None);
        if (HlsManifest(bad) || fixture.Take(path, desktop, referrer) != null)
            throw new Exception("子清单错误页被选中");
        using (var cancel = new CancellationTokenSource())
        {
            try
            {
                await fixture.Verify(key, path, direct, master, child =>
                {
                    cancel.Cancel();
                    return Task.FromResult(bytes);
                }, cancel.Token);
                throw new Exception("取消后仍复用子清单");
            }
            catch (OperationCanceledException)
            {
                if (fixture.Take(path, desktop, referrer) != null)
                    throw new Exception("取消后仍缓存");
            }
        }

        var verified = await fixture.Verify(key, path, direct, master, child => Task.FromResult(bytes), CancellationToken.None);
        var accepted = fixture.Take(path, desktop, referrer);
        if (verified != bytes || accepted == null || accepted.Url != "https://media.example.org/v.m3u8" || accepted.Playlist != bytes)
            throw new Exception("预检子清单定位或复用错误");
        Log("PASS 同站单画质子清单内容检查、错误页过滤、取消及完整清单复用");
        Log("PASS 预检清单一次性复用、查询参数和请求头隔离、滚动清单、跳转及跨站限制");
        var saved = list;
        var oldParent = parent;
        var oldVersions = versions;
        try
        {
            var from = Providers("仙逆", false).First(s => s.Name == "热播");
            var rows = await Equivalent(from, from.Url, "2023", () => false);
            if (rows == null)
                throw new Exception("热播未找到仙逆");
            var reference = rows.First(e => EpisodeKey(e.Title) == EpisodeKey("01"));
            var first = new Entry
            {
                Site = reference.Site,
                Series = reference.Series,
                Title = reference.Title,
                Year = reference.Year,
                Label = "模拟慢线路",
                PlayId = "https://example.org/slow.m3u8"
            };
            parent = null;
            versions = null;
            var pool = new[]
            {
                first
            }.Concat(rows).ToArray();
            var standby = new WarmRoute
            {
                Trace = true
            };
            var timer = System.Diagnostics.Stopwatch.StartNew();
            bool failedCheck = false;
            {
                var active = await TryRoutes(first, pool, async e =>
                {
                    if (e == first)
                    {
                        var pending = new TaskCompletionSource<bool>();
                        await WaitForMedia(e, pool, standby, pending.Task, pending.Task, 16000);
                        failedCheck = timer.ElapsedMilliseconds < 7950 || timer.ElapsedMilliseconds >= 11000 || standby.Selected == null;
                        Log("模拟首选无响应，首选等待结束 " + timer.ElapsedMilliseconds + "ms");
                        throw new TimeoutException();
                    }

                    if (e != standby.Selected || !MatchEpisode(first, e) || !standby.Pool.Contains(e))
                        throw new Exception("未选择已预检的同集");
                    list = standby.Pool.ToList();
                    var deck = new Deck(this, e, true);
                    try
                    {
                        await deck.Start(true, prepared: standby);
                    }
                    finally
                    {
                        deck.Close();
                    }
                }, () => failedCheck, true, q => pool = q, standby);
                if (active != standby.Selected || pool != standby.Pool || timer.ElapsedMilliseconds < 7950)
                    throw new Exception("预检队列发生变化");
                Log("PASS 模拟首选超时，热播真实同集主窗口实播 " + active.Label);
            }
        }
        finally
        {
            list = saved;
            parent = oldParent;
            versions = oldVersions;
        }
    }

    async Task CheckStall()
    {
        var saved = list;
        bool enabled = autoSwitch;
        try
        {
            autoSwitch = true;
            var from = Providers("吞噬星空", false).First(s => s.Name == "热播");
            var rows = await Equivalent(from, from.Url, "", () => false);
            if (rows == null)
                throw new Exception("热播未找到测试节目");
            var first = rows.First(e => EpisodeKey(e.Title) == EpisodeKey("01"));
            list = new List<Entry>
            {
                first
            };
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true);
                await deck.VerifyStall();
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            autoSwitch = enabled;
            list = saved;
        }
    }

    async Task CheckPair(bool plugins = false)
    {
        string title = plugins ? "仙逆" : "爱情来了2026";
        var pair = plugins ? new[]
        {
            "比特",
            "巴士动漫"
        }

        : new[]
        {
            "奶酪",
            "韩迷"
        };
        var original = sources;
        try
        {
            foreach (var target in pair)
            {
                sources = original.Where(s => s.Site != null && pair.Contains(s.Name)).ToList();
                var from = Providers(title, false).Single(s => s.Name != target);
                var entries = await Equivalent(from, title, plugins ? "" : "2026", () => false);
                if (entries == null)
                    throw new Exception(from.Name + " 无匹配节目");
                list = entries;
                var start = list.First(e => EpisodeKey(e.Title) == EpisodeKey("01"));
                if (plugins)
                {
                    // Simulate a failed first line without sending an invalid request to a provider.
                    start.Site = new Catalog
                    {
                        Name = from.Name,
                        Key = "test"
                    };
                    list = new List<Entry>
                    {
                        start
                    };
                }

                start.PlayId = "forced-failure";
                var deck = new Deck(this, start, true);
                try
                {
                    await deck.Start(true, true);
                    if (deck.Actual != target)
                        throw new Exception("实际来源 " + deck.Actual);
                    Log("PASS " + title + " 第1集 " + from.Name + " -> " + target);
                }
                finally
                {
                    deck.Close();
                }
            }
        }
        finally
        {
            sources = original;
        }
    }

    async Task CheckMovieSwitch()
    {
        const string title = "唐人街探案2";
        var saved = sources;
        var before = list;
        bool enabled = autoSwitch;
        try
        {
            autoSwitch = true;
            sources = saved.Where(x => x.Site != null && (x.Name == "光影" || x.Name == "奶酪")).ToList();
            var from = Providers(title, false).Single(x => x.Name == "光影");
            var entries = await Equivalent(from, title, "2018", () => false, null, CancellationToken.None, "电影");
            if (entries == null || entries.Count != 1 || entries[0].WorkType != "电影")
                throw new Exception("未核实光影电影版");
            var first = entries[0].CopyWebRow();
            first.PlayId = "forced-failure";
            list = new List<Entry>
            {
                first
            };
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true, true);
                if (deck.Actual != "奶酪")
                    throw new Exception("未换到奶酪电影版");
                Log("PASS 电影版 " + title + " 2018 光影 " + first.Title + " 中断，奶酪主窗口实播");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = saved;
            list = before;
            autoSwitch = enabled;
        }
    }

    async Task CheckWorkTypes()
    {
        var data = Json(@"{'list':[
   {'vod_name':'同名','vod_year':'2024','type_name':'动作片','vod_id':'1','vod_play_url':'01$https://example.org/film.m3u8'},
   {'vod_name':'同名','vod_year':'2024','type_name':'国产剧','vod_id':'2','vod_play_url':'01$https://example.org/a.m3u8#02$https://example.org/b.m3u8'}]}");
        var a = new Catalog
        {
            Name = "甲",
            Key = "光影"
        };
        var b = new Catalog
        {
            Name = "乙",
            Key = "奶酪"
        };
        var left = NativeCards(a, data, "gy");
        var right = NativeCards(b, data, "nl");
        var groups = GroupFilms(left.Concat(right).ToList(), "同名");
        if (groups.Count != 2 || groups.Any(g => g.WorkType == null || !g.PosterDetail.Contains(g.WorkType) || g.Versions == null || g.Versions.Length != 2 || g.Versions.Any(f => f.WorkType != g.WorkType)) || JoinRebo(left.Take(1).ToList(), right.Skip(1).ToList(), 1).Count != 2)
            throw new Exception("电影和剧集混入同一版本");
        var film = (await ReadFilm(left[0])).Single();
        var show = (await ReadFilm(left[1])).First();
        var alternate = (await ReadFilm(right[1])).First();
        alternate.PlayId = "https://example.org/alternate.m3u8";
        if (await Equivalent(new Source { Site = b }, "同名", "2024", () => false, right[0], CancellationToken.None, "剧集") != null)
            throw new Exception("详情换源误选电影");
        if (film.WorkType != "电影" || show.WorkType != "剧集" || MatchEpisode(film, show) || !MatchEpisode(show, alternate) || ParseEpisodes(left[0], Items(data, "list").Last()).Any())
            throw new Exception("详情或分集类型不符");
        var unknown = film.CopyWebRow();
        unknown.WorkType = null;
        if (MatchEpisode(show, unknown))
            throw new Exception("单条 01 误判为连续剧");
        var updating = show.CopyWebRow();
        updating.Single = true;
        if (!MatchEpisode(updating, alternate))
            throw new Exception("同剧更新进度不同导致误拒绝");
        var called = new List<Entry>();
        var winner = await TryRoutes(show, new[] { show, film, alternate }, e =>
        {
            called.Add(e);
            if (e == show)
                throw new Exception("模拟中断");
            return Task.CompletedTask;
        }, () => false, true, pool =>
        {
        });
        if (winner != alternate || !called.SequenceEqual(new[] { show, alternate }))
            throw new Exception("换源尝试了错误类型");
        Log("PASS 同名同年片剧分组、01 分集、详情冲突、更新进度和中断换源隔离");
    }

    async Task CheckSearchTiming()
    {
        ChangeTab(true);
        foreach (var term in new[]
        {
            "仙逆",
            "吞噬星空"
        }

        )
        {
            var providers = Providers(term, true).ToList();
            var src = new Source
            {
                Category = "all",
                Name = term,
                Url = term
            };
            parent = null;
            sub = src;
            page = 1;
            loading = true;
            list = new List<Entry>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var pending = SearchAll(src, 1, ++version);
            while (!pending.IsCompleted && list.Count == 0)
                await Task.WhenAny(pending, Task.Delay(25));
            var first = clock.ElapsedMilliseconds;
            await pending;
            var matches = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == term).ToList();
            Log("全源耗时 " + term + " 首批 " + first + "ms 总计 " + clock.ElapsedMilliseconds + "ms " + src.SearchSummary);
            foreach (var provider in providers)
            {
                string timing;
                if (!scopeTiming.TryGetValue(ScopeKey(provider), out timing))
                    throw new Exception("缺少来源耗时");
                Log("检索计时 " + provider.Name + " " + timing);
            }

            if (matches.Count == 0)
                throw new Exception("未命中目标片名");
            foreach (var card in list.Where(x => x.Title == term && x.Versions != null))
                Log("全源分组 " + card.Title + " " + card.Year + " " + String.Join("、", card.Versions.Select(v => Origin(v) + (v.Title == term ? "" : "（" + v.Title + "）"))));
            Log("PASS 全源同名 " + term + " " + String.Join("、", matches.Select(Origin).Distinct()));
        }
    }

    async Task CheckRoutes()
    {
        if (EpisodeKey("01") != EpisodeKey("第1集") || EpisodeKey("02") == EpisodeKey("1") || MatchEpisode(new Entry { Series = "信号", Year = "2016", Title = "1" }, new Entry { Series = "信号", Year = "2026", Title = "1" }))
            throw new Exception("分集匹配错误");
        nav.ItemsSource = VodNavigation();
        Find<TextBlock>("info").Text = "饭太硬    /    点播源   " + nav.Items.Count;
        Find<Button>("vod").Background = selected;
        var src = new Source
        {
            Category = "all",
            Name = "吞噬星空",
            Url = "吞噬星空"
        };
        sub = src;
        loading = true;
        Find<TextBlock>("heading").Text = src.Name;
        Adjust();
        Find<TextBlock>("page").Text = "第 1 页";
        await SearchAll(src, 1, ++version);
        await Task.Delay(1000);
        Capture(w, "search.png");
        var results = list.SelectMany(f => f.Versions ?? new[] { f }).ToList();
        Log("聚合 " + results.Count + " -> " + list.Count + " " + String.Join("、", results.Select(Origin).Distinct()));
        var candidates = results.Where(e => e.Site != null && e.Site.Changeable && e.Title == src.Url).OrderBy(e => Origin(e) == "光影" ? 0 : Origin(e) == "热播" ? 2 : 1).ToArray();
        if (candidates.Select(Origin).Distinct().Count() < 2)
            throw new Exception("同名换源测试需要至少两个响应源");
        Entry start = null;
        foreach (var film in candidates)
        {
            try
            {
                var rows = await ReadFilm(film);
                start = rows.FirstOrDefault(x => EpisodeKey(x.Title) == EpisodeKey("01"));
                if (start != null)
                    break;
            }
            catch (Exception err)
            {
                Log(Origin(film) + " " + err.Message);
            }
        }

        if (start == null)
            throw new Exception("未找到第一集");
        list = new List<Entry>
        {
            start
        };
        int calls = 0;
        try
        {
            await TryRoutes(start, list.ToArray(), e =>
            {
                calls++;
                throw new Exception("forced");
            }, () => false, false, _ =>
            {
            });
        }
        catch (Exception ex)
        {
            if (ex.Message != "forced")
                throw;
        }

        if (calls != 1)
            throw new Exception("禁用换源无效");
        Log("PASS 已禁止错集、年份冲突和关闭自动换源时的重试");
        start.Site = new Catalog
        {
            Name = Origin(start),
            Key = "test"
        };
        start.PlayId = "forced-failure"; // Exercise fallback before opening mpv.
        var deck = new Deck(this, start, true);
        try
        {
            await deck.Start(true, true);
            Log("实际来源 " + deck.Actual);
            if (deck.Actual == Origin(start))
                throw new Exception("原来源可用，未触发换源");
            Log("PASS 同名同集自动换源");
        }
        finally
        {
            deck.Close();
        }
    }
}
