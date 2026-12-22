using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    bool expandStations;
    static bool MultipleStations(IEnumerable<Entry> entries)
    {
        var seen = new HashSet<string>();
        foreach (var item in entries)
        {
            string id = item.Room == null ? StationId(item.Title) : "";
            if (id != "" && !seen.Add(id))
                return true;
        }

        return false;
    }

    static List<Entry> StationRows(List<Entry> matches, bool expanded, bool search)
    {
        var stations = new Dictionary<string, List<Entry>>();
        var visible = new List<Entry>();
        foreach (var item in matches)
        {
            item.ChannelInfo = null;
            string id = expanded || item.Room != null ? "" : StationId(item.Title);
            if (id == "")
            {
                visible.Add(item);
                continue;
            }

            List<Entry> group;
            if (!stations.TryGetValue(id, out group))
            {
                stations[id] = group = new List<Entry>();
                visible.Add(item);
            }

            group.Add(item);
        }

        foreach (var group in stations.Values.Where(g => g.Count > 1))
        {
            int groups = group.Select(x => x.ChannelGroup).Distinct().Count();
            string label = search ? group.Select(x => x.PlaylistSource).Distinct().Count() + " 份列表" : groups > 1 ? groups + " 个分组" : group[0].ChannelGroup;
            group[0].ChannelInfo = group.Count + " 条线路 · " + label;
        }

        for (int i = 0; i < visible.Count; i++)
            visible[i].Number = (i + 1).ToString(search ? "D2" : "D3");
        return visible;
    }

    sealed class ChannelSearch
    {
        internal CancellationTokenSource Stop;
        internal List<Entry> Hits = new List<Entry>();
        internal HashSet<string> Seen = new HashSet<string>();
        internal Dictionary<Source, int> NextRoomPage = new Dictionary<Source, int>();
        internal IEnumerable<Source> MorePlatforms()
        {
            return NextRoomPage.Keys.Where(x => Scope == null || Scope == x);
        }

        internal Source Scope;
        internal string Term, Previous, Heading;
        internal int Done, Failed, Total;
        internal bool Pending, Expanded, Online;
        internal List<Entry> Visible()
        {
            var matches = Hits.Where(x => Scope == null || x.PlaylistSource == Scope).ToList();
            return Online ? matches : StationRows(matches, Expanded, true);
        }

        internal void Add(IEnumerable<Entry> items)
        {
            var station = StationId(Term);
            foreach (var e in items)
            {
                bool match = station.StartsWith("CCTV", StringComparison.Ordinal) ? station == StationId(e.Title) : (e.Title + " " + e.ChannelGroup + " " + e.Id).IndexOf(Term, StringComparison.OrdinalIgnoreCase) >= 0 || (station != "" && station == StationId(e.Title));
                if (!match || !Seen.Add(e.Url + "\n" + e.UA + "\n" + e.Referer))
                    continue;
                var hit = e.CopyWebRow();
                // Keep search local even when channel logos are hosted elsewhere.
                hit.Image = null;
                hit.ChannelSource = e.PlaylistSource.Caption;
                hit.Detail = hit.ChannelSource + "   ·   " + hit.Detail;
                hit.Number = (Hits.Count + 1).ToString("D2");
                Hits.Add(hit);
            }
        }
    }

    ChannelSearch channelSearch;
    bool RoomResults
    {
        get
        {
            return channelSearch != null && channelSearch.Online;
        }
    }

    IEnumerable<Source> RoomProviders()
    {
        return sources.Where(x => x.RoomSearch && (x.Room == Huya || x.Room == Douyu)).GroupBy(x => x.Room).Select(g => g.First());
    }

    bool AddRoomSearchButton(StackPanel strip)
    {
        string term = query.Text.Trim();
        if (loading || term.Length == 0 || term.Length > 100 || term.Contains("://") || !RoomProviders().Any())
            return false;
        bool online = RoomResults;
        var button = new Button
        {
            Content = online ? "搜频道" : "搜直播间",
            ToolTip = online ? "在全部直播列表中查找" : "将关键词发送到 " + String.Join("、", RoomProviders().Select(x => x.Room)) + "，查询直播间"
        };
        button.Click += async (s, e) =>
        {
            if (query.Text.Trim() == term)
                await SearchChannels(term, !online);
        };
        strip.Children.Add(button);
        return true;
    }

    void ClearChannelSearch()
    {
        var old = channelSearch;
        if (old == null)
            return;
        channelSearch = null;
        if (old.Stop != null)
            old.Stop.Cancel();
        status.Text = old.Previous;
        Find<TextBlock>("heading").Text = old.Heading;
    }

    void ChannelButtons(StackPanel strip)
    {
        var state = channelSearch;
        var back = new Button
        {
            Content = "返回频道",
            ToolTip = "清空搜索并恢复原分组 (Esc)"
        };
        back.Click += (s, e) => query.Clear();
        strip.Children.Add(back);
        AddRoomSearchButton(strip);
        string all = state.Online ? "全部平台" : "全部列表";
        var select = new Button
        {
            Content = (state.Scope == null ? all : state.Scope.Caption) + "  ▾",
            Background = selected,
            MaxWidth = 210
        };
        select.Click += (s, e) =>
        {
            var menu = new ContextMenu
            {
                PlacementTarget = select,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            foreach (var source in new Source[]
            {
                null
            }.Concat(state.Hits.Select(x => x.PlaylistSource).Distinct()))
            {
                var item = new MenuItem
                {
                    Header = source == null ? all : source.Caption,
                    IsChecked = source == state.Scope
                };
                item.Click += (sender, ev) =>
                {
                    if (channelSearch != state)
                        return;
                    state.Scope = source;
                    livePage = 0;
                    Filter();
                };
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        };
        strip.Children.Add(select);
        var toggle = new Button
        {
            Content = state.Expanded ? "合并频道" : "展开线路",
            ToolTip = "仅合并同编号央视和同名卫视频道"
        };
        toggle.Click += (s, e) =>
        {
            state.Expanded = !state.Expanded;
            livePage = 0;
            Filter();
        };
        if (!state.Online)
            strip.Children.Add(toggle);
        else if (!state.Pending && state.MorePlatforms().Any())
        {
            var more = new Button
            {
                Content = "加载更多",
                ToolTip = "查询当前范围的下一页直播间，已显示的房间不会重复添加"
            };
            more.Click += async (s, e) => await SearchChannels(state.Term, true, state);
            strip.Children.Add(more);
        }

        strip.Children.Add(new TextBlock { Text = "  " + state.Done + " / " + state.Total + (state.Online ? " 个平台" : " 份列表") + (state.Failed == 0 ? "" : "，" + state.Failed + " 未加载"), VerticalAlignment = VerticalAlignment.Center });
    }

    IEnumerable<Source> ChannelFeeds(Source current)
    {
        return sources.Where(x => x.Category == null && x.Room == null && (x.InlineChannels || Media(x.Url))).OrderByDescending(x => x == current).GroupBy(x => new { x.Url, x.UA, x.Referer, Inline = x.InlineChannels ? x : null }).Select(g => g.First());
    }

    static async Task<byte[]> ChannelBytes(Func<CancellationToken, Task<byte[]>> fetch, CancellationToken stop)
    {
        using (var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            attempt.CancelAfter(4500);
            try
            {
                return await fetch(attempt.Token);
            }
            catch (OperationCanceledException)
            {
                if (!attempt.IsCancellationRequested)
                    throw;
            }
            catch (System.Net.Http.HttpRequestException ex)
            {
                if (ex.InnerException == null)
                    throw;
            }
        }

        stop.ThrowIfCancellationRequested();
        return await fetch(stop);
    }

    static async Task<List<Entry>> ReadChannels(Source src, SemaphoreSlim gate, CancellationToken stop, bool refresh = false)
    {
        stop.ThrowIfCancellationRequested();
        if (src.InlineChannels || !refresh && src.Channels != null && DateTime.UtcNow < src.ChannelsUntil)
            return src.Channels;
        if (gate != null)
            await gate.WaitAsync(stop);
        try
        {
            var data = await ChannelBytes(token => Get(src.Url, src.UA ?? "Mozilla/5.0", token, src.Referer), stop);
            var entries = await Task.Run(() => Playlist(Encoding.UTF8.GetString(data), src), stop);
            stop.ThrowIfCancellationRequested();
            if (entries.Count > 0 && entries.Count <= 10000)
            {
                src.Channels = entries;
                src.ChannelsUntil = DateTime.UtcNow.AddMinutes(2);
            }

            return entries;
        }
        finally
        {
            if (gate != null)
                gate.Release();
        }
    }

    async Task<List<Entry>> ReadRoomHits(Source platform, ChannelSearch state, CancellationToken stop)
    {
        int number = state.NextRoomPage[platform];
        var request = new Source
        {
            Room = platform.Room,
            RoomQuery = state.Term
        };
        var matches = await RoomPage(request, number, stop);
        stop.ThrowIfCancellationRequested();
        foreach (var hit in matches)
        {
            hit.PlaylistSource = platform;
            hit.ChannelSource = platform.Room;
            hit.Detail = platform.Room + "   ·   " + hit.Detail;
        }

        var unique = matches.Where(x => state.Seen.Add(x.Room + ":" + x.Id)).ToList();
        if (request.MoreRooms && unique.Count > 0)
            state.NextRoomPage[platform] = number + 1;
        else
            state.NextRoomPage.Remove(platform);
        return unique;
    }

    async Task SearchChannels(string term, bool online = false, ChannelSearch more = null)
    {
        if (!IsLive || InRooms || loading)
            return;
        if (more != null && (channelSearch != more || more.Pending || !more.Online))
            return;
        if (more == null)
            ClearChannelSearch();
        var current = nav.SelectedItem as Source;
        var feeds = more != null ? more.MorePlatforms().ToList() : online ? RoomProviders().ToList() : ChannelFeeds(current).ToList();
        using (var stop = new CancellationTokenSource(12000))
        using (var gate = new SemaphoreSlim(5))
        {
            var heading = Find<TextBlock>("heading");
            var state = channelSearch = more ?? new ChannelSearch
            {
                Term = term,
                Online = online,
                Previous = status.Text,
                Heading = heading.Text
            };
            state.Stop = stop;
            state.Total = feeds.Count;
            state.Done = state.Failed = 0;
            state.Pending = true;
            if (online && more == null)
                foreach (var platform in feeds)
                    state.NextRoomPage[platform] = 1;
            heading.Text = online ? "直播  ·  直播间" : "直播  ·  全部列表";
            if (more == null)
                livePage = 0;
            if (!online && list.Count > 0 && feeds.Remove(current))
            {
                state.Add(list);
                state.Done++;
            }

            var jobs = feeds.Select(x => online ? ReadRoomHits(x, state, stop.Token) : ReadChannels(x, gate, stop.Token)).ToList();
            status.Text = online ? "正在搜索直播间…" : "正在搜索全部直播列表…";
            Filter(more != null);
            while (jobs.Count > 0)
            {
                var job = await Task.WhenAny(jobs);
                jobs.Remove(job);
                try
                {
                    var items = await job;
                    if (online && channelSearch == state)
                        state.Hits.AddRange(items);
                    else if (items.Count == 0)
                        state.Failed++;
                    else if (channelSearch == state)
                        state.Add(items);
                }
                catch (Exception)
                {
                    state.Failed++;
                }

                state.Done++;
                if (channelSearch == state && jobs.Count > 0)
                    Filter(true);
            }

            state.Stop = null;
            state.Pending = false;
            if (channelSearch != state)
                return;
            if (activeDeck == null)
                status.Text = "直播搜索   ·   " + state.Hits.Count + (online ? " 个直播间" : " 条线路") + "   ·   Esc 返回原列表";
            Filter(true);
        }
    }

    async Task CheckRoomSearch()
    {
        ChangeTab(false);
        for (int n = 0; n < 200 && loading; n++)
            await Task.Delay(100);
        if (loading || InRooms || list.Count == 0)
            throw new Exception("原直播页未就绪");
        var before = list;
        var group = channelGroup;
        var providers = RoomProviders().ToArray();
        if (providers.Length != 2)
            throw new Exception("缺少虎牙或斗鱼搜索入口");
        var strip = Find<StackPanel>("shortcuts");
        Func<Button> button = () => strip.Children.OfType<Button>().Single(x => Equals(x.Content, "搜直播间"));
        query.Text = "测试";
        button().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var old = channelSearch;
        query.Text = "英雄联盟";
        if (channelSearch != null || old.Stop != null && !old.Stop.IsCancellationRequested)
            throw new Exception("旧房间请求未取消");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        button().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var state = channelSearch;
        for (int i = 0; i < 140 && state.Pending; i++)
            await Task.Delay(100);
        Log("直播间统一检索 " + timer.ElapsedMilliseconds + "ms " + String.Join("、", state.Hits.GroupBy(x => x.Room).Select(g => g.Key + " " + g.Count())));
        if (!RoomResults || state.Pending || state.Failed > 0 || state.Hits.Count != liveQueue.Count || providers.Any(s => !state.Hits.Any(x => x.PlaylistSource == s && x.Room == s.Room)))
            throw new Exception("平台搜索未返回两组直播间");
        int count = state.Hits.Count;
        foreach (var platform in state.MorePlatforms().ToArray())
        {
            var initial = state.Hits.ToArray();
            state.Scope = platform;
            Filter();
            strip.Children.OfType<Button>().Single(x => Equals(x.Content, "加载更多")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 140 && state.Pending; i++)
                await Task.Delay(100);
            if (state.Pending || state.Failed != 0 || !state.Hits.Take(initial.Length).SequenceEqual(initial) || state.Hits.Skip(initial.Length).Any(x => x.PlaylistSource != platform) || state.Hits.Count != state.Seen.Count || state.Hits.Count == initial.Length && state.NextRoomPage.ContainsKey(platform))
                throw new Exception("追加直播间时平台、顺序或去重错误 " + platform.Room);
            Log("PASS " + platform.Room + " 追加 " + (state.Hits.Count - initial.Length) + " 个不同直播间，保留原结果");
        }

        if (state.Hits.Count == count)
            throw new Exception("所有平台都没有新的直播间");
        foreach (var src in providers)
        {
            state.Scope = src;
            Filter();
            if (liveQueue.Any(x => x.Room != src.Room) || rows.Items.Count == 0)
                throw new Exception("直播间筛选错误");
            var first = liveQueue.First();
            rows.SelectedItem = first;
            await WatchRooms(src.Room, liveQueue);
            if (state != channelSearch || activeDeck != null || !rows.Items.Contains(first))
                throw new Exception("直播间返回错误");
        }

        query.Clear();
        if (channelSearch != null || list != before || group != channelGroup)
            throw new Exception("未恢复原频道");
        Log("PASS 虎牙和斗鱼并行搜索、旧查询取消、平台队列隔离、主窗口实播及返回");
    }

    async Task CheckStationShelf()
    {
        int calls = 0;
        var bytes = await ChannelBytes(token =>
        {
            if (++calls == 1)
                throw new System.Net.Http.HttpRequestException("模拟连接中断", new System.IO.IOException());
            return Task.FromResult(new byte[] { 1 });
        }, CancellationToken.None);
        if (calls != 2 || bytes.Length != 1)
            throw new Exception("列表重试异常");
        using (var cancel = new CancellationTokenSource())
        {
            calls = 0;
            try
            {
                await ChannelBytes(token =>
                {
                    calls++;
                    cancel.Cancel();
                    throw new OperationCanceledException();
                }, cancel.Token);
            }
            catch (OperationCanceledException)
            {
            }

            if (calls != 1)
                throw new Exception("已取消的列表又重试");
        }

        expandStations = false;
        ChangeTab(false);
        var source = sources.Single(x => x.Name == "直播   Supprise");
        nav.SelectedItem = source;
        await WaitShelf();
        var original = list;
        bool enabled = autoSwitch;
        try
        {
            var grouped = liveQueue;
            if (await Load(source, 1) != original)
                throw new Exception("直播列表未复用缓存");
            Log("PASS 直播列表重试、取消和缓存复用");
            if (grouped.Count >= list.Count || grouped.Count(x => StationId(x.Title) == "CCTV12") != 1 || !grouped.Any(x => StationId(x.Title) == "CCTV5+") || !grouped.Any(x => StationId(x.Title) == "CCTV5"))
                throw new Exception("直播频道合并异常");
            var station = grouped.Single(x => StationId(x.Title) == "CCTV12");
            int count = list.Count(x => SameStation(station, x));
            if (!station.LineDetail.StartsWith(count + " 条线路"))
                throw new Exception("同台线路数错误");
            Log("PASS Supprise " + original.Count + " 条线路合并为 " + grouped.Count + " 个频道，CCTV12 保留 " + count + " 条线路");
            Action<string> toggle = name => Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toggle("展开线路");
            if (!liveQueue.SequenceEqual(original) || liveQueue.Any(x => x.ChannelInfo != null))
                throw new Exception("展开线路丢失频道");
            toggle("合并频道");
            if (!liveQueue.SequenceEqual(grouped))
                throw new Exception("合并后顺序异常");
            if (liveQueue.Count > batch)
            {
                TurnPage(1);
                if (rows.Items[0] != liveQueue[batch])
                    throw new Exception("频道分页异常");
                TurnPage(-1);
            }

            var backup = list.First(x => x.Title == "河南卫视");
            var failed = backup.CopyWebRow();
            failed.Url = "https://example.invalid/interrupted.m3u8";
            list = new List<Entry>
            {
                station,
                failed,
                backup,
                grouped.Single(x => StationId(x.Title) == "CCTV5+")
            };
            Filter();
            autoSwitch = true;
            if (liveQueue.Count != 3 || liveQueue[1] != failed)
                throw new Exception("隐藏备用线路失败");
            var deck = new Deck(this, failed, true);
            try
            {
                await deck.Start(true, true, true);
                deck.VerifyGroupedStation(backup);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = original;
            expandStations = false;
            autoSwitch = enabled;
            livePage = 0;
            Filter();
        }
    }

    async Task CheckChannelSearch()
    {
        var fixture = new ChannelSearch
        {
            Term = "CCTV-5"
        };
        var sample = Playlist("CCTV5,https://example.org/a\nCCTV-5,https://example.org/b\nCCTV5+,https://example.org/c", new Source { Name = "测试" });
        fixture.Add(sample);
        fixture.Add(sample);
        if (fixture.Hits.Count != 2 || fixture.Visible().Count != 1 || sample.Any(x => x.ChannelInfo != null))
            throw new Exception("频道编号匹配或副本隔离失败");
        ChangeTab(false);
        for (int i = 0; i < 250 && loading; i++)
            await Task.Delay(100);
        if (loading || list.Count == 0)
            throw new Exception("原直播列表未加载");
        var before = list;
        var group = channelGroup = list[0].ChannelGroup;
        query.Text = "卫视";
        var old = SearchChannels(query.Text);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        query.Text = "河南卫视";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var state = channelSearch;
        if (state == null)
            throw new Exception("未启动跨列表搜索");
        await old;
        for (int i = 0; i < 160 && state.Pending; i++)
            await Task.Delay(100);
        Log("直播检索 " + timer.ElapsedMilliseconds + "ms " + state.Done + "/" + state.Total + "，未加载 " + state.Failed + "，" + String.Join("、", state.Hits.GroupBy(x => x.ChannelSource).Select(g => g.Key + " " + g.Count())));
        if (state.Hits.Count <= liveQueue.Count || liveQueue.Count(x => x.Title == "河南卫视") != 1)
            throw new Exception("未合并卫视频道");
        await Task.Delay(100);
        Capture(w, "channel-groups.png");
        var toggle = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b => Equals(b.Content, "展开线路"));
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (state.Pending || state != channelSearch || state.Total != 5 || state.Done != state.Total || state.Hits.Select(x => x.PlaylistSource).Distinct().Count() < 2 || liveQueue.Any(x => !x.Title.Contains("河南卫视") || x.ChannelSource == null) || liveQueue.Count != state.Hits.Count)
            throw new Exception("直播跨源或取消校验失败");
        var hit = liveQueue.First(x => x.PlaylistSource != nav.SelectedItem && x.Room == null);
        state.Scope = hit.PlaylistSource;
        Filter();
        if (!liveQueue.Contains(hit) || liveQueue.Any(x => x.PlaylistSource != state.Scope))
            throw new Exception("来源筛选错误");
        state.Scope = null;
        Filter();
        rows.SelectedItem = hit;
        await Task.Delay(200);
        Capture(w, "channel-search.png");
        var deck = new Deck(this, hit, true);
        try
        {
            await deck.Start(true, true);
            Log("直播搜索选中 " + hit.ChannelSource + "，实际播放 " + deck.Actual);
        }
        finally
        {
            deck.Close();
        }

        if (rows.SelectedItem != hit || channelSearch != state)
            throw new Exception("未保留直播搜索选择");
        query.Clear();
        if (channelSearch != null || list != before || channelGroup != group || liveQueue.Any(x => x.ChannelGroup != group))
            throw new Exception("未恢复原频道组");
        timer.Restart();
        query.Text = "河南卫视";
        await SearchChannels(query.Text);
        if (channelSearch.Hits.Count != state.Hits.Count || liveQueue.Count(x => x.Title == "河南卫视") != 1)
            throw new Exception("再次搜索结果不一致");
        Log("重复直播检索 " + timer.ElapsedMilliseconds + "ms");
        query.Clear();
        Log("PASS 直播全列表检索、取消旧查询、筛选来源、跨列表主窗口播放和恢复分组");
    }
}
