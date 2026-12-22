using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    // Episode numbers may differ in padding. Keep channel names, specials and seasons literal.
    static string DirectKey(Entry ep)
    {
        return !ep.LiveInput && Regex.IsMatch(ep.Title, @"^(?:第|[Ee][Pp])?[0-9]+(?:集|话|期)?$") ? "n:" + EpisodeKey(ep.Title) : "t:" + ep.Title;
    }

    static Entry DirectPlaylist(string text, bool live, string from = "")
    {
        var lines = text.Split(new[] { "$$$" }, StringSplitOptions.None);
        var labels = from.Split(new[] { "$$$" }, StringSplitOptions.None).Select(s => s.Trim()).ToArray();
        bool named = labels.Length == lines.Length && labels.All(T4Label);
        if (lines.Length == 1)
        {
            var only = DirectLine(text, live);
            if (only != null && named)
                foreach (var ep in only.DirectParts)
                    ep.Label = "线路 1 · " + labels[0];
            return only;
        }

        if (lines.Length > 5)
            return null;
        var groups = new Dictionary<string, List<Entry>>();
        Entry[] primary = null;
        int total = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var start = DirectLine(lines[i].Trim(), live);
            if (start == null || (total += start.DirectParts.Length) > 100)
                return null;
            if (i == 0)
                primary = start.DirectParts;
            var seen = new HashSet<string>();
            foreach (var ep in start.DirectParts)
            {
                string key = DirectKey(ep);
                if (!seen.Add(key))
                    return null;
                if (i == 0)
                    groups[key] = new List<Entry>();
                if (!groups.ContainsKey(key))
                    return null;
                ep.Label = named ? "线路 " + (i + 1) + " · " + labels[i] : "片单线路 " + (i + 1);
                if (!groups[key].Any(x => x.Url == ep.Url))
                    groups[key].Add(ep);
            }
        }

        // Follow the selected line in primary order. Missing episodes retain the original address.
        foreach (var group in groups.Values)
        {
            var routes = group.ToArray();
            foreach (var ep in group)
                ep.DirectRoutes = routes;
        }

        foreach (var line in groups.Values.SelectMany(x => x).GroupBy(x => x.Label))
        {
            var queue = primary.Select(ep => ep.DirectRoutes.FirstOrDefault(x => x.Label == line.Key) ?? ep).ToArray();
            foreach (var ep in line)
                ep.DirectParts = queue;
        }

        return primary[0];
    }

    static bool AudioUrl(string url)
    {
        return Media(url) && Regex.IsMatch(new Uri(url).AbsolutePath, @"(?i)\.(mp3|m4a|flac|wav|aac|ogg|opus)$");
    }

    static Entry DirectLine(string text, bool live)
    {
        var items = new List<Entry>();
        foreach (var line in Regex.Split(text, @"#|\r?\n"))
        {
            string row = line.Trim();
            if (row == "" || items.Count >= 100)
                return null;
            int sep = row.IndexOf('$');
            if (sep < 1 || sep > 80)
                return null;
            string name = row.Substring(0, sep).Trim(), url = row.Substring(sep + 1).Trim();
            if (name.Length == 0 || name.Contains("://") || name.Any(Char.IsControl) || Regex.IsMatch(name, @"[\u202a-\u202e\u2066-\u2069]") || url.Length > 4096 || url.Contains("|") || url.Contains("$$$") || !(FeedMedia(url) || !live && AudioUrl(url) || live && LiveGzId(url) != null))
                return null;
            var uri = new Uri(url);
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || Regex.IsMatch(uri.Host.TrimEnd('.'), @"\.(?:local|localhost|internal|lan)$", RegexOptions.IgnoreCase))
                return null;
            var item = new Entry
            {
                Title = name,
                Detail = uri.IdnHost,
                Url = uri.AbsoluteUri,
                Label = "推送片单",
                DirectInput = true,
                LiveInput = live
            };
            string match = live ? LiveGzId(item.Url) : null;
            if (match != null)
                MarkLiveGz(item, match);
            items.Add(item);
        }

        var queue = items.ToArray();
        foreach (var ep in queue)
            ep.DirectParts = queue;
        return queue[0];
    }

    static IEnumerable<Entry> DirectItems(Entry entry)
    {
        return (entry.DirectTitles ?? new[]
        {
            entry
        }

        ).SelectMany(title => title.DirectParts);
    }

    static string DirectSummary(Entry entry)
    {
        var parts = DirectItems(entry).ToArray();
        var all = parts.SelectMany(x => x.DirectRoutes ?? new[] { x }).ToArray();
        var hosts = all.Select(x => new Uri(x.Url).IdnHost).Distinct().ToList();
        int lines = all.Select(x => x.Label).Distinct().Count();
        string summary = entry.DirectTitles == null ? "片单 " + parts.Length + " 项" + (lines > 1 ? "，" + lines + " 条线路" : "") + "，按 L 选集" : "片单 " + entry.DirectTitles.Length + " 部，共 " + parts.Length + " 项，按 L 选片和分集";
        return summary + "。请核对所有地址。来源 " + String.Join("、", hosts.Take(3)) + (hosts.Count > 3 ? " 等 " + hosts.Count + " 个站点" : "");
    }

    static Entry DirectDetails(System.Collections.IList rows, bool live)
    {
        if (rows == null || rows.Count < 1 || rows.Count > 20)
            return null;
        var titles = new Entry[rows.Count];
        int total = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i] as D;
            object value;
            if (row == null || !T4Direct(row) || row.ContainsKey("url") || row.ContainsKey("list") || !row.TryGetValue("vod_play_url", out value) || !(value is string))
                return null;
            var first = DirectPlaylist(((string)value).Trim(), live, Read(row, "vod_play_from"));
            if (first == null)
                return null;
            titles[i] = first;
            string name = Read(row, "vod_name").Trim();
            if (name.Length > 80 || name.Contains("://") || name.Any(Char.IsControl) || Regex.IsMatch(name, @"[\u202a-\u202e\u2066-\u2069]"))
                name = "";
            if (name == "" && rows.Count > 1)
                name = "节目 " + (i + 1);
            foreach (var ep in first.DirectParts.SelectMany(x => x.DirectRoutes ?? new[] { x }))
            {
                if (++total > 100)
                    return null;
                ep.Series = name;
                if (rows.Count > 1)
                {
                    ep.DirectTitles = titles;
                    ep.DirectTitleIndex = i;
                }
            }
        }

        return titles[0];
    }

    // Never execute a parser or forward JSON headers.
    static Entry DirectJson(string text, bool live)
    {
        try
        {
            var row = new JavaScriptSerializer
            {
                MaxJsonLength = 16384,
                RecursionLimit = 12
            }.Deserialize<D>(text);
            if (row == null || !T4Direct(row))
                return null;
            object value;
            if (row.TryGetValue("list", out value))
            {
                var rows = value as System.Collections.IList;
                if (rows == null || rows.Count == 0 || row.ContainsKey("url") || row.ContainsKey("vod_play_url"))
                    return null;
                if (rows.Count > 1)
                    return DirectDetails(rows, live);
                row = rows[0] as D;
                if (row == null || !T4Direct(row))
                    return null;
            }

            if (row.ContainsKey("vod_play_url"))
                return DirectDetails(new[] { row }, live);
            if (!row.TryGetValue("url", out value))
                return null;
            if (value is System.Collections.IList)
                return DirectT4(row, live);
            string url = value as string;
            if (!Media(url) || url.Contains("#") || url.Contains("$$$"))
                return null;
            return DirectLine("直接播放$" + url, live);
        }
        catch (IOException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    static Entry AddressEntry(string input, bool live)
    {
        string text = (input ?? "").Trim();
        if (text.Length == 0 || text.Length > 16384)
            return null;
        if (text.StartsWith("{"))
            return DirectJson(text, live);
        if (Regex.IsMatch(text, @"\A(?!https?://)[^$#\r\n]{1,80}\$\s*https?://", RegexOptions.IgnoreCase))
            return DirectPlaylist(text, live);
        // Only recognized provider URLs may be extracted from mixed clipboard text.
        string url = text;
        bool mixed = !Media(url);
        if (mixed)
        {
            var links = Regex.Matches(text, @"https?://[^\s<>""'，。；、【】《》]+", RegexOptions.IgnoreCase);
            if (links.Count != 1)
                return null;
            url = links[0].Value.TrimEnd('）', ')', '。', ',', ';');
            if (!Media(url))
                return null;
        }

        var uri = new Uri(url);
        if (String.IsNullOrWhiteSpace(uri.Host))
            return null;
        if (CanPreviewShare(url))
        {
            if (mixed && uri.Host == "pan.baidu.com" && uri.Query == "")
            {
                var code = Regex.Match(text, @"(?:提取码|访问码)\s*[:：]?\s*([0-9a-zA-Z]{4})(?![0-9a-zA-Z])");
                if (code.Success)
                    url += "?pwd=" + code.Groups[1].Value;
            }

            return new Entry
            {
                ShareLink = url,
                Title = uri.Host,
                DirectInput = true,
                Label = "网盘预览"
            };
        }

        if (Regex.IsMatch(uri.Host, @"^(?:pan\.(?:quark\.cn|baidu\.com|xunlei\.com)|(?:drive|fast)\.uc\.cn|(?:www\.)?(?:alipan|aliyundrive)\.com)$") && uri.AbsolutePath.StartsWith("/s/"))
            return null;
        if (uri.Host == "www.bilibili.com" || uri.Host == "m.bilibili.com" || uri.Host == "bilibili.com")
        {
            var video = Regex.Match(uri.AbsolutePath, @"^/video/(BV[0-9a-zA-Z]{10})/?$");
            if (!uri.IsDefaultPort || !video.Success)
                return null;
            string part = System.Web.HttpUtility.ParseQueryString(uri.Query)["p"] ?? "1";
            if (!Regex.IsMatch(part, @"\A[1-9]\d{0,4}\z"))
                return null;
            string bv = video.Groups[1].Value;
            return new Entry
            {
                Title = bv,
                Label = "B 站",
                BV = bv,
                Part = part,
                DirectInput = true,
                Url = "https://www.bilibili.com/video/" + bv + "/?p=" + part
            };
        }

        if (mixed)
            return null;
        var direct = new Entry
        {
            Url = uri.AbsoluteUri,
            Title = uri.Host,
            Detail = live ? "网络直播" : "网络媒体",
            Label = "打开链接",
            DirectInput = true,
            LiveInput = live
        };
        string sport = live ? LiveGzId(direct.Url) : null;
        if (sport != null)
            MarkLiveGz(direct, sport);
        return direct;
    }

    static async Task<Entry> DirectVideo(Entry input)
    {
        var parts = (await Episodes(input)).ToArray();
        var first = parts.FirstOrDefault(e => e.Part == input.Part);
        if (first == null)
            throw new IOException("未找到指定的 B 站分集。");
        foreach (var ep in parts)
        {
            ep.DirectInput = true;
            ep.DirectParts = parts;
            ep.Url = input.Url;
        }

        return first;
    }

    async Task OpenInput(Entry entry)
    {
        int id = ++playing, v = version;
        if (entry.ShareLink != null)
        {
            await OpenSharePreview(entry);
            return;
        }

        try
        {
            if (entry.BV != null)
            {
                status.Text = "正在读取 B 站分集…";
                entry = await DirectVideo(entry);
            }

            if (id == playing && v == version && activeDeck == null && sharePage == null)
                await Watch(entry, false);
        }
        catch (Exception ex)
        {
            if (id == playing && v == version)
                status.Text = ex.Message;
        }
    }

    async Task CheckAddressDialog()
    {
        await Task.Delay(300);
        var dialog = w.OwnedWindows.Cast<Window>().First();
        try
        {
            var children = ((StackPanel)dialog.Content).Children;
            var input = children.OfType<TextBox>().Single();
            if (!children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Button>()).Any(b => Equals(b.Content, "本地视频") && b.IsVisible))
                throw new IOException("打开媒体缺少本地视频入口");
            var phone = children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Button>()).Single(b => (string)b.Content == "手机推送");
            phone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if ((string)phone.Content != "收起推送")
                throw new Exception("手机推送面板未展开");
            phone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var ok = children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Button>()).Single(b => b.IsDefault);
            var check = children.OfType<CheckBox>().Single();
            input.Text = "链接：https://pan.baidu.com/s/share_demo\r\n提取码：Ab12";
            var copied = AddressEntry(input.Text, false);
            if (!input.AcceptsReturn || copied == null || copied.ShareLink != "https://pan.baidu.com/s/share_demo?pwd=Ab12")
                throw new IOException("未保留多行分享提取码");
            input.Text = "https://pan.quark.cn/s/share_demo";
            if (!Equals(ok.Content, "官网预览") || check.IsEnabled)
                throw new IOException("未识别网盘地址");
            input.Text = "https://www.bilibili.com/video/BV1234567890/?p=3";
            if (!Equals(ok.Content, "播放") || check.IsEnabled || !children.OfType<TextBlock>().Last().Text.Contains("P3"))
                throw new IOException("未识别 B 站分集");
            input.Text = "第一集$https://example.org/1.mp4#第二集$https://example.org/2.mp4";
            if (!check.IsEnabled || !children.OfType<TextBlock>().Last().Text.Contains("片单 2 项"))
                throw new IOException("未显示片单数量");
            input.Text = "https://example.org/test.m3u8";
            if (!check.IsEnabled || !Equals(ok.Content, "播放"))
                throw new IOException("未恢复直链模式");
            input.Text = "file:///c:/windows";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!dialog.IsVisible || !children.OfType<TextBlock>().Last().Text.StartsWith("地址无效"))
                throw new Exception("没有拒绝本地路径");
            Log("PASS 打开媒体窗口、本地视频入口及网络地址校验");
        }
        finally
        {
            dialog.Close();
        }
    }

    async void OpenAddress(string initial)
    {
        var dialog = new Window
        {
            Title = "打开媒体",
            Owner = w,
            Resources = w.Resources,
            Width = 580,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = w.Background,
            Foreground = w.Foreground,
            FontFamily = w.FontFamily,
            FontSize = 14,
            ShowInTaskbar = false
        };
        DarkTitle(dialog);
        var content = new StackPanel
        {
            Margin = new Thickness(24)
        };
        dialog.Content = content;
        content.Children.Add(new TextBlock { Text = "粘贴媒体直链、TVBox 播放结果、网盘分享或 B 站地址", FontSize = 18 });
        var input = new TextBox
        {
            Text = initial,
            MaxLength = 16384,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 4,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10),
            Margin = new Thickness(0, 16, 0, 12),
            Foreground = w.Foreground,
            Background = selected,
            CaretBrush = w.Foreground,
            BorderThickness = new Thickness(0)
        };
        content.Children.Add(input);
        var live = new CheckBox
        {
            Content = "直播流（无进度条）",
            Foreground = w.Foreground
        };
        content.Children.Add(live);
        var hint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 16)
        };
        content.Children.Add(hint);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        SetupPhone(dialog, content, actions, input, hint);
        var ok = new Button
        {
            Content = "播放",
            Width = 100,
            Background = selected,
            IsDefault = true
        };
        var cancel = new Button
        {
            Content = "取消",
            Width = 100,
            IsCancel = true,
            Margin = new Thickness(8, 0, 0, 0)
        };
        actions.Children.Add(ok);
        actions.Children.Add(cancel);
        content.Children.Add(actions);
        Action describe = () =>
        {
            var value = AddressEntry(input.Text, false);
            if (value == null && live.IsChecked == true)
                value = AddressEntry(input.Text, true);
            bool preview = value != null && value.ShareLink != null;
            bool bili = value != null && value.BV != null;
            bool audioList = value != null && value.DirectParts != null && DirectItems(value).Any(x => (x.DirectRoutes ?? new[] { x }).Any(e => AudioUrl(e.Url)));
            if (audioList)
                live.IsChecked = false;
            live.IsEnabled = !preview && !bili && !audioList;
            ok.Content = preview ? "官网预览" : "播放";
            hint.Text = preview ? "将在原窗口打开 " + value.Title + " 分享页，预览权限由网盘决定。" : bili ? "B 站  ·  " + value.BV + "  ·  从 P" + value.Part + " 开始播放。" : value != null && value.DirectParts != null ? DirectSummary(value) : value != null && LiveGzId(value.Url) != null ? "吃瓜赛事直链。勾选直播流并开启自动换源后，原线路失败时会核对 88 看球同场公开信号。" : "支持 TVBox 详情或直链 JSON、标题$HTTPS地址。用 # 分集、$$$ 分线。吃瓜赛事请勾选直播流。";
        };
        input.TextChanged += (s, e) => describe();
        live.Checked += (s, e) => describe();
        live.Unchecked += (s, e) => describe();
        describe();
        input.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
        Entry entry = null;
        var local = new Button
        {
            Content = "本地视频",
            ToolTip = "从 Windows 选择一个或多个视频，在当前窗口播放",
            Margin = new Thickness(0, 0, 12, 0)
        };
        actions.Children.Insert(0, local);
        local.Click += (s, e) =>
        {
            try
            {
                var choice = PickVideoFiles(dialog);
                if (choice != null && dialog.IsVisible)
                {
                    entry = choice;
                    dialog.DialogResult = true;
                }
            }
            catch (Exception)
            {
                hint.Text = "无法选择视频，请检查文件路径和扩展名。";
            }
        };
        ok.Click += (s, e) =>
        {
            entry = AddressEntry(input.Text, live.IsChecked == true);
            if (entry == null)
            {
                hint.Text = "地址无效，请检查媒体直链、网盘分享、B 站链接或片单中的每一项。";
                input.Focus();
                return;
            }

            dialog.DialogResult = true;
        };
        dialog.Loaded += (s, e) =>
        {
            input.Focus();
            input.SelectAll();
        };
        if (dialog.ShowDialog() == true)
            await OpenInput(entry);
    }
}
