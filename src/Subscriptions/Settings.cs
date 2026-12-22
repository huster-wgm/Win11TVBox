using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Reflection;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string DefaultAddress = "https://www.xn--sss604efuw.cc/tv";
    const string MirrorAddress = "https://www.xn--sss604efuw.net/tv";
    static readonly string[] presetUrls =
    {
        DefaultAddress,
        MirrorAddress,
        "http://www.饭太硬.com/tv/",
        "http://www.饭太硬.com/tv",
        "http://饭太硬.top/tv",
        "http://fty.xxooo.cf/tv",
        "http://肥猫.com",
        "http://tv.nxog.top/m/",
        "https://fm.t4tv.hz.cz/json/config.json",
        "https://raw.githubusercontent.com/FongMi/TV/refs/heads/release/json/config.json",
        "http://www.饭太硬.net/tv",
        RegionAddress,
        PortalNet,
        PortalCc
    };
    static readonly string[] presetNames =
    {
        "饭太硬 · 默认 HTTPS",
        "饭太硬 · 备用 HTTPS (.net)",
        "饭太硬 · .com /tv/",
        "饭太硬 · .com /tv",
        "饭太硬 · .top",
        "饭太硬 · xxooo",
        "肥猫",
        "讴歌多线",
        "FongMi",
        "FongMi · GitHub",
        "饭太硬 · .net HTTP（检测时升级）",
        "饭太硬 · 江苏福建 HTTPS",
        "饭太硬 · 导航目录 (.net)",
        "饭太硬 · 导航目录 (.cc)"
    };
    static string ConfigName(string url)
    {
        int i = PresetIndex(url);
        if (i < 0)
            return "自定义";
        if (presetNames[i].StartsWith("饭太硬"))
            return "饭太硬";
        return presetNames[i].StartsWith("FongMi") ? "FongMi" : presetNames[i];
    }

    static string FileKey(string url)
    {
        if (url == DefaultAddress)
            return "sources.json";
        using (var hash = System.Security.Cryptography.SHA256.Create())
            return "cfg-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-", "") + ".json";
    }

    string configUrl = CachedText("selected.txt", 5256000) ?? DefaultAddress;
    static string AbsoluteUrl(string address, string value)
    {
        Uri u;
        return !String.IsNullOrWhiteSpace(value) && Uri.TryCreate(new Uri(address), value, out u) && Media(u.AbsoluteUri) ? u.AbsoluteUri : "";
    }

    class ConfigData
    {
        public string Url, JsonText, Summary;
        public List<D> Lines;
        public string Report;
        public bool Usable, NeedsWogg;
    }

    static ConfigData ParseConfig(string url, byte[] bytes, string wogg = null)
    {
        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\n', '\r', '\t');
        if (raw.StartsWith("<"))
            throw new IOException("返回了网页，无法读取片源配置。");
        if (!raw.StartsWith("{"))
        {
            int offset = raw.LastIndexOf("**", StringComparison.Ordinal);
            if (offset < 0)
                throw new IOException("未识别的配置格式。");
            raw = Encoding.UTF8.GetString(Convert.FromBase64String(raw.Substring(offset + 2)));
        }

        raw = Regex.Replace(raw, @"(?m)^\s*//.*$", "");
        var obj = Json(raw);
        var sites = Items(obj, "sites").Select(PluginSite).ToList();
        var lives = LiveSources(url, obj).Count();
        var lines = Items(obj, "urls").Where(x => AbsoluteUrl(url, Read(x, "url")) != "").Take(100).ToList();
        var plan = Scan(url, sites, wogg, IncludeCloudSources);
        if (sites.Count + lives + lines.Count == 0)
            throw new IOException("没有找到站点、直播列表或子线路。");
        string summary = sites.Count + " 个条目  ·  原生映射 " + plan.Mapped + "  ·  标准接口 " + plan.Feeds.Count + (plan.FeedRows < plan.Feeds.Count ? "（来自 " + plan.FeedRows + " 项）" : "") + (plan.Previews > 0 ? "  ·  试看 " + plan.Previews : "") + (plan.SkippedCloud > 0 ? "  ·  跳过网盘 " + plan.SkippedCloud : "") + (plan.Mounted > 0 ? "  ·  Windows 目录 " + plan.Mounted : "") + (plan.Indexes > 0 ? "  ·  仅检索 " + plan.Indexes : "") + (plan.Alternatives > 0 ? "  ·  公开替代 " + plan.Alternatives : "") + (plan.Notices > 0 ? "  ·  提示 " + plan.Notices : "") + (plan.Resources.Any(x => x.LineGroup != null) ? "  ·  风云替代线路 " + plan.Resources.Count(x => x.LineGroup != null) : "") + (plan.Pending > 0 ? "  ·  待验证 " + plan.Pending : "") + "  ·  其他 " + (sites.Count - plan.SkippedCloud - plan.Pending - plan.Mapped - plan.FeedRows - plan.Previews - plan.Mounted - plan.Indexes - plan.Alternatives - plan.Notices) + "  ·  直播列表 " + lives;
        return new ConfigData
        {
            Url = url,
            NeedsWogg = IncludeCloudSources && sites.Any(x => Read(x, "type") == "3" && WoggApi(Read(x, "api")) && NeedsWoggAddress(x)),
            JsonText = raw,
            Lines = lines,
            Summary = summary,
            Report = String.Join(Environment.NewLine, plan.Details),
            Usable = plan.Seed || plan.Resources.Any(x => x.LineGroup != null) || plan.Pending + plan.Mapped + plan.Feeds.Count + plan.Alternatives + plan.Indexes + plan.Mounted + plan.Previews + lives > 0
        };
    }

    static async Task<ConfigData> DownloadConfig(string url)
    {
        if (!Media(url))
            throw new IOException("请输入有效的 HTTP 或 HTTPS 地址。");
        if (IsFtyPortal(url) || IsFtyHttps(url))
            return await SecureConfig(url, System.Threading.CancellationToken.None);
        var uri = new Uri(url);
        var wire = new UriBuilder(uri)
        {
            Host = uri.IdnHost
        };
        return ParseConfig(url, await Get(wire.Uri.AbsoluteUri, "curl/8.12.1"));
    }

    async Task CheckSettings()
    {
        var lines = ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes("{\"urls\":[{\"name\":\"样例\",\"url\":\"./sub.json\"}]}"));
        if (lines.Lines.Count != 1)
            throw new Exception("解析多线失败");
        try
        {
            ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes("<html>"));
            throw new Exception("未拒绝网页");
        }
        catch (IOException)
        {
        }

        var before = configUrl; // Detection must never persist a selection.
        var task = CheckDialog();
        Settings();
        await task;
        if (before != configUrl)
            throw new Exception("取消后地址改变");
        Log("PASS 多线、拒绝网页、检测与取消");
    }

    async Task CheckDialog()
    {
        await Task.Delay(300);
        var dialog = w.OwnedWindows.Cast<Window>().First();
        try
        {
            var presets = (ComboBox)dialog.FindName("presets");
            var check = (Button)dialog.FindName("probe");
            var apply = (Button)dialog.FindName("apply");
            var result = (TextBlock)dialog.FindName("result");
            foreach (int i in new[]
            {
                0,
                1
            }

            )
            {
                presets.SelectedIndex = i;
                if (i == 1 && apply.IsEnabled)
                    throw new Exception("切换未重置");
                check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (!check.IsEnabled)
                    await Task.Delay(100);
                Log(presetUrls[i] + " " + result.Text);
                if (!apply.IsEnabled)
                    throw new Exception("检测未通过");
            }

            var input = (TextBox)dialog.FindName("address");
            input.Text = "https://www.饭太硬.net/tv";
            if (presets.SelectedIndex != 1 || apply.IsEnabled || input.Text != "https://www.饭太硬.net/tv")
                throw new IOException("中文域名选择错误");
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!check.IsEnabled)
                await Task.Delay(100);
            if (!apply.IsEnabled || !result.Text.Contains("原生映射"))
                throw new IOException("中文域名检测失败");
            Log("PASS 中文域名原生规则和设置预览");
            Capture(dialog, "settings.png");
            var mirror = (TextBox)dialog.FindName("wogg");
            if (mirror.IsVisible)
            {
                var stored = CachedText(WoggSetting(input.Text), 5256000);
                mirror.Text = "http://example.org";
                if (apply.IsEnabled)
                    throw new Exception("接受明文玩偶站点");
                mirror.Text = "https://example.org/ https://example.net/";
                if (!apply.IsEnabled || !((TextBox)dialog.FindName("report")).Text.Contains("玩偶 · example.org → example.net"))
                    throw new Exception("未更新玩偶站点预览");
                if (stored != CachedText(WoggSetting(input.Text), 5256000))
                    throw new Exception("预览写入站点配置");
                Log("PASS 玩偶站点编辑、地址校验和不落盘预览");
            }

            input.Text = PortalNet;
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!check.IsEnabled)
                await Task.Delay(100);
            var lines = (ComboBox)dialog.FindName("lines");
            if (apply.IsEnabled || !lines.IsVisible || !lines.Items.OfType<ComboBoxItem>().Any(x => Equals(x.Tag, DefaultAddress)))
                throw new IOException("导航目录缺少 HTTPS 主线或可直接应用");
            var regional = lines.Items.OfType<ComboBoxItem>().Single(x => Equals(x.Tag, RegionAddress));
            Log("PASS 饭太硬导航页识别 " + lines.Items.Count + " 个入口，未自动应用目录");
            Capture(dialog, "portal.png");
            lines.SelectedItem = regional;
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!check.IsEnabled)
                await Task.Delay(100);
            if (!apply.IsEnabled || !result.Text.Contains("原生映射"))
                throw new IOException("江苏福建线路无法检测");
            input.Text = "http://www.饭太硬.cc/tv";
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!check.IsEnabled)
                await Task.Delay(100);
            if (!apply.IsEnabled || input.Text != DefaultAddress || lines.IsVisible)
                throw new IOException("未升级官网主线地址");
            Log("PASS 选择江苏福建线路、直接粘贴官网 HTTP 主线升级、退出目录");
            input.Text = "invalid";
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (apply.IsEnabled)
                throw new Exception("接受错误配置");
        }
        finally
        {
            dialog.Close();
        }
    }

    async void Settings(Func<List<D>> sampleFeeds = null)
    {
        var dialog = (Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"));
        dialog.MaxHeight = SystemParameters.WorkArea.Height;
        dialog.Owner = w;
        dialog.Icon = w.Icon;
        dialog.Resources = w.Resources;
        DarkTitle(dialog);
        var current = (TextBlock)dialog.FindName("current");
        current.Text = "使用中    " + configUrl;
        current.ToolTip = configUrl;
        var presets = (ComboBox)dialog.FindName("presets");
        var lines = (ComboBox)dialog.FindName("lines");
        var box = (TextBox)dialog.FindName("address");
        var result = (TextBlock)dialog.FindName("result");
        var report = (TextBox)dialog.FindName("report");
        var wogg = (TextBox)dialog.FindName("wogg");
        var woggRow = (DockPanel)dialog.FindName("woggRow");
        string woggFor = null;
        Action<ConfigData> showWogg = data =>
        {
            if (data.NeedsWogg && data.Url != woggFor)
            {
                woggFor = data.Url;
                wogg.Text = CachedText(WoggSetting(data.Url), 5256000) ?? "";
            }

            woggRow.Visibility = data.NeedsWogg ? Visibility.Visible : Visibility.Collapsed;
        };
        var check = (Button)dialog.FindName("probe");
        var apply = (Button)dialog.FindName("apply");
        var add = (Button)dialog.FindName("addFeeds");
        var clear = (Button)dialog.FindName("clearFeeds");
        var count = (TextBlock)dialog.FindName("feedCount");
        string extraFor = null;
        var extras = new List<D>();
        var effective = new List<D>();
        bool edited = false;
        ConfigData ready = null;
        int versionId = 0;
        Action reset = () =>
        {
            add.IsEnabled = clear.IsEnabled = false;
            count.Text = "请先检测配置";
            report.Clear();
            versionId++;
            ready = null;
            apply.IsEnabled = false;
            result.Text = "检测通过后才能应用，取消将保留原配置。";
        };
        Action<ConfigData> preview = data =>
        {
            ready = data;
            if (extraFor != data.Url)
            {
                extras = SavedSupplements(data.Url);
                extraFor = data.Url;
                edited = false;
            }

            add.IsEnabled = data.Usable;
            clear.IsEnabled = extras.Count > 0;
            if (data.NeedsWogg && wogg.Text.Trim() != "" && WoggAddresses(wogg.Text).Length == 0)
            {
                apply.IsEnabled = false;
                report.Clear();
                result.Text = "玩偶站点最多 3 个，用空格分隔 HTTPS 首页地址，或留空。";
                return;
            }

            if (data.NeedsWogg)
                data = ParseConfig(data.Url, Encoding.UTF8.GetBytes(data.JsonText), wogg.Text.Trim());
            string summary = "";
            count.Text = "未补充片库";
            effective = new List<D>();
            if (extras.Count > 0)
            {
                var plan = Scan(data.Url, Items(Json(data.JsonText), "sites").ToList(), wogg.Text.Trim(), IncludeCloudSources);
                int index = plan.Details.Count;
                effective = AddSupplements(plan, extras);
                int n = effective.Count;
                count.Text = "补充 " + n + " 个接口  ·  重复 " + (extras.Count - n) + " 个";
                summary = String.Join(Environment.NewLine, plan.Details.Skip(index)) + Environment.NewLine;
            }

            result.Text = data.Summary;
            report.Text = summary + data.Report;
            report.ScrollToHome();
            apply.IsEnabled = data.Usable;
        };
        clear.Click += (s, e) =>
        {
            if (ready == null)
                return;
            extras.Clear();
            edited = true;
            preview(ready);
        };
        add.Click += (s, e) =>
        {
            if (ready == null)
                return;
            try
            {
                List<D> selected;
                if (sampleFeeds != null)
                    selected = sampleFeeds();
                else
                {
                    var picker = new Microsoft.Win32.OpenFileDialog
                    {
                        Filter = "TVBox 配置|*.json;*.txt",
                        Multiselect = true,
                        CheckFileExists = true
                    };
                    if (picker.ShowDialog(dialog) != true)
                        return;
                    selected = ReadSupplementFiles(picker.FileNames);
                }

                if (selected.Count == 0)
                {
                    result.Text = "未找到绝对 HTTPS 标准接口，原补充列表不变。";
                    return;
                }

                var merged = extras.Concat(selected).GroupBy(x => FeedIdentity(Read(x, "api"))).Select(g => g.First()).ToList();
                if (merged.Count > 200)
                {
                    result.Text = "每份配置最多补充 200 个接口。";
                    return;
                }

                extras = merged;
                edited = true;
                preview(ready);
            }
            catch (Exception)
            {
                result.Text = "导入失败，请使用总计不超过 8 MB 的本地 TVBox JSON 配置。";
            }
        };
        wogg.TextChanged += (s, e) =>
        {
            if (woggRow.IsVisible && ready != null)
                preview(ready);
        };
        var labels = presetNames.Concat(new[] { "自定义地址" }).ToArray();
        presets.ItemsSource = labels;
        presets.SelectionChanged += (s, e) =>
        {
            if (presets.SelectedIndex < 0)
                return;
            if (presets.SelectedIndex < presetUrls.Length)
            {
                if (PresetIndex(box.Text) != presets.SelectedIndex)
                    box.Text = presetUrls[presets.SelectedIndex];
            }
            else
            {
                box.Focus();
                box.SelectAll();
            }
        };
        box.TextChanged += (s, e) =>
        {
            reset();
            woggRow.Visibility = Visibility.Collapsed;
            lines.Visibility = Visibility.Collapsed;
            lines.Items.Clear();
            int i = PresetIndex(box.Text);
            presets.SelectedIndex = i < 0 ? presetUrls.Length : i;
        };
        lines.SelectionChanged += (s, e) =>
        {
            reset();
            woggRow.Visibility = Visibility.Collapsed;
            if (lines.SelectedIndex >= 0)
                result.Text = "请检测选中的线路。";
        };
        box.Text = configUrl;
        var cached = LastConfig(configUrl);
        if (cached != null)
            try
            {
                var data = ParseConfig(configUrl, Encoding.UTF8.GetBytes(cached));
                showWogg(data);
                result.Text = "本地配置  ·  " + data.Summary;
                report.Text = data.Report;
            }
            catch (Exception)
            {
            }

        check.Click += async (s, e) =>
        {
            string address = lines.SelectedItem == null ? box.Text.Trim() : (string)((ComboBoxItem)lines.SelectedItem).Tag;
            if (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && FtyInput(address) != address)
            {
                address = FtyInput(address);
                if (lines.SelectedItem == null)
                    box.Text = address;
            }

            reset();
            int id = versionId;
            result.Text = "正在检测…";
            check.IsEnabled = false;
            try
            {
                var data = await DownloadConfig(address);
                if (id != versionId)
                    return;
                if (data.Lines.Count > 0)
                {
                    lines.Items.Clear();
                    if (data.Usable)
                        lines.Items.Add(new ComboBoxItem { Content = "当前配置   " + address, Tag = address });
                    foreach (var line in data.Lines)
                    {
                        var target = AbsoluteUrl(address, Read(line, "url"));
                        lines.Items.Add(new ComboBoxItem { Content = Read(line, "name") + "   " + target, Tag = target });
                    }

                    lines.Visibility = Visibility.Visible;
                    lines.SelectedIndex = 0;
                    if (IsFtyPortal(address))
                    {
                        result.Text = "识别到 " + data.Lines.Count + " 条导航线路。请选择可信线路，再点「检测地址」。";
                        report.Text = String.Join(Environment.NewLine, data.Lines.Select(x => Read(x, "name") + "    /    " + Read(x, "url")));
                    }

                    if (data.Usable)
                    {
                        showWogg(data);
                        preview(data);
                    }
                    else
                        woggRow.Visibility = Visibility.Collapsed;
                    return;
                }

                showWogg(data);
                preview(data);
            }
            catch (Exception ex)
            {
                if (id == versionId)
                    result.Text = "检测失败    " + ex.Message;
            }
            finally
            {
                check.IsEnabled = true;
            }
        };
        apply.Click += (s, e) =>
        {
            if (ready == null || !apply.IsEnabled)
                return;
            if (!SaveText(FileKey(ready.Url), ready.JsonText) || (edited && !SaveText(SupplementKey(ready.Url), SupplementJson(effective))) || (ready.NeedsWogg && !SaveText(WoggSetting(ready.Url), wogg.Text.Trim())) || !SaveText("selected.txt", ready.Url))
            {
                result.Text = "无法写入本地配置。";
                return;
            }

            configUrl = ready.Url;
            dialog.DialogResult = true;
        };
        dialog.Closed += (s, e) => versionId++;
        if (dialog.ShowDialog() == true)
            await Refresh();
    }
}
