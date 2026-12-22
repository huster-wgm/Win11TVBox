using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string YY = "YY", YyOrigin = "https://www.yy.com";
    static string RelayFlvLocation(string platform, int code, Uri location, bool edge = false)
    {
        if (location == null || !location.IsAbsoluteUri || !Media(location.AbsoluteUri) || !location.IsDefaultPort || location.Fragment != "" || !location.AbsolutePath.EndsWith(".flv", StringComparison.OrdinalIgnoreCase) || (code != 301 && code != 302 && code != 303 && code != 307 && code != 308))
            return null;
        var host = location.IdnHost;
        if (edge)
            return platform == Huya && location.Scheme == "https" && host.EndsWith(".mobgslb.tbcache.com", StringComparison.OrdinalIgnoreCase) ? location.AbsoluteUri : null;
        if (platform == Huya)
            return PlatformFlv(Huya, location.AbsoluteUri);
        if (platform == Douyu ? !DyMediaHost(host) : platform != YY || !host.EndsWith(".yy.com", StringComparison.OrdinalIgnoreCase) || !host.Contains("flv"))
            return null;
        return location.Scheme == "http" ? "https" + location.AbsoluteUri.Substring(4) : location.AbsoluteUri;
    }

    static async Task<string> RelayFlv(Entry entry)
    {
        if (entry.RelayUrl == null || entry.RelayUrl != entry.Url || entry.PlaylistSource == null)
            return null;
        var check = new Entry
        {
            Url = entry.RelayUrl
        };
        IdentifyRelay(check);
        if (check.RelayUrl == null || check.Id != entry.Id || check.Room != entry.Room)
            return null;
        using (var limit = new System.Threading.CancellationTokenSource(3000))
        using (var req = new HttpRequestMessage(HttpMethod.Get, entry.RelayUrl))
        {
            req.Headers.UserAgent.ParseAdd(entry.UA ?? desktop);
            using (var res = await playlistClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false))
            {
                return RelayFlvLocation(entry.Room, (int)res.StatusCode, res.Headers.Location);
            }
        }
    }

    static void IdentifyRelay(Entry item)
    {
        var sport = LiveGzId(item.Url);
        if (sport != null)
        {
            MarkLiveGz(item, sport);
            return;
        }

        var m = Regex.Match(item.Url, @"\Ahttps://lunbo\.ottiptv\.cc/(huya|douyu|yy)/([1-9][0-9]{0,14})\z");
        if (!m.Success)
            return;
        var provider = m.Groups[1].Value;
        item.Room = provider == "huya" ? Huya : provider == "douyu" ? Douyu : YY;
        item.Id = m.Groups[2].Value;
        item.RelayUrl = item.Url;
        if (item.Room == YY)
        {
            if (item.ChannelGroup == "zonghe")
                item.ChannelGroup = "综合";
            if (item.ChannelGroup == "car")
                item.ChannelGroup = "汽车";
            if (item.ChannelGroup == "other")
                item.ChannelGroup = "其他";
        }

        item.Detail = item.ChannelGroup + "   ·   " + item.Room + "   ·   房间 " + item.Id;
    }

    async Task CheckRelayFlv(string caption)
    {
        var demo = LiveSources("https://example.org/a", Json(@"{'lives':[{'name':'a','url':'https://example.org/a','timeout':10},{'name':'b','url':'https://example.org/b','timeout':-1}]}")).ToList();
        var sample = new Uri("http://openhls-hw.douyucdn2.cn/live/a.flv?t=2");
        if (demo.Count != 2 || demo[0].RelayTimeoutMs != 10000 || demo[1].RelayTimeoutMs != 0 || RelayFlvLocation(Douyu, 302, sample) != "https://openhls-hw.douyucdn2.cn/live/a.flv?t=2" || RelayFlvLocation(YY, 302, sample) != null || RelayFlvLocation(Douyu, 200, sample) != null || RelayFlvLocation(YY, 302, new Uri("https://flv.yy.com.example.org/a.flv")) != null || RelayFlvLocation(Huya, 302, new Uri("https://cdn.mobgslb.tbcache.com/a.flv")) != null || RelayFlvLocation(Huya, 302, new Uri("http://cdn.mobgslb.tbcache.com/a.flv"), true) != null)
            throw new Exception("轮播等待时间或跳转域名校验错误");
        ChangeTab(false);
        var src = sources.Single(x => x.Caption == caption);
        nav.SelectedItem = src;
        await WaitShelf();
        if (section != src || liveQueue == null || !IsLive)
            throw new Exception("轮播频道列表未加载");
        var entries = liveQueue;
        bool swap = autoSwitch;
        try
        {
            autoSwitch = false;
            Log(caption + " 订阅等待 " + src.RelayTimeoutMs + "ms");
            foreach (var entry in entries.Where(x => x.RelayUrl != null).Take(3))
            {
                var deck = new Deck(this, entry, true);
                try
                {
                    if (entry.Room == Douyu)
                        await deck.CheckRelayDeadline(entry);
                    await deck.Start(true);
                    deck.AssertLiveFlv();
                    deck.VerifyRelay(entry, true);
                    Log("PASS " + caption + " 订阅原线路 Windows 直连 " + entry.Id);
                    return;
                }
                catch (Exception ex)
                {
                    Log(caption + " 直连失败 " + ex.Message);
                }
                finally
                {
                    deck.Close();
                }
            }

            throw new Exception(caption + " 未通过轮播原线路实播");
        }
        finally
        {
            autoSwitch = swap;
        }
    }

    async Task CheckPlaylists(bool yyOnly = false)
    {
        var feeds = sources.Where(x => x.Category == null && x.Room == null && (!yyOnly || x.Caption == "YY轮播")).ToArray();
        if (feeds.Length == 0)
            throw new Exception("未发现订阅直播列表");
        var sample = Playlist("#EXTINF:-1 tvg-name=\"测试,频道\" group-title=\"一起看\",同名,测试\nhttps://lunbo.ottiptv.cc/huya/123\nhttps://lunbo.ottiptv.cc/huya/124\nhttps://lunbo.ottiptv.cc.example.org/huya/125\nhttps://lunbo.ottiptv.cc/yy/126?extra=1", feeds[0]);
        if (sample.Count != 4 || sample[0].Title != "同名,测试" || sample[0].Id != "123" || SameStation(sample[0], sample[1]) || sample.Skip(2).Any(x => x.Room != null))
            throw new Exception("轮播地址或房间匹配错误");
        Log("PASS 同名不同房间、非指定域名和额外参数隔离");
        var failed = new List<string>();
        ChangeTab(false);
        foreach (var src in feeds)
        {
            try
            {
                nav.SelectedItem = src;
                await WaitShelf();
                var relay = list.Where(x => x.RelayUrl != null).ToList();
                var targets = relay.Count == 0 ? list : relay;
                Log(src.Caption + " 总计 " + list.Count + " 轮播 " + relay.Count + " 声明 Referer " + list.Count(x => x.Referer != null));
                if (!IsLive || section != src || liveQueue == null || !liveQueue.Contains(targets[0]))
                    throw new Exception("直播队列不一致");
                if (relay.Count > 0)
                {
                    if (relay.Count > list.Count / 2)
                    {
                        if (list[0].RelayUrl == null)
                            throw new Exception("测试片排在实际频道之前");
                        var group = relay[0].ChannelGroup;
                        var button = Find<StackPanel>("shortcuts").Children.OfType<Button>().First(x => Equals(x.Content, group));
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (liveQueue.Count != list.Count(x => x.ChannelGroup == group))
                            throw new Exception("轮播分组错误");
                        if (liveQueue.Count > batch)
                        {
                            TurnPage(1);
                            if (rows.Items[0] != liveQueue[batch])
                                throw new Exception("直播翻页错误");
                            TurnPage(-1);
                        }

                        if (yyOnly)
                            Capture(w, "yy-list.png");
                    }

                    query.Text = relay[0].Id;
                    if (!liveQueue.Contains(relay[0]) || liveQueue.Any(x => x.Id != relay[0].Id && !x.Detail.Contains(query.Text) && !x.Title.Contains(query.Text)))
                        throw new Exception("房间号筛选错误");
                    query.Clear();
                    channelGroup = null;
                    Filter();
                }

                bool played = false;
                foreach (var entry in targets.Take(3))
                {
                    var deck = new Deck(this, entry, true);
                    try
                    {
                        await deck.Start(true);
                        if (entry.RelayUrl != null)
                        {
                            await deck.Start(true, true, true);
                            deck.VerifyRelay(entry);
                        }

                        played = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log(src.Caption + " 抽查失败 " + ex.Message);
                    }
                    finally
                    {
                        deck.Close();
                    }
                }

                if (!played || activeDeck != null || section != src)
                    throw new Exception("实播或返回失败");
                Log("PASS " + src.Caption + " 主窗口实播" + (relay.Count > 0 ? "、同房间重连" : "") + "和返回");
            }
            catch (Exception ex)
            {
                Log(src.Caption + " " + ex.Message);
                failed.Add(src.Caption);
            }
        }

        if (failed.Any())
            throw new Exception("直播列表未通过 " + String.Join("、", failed));
    }

    const string HuyaOrigin = "https://www.huya.com";
    const string Huya = "虎牙", Douyu = "斗鱼", DyOrigin = "https://m.douyu.com";
    const string dyMobile = "Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Mobile Safari/537.36";
    static readonly string[] huGroups =
    {
        "推荐",
        "娱乐",
        "网游",
        "单机",
        "手游"
    };
    static readonly string[] dyGroups =
    {
        "推荐",
        "娱乐天地",
        "网游竞技",
        "单机热游",
        "手游休闲",
        "颜值",
        "科技文化",
        "语音互动",
        "语音直播",
        "正能量"
    };
    static readonly string[] huIds =
    {
        "2168",
        "2135",
        "1",
        "1732",
        "2336"
    };
    static readonly string[] dyIds =
    {
        "",
        "yqk",
        "LOL",
        "TVgame",
        "wzry",
        "yz",
        "smkj",
        "yiqiwan",
        "yyzs",
        "znl"
    };
    static D Field(D data, string key)
    {
        object v;
        return data != null && data.TryGetValue(key, out v) && v is D ? (D)v : new D();
    }

    static string RoomRule(D site)
    {
        if (Read(site, "type") != "3")
            return null;
        if (Regex.IsMatch(Read(site, "api"), @"\Acsp_(Kanqiu|Sir88)(Guard)?\z"))
            return BallLabel;
        if (Read(site, "api") == "csp_AllliveGuard")
            return AllLive;
        const string repo = "https://raw.githubusercontent.com/fantaiying7/EXT/refs/heads/main/";
        string path = Direct(Read(site, "ext"));
        if (Direct(Read(site, "api")) != repo + "drpy2.min.js")
            return null;
        return path == repo + "虎牙.js" ? Huya : path == repo + "斗鱼直播.js" ? Douyu : null;
    }

    static string RoomText(string value)
    {
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]*>", "")), @"\s+", " ").Trim();
    }

    async Task<List<Entry>> RoomPage(Source src, int page, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
    {
        if (src.Room == LiveGzLabel)
            return await GzPage(src);
        if (src.Room == BallLabel)
            return await BrowseBall(src, () => BallRead("/"));
        if (src.Room == AllLive)
            return await PlatformPage(src, page);
        int request = version;
        bool more;
        bool hu = src.Room == Huya, search = !String.IsNullOrEmpty(src.RoomQuery);
        var group = src.RoomGroup;
        var groupName = (hu ? huGroups : dyGroups)[group];
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        Action<D, string> add = (row, category) =>
        {
            string id = Read(row, hu ? (search ? "room_id" : "profileRoom") : (search ? "roomId" : "rid"));
            if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,14}\z") || Read(row, "isLive", "1") == "0" || Read(row, "isRoomPay", "0") == "1" || !seen.Add(id))
                return;
            string nick = RoomText(Read(row, hu ? (search ? "game_nick" : "nick") : "nickname"));
            string title = RoomText(Read(row, hu ? (search ? "game_introduction" : "introduction") : "roomName"));
            string image = Read(row, hu ? (search ? "game_screenshot" : "screenshot") : "roomSrc");
            if (hu)
                category = RoomText(Read(row, search ? "gameName" : "gameFullName", category));
            if (category == "")
                category = src.Room;
            result.Add(new Entry { Room = src.Room, Id = id, Label = "LIVE", Number = id, Title = nick == "" ? title : nick, Url = (hu ? "https://www.huya.com/" : DyOrigin + "/") + id, ChannelGroup = category, Detail = category + "  ·  " + title, Image = image.StartsWith("https://") && Media(image) ? image : null, UA = hu ? desktop : dyMobile });
        };
        if (hu)
        {
            string url = search ? "https://search.cdn.huya.com/?m=Search&do=getSearchContent&q=" + Uri.EscapeDataString(src.RoomQuery) + "&uid=0&v=4&typ=-5&livestate=0&rows=40&start=" + ((page - 1) * 40) : "https://www.huya.com/cache.php?m=LiveList&do=getLiveListByPage&gameId=" + huIds[group] + "&tagAll=0&page=" + page;
            var data = Json(Encoding.UTF8.GetString(await Get(url, desktop, stop)));
            var block = search ? Field(Field(data, "response"), "3") : Field(data, "data");
            foreach (var row in Items(block, search ? "docs" : "datas"))
                add(row, groupName);
            int total;
            more = search ? (Int32.TryParse(Read(block, "numFound"), out total) ? page * 40 < total : result.Count >= 40) : page < Convert.ToInt32(Read(block, "totalPage", "1"));
        }
        else if (search)
        {
            using (var form = new FormUrlEncodedContent(new Dictionary<string, string> { { "limit", "20" }, { "offset", ((page - 1) * 20).ToString() }, { "sk", src.RoomQuery } }))
            using (var res = await http.PostAsync(DyOrigin + "/api/search/liveRoom", form, stop))
            {
                res.EnsureSuccessStatusCode();
                var data = Json(Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync()));
                foreach (var row in Items(Field(data, "data"), "list"))
                    add(row, Read(row, "cateName"));
                more = Items(Field(data, "data"), "list").Count() >= 20;
            }
        }
        else
        {
            var url = DyOrigin + (group == 0 ? "/api/home/mix" : "/api/room/list?page=" + page + "&type=" + dyIds[group]);
            var data = Json(Encoding.UTF8.GetString(await Get(url, dyMobile)));
            if (group == 0)
            {
                foreach (var cat in Items(data, "data"))
                    foreach (var row in Items(cat, "list"))
                        add(row, Read(cat, "tabName"));
                more = false;
            }
            else
            {
                var block = Field(data, "data");
                foreach (var row in Items(block, "list"))
                    add(row, groupName);
                more = page < Convert.ToInt32(Read(block, "pageCount", "1"));
            }
        }

        if (version == request)
            src.MoreRooms = more;
        return result;
    }

    static string PlatformFlv(string platform, string url)
    {
        if (platform != Huya && platform != BiliLive)
            return null;
        if (!Media(url) || !new Uri(url).AbsolutePath.EndsWith(".flv", StringComparison.OrdinalIgnoreCase))
            return null;
        var uri = new Uri(url);
        if (!uri.IsDefaultPort || uri.Fragment != "" || !uri.IdnHost.EndsWith(platform == Huya ? ".flv.huya.com" : ".bilivideo.com", StringComparison.OrdinalIgnoreCase))
            return null;
        return uri.Scheme == "http" ? "https" + url.Substring(4) : url;
    }

    static async Task<List<string>> HuyaStreams(Entry room, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
    {
        if (!Regex.IsMatch(room.Id ?? "", @"\A[1-9][0-9]{0,14}\z"))
            throw new Exception("虎牙房间编号无效");
        var data = Field(Json(Encoding.UTF8.GetString(await Get("https://mp.huya.com/cache.php?m=Live&do=profileRoom&roomid=" + room.Id, desktop, stop))), "data");
        if (Read(data, "liveStatus") != "ON" || !new[]
        {
            "False",
            "0"
        }.Contains(Read(data, "isRoomPay", "0")))
            throw new Exception("该房间已下播或需要付费");
        var stream = Field(data, "stream");
        var urls = new List<string>();
        // Use only complete media URLs returned by the public player.
        foreach (string format in new[]
        {
            "hls",
            "flv"
        }

        )
        {
            foreach (var line in Items(Field(stream, format), "multiLine").OrderByDescending(x => Read(x, "cdnType") == "HS"))
            {
                string url = Read(line, "url");
                if (Media(url) && new Uri(url).Host.EndsWith(".huya.com", StringComparison.OrdinalIgnoreCase))
                    urls.Add(url);
            }
        }

        return urls.Distinct().ToList();
    }

    static bool DyMediaHost(string host)
    {
        return Regex.IsMatch(host, @"\.(douyucdn2?\.cn|douyu\.com|livehwc4\.com)$", RegexOptions.IgnoreCase);
    }

    async Task<List<string>> WebRoomStreams(Entry room, Func<bool> cancelled, bool test)
    {
        bool yy = room.Room == YY;
        string origin = yy ? YyOrigin : DyOrigin;
        var parser = new SiteParser(this);
        try
        {
            await parser.Start(origin);
            var core = parser.web.CoreWebView2;
            if (!yy)
                core.Settings.UserAgent = dyMobile;
            var urls = new List<string>();
            core.WebResourceResponseReceived += (s, e) =>
            {
                if (parser.closed || e.Response.StatusCode < 200 || e.Response.StatusCode >= 300)
                    return;
                string url = e.Request.Uri;
                if (!Media(url))
                    return;
                var u = new Uri(url);
                string mime = e.Response.Headers.Contains("Content-Type") ? e.Response.Headers.GetHeader("Content-Type").Split(';')[0] : "";
                if (yy)
                {
                    if (!u.Host.EndsWith(".yy.com", StringComparison.OrdinalIgnoreCase) || !u.Host.Contains("flv") || !String.Equals(new Uri(core.Source).AbsolutePath.Trim('/'), room.Id, StringComparison.Ordinal))
                        return;
                }
                else if (!DyMediaHost(u.IdnHost))
                    return;
                if (!(yy && mime == "video/x-flv") && !Regex.IsMatch(mime, @"^application/(vnd\.apple\.mpegurl|x-mpegurl)$", RegexOptions.IgnoreCase) && !Regex.IsMatch(u.AbsolutePath, @"\.(m3u8|flv)$", RegexOptions.IgnoreCase))
                    return;
                if (!urls.Contains(url))
                    urls.Add(url);
            };
            core.Navigate(origin + "/" + room.Id);
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(400);
                if (cancelled() || parser.closed)
                    throw new OperationCanceledException();
                if (urls.Count > 0 && (i > 4 || urls.Count > 1))
                    return urls.ToList();
                var state = await parser.web.ExecuteScriptAsync(@"(()=>{
      const v=document.querySelector('video');
      const button=document.querySelector('[class*=""Player-module__playButton""]');
      if(button&&button.offsetWidth&&!button.dataset.started){
        button.dataset.started='1';button.click();
      }
      if(v){v.muted=true;if(v.currentSrc&&v.paused&&!v.dataset.started){v.dataset.started='1';v.play().catch(()=>{});}}
      return v?(v.error?'error':v.readyState):'pending';
    })()");
                if (test && i % 10 == 3)
                    Log(room.Room + "视频状态 " + state);
            }

            return urls;
        }
        finally
        {
            parser.Close();
        }
    }

    bool InRooms
    {
        get
        {
            return IsLive && section != null && section.Room != null;
        }
    }

    void RoomTabs(StackPanel strip)
    {
        var tabs = section.Room == LiveGzLabel ? gzTabs : section.Room == BallLabel ? ballTabs : section.Room == AllLive ? platforms : section.Room == Huya ? huGroups : dyGroups;
        int current = section.RoomGroup;
        Action<int> select = n =>
        {
            if (section.Room == LiveGzLabel || section.Room == BallLabel)
                section.RefreshSchedule = n == current;
            section.RoomGroup = n;
            section.RoomQuery = null;
            ShowList(1);
        };
        if (section.RoomQuery != null)
        {
            var back = new Button
            {
                Content = "←  返回分类",
                Background = selected
            };
            back.Click += (s, e) => select(current);
            strip.Children.Add(back);
            strip.Children.Add(new TextBlock { Text = "搜索  " + section.RoomQuery, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return;
        }

        bool signals = (section.Room == LiveGzLabel || section.Room == BallLabel) && !loading && list.Any(e => !e.Upcoming);
        double room = rows.ActualWidth - 220 - (signals ? 95 : 0);
        var overflow = new ContextMenu();
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            var button = new Button
            {
                Content = tabs[i],
                FontSize = 13,
                Background = current == i ? selected : clear
            };
            button.Measure(new Size(double.PositiveInfinity, 40));
            if (room >= button.DesiredSize.Width || current == i)
            {
                button.Click += (s, e) => select(index);
                strip.Children.Add(button);
                room -= button.DesiredSize.Width;
            }
            else
            {
                var option = new MenuItem
                {
                    Header = tabs[i]
                };
                option.Click += (s, e) => select(index);
                overflow.Items.Add(option);
            }
        }

        if (overflow.Items.Count > 0)
        {
            var button = new Button
            {
                Content = "更多 ▾",
                FontSize = 13
            };
            button.Click += (s, e) =>
            {
                overflow.PlacementTarget = button;
                overflow.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                overflow.IsOpen = true;
            };
            strip.Children.Add(button);
        }

        if (section.Room == LiveGzLabel)
            GzNamesButton(strip);
        if (signals)
        {
            var check = new Button
            {
                Content = signalScan == null ? "检查信号" : "停止检查",
                FontSize = 13,
                IsEnabled = gzNames == null,
                ToolTip = "检查筛选结果中最多 8 场已开赛比赛，优先检查未测场次。仅验证播放清单，点击比赛时重新连接。"
            };
            check.Click += async (s, e) =>
            {
                if (signalScan != null)
                    CancelSignals();
                else
                    await ScanSignals(ProbeMatch);
            };
            strip.Children.Add(check);
        }
    }

    async Task WaitRoomList()
    {
        for (int n = 0; n < 220 && loading; n++)
            await Task.Delay(100);
        if (loading || !InRooms || list.Count == 0 || rows.Items.Count != list.Count)
            throw new Exception("直播间列表异常 " + status.Text);
    }

    async Task CheckRoomNavigation()
    {
        ChangeTab(false);
        foreach (string platform in new[]
        {
            Huya,
            Douyu
        }

        )
        {
            nav.SelectedItem = sources.Single(src => src.Room == platform);
            await WaitRoomList();
            var strip = Find<StackPanel>("shortcuts");
            var button = strip.Children.OfType<Button>().First(x => x.Content.ToString().StartsWith("网游"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitRoomList();
            if (section.RoomGroup != 2 || !Find<Button>("next").IsEnabled)
                throw new Exception("分类或翻页缺失");
            TurnPage(1);
            await WaitRoomList();
            if (page != 2)
                throw new Exception("翻页异常");
            query.Text = "英雄联盟";
            Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitRoomList();
            if (section.RoomQuery != "英雄联盟" || page != 1 || liveQueue != rows.ItemsSource)
                throw new Exception("直播间搜索异常");
            await Task.Delay(850);
            Capture(w, platform + ".png");
            strip.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitRoomList();
            if (section.RoomQuery != null || section.RoomGroup != 2)
                throw new Exception("直播分类未还原");
            Log("PASS " + platform + " 实际导航、分类、翻页、搜索和返回");
        }
    }

    async Task CheckRooms(string platform)
    {
        if (platform == AllLive)
        {
            await CheckAllLive();
            return;
        }

        var original = sources.Single(s => s.Room == platform);
        var src = new Source
        {
            Room = platform,
            RoomSearch = original.RoomSearch
        };
        var homeRows = await RoomPage(src, 1);
        src.RoomGroup = 2;
        var next = await RoomPage(src, 2);
        src.RoomQuery = "英雄联盟";
        var hits = await RoomPage(src, 1);
        Log(platform + " 推荐 " + homeRows.Count + " 网游第2页 " + next.Count + " 搜索 " + hits.Count);
        if (homeRows.Count == 0 || next.Count == 0 || hits.Count == 0)
            throw new Exception("直播列表不完整");
        await WatchRooms(platform, hits);
    }

    async Task WatchRooms(string platform, List<Entry> hits)
    {
        var prior = list;
        var queue = liveQueue;
        try
        {
            list = hits;
            liveQueue = hits;
            foreach (var ep in hits.Take(3))
            {
                try
                {
                    await Watch(ep, true);
                    Log("PASS " + platform + " 直播间实播");
                    return;
                }
                catch (Exception err)
                {
                    Log(platform + " " + err.Message);
                }
            }

            throw new Exception("抽测直播间未出画");
        }
        finally
        {
            list = prior;
            liveQueue = queue;
        }
    }
}
