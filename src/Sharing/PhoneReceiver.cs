using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    // A single-use form for a trusted LAN. No listener exists until the user starts it.
    sealed class PhoneReceiver : IDisposable
    {
        readonly TcpListener listener;
        readonly TaskCompletionSource<string> result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly object gate = new object ();
        TcpClient current;
        public readonly string Address, Pin;
        public Task<string> Result
        {
            get
            {
                return result.Task;
            }
        }

        static bool Private(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork)
                return false;
            var b = address.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
        }

        public static IEnumerable<IPAddress> Addresses()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Count > 0).SelectMany(p => p.UnicastAddresses).Select(u => u.Address).Where(Private).Distinct();
        }

        public PhoneReceiver(IPAddress ip, int lifetime = 120000)
        {
            if (!Private(ip) && !IPAddress.IsLoopback(ip))
                throw new ArgumentException("请使用局域网地址");
            byte[] random = new byte[4];
            using (var generator = RandomNumberGenerator.Create())
                generator.GetBytes(random);
            Pin = (BitConverter.ToUInt32(random, 0) % 1000000).ToString("D6");
            listener = new TcpListener(ip, 0)
            {
                ExclusiveAddressUse = true
            };
            try
            {
                listener.Start(4);
            }
            catch
            {
                listener.Stop();
                throw;
            }

            Address = "http://" + listener.LocalEndpoint;
            Task.Run((Action)Receive);
            Expire(lifetime);
        }

        async void Expire(int lifetime)
        {
            if (await Task.WhenAny(Result, Task.Delay(lifetime)) != Result)
                Dispose();
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (result.TrySetResult(null))
                {
                    listener.Stop();
                    if (current != null)
                        current.Close();
                }
            }
        }

        void Receive()
        {
            try
            {
                int attempts = 0;
                while (!Result.IsCompleted && attempts < 8)
                {
                    using (var client = listener.AcceptTcpClient())
                    {
                        lock (gate)
                        {
                            if (Result.IsCompleted)
                                return;
                            current = client;
                        }

                        try
                        {
                            var peer = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                            if (!Private(peer) && !IPAddress.IsLoopback(peer))
                                continue;
                            client.ReceiveTimeout = 3500;
                            client.SendTimeout = 3500;
                            using (var stream = client.GetStream())
                            {
                                string url = ReadRequest(stream, ref attempts);
                                if (url != null)
                                {
                                    lock (gate)
                                    {
                                        listener.Stop();
                                        result.TrySetResult(url);
                                    }

                                    return;
                                }
                            }
                        }
                        catch (IOException)
                        {
                        }
                        catch (SocketException)
                        {
                        }
                        finally
                        {
                            lock (gate)
                            {
                                current = null;
                            }
                        }
                    }
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SocketException)
            {
            }
            finally
            {
                Dispose();
            }
        }

        const string form = @"<!doctype html><html lang=zh-CN><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'>
<title>WinTVBox 手机推送</title><style>body{color:#ecf1f8;background:#111317;font:16px system-ui;max-width:30rem;margin:10vh auto;padding:1.4rem}
label{display:block;margin-top:1.4rem}input,textarea,button{width:100%;box-sizing:border-box;font:inherit;border-radius:.6rem;padding:.85rem;margin-top:.5rem;color:inherit;background:#212731;border:1px solid #495261}
button{margin-top:1.6rem;background:#91cfff;color:#0e1e33;font-weight:600}p{color:#b5c2d6;line-height:1.6}</style>
<h2>发送到 WinTVBox</h2><p>只在可信局域网使用。链接以明文传输，请勿发送账号、密码或私密链接。</p>
<form method=post action=/send autocomplete=off><label>电脑显示的 6 位接收码<input name=code required inputmode=numeric pattern='[0-9]{6}' maxlength=6></label>
<label>直链、TVBox 播放 JSON、网盘分享、B 站视频或片单（标题$HTTPS音视频地址，多项用 #，线路用 $$$ 分隔）<textarea name=url rows=4 required maxlength=16384 placeholder='https://'></textarea></label><button>发送链接</button></form></html>";
        static void Reply(Stream stream, string status, string body)
        {
            var data = Encoding.UTF8.GetBytes(body);
            var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nConnection: close\r\nCache-Control: no-store\r\nContent-Type: text/html; charset=utf-8\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'\r\nContent-Length: " + data.Length + "\r\n\r\n");
            stream.Write(header, 0, header.Length);
            stream.Write(data, 0, data.Length);
        }

        string ReadRequest(Stream stream, ref int attempts)
        {
            var bytes = new byte[8192];
            int count = 0;
            while (count < bytes.Length)
            {
                int b = stream.ReadByte();
                if (b < 0)
                    return null;
                bytes[count++] = (byte)b;
                if (count >= 4 && b == 10 && bytes[count - 2] == 13 && bytes[count - 3] == 10 && bytes[count - 4] == 13)
                    break;
            }

            if (count >= bytes.Length)
                return null;
            var lines = Encoding.ASCII.GetString(bytes, 0, count).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                int sep = line.IndexOf(':');
                if (sep <= 0)
                    return null;
                string name = line.Substring(0, sep);
                if (fields.ContainsKey(name))
                    return null;
                fields.Add(name, line.Substring(sep + 1).Trim());
            }

            string host;
            if (lines.Length == 0 || !fields.TryGetValue("Host", out host) || "http://" + host != Address || fields.ContainsKey("Transfer-Encoding"))
                return null;
            if (lines[0] == "GET / HTTP/1.1")
            {
                Reply(stream, "200 OK", form);
                return null;
            }

            if (lines[0] != "POST /send HTTP/1.1")
            {
                Reply(stream, "404 Not Found", "");
                return null;
            }

            int size;
            string type, length, origin;
            attempts++;
            if (!fields.TryGetValue("Content-Type", out type) || type.Split(';')[0] != "application/x-www-form-urlencoded" || !fields.TryGetValue("Content-Length", out length) || !int.TryParse(length, out size) || size < 1 || size > 49152 || fields.TryGetValue("Origin", out origin) && origin != Address)
            {
                Reply(stream, "400 Bad Request", "");
                return null;
            }

            var body = new byte[size];
            int n = 0;
            while (n < size)
            {
                int read = stream.Read(body, n, size - n);
                if (read == 0)
                    return null;
                n += read;
            }

            var values = System.Web.HttpUtility.ParseQueryString(Encoding.UTF8.GetString(body));
            string url = (values["url"] ?? "").Trim();
            var entry = values["code"] == Pin ? AddressEntry(url, false) : null;
            if (entry == null)
            {
                Reply(stream, "400 Bad Request", "接收码或链接无效，请返回重试。");
                return null;
            }

            Reply(stream, "200 OK", "发送成功。请在电脑上核对地址，再确认播放或预览。");
            return entry.ShareLink ?? (entry.BV != null ? entry.Url : url);
        }
    }

    void SetupPhone(Window dialog, StackPanel content, StackPanel actions, TextBox input, TextBlock hint)
    {
        var panel = new StackPanel
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var help = new TextBlock
        {
            Text = "仅在可信的同一局域网内使用。HTTP 明文传输，请勿发送私密链接。",
            TextWrapping = TextWrapping.Wrap
        };
        var adapters = new ComboBox
        {
            MinWidth = 168,
            Padding = new Thickness(6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var start = new Button
        {
            Content = "开始接收",
            Background = selected,
            Margin = new Thickness(8, 0, 0, 0)
        };
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0)
        };
        bar.Children.Add(adapters);
        bar.Children.Add(start);
        var instructions = new TextBox
        {
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = dialog.Background,
            Foreground = dialog.Foreground,
            FontSize = 16,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed
        };
        panel.Children.Add(help);
        panel.Children.Add(bar);
        panel.Children.Add(instructions);
        content.Children.Insert(content.Children.IndexOf(hint), panel);
        var phone = new Button
        {
            Content = "手机推送",
            Margin = new Thickness(0, 0, 24, 0)
        };
        actions.Children.Insert(0, phone);
        PhoneReceiver current = null;
        Action stop = () =>
        {
            if (current != null)
            {
                current.Dispose();
                current = null;
            }

            start.Content = "开始接收";
            adapters.IsEnabled = true;
            instructions.Visibility = Visibility.Collapsed;
            instructions.Clear();
        };
        dialog.Closed += (s, e) => stop();
        phone.Click += (s, e) =>
        {
            if (panel.IsVisible)
            {
                stop();
                panel.Visibility = Visibility.Collapsed;
                phone.Content = "手机推送";
                hint.Text = "接收已关闭。";
                return;
            }

            try
            {
                adapters.ItemsSource = PhoneReceiver.Addresses().ToList();
                adapters.SelectedIndex = 0;
                start.IsEnabled = adapters.Items.Count > 0;
                panel.Visibility = Visibility.Visible;
                phone.Content = "收起推送";
                hint.Text = start.IsEnabled ? "选择电脑的局域网地址，手动开启后 2 分钟内有效。" : "未找到局域网 IPv4 地址，请先连接同一网络。";
            }
            catch (NetworkInformationException)
            {
                hint.Text = "暂时无法读取局域网地址。";
            }
        };
        start.Click += async (s, e) =>
        {
            if (current != null)
            {
                stop();
                hint.Text = "已停止接收。";
                return;
            }

            try
            {
                var session = new PhoneReceiver((IPAddress)adapters.SelectedItem);
                current = session;
                adapters.IsEnabled = false;
                start.Content = "停止接收";
                instructions.Text = session.Address + "    接收码  " + session.Pin;
                instructions.Visibility = Visibility.Visible;
                hint.Text = "用手机浏览器打开上方地址。接收一条后自动关闭。";
                string url = await session.Result;
                if (session != current)
                    return;
                stop();
                if (url == null)
                {
                    hint.Text = "接收已结束，请重新开启。";
                    return;
                }

                input.Text = url;
                input.Focus();
                input.SelectAll();
                var pushed = AddressEntry(input.Text, false);
                hint.Text = pushed != null && pushed.DirectParts != null ? DirectSummary(pushed) : "已收到链接。请核对上方地址，确认后再播放或预览。";
            }
            catch (Exception)
            {
                stop();
                hint.Text = "无法在该地址接收，请检查网络或更换地址。";
            }
        };
    }

    static async Task<string> PushFixture(string value)
    {
        using (var receiver = new PhoneReceiver(IPAddress.Loopback))
        using (var httpTest = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(5)
        }

        )
        using (var form = new FormUrlEncodedContent(new Dictionary<string, string> { { "url", value }, { "code", receiver.Pin } }))
        using (var sent = await httpTest.PostAsync(receiver.Address + "/send", form))
        {
            if (!sent.IsSuccessStatusCode)
                throw new IOException("推送未接收已识别链接");
            return await receiver.Result;
        }
    }

    async Task CheckBiliInput()
    {
        var saved = list;
        var source = new Source
        {
            Category = "search",
            Url = "人教版1年级语文"
        };
        source.BiliChoice["duration"] = "4";
        var results = await Catalog(source, 1);
        foreach (var film in results.Take(6))
        {
            var url = await PushFixture("【公开课程】 https://www.bilibili.com/video/" + film.BV + "/?p=2&from=test");
            var input = AddressEntry(url, false);
            if (input == null || input.BV != film.BV || input.Part != "2" || input.Url.Contains("from="))
                throw new IOException("未保留视频和分集");
            Entry part;
            try
            {
                part = await DirectVideo(input);
            }
            catch (Exception)
            {
                continue;
            }

            if (part.DirectParts[1] != part || part.Part != "2")
                throw new IOException("没有选中指定的分集");
            try
            {
                await Watch(part, true);
            }
            catch (Exception ex)
            {
                Log("B 站推送试播 " + ex.Message);
                continue;
            }

            if (list != saved || activeDeck != null)
                throw new IOException("推送后未恢复列表");
            Log("PASS B 站多分集链接回环推送，第 2 集原窗口实播，队列 " + part.DirectParts.Length + " 项，原列表已保留");
            return;
        }

        throw new IOException("未验证 B 站链接第二集");
    }

    async Task CheckAudioPush()
    {
        const string root = "https://www.soundhelix.com/examples/mp3/SoundHelix-Song-";
        const string text = "SoundHelix Song 1$" + root + "1.mp3#SoundHelix Song 2$" + root + "2.mp3";
        foreach (string ext in new[]
        {
            "MP3",
            "m4a",
            "wav",
            "aac",
            "flac",
            "ogg",
            "opus"
        }

        )
        {
            var row = "音轨$https://example.org/demo." + ext + "?test=1";
            if (AddressEntry(row, false) == null || AddressEntry(row, true) != null)
                throw new IOException("音轨格式异常 " + ext);
        }

        if (AddressEntry("曲目$https://localhost/file.mp3", false) != null || AddressEntry("曲目$https://example.org/file.mp3|ua=x", false) != null)
            throw new IOException("音频片单地址未过滤");
        var lesson = (await GuidePage(new Source { Site = sources.First(x => Lessons(x.Site)).Site })).First();
        var entry = AddressEntry(await PushFixture(text + "#教学视频$" + await LessonVideo(lesson)), false);
        if (entry == null || entry.DirectParts.Length != 3)
            throw new IOException("音频片单推送错误");
        var deck = new Deck(this, entry, true);
        try
        {
            await deck.Start(true);
            await deck.VerifyAudioQueue();
        }
        finally
        {
            deck.Close();
        }
    }

    partial class Deck
    {
        public async Task VerifyAudioQueue()
        {
            var prior = engine;
            for (int index = 0; index < 2; index++)
            {
                if (index != 0)
                    await Switch(index);
                if (!audioOnly || current != index || engine == null || preview != null || index > 0 && prior == engine || Get<Grid>("musicPanel").DataContext != queue[index] || !Get<Grid>("musicPanel").IsVisible || Get<TextBlock>("songTitle").Text != queue[index].Title || episodes.SelectedItem != queue[index])
                    throw new IOException("原生音频队列或界面异常");
                double at = pos;
                await WaitFor(() => pos > at + .8 && length > 0 && !paused, 6000, "音频连续播放");
                AssertEmbedded();
            }

            await Switch(2);
            if (audioOnly || current != 2 || Get<Grid>("musicPanel").IsVisible || width <= 0 || episodes.SelectedItem != queue[2])
                throw new IOException("切回视频后界面异常");
            await Switch(0);
            if (!audioOnly || current != 0 || !Get<Grid>("musicPanel").IsVisible || width != 0 || episodes.SelectedItem != queue[0] || pos <= 0)
                throw new IOException("重新播放音频失败");
            AssertEmbedded();
            Log("PASS 手机回环推送音频片单、原生播放、切曲、切换视频并返回音频");
        }
    }

    async Task CheckPlaylistPush(bool multi = false, bool json = false, bool titles = false)
    {
        const string first = "01$https://example.org/1.mp4#02$https://example.org/2.mp4";
        if (multi)
        {
            var partial = AddressEntry(first + "$$$第1集$https://example.org/a.mp4", false);
            if (partial == null || partial.DirectRoutes.Length != 2 || partial.DirectRoutes[1].DirectParts[1] != partial.DirectParts[1])
                throw new IOException("备用缺集处理异常");
            int calls = 0;
            foreach (bool allow in new[]
            {
                false,
                true
            }

            )
            {
                calls = 0;
                try
                {
                    await TryRoutes(partial, partial.DirectParts, x =>
                    {
                        calls++;
                        throw new IOException("测试中断");
                    }, () => false, allow, q =>
                    {
                    });
                }
                catch (Exception ex)
                {
                    if (allow ? !ex.Message.StartsWith("片单内 2 条") : ex.Message != "测试中断")
                        throw;
                }

                if (calls != (allow ? 2 : 1))
                    throw new IOException("推送片单越界换源");
            }

            var channels = AddressEntry("CCTV5$https://example.org/a.m3u8$$$CCTV5$https://example.org/b.m3u8", true);
            if (channels == null || channels.DirectRoutes.Length != 2 || !channels.DirectRoutes[1].LiveInput || AddressEntry("CCTV5$https://example.org/a.m3u8$$$CCTV5+$https://example.org/b.m3u8", true) != null)
                throw new IOException("直播线路误匹配");
            Log("PASS 备用缺集保留首线、自动换源开关、仅尝试片单内同集、直播频道精确匹配");
        }

        var saved = list;
        var from = Providers("仙逆", false).First(s => s.Name == "热播");
        Entry[] parts = null;
        for (int pass = 0; pass < 2; pass++)
        {
            var film = await Equivalent(from, from.Url, "2023", () => false);
            if (film == null)
                continue;
            parts = film.Where(e => EpisodeKey(e.Title) == EpisodeKey("1") || EpisodeKey(e.Title) == EpisodeKey("2")).GroupBy(e => e.Label).OrderByDescending(g => g.Key == "ff").Where(g => g.Count() == 2 && g.Select(e => EpisodeKey(e.Title)).Distinct().Count() == 2).Select(g => g.OrderBy(e => EpisodeKey(e.Title)).ToArray()).FirstOrDefault();
            if (parts != null)
                break;
        }

        if (parts == null)
            throw new IOException("热播样本缺少前两集");
        var value = String.Join("#", parts.Select(e => e.Title + "$" + DirectStream(e)));
        if (multi)
            value = first + "$$$" + String.Join("#", value.Split('#').Reverse());
        if (json)
        {
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var row = new System.Collections.Generic.Dictionary<string, object>
            {
                {
                    "vod_play_url",
                    value
                }
            };
            var single = AddressEntry(serializer.Serialize(row), false);
            if (single == null || single.DirectParts.Length != 2)
                throw new IOException("详情导入失败");
            foreach (var invalid in new[]
            {
                "{",
                "{\"list\":[{},{}]}",
                "{\"url\":\"https://localhost/a.mp4\"}",
                "{\"jx\":1,\"url\":\"https://example.org/a.mp4\"}",
                "{\"vod_play_url\":\"测试$https://example.org/1.m3u8#错误$plugin:1\"}",
                "{\"url\":\"https://example.org/a.mp4#注入$https://example.org/2.mp4\"}"
            }

            )
                if (AddressEntry(invalid, false) != null)
                    throw new IOException("未拒绝无效 JSON");
            value = serializer.Serialize(new { list = new[] { row } });
            if (titles)
            {
                row["vod_name"] = "仙逆";
                row["vod_play_from"] = "首选$$$热播";
                var second = new Dictionary<string, object>
                {
                    {
                        "vod_name",
                        "单独选集"
                    },
                    {
                        "vod_play_from",
                        "单集"
                    },
                    {
                        "vod_play_url",
                        "01$" + DirectStream(parts[1])
                    }
                };
                second["parse"] = 1;
                if (AddressEntry(serializer.Serialize(new { list = new[] { row, second } }), false) != null)
                    throw new IOException("未拒绝含外部解析的片单");
                second.Remove("parse");
                value = serializer.Serialize(new { list = new[] { row, second } });
            }

            Log("PASS TVBox 单详情、无效条目、外部解析及非媒体拒绝");
        }

        var entry = AddressEntry(await PushFixture(value), false);
        var target = multi ? entry.DirectRoutes[1] : entry;
        if (titles && (target.DirectTitles.Length != 2 || target.Series != "仙逆" || target.Label != "线路 2 · 热播" || target.DirectTitles[1].Series != "单独选集" || !DirectSummary(entry).Contains("2 部，共 3 项")))
            throw new IOException("片单标题或线路分组异常");
        if (target.DirectParts.Length != 2 || target.Url != DirectStream(parts[0]) || target.DirectParts[1].Url != DirectStream(parts[1]))
            throw new IOException("片单传输或分集排序异常");
        var deck = new Deck(this, entry, true);
        bool savedSwitch = autoSwitch;
        try
        {
            autoSwitch = true;
            await deck.Start(true, multi, multi);
            if (deck.Actual != target.Label)
                throw new IOException("未切到对应线路");
            await deck.VerifyDirectNext();
            if (titles)
                await deck.VerifyTitleSwitch();
            if (multi)
                Log("PASS 模拟第一线路中断，逆序备用线路按原顺序实播两集");
        }
        finally
        {
            autoSwitch = savedSwitch;
            deck.Close();
        }

        if (multi)
        {
            deck = new Deck(this, entry, true);
            try
            {
                autoSwitch = false;
                await deck.VerifyManualDirect();
            }
            finally
            {
                autoSwitch = savedSwitch;
                deck.Close();
            }
        }

        if (list != saved || activeDeck != null)
            throw new IOException("片单返回异常");
        Log("PASS 热播真实直链回环推送、第一集主窗口实播、切换第二集和返回");
    }

    static async Task CheckPhone()
    {
        const string one = "上集$https://example.org/01.m3u8?a=1&b=2";
        const string two = "下集$https://example.org/02.mp4?x=a%23b";
        var playlist = AddressEntry(await PushFixture(one + "#" + two), false);
        var channels = AddressEntry(one + "\r\n" + two, true);
        if (playlist.DirectParts.Length != 2 || playlist.DirectParts[1].Title != "下集" || playlist.DirectParts[0].Url != "https://example.org/01.m3u8?a=1&b=2" || channels.DirectParts.Any(x => !x.LiveInput || x.DirectParts != channels.DirectParts) || channels.DirectParts[1].Url != playlist.DirectParts[1].Url)
            throw new IOException("片单解析错误");
        foreach (var badRow in new[]
        {
            "",
            "file:///bad",
            "https://localhost/b.mp4",
            "https://user@example.org/b.mp4",
            "https://example.org/b.js",
            "http://example.org/b.mp4",
            "https://example.org/b.mp4|referer=bad"
        }

        )
            if (AddressEntry(one + "#下集$" + badRow, false) != null)
                throw new IOException("片单错误条目被忽略");
        if (AddressEntry(String.Join("#", Enumerable.Repeat(one, 101)), false) != null || AddressEntry(one + "$$$" + two, false) != null)
            throw new IOException("超限或错集片单未拒绝");
        var repeated = AddressEntry(one + "$$$" + one, false);
        if (repeated == null || repeated.DirectRoutes.Length != 1 || AddressEntry(one + "$$$" + one + "#" + one, false) != null || AddressEntry(one + "$$$", false) != null || AddressEntry(String.Join("$$$", Enumerable.Repeat(one, 6)), false) != null || AddressEntry(one + "$$$上集$file:///invalid.mp4", false) != null)
            throw new IOException("多线路校验错误");
        Log("PASS 多线路重复地址去重，拒绝错集、重名、空线路、超限及非法备用地址");
        Log("PASS 片单回环推送、分隔符、参数保留、直播队列、整单校验和上限");
        using (var httpTest = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(4)
        }

        )
        using (var receiver = new PhoneReceiver(IPAddress.Loopback))
        {
            if (!(await httpTest.GetStringAsync(receiver.Address)).Contains("WinTVBox"))
                throw new Exception("未收到推送表单");
            Log("已读取本机推送表单");
            const string url = "https://example.org/video.mp4?a=1&b=2";
            Func<string, string, Task<HttpResponseMessage>> post = async (code, link) =>
            {
                using (var form = new FormUrlEncodedContent(new Dictionary<string, string> { { "url", link }, { "code", code } }))
                    return await httpTest.PostAsync(receiver.Address + "/send", form);
            };
            using (var bad = await post("wrong", url))
                if (bad.IsSuccessStatusCode || receiver.Result.IsCompleted)
                    throw new Exception("未拒绝错误接收码");
            using (var bad = await post(receiver.Pin, "file:///example"))
                if (bad.IsSuccessStatusCode || receiver.Result.IsCompleted)
                    throw new Exception("未拒绝非媒体协议");
            using (var bad = await post(receiver.Pin, one + "#下集$file:///invalid.mp4"))
                if (bad.IsSuccessStatusCode || receiver.Result.IsCompleted)
                    throw new Exception("坏片单仍被接收");
            Log("推送已拒绝无效链接、错误接收码和混入无效地址的片单");
            using (var ok = await post(receiver.Pin, url))
                if (!ok.IsSuccessStatusCode || await receiver.Result != url)
                    throw new Exception("推送数据不一致");
            Log("推送已收到测试链接");
            var endpoint = new IPEndPoint(IPAddress.Loopback, new Uri(receiver.Address).Port);
            if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Contains(endpoint))
                throw new Exception("接收后仍在监听");
        }

        string shared = await PushFixture("链接：https://pan.baidu.com/s/share_demo\n提取码：Ab12");
        var cloud = AddressEntry(shared, true);
        if (shared != "https://pan.baidu.com/s/share_demo?pwd=Ab12" || cloud.ShareLink != shared || cloud.Url != null || cloud.LiveInput || AddressEntry("https://pan.baidu.com/s/a https://pan.quark.cn/s/b", false) != null || AddressEntry("https://pan.quark.cn/s/id?redirect=other", false) != null || AddressEntry("https://www.bilibili.com/video/BV1234567890?p=0", false) != null)
            throw new IOException("分享推送校验失败");
        Log("PASS 网盘分享、提取码、重复地址和非法参数校验");
        using (var timed = new PhoneReceiver(IPAddress.Loopback, 100))
        {
            if (await timed.Result != null)
                throw new Exception("自动关闭失败");
        }

        Log("PASS 手机推送本机回环测试，表单、错误接收码、协议、单次接收及超时关闭");
    }
}
