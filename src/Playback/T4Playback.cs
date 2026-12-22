using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    sealed class T4Option
    {
        public string Url, Name;
        public bool HlsHint;
        public PlaybackHeaders Headers;
        public string Identity
        {
            get
            {
                return Url + "\n" + Headers.Agent + "\n" + Headers.Referer;
            }
        }
    }

    static bool HlsHint(string label)
    {
        label = (label ?? "").Trim();
        return label.EndsWith("m3u8", StringComparison.OrdinalIgnoreCase) || label.Equals("hls", StringComparison.OrdinalIgnoreCase);
    }

    static bool T4Direct(D row)
    {
        return (!row.ContainsKey("parse") || SiteFlag(row, "parse") == "0") && (!row.ContainsKey("jx") || SiteFlag(row, "jx") == "0");
    }

    static bool T4Label(string label)
    {
        return Regex.IsMatch(label, @"\A[\p{L}\p{N} ._+()（）-]{1,20}\z");
    }

    static List<T4Option> T4Options(D data, PlaybackHeaders defaults, bool pushed = false)
    {
        if (!T4Direct(data))
            throw new IOException("此线路要求额外解析");
        var options = new List<T4Option>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var common = defaults.Copy();
        if (!pushed)
            common.Fields(data);
        string format = Read(data, "format", Read(data, "type"));
        object raw;
        data.TryGetValue("url", out raw);
        var array = raw as System.Collections.IList;
        if (pushed && (array == null || array.Count > 10))
            throw new IOException("播放结果过长");
        string label = "";
        foreach (var item in (array == null ? new object[]
        {
            raw
        }

        : array.Cast<object>()).Take(64))
        {
            var headers = common.Copy();
            var map = item as D;
            string value = item as string;
            if (map != null)
            {
                if (pushed && (!T4Direct(map) || label != "" || map.ContainsKey("vod_play_url") || map.ContainsKey("list")))
                    throw new IOException("推送含非直连线路或重复标签");
                label = "";
                if (!T4Direct(map))
                    continue;
                if (!pushed)
                    headers.Fields(map);
                value = Read(map, "url");
                label = Read(map, "name", Read(map, "title"));
            }

            if (pushed)
            {
                if (String.IsNullOrWhiteSpace(value) || value.Contains("|") || value.Contains("#") || value.Contains("$$$") || value.Any(Char.IsControl))
                    throw new IOException("无效的推送地址");
                if (!Media(value))
                {
                    if (map != null || label != "" || !T4Label(value))
                        throw new IOException("无效的推送线路");
                    label = value;
                    continue;
                }
            }

            if (String.IsNullOrWhiteSpace(value))
            {
                label = "";
                continue;
            }

            string url = headers.MediaPath(value);
            if (!Media(url))
            {
                label = map == null ? value : "";
                continue;
            }

            var option = new T4Option
            {
                Url = url,
                Headers = headers,
                Name = T4Label(label) ? label.Trim() : "",
                HlsHint = !pushed && HlsHint(map == null ? format : Read(map, "format", Read(map, "type", format)))
            };
            label = "";
            if (seen.Add(option.Identity))
                options.Add(option);
        }

        if (options.Count == 0 || pushed && (label != "" || options.Count > 5))
            throw new IOException("该线路未提供可直接播放的媒体地址");
        return options;
    }

    static Entry DirectT4(D row, bool live)
    {
        var routes = new List<Entry>();
        foreach (var option in T4Options(row, new PlaybackHeaders(), true))
        {
            var ep = DirectLine("直接播放$" + option.Url, live);
            if (ep == null || ep.DirectParts.Length != 1 || ep.Room != null)
                return null;
            if (routes.Count > 0 && AudioUrl(ep.Url) != AudioUrl(routes[0].Url))
                return null;
            if (routes.Any(x => x.Url == ep.Url))
                continue;
            ep.Label = "线路 " + (routes.Count + 1) + (option.Name == "" ? "" : " · " + option.Name);
            routes.Add(ep);
        }

        var all = routes.ToArray();
        foreach (var ep in routes)
            ep.DirectRoutes = all;
        return all[0];
    }

    partial class Deck
    {
        public HttpClient gatewayFixture;
        public async Task VerifyT4Push(Entry target, bool automatic)
        {
            if (automatic)
                await Start(true, true, true);
            else
            {
                try
                {
                    await Start(false, false, true);
                }
                catch (Exception)
                {
                    if (!OfferDirectRoutes())
                        throw;
                }

                var button = Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single(x => x.IsEnabled);
                if (!drawer.IsVisible || button.Tag != target || !Equals(button.Content, target.Label))
                    throw new IOException("清晰度按钮异常");
                button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await WaitFor(() => !changing && pos > .5 && width > 0, 20000, "手动选择清晰度");
            }

            if (queue.Length != 1 || queue[0] != target || Actual != target.Label || episodes.SelectedItem != target || !DecoderActive)
                throw new IOException("推送清晰度被当成分集");
            AssertEmbedded();
            Log("PASS 推送清晰度" + (automatic ? "自动" : "手动") + "换线，单集主窗口实播 " + target.Label);
        }

        string lastT4;
        Entry t4Owner;
        List<T4Option> t4Tracks;
        bool HasT4Choices
        {
            get
            {
                return queue[current] == t4Owner && t4Tracks != null && t4Tracks.Count > 1;
            }
        }

        void ShowT4Choices(WrapPanel strip)
        {
            strip.Visibility = System.Windows.Visibility.Visible;
            var menu = new ContextMenu
            {
                MaxHeight = 420
            };
            var button = new Button
            {
                Content = "选择线路  ▾",
                ContextMenu = menu
            };
            for (int i = 0; i < t4Tracks.Count; i++)
            {
                var option = t4Tracks[i];
                bool active = lastT4 == option.Identity;
                string caption = (i + 1) + " · " + (option.Name == "" ? new Uri(option.Url).IdnHost : option.Name);
                var item = new MenuItem
                {
                    Header = caption,
                    IsChecked = active,
                    IsEnabled = !active,
                    Tag = option
                };
                if (active)
                    button.Content = caption + "  ▾";
                item.Click += async (s, e) => await PickT4(option);
                menu.Items.Add(item);
            }

            button.Click += (s, e) => ShowCategoryMenu(button, menu);
            strip.Children.Add(button);
        }

        async Task PickT4(T4Option selected)
        {
            if (closed || changing || !HasT4Choices || !t4Tracks.Contains(selected) || selected.Identity == lastT4)
                return;
            var previous = t4Tracks.FirstOrDefault(x => x.Identity == lastT4);
            var resume = pos;
            changing = true;
            lastT4 = null;
            try
            {
                foreach (var option in new[]
                {
                    selected,
                    previous
                }

                )
                {
                    if (option == null || closed || option == previous && !tv.autoSwitch)
                        break;
                    try
                    {
                        await LoadTrack(t4Owner, option.Url, option);
                        if (closed)
                            return;
                        lastT4 = option.Identity;
                        Actual = Origin(t4Owner);
                        recoveries = 0;
                        if (resume > 4 && resume < length - 3)
                            Send("seek", resume, "absolute");
                        tv.status.Text = option == selected ? "已切换同集线路" : "所选线路不可用，已恢复原线路";
                        return;
                    }
                    catch (Exception)
                    {
                        if (closed)
                            return;
                        generation++;
                        Stop();
                    }
                }

                if (!closed)
                {
                    clock.Text = "加载失败";
                    Get<TextBlock>("nowPlaying").Text = "线路不可用，请重新选择";
                }
            }
            finally
            {
                changing = false;
                if (!closed)
                {
                    skip.IsEnabled = current + 1 < queue.Length;
                    this.previous.IsEnabled = current > 0;
                    ShowDirectRoutes();
                }
            }
        }

        async Task PlayT4(Entry ep, bool recovering, Func<bool> restored, bool? requiredAudio)
        {
            if (!recovering)
            {
                lastT4 = null;
                generation++;
                Stop();
            }

            clock.Text = "正在获取播放线路…";
            var data = await QueryFeed(ep.Site, "play=" + Uri.EscapeDataString(ep.PlayId) + "&flag=" + Uri.EscapeDataString(ep.Label));
            if (closed || restored != null && restored())
                throw new OperationCanceledException();
            var options = T4Options(data, new PlaybackHeaders { Agent = ep.Site.Agent ?? ep.UA, Referer = ep.Site.Referer ?? ep.Referer });
            Exception failure = new IOException("当前线路已中断");
            var primary = options.FirstOrDefault(x => !AudioUrl(x.Url) || ExtraEndpoint(x.Url));
            if (primary == null)
                throw new IOException("未提供可播放的 HTTPS 音频线路");
            bool audio = requiredAudio ?? AudioUrl(primary.Url);
            if (audio && ep.ShortForm)
                throw new IOException("短剧线路未提供视频");
            ep.FeedSound = audio;
            t4Owner = ep;
            t4Tracks = options.Where(x => AudioUrl(x.Url) == audio && (!audio || ExtraEndpoint(x.Url))).ToList();
            foreach (var option in t4Tracks.Where(x => !recovering || x.Identity != lastT4).Take(tv.autoSwitch ? 3 : 1))
            {
                try
                {
                    await LoadTrack(ep, option.Url, option);
                    if (closed)
                        throw new OperationCanceledException();
                    lastT4 = option.Identity;
                    return;
                }
                catch (Exception ex)
                {
                    if (closed)
                        throw new OperationCanceledException();
                    if (testingDeck)
                        Log("T4 " + option.Name + " 线路失败 " + ex.GetType().Name);
                    failure = ex;
                    generation++;
                    Stop();
                }
            }

            throw failure;
        }

        public async Task CheckT4Recovery(bool sound)
        {
            await Start(true);
            if (!Get<TextBlock>("sourceName").Text.EndsWith("主线"))
                throw new IOException("首选线路不正确");
            var first = lastT4;
            var before = pos;
            await Recover(true);
            await WaitFor(() => pos >= before - 2 && pos < before + 6, 15000, "T4 恢复进度");
            var resumed = pos;
            await WaitFor(() => pos > resumed + .7, 6000, "T4 切换后继续播放");
            AssertEmbedded();
            Log("PASS T4 断点续播 " + resumed.ToString("0.0") + " 秒");
            if (first == lastT4 || !Get<TextBlock>("sourceName").Text.EndsWith("备用"))
                throw new IOException("未换到备用线路");
            var button = Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single();
            var menu = button.ContextMenu.Items.OfType<MenuItem>().ToArray();
            if (menu.Length != 2 || menu[1].IsEnabled || !menu[0].IsEnabled)
                throw new IOException("T4 手动线路选择状态错误");
            double saved = pos;
            menu[0].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
            await WaitFor(() => !changing && lastT4 == first && Math.Abs(pos - saved) < 3, 25000, "T4 手动切回首选并续播");
            double switched = pos;
            await WaitFor(() => pos > switched + .7, 7000, "T4 手动切换后播放");
            AssertEmbedded();
            Log("PASS T4 手动切回首选，保留进度 " + Stamp(saved) + " -> " + Stamp(pos));
        }
    }

    static async Task ServeT4(TcpListener server, byte[] body)
    {
        for (int n = 0; n < 2; n++)
        {
            using (var client = await server.AcceptTcpClientAsync())
            using (var stream = client.GetStream())
            {
                var reader = new StreamReader(stream, Encoding.ASCII);
                var line = await reader.ReadLineAsync();
                if (line == null || !line.StartsWith("GET /api?play=test%26id&flag=test "))
                    throw new IOException("T4 参数不匹配");
                while (!String.IsNullOrEmpty(await reader.ReadLineAsync()))
                {
                }

                var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(head, 0, head.Length);
                await stream.WriteAsync(body, 0, body.Length);
            }
        }
    }

    async Task CheckMp4Inputs()
    {
        var site = sources.First(x => Lessons(x.Site)).Site;
        var sample = (await GuidePage(new Source { Site = site })).First();
        var url = await LessonVideo(sample);
        var ep = AddressEntry(await PushFixture(url), false);
        var deck = new Deck(this, ep, true);
        try
        {
            await deck.Start(true);
            Log("PASS 手机推送回环 MP4 按需读取和主窗播放");
        }
        finally
        {
            deck.Close();
        }

        var video = new Entry
        {
            PlayId = url,
            Title = sample.Title
        };
        await CheckFeedVideo(video, true);
        await CheckT4Video(video);
    }

    async Task CheckFeedHeaders()
    {
        var src = sources.Single(x => ShortDrama(x.Site) && x.Site.Key == "short-nl");
        var films = await NativePage(src, 1);
        var video = (await ReadFilm(films.First(x => x.Detail.Contains("集可选")))).First(x => Hls(x.PlayId));
        await CheckFeedVideo(video, false);
    }

    async Task CheckFeedAudio()
    {
        var site = new Catalog
        {
            Format = "1",
            Api = "https://example.org/feed"
        };
        foreach (string bad in new[]
        {
            "file:///a.mp3",
            "http://example.org/a.mp3",
            "https://localhost/a.mp3",
            "https://example.org/a.mp3#x"
        }

        )
            if (FeedAudio(new Entry { Site = site, PlayId = bad }))
                throw new IOException("音频地址校验失败");
        var song = new Entry
        {
            Title = "第01集",
            Series = "样例",
            PlayId = "https://www.soundhelix.com/examples/mp3/SoundHelix-Song-1.mp3",
            FeedSound = true,
            Site = site,
            Label = "A"
        };
        if (MatchEpisode(song, new Entry { Title = song.Title, Series = song.Series }) || FeedMedia(song.PlayId))
            throw new IOException("音频与影视未隔离");
        var backup = new Entry
        {
            Title = song.Title,
            Series = song.Series,
            PlayId = song.PlayId,
            FeedSound = true,
            Site = site,
            Label = "B"
        };
        var queue = new[]
        {
            song,
            new Entry
            {
                Site = site,
                Title = song.Title,
                Series = song.Series,
                PlayId = "https://example.org/demo.mp4"
            },
            new Entry
            {
                Site = site,
                Title = "第02集",
                Series = song.Series,
                PlayId = song.PlayId,
                FeedSound = true
            },
            new Entry
            {
                Site = new Catalog(),
                Title = song.Title,
                Series = song.Series,
                PlayId = song.PlayId,
                FeedSound = true
            },
            backup
        };
        int calls = 0;
        var chosen = await TryRoutes(song, queue, e =>
        {
            calls++;
            if (e == song)
                throw new IOException("模拟断开");
            return Task.CompletedTask;
        }, () => false, true, rows =>
        {
        });
        if (chosen != backup || calls != 2)
            throw new IOException("音频串集或混入视频");
        Log("PASS 订阅音频同专辑备线、跨站、异集与同名视频隔离");
        await CheckFeedVideo(song, false);
        await CheckT4Video(song);
    }

    async Task CheckFeedVideo(Entry video, bool mp4)
    {
        var prior = list;
        try
        {
            foreach (bool xml in new[]
            {
                true,
                false
            }

            )
            {
                string name = xml ? "XML" : "JSON";
                string raw = "01$" + video.PlayId + (xml ? "|User-Agent=WinTVBox%2F1.0" : "");
                var data = xml ? XmlFeed("<rss><list><video><id>7</id><name>样例</name><dl><dd flag='一'>" + WebUtility.HtmlEncode(raw) + "</dd></dl></video></list></rss>") : Json(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { list = new[] { new { vod_id = "7", vod_name = "样例", vod_play_from = "一", vod_play_url = raw } } }));
                var site = new Catalog
                {
                    Format = xml ? "0" : "1",
                    Api = "https://example.org/feed",
                    Agent = desktop,
                    Key = "fixture",
                    Name = name
                };
                var film = CatalogFilms(site, data).Single();
                AttachFeedDetails(new List<Entry> { film }, data);
                if (film.NativeRow == null)
                    throw new IOException(name + " 未保留分集信息");
                list = await FeedEpisodes(film);
                var ep = list.Single();
                string ua = xml ? "WinTVBox/1.0" : desktop;
                Func<Entry, T4Option, string, string, string, bool> accepts = HeaderFeed;
                if (video.FeedSound || mp4)
                    accepts = FeedRequest;
                if (!accepts(ep, null, video.PlayId, ua, null) || accepts(ep, null, video.PlayId, "other", null) || accepts(ep, null, video.PlayId + "?extra", ua, null))
                    throw new IOException(name + " 播放参数范围错误");
                var deck = new Deck(this, ep, true);
                try
                {
                    await deck.Start(true);
                    Log("PASS " + name + " 片库" + (xml ? "地址覆盖" : "继承默认") + " UA 主窗口实播");
                }
                finally
                {
                    deck.Close();
                }
            }
        }
        finally
        {
            list = prior;
        }
    }

    async Task CheckT4Push()
    {
        const string main = "https://example.org/first.mp4";
        var json = new System.Web.Script.Serialization.JavaScriptSerializer();
        foreach (var bad in new object[][]
        {
            new object[]
            {
                main,
                "高清"
            },
            new object[]
            {
                main,
                "https://example.org/next.mp3"
            },
            new object[]
            {
                main,
                "http://example.org/b.mp4"
            },
            new object[]
            {
                main,
                "https://localhost/b.mp4"
            },
            new object[]
            {
                main,
                "https://example.org/a.mp4|User-Agent=Injected"
            },
            new object[]
            {
                main,
                new
                {
                    url = main,
                    parse = true
                }
            },
            new object[]
            {
                main,
                new
                {
                    url = main,
                    jx = 1
                }
            },
            Enumerable.Range(1, 6).Select(n => (object)(main + "?n=" + n)).ToArray()
        }

        )
        {
            if (AddressEntry(json.Serialize(new { url = bad }), false) != null)
                throw new IOException("错误接受多线推送");
        }

        var src = sources.Single(x => ShortDrama(x.Site) && x.Site.Key == "short-nl");
        var films = await NativePage(src, 1);
        var video = (await ReadFilm(films.First(x => x.Detail.Contains("集可选")))).First();
        var payload = json.Serialize(new { parse = false, header = new { ua = "Ignore" }, url = new object[] { "高清", main, main, new { name = "备用", url = video.PlayId, headers = new { referer = "https://example.org/" } } } });
        var first = AddressEntry(await PushFixture(payload), false);
        if (first == null || first.DirectRoutes.Length != 2 || first.DirectRoutes.Any(x => x.UA != null || x.Referer != null || x.DirectParts.Single() != x) || !first.Label.EndsWith("高清") || !first.DirectRoutes[1].Label.EndsWith("备用") || first.DirectRoutes[1].Url != video.PlayId)
            throw new IOException("清晰度、去重或请求头隔离异常");
        Log("PASS 播放数组回环推送、去重、请求头隔离、拒绝二次解析、混合音视频及无效地址");
        var saved = autoSwitch;
        try
        {
            foreach (var automatic in new[]
            {
                true,
                false
            }

            )
            {
                autoSwitch = automatic;
                var deck = new Deck(this, first, true);
                try
                {
                    await deck.VerifyT4Push(first.DirectRoutes[1], automatic);
                }
                finally
                {
                    deck.Close();
                }
            }
        }
        finally
        {
            autoSwitch = saved;
        }
    }

    async Task CheckT4()
    {
        var sample = Json(@"{""url"":[""高清"",""https://example.org/a|User-Agent=A"",""https://example.org/a|User-Agent=A"",""file:///bad"",""http://localhost/test"",{""url"":""https://example.org/b"",""parse"":1},{""url"":""https://example.org/c"",""name"":""标清""}]}");
        var rows = T4Options(sample, new PlaybackHeaders { Agent = "B" });
        if (rows.Count != 2 || rows[0].Name != "高清" || rows[0].Headers.Agent != "A" || rows[1].Headers.Agent != "B" || rows[1].Name != "标清")
            throw new IOException("多线解析错误");
        sample["jx"] = 1;
        try
        {
            T4Options(sample, new PlaybackHeaders());
            throw new Exception("未拒绝解析请求");
        }
        catch (IOException)
        {
        }

        Log("PASS T4 地址数组、对象、去重、请求头隔离和拒绝非直连");
        var src = sources.Single(x => ShortDrama(x.Site) && x.Site.Key == "short-nl");
        var films = await NativePage(src, 1);
        var video = (await ReadFilm(films.First(x => x.Detail.Contains("集可选")))).First();
        await CheckT4Video(video);
    }

    sealed class GatewaySample : HttpMessageHandler
    {
        public string Target;
        public string Manifest;
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, System.Threading.CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            string expected = Calls == 3 ? "WinTVBox/1.0" : desktop;
            if (request.RequestUri.AbsoluteUri != "https://media.example.org/channel?id=7" || request.Headers.UserAgent.ToString() != expected)
                throw new IOException("入口地址或 UA 错误");
            Calls++;
            var result = new HttpResponseMessage(Target == null ? HttpStatusCode.OK : HttpStatusCode.Found);
            if (Target == null)
                result.Content = new StringContent(Manifest ?? "<html>not a playlist</html>");
            else
                result.Headers.Location = new Uri(Target);
            return Task.FromResult(result);
        }
    }

    async Task CheckFeedGateway()
    {
        const string url = "https://media.example.org/channel?id=7";
        var sample = new GatewaySample();
        using (var client = new HttpClient(sample))
        {
            foreach (var format in new[]
            {
                "0",
                "1"
            }

            )
            {
                var site = new Catalog
                {
                    Name = "入口样例",
                    Api = "https://example.org/feed",
                    Format = format
                };
                var data = format == "0" ? XmlFeed("<rss><list><video><id>7</id><name>样例</name><dl><dd flag='cdnm3u8'>正片$" + url + "</dd></dl></video></list></rss>") : Json("{'list':[{'vod_id':'7','vod_name':'样例','vod_play_from':'hls','vod_play_url':'正片$" + url + "'}]}");
                var films = CatalogFilms(site, data);
                AttachFeedDetails(films, data);
                if (films.Single().NativeRow == null)
                    throw new IOException("内嵌分集未复用");
                var ep = (await FeedEpisodes(films.Single())).Single();
                if (!FeedGateway(ep) || FeedStream(ep, new PlaybackHeaders()) != url || ProbeHls(ep) || sample.Calls != 0)
                    throw new IOException("点播入口在选集前被请求或丢失");
                ep.Label = "网页";
                if (FeedGateway(ep))
                    throw new IOException("未声明 HLS 的地址误入选集");
                ep.Label = "m3u8";
                foreach (string bad in new[]
                {
                    "http://example.org/live",
                    "https://127.0.0.1/live",
                    "https://host.example.org/player.html",
                    "https://example.org/",
                    "https://example.org:9000/video"
                }

                )
                {
                    ep.PlayId = bad;
                    if (FeedGateway(ep))
                        throw new IOException("点播入口地址限制错误");
                }
            }

            try
            {
                await VodGateway(client, url, null, null);
                throw new Exception("将 HTML 当成清单");
            }
            catch (IOException)
            {
            }

            if (sample.Calls != 1)
                throw new IOException("未检验入口内容");
            sample.Manifest = "#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXTINF:5,\npart.ts\n#EXT-X-ENDLIST\n";
            var direct = await VodGateway(client, url, null, null);
            if (direct.Item1 != url || direct.Item2 == null || Encoding.UTF8.GetString(direct.Item2) != sample.Manifest)
                throw new IOException("未保留完整点播清单");
            Log("PASS XML 和 JSON 无后缀 HLS 选集、延迟请求及拒绝网页");
            var from = Providers("仙逆", false).First(x => x.Name == "热播");
            var episodes = await Equivalent(from, from.Url, "2023", () => false);
            var video = episodes.First(x => EpisodeKey(x.Title) == EpisodeKey("01") && Hls(x.PlayId) && ExtraEndpoint(x.PlayId));
            sample.Target = video.PlayId;
            await CheckT4Video(new Entry { Title = video.Title, PlayId = url }, client);
            if (sample.Calls != 5)
                throw new IOException("重新选择线路时未重新读取入口");
            Log("PASS 模拟 T4 无后缀入口跳转至热播真实 HLS，自动换线、手动返回和主窗续播");
        }
    }

    async Task CheckT4Video(Entry video, HttpClient gateway = null)
    {
        var body = Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { format = gateway == null ? "" : "hls", url = new object[] { "主线", video.PlayId, new { name = "备用", url = video.PlayId, header = new { ua = "WinTVBox/1.0" } } } }));
        var prior = list;
        bool enabled = autoSwitch;
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            var serving = ServeT4(server, body);
            var plugin = Json(@"{'type':3,'name':'测试片库','api':'csp_Demo','ext':{'lines':[{'type':4,'api':'./api'}]}}");
            plugin["ua"] = desktop;
            var catalog = Scan("https://example.org/config.json", new List<D> { plugin }).Feeds.Single();
            if (catalog.Format != "4" || catalog.Api != "https://example.org/api" || catalog.Agent != desktop)
                throw new IOException("未识别内嵌 T4 线路");
            // Bind the parsed catalogue to the fixture only after validating normal URL rules.
            catalog.Api = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/api";
            var ep = new Entry
            {
                Site = catalog,
                Label = "test",
                PlayId = "test&id",
                Series = "片库实播",
                Title = video.Title
            };
            list = new List<Entry>
            {
                ep
            };
            autoSwitch = true;
            var deck = new Deck(this, ep, true);
            deck.gatewayFixture = gateway;
            try
            {
                await deck.CheckT4Recovery(video.FeedSound);
                await serving;
            }
            finally
            {
                deck.Close();
            }

            Log("PASS 本机 T4 接口模拟中断，同集两组请求头在主窗实播");
        }
        finally
        {
            server.Stop();
            list = prior;
            autoSwitch = enabled;
        }
    }
}
