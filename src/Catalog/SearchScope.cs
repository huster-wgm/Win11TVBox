using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class TV
{
    // Stable IDs keep unrelated feeds with identical display names independent.
    Dictionary<string, int> scopeLevels = new Dictionary<string, int>(), suggestedScope = new Dictionary<string, int>();
    readonly Dictionary<string, string> scopeTiming = new Dictionary<string, string>();
    static string ScopeKey(Source provider)
    {
        return provider.Site == null ? provider.Category : "site-" + provider.Site.Key;
    }

    static int ScopeLimit(Source provider)
    {
        return provider.Site != null ? (provider.Site.Changeable ? 2 : 1) : provider.Category == "libquery" ? 2 : 1;
    }

    int ScopeLevel(string key, int limit)
    {
        int level;
        if (scopeLevels.TryGetValue(key, out level))
            return Math.Min(level, limit);
        return key == RabbitKey && suggestedScope.TryGetValue(key, out level) ? Math.Min(level, limit) : limit;
    }

    static string ScopeFile(string address)
    {
        return "scope-" + FileKey(address);
    }

    static Dictionary<string, int> ParseScope(string text)
    {
        var result = new Dictionary<string, int>();
        if (!String.IsNullOrEmpty(text) && text.Length < 262144)
            try
            {
                foreach (var pair in Json(text))
                {
                    int value;
                    if (Int32.TryParse(Convert.ToString(pair.Value), out value) && value >= 0 && value <= 2)
                        result[pair.Key] = value;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

        // Existing users who disabled Bilibili should not start sending searches to its new tabs.
        if (result.ContainsKey("search") && result["search"] == 0)
        {
            if (!result.ContainsKey("biliAnime"))
                result["biliAnime"] = 0;
            if (!result.ContainsKey("biliMedia"))
                result["biliMedia"] = 0;
        }

        return result;
    }

    void ReadScope(ImportPlan plan)
    {
        startup = Environment.GetCommandLineArgs().Contains("--test") ? new StartupHistory() : new StartupHistory(configUrl);
        suggestedScope = plan.NativeScope.ToDictionary(x => "site-" + x.Key, x => x.Value);
        scopeLevels = ParseScope(CachedText(ScopeFile(configUrl), 5256000));
        scopeTiming.Clear();
    }

    sealed class ScopeSelector : StackPanel
    {
        public int SelectedIndex
        {
            get
            {
                return index;
            }

            set
            {
                if (value < 0 || value >= Children.Count)
                    return;
                index = value;
                for (int n = 0; n < Children.Count; n++)
                {
                    var item = (Button)Children[n];
                    item.Background = n == index ? highlight : Brushes.Transparent;
                    item.Foreground = n == index ? Brushes.White : Brushes.LightSlateGray;
                }
            }
        }

        int index;
        readonly Brush highlight;
        public ScopeSelector(string key, int limit, Brush selected)
        {
            Tag = key;
            Width = 200;
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(3);
            highlight = selected;
            foreach (var label in new[]
            {
                "不参与",
                "仅搜索",
                "搜索和换源"
            }.Take(limit + 1))
            {
                var b = new Button
                {
                    Content = label,
                    Padding = new Thickness(9, 6, 9, 6),
                    FontSize = 13
                };
                b.Click += (s, e) => SelectedIndex = Children.IndexOf(b);
                Children.Add(b);
            }
        }
    }

    void EditScope(Func<string, bool> save = null)
    {
        bool test = save != null;
        var dialog = new Window
        {
            Owner = w,
            Resources = w.Resources,
            Title = "搜索范围",
            Background = w.Background,
            Foreground = w.Foreground,
            FontFamily = w.FontFamily,
            FontSize = 14,
            Width = 606,
            Height = Math.Min(720, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        DarkTitle(dialog);
        var body = new DockPanel
        {
            Margin = new Thickness(22, 16, 22, 16)
        };
        dialog.Content = new Border
        {
            Background = w.Background,
            Child = body
        };
        var title = new TextBlock
        {
            Text = ConfigName(configUrl) + "   /   搜索范围",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold
        };
        DockPanel.SetDock(title, Dock.Top);
        body.Children.Add(title);
        const string normal = "仅影响当前订阅的统一搜索和自动换源。中间一列显示最近一次检索的耗时与返回数量。";
        var note = new TextBlock
        {
            Text = normal,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 14),
            Foreground = Brushes.LightGray,
            FontSize = 13
        };
        DockPanel.SetDock(note, Dock.Top);
        body.Children.Add(note);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var defaults = new Button
        {
            Content = "恢复默认",
            ToolTip = "恢复内置片库默认值，兔小贝遵循订阅设置"
        };
        var suggested = new Button
        {
            Content = "按订阅设置",
            ToolTip = "按订阅中的 searchable 和 changeable 设置内置片库"
        };
        var cancel = new Button
        {
            Content = "取消",
            IsCancel = true,
            Margin = new Thickness(20, 0, 6, 0)
        };
        var apply = new Button
        {
            Content = "保存",
            IsDefault = true,
            Background = selected,
            Width = 86
        };
        foreach (var button in new[]
        {
            defaults,
            suggested,
            cancel,
            apply
        }

        )
            footer.Children.Add(button);
        var seed = new CheckBox
        {
            Content = "网盘与磁力同时搜聚剧频道（将片名发送至 t.me）",
            Foreground = w.Foreground,
            IsChecked = IncludeSeed,
            Margin = new Thickness(2, 10, 0, 2),
            ToolTip = "仅在「网盘与磁力」中查询 SeedHub 公开频道，不参与影视自动换源。"
        };
        if (hasSeed && cloudSites.Length > 0)
        {
            DockPanel.SetDock(seed, Dock.Bottom);
            body.Children.Add(seed);
        }

        var rowsPanel = new StackPanel();
        body.Children.Add(new ScrollViewer { Content = rowsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var options = new Dictionary<string, ScopeSelector>();
        var available = AvailableProviders("", true).OrderBy(StartupCost).ToList();
        if (indexAvailable)
            available.Add(new Source { Name = "厂长片目", Category = "index" });
        foreach (var provider in available)
        {
            string key = ScopeKey(provider);
            int limit = ScopeLimit(provider);
            if (options.ContainsKey(key))
                continue;
            var line = new DockPanel
            {
                Margin = new Thickness(0, 0, 8, 4),
                Background = new SolidColorBrush(Color.FromRgb(30, 35, 43))
            };
            var select = new ScopeSelector(key, limit, selected);
            select.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) => note.Text = normal));
            select.SelectedIndex = ScopeLevel(key, limit);
            options.Add(key, select);
            DockPanel.SetDock(select, Dock.Right);
            line.Children.Add(select);
            string speed;
            var time = new TextBlock
            {
                Text = key == "index" ? (indexTiming ?? "—") : scopeTiming.TryGetValue(key, out speed) ? speed : "—",
                Foreground = Brushes.LightGray,
                Width = 145,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            string history = startup.Summary(StartupKey(provider));
            if (history != "") time.Text += "\n" + history;
            DockPanel.SetDock(time, Dock.Right);
            line.Children.Add(time);
            int rule;
            var name = new TextBlock
            {
                Text = provider.Name,
                Margin = new Thickness(10, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = provider.Name
            };
            if (suggestedScope.TryGetValue(key, out rule))
                name.ToolTip = provider.Name + "   ·   订阅建议" + (rule == 0 ? "仅浏览" : rule == 1 ? "仅搜索" : "搜索和换源");
            line.Children.Add(name);
            rowsPanel.Children.Add(line);
        }

        foreach (var b in new[]
        {
            defaults,
            suggested
        }

        )
            b.Click += (s, e) =>
            {
                seed.IsChecked = false;
                foreach (var pair in options)
                {
                    int level;
                    pair.Value.SelectedIndex = (s == suggested || pair.Key == RabbitKey) && suggestedScope.TryGetValue(pair.Key, out level) ? Math.Min(level, pair.Value.Children.Count - 1) : pair.Value.Children.Count - 1;
                }
            };
        apply.Click += (s, e) =>
        {
            if (!options.Any(x => x.Key != "index" && x.Value.SelectedIndex > 0))
            {
                note.Text = "请至少保留一个影视搜索来源。";
                return;
            }

            var values = options.Where(x => x.Key == RabbitKey || x.Key == "biliAnime" || x.Key == "biliMedia" || x.Value.SelectedIndex < x.Value.Children.Count - 1).ToDictionary(x => x.Key, x => x.Value.SelectedIndex);
            if (hasSeed && seed.IsChecked == true)
                values[SeedOptIn] = 1;
            var json = new JavaScriptSerializer().Serialize(values);
            if (!(test ? save(json) : SaveText(ScopeFile(configUrl), json)))
            {
                note.Text = "无法保存搜索范围。";
                return;
            }

            scopeLevels = values;
            recent.Clear();
            ResetIndex();
            dialog.DialogResult = true;
        };
        if (dialog.ShowDialog() != true || test)
            return;
        if (sub != null && sub.Category == "all" && sub.Section == "cloud" && parent == null)
        {
            ShowList(1);
            return;
        }

        if (sub != null && sub.Category == "all" && (sub.Section == null || sub.Section == CzSection))
        {
            if (!hasCz)
                sub.Section = null;
            sub.IndexVideos = null;
            parent = null;
            versions = null;
            ShowList(1);
        }
        else
            status.Text = "搜索范围已保存   ·   " + Providers("", true).Count() + " 个影视来源";
    }

    async Task ScopeActions(bool rabbit = false)
    {
        await Task.Delay(300);
        var dialog = w.OwnedWindows.Cast<Window>().Single();
        try
        {
            var body = (DockPanel)((Border)dialog.Content).Child;
            var actions = body.Children.OfType<StackPanel>().Single().Children.OfType<Button>();
            var rowsPanel = (StackPanel)body.Children.OfType<ScrollViewer>().Single().Content;
            var choices = rowsPanel.Children.OfType<DockPanel>().SelectMany(x => x.Children.OfType<ScopeSelector>()).ToDictionary(x => (string)x.Tag);
            Action<string> click = text => actions.Single(x => Equals(x.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            click("按订阅设置");
            if (choices["site-光影"].SelectedIndex != 1 || choices["site-奶酪"].SelectedIndex != 1 || choices["search"].Children.Count != 2)
                throw new IOException("未读取订阅建议或错误开放换源");
            var seed = body.Children.OfType<CheckBox>().SingleOrDefault();
            if (hasSeed && cloudSites.Length > 0 && seed == null)
                throw new IOException("缺少聚剧频道选项");
            if (seed != null)
                seed.IsChecked = true;
            click("恢复默认");
            if (seed != null)
            {
                if (seed.IsChecked != false)
                    throw new IOException("默认不应发送片名到聚剧频道");
                seed.IsChecked = true;
            }

            if (rabbit && (choices[RabbitKey].Children.Count != 2 || choices[RabbitKey].SelectedIndex != suggestedScope[RabbitKey]))
                throw new IOException("兔小贝默认值或选项错误");
            foreach (var c in choices.Values)
                c.SelectedIndex = 0;
            if (rabbit)
            {
                ((Button)choices[RabbitKey].Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                click("保存");
                return;
            }

            click("保存");
            if (!dialog.IsVisible)
                throw new IOException("错误接受空范围");
            ((Button)choices["site-热播"].Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)choices["site-光影"].Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(100);
            click("保存");
        }
        finally
        {
            if (dialog.IsVisible)
                dialog.Close();
        }
    }

    async Task PreviewScope()
    {
        await Task.Delay(240);
        var dialog = w.OwnedWindows.Cast<Window>().Single();
        try
        {
            Capture(dialog, "scope.png");
        }
        finally
        {
            dialog.Close();
        }
    }

    async Task CheckScope()
    {
        var before = scopeLevels;
        var saved = sub;
        var oldList = list;
        string text = null;
        try
        {
            var control = ScopeActions();
            EditScope(json =>
            {
                text = json;
                return true;
            });
            await control;
            scopeLevels = ParseScope(text);
            if (hasSeed && cloudSites.Length > 0 && !IncludeSeed)
                throw new IOException("未保存聚剧频道选项");
            if (hasCz || Providers("", true).Count() != 2 || Providers("", false).Single().Name != "热播" || ScopeFile(DefaultAddress) == ScopeFile("https://example.org"))
                throw new IOException("范围隔离错误");
            sub = new Source
            {
                Name = "心诉",
                Url = "心诉",
                Category = "all"
            };
            parent = null;
            list = new List<Entry>();
            await SearchAll(sub, 1, ++version);
            var titles = list.SelectMany(x => x.Versions ?? new[] { x }).ToList();
            if (titles.Any(x => Origin(x) != "光影" && Origin(x) != "热播") || !titles.Any(x => Origin(x) == "热播") || !titles.Any(x => Origin(x) == "光影"))
                throw new IOException("检索未覆盖两个指定来源 " + status.Text);
            if (scopeTiming.Count != 2 || !scopeTiming.Values.All(x => x.Contains("毫秒")))
                throw new IOException("缺少检索计时");
            var preview = PreviewScope();
            EditScope(json => false);
            await preview;
            Log("PASS 搜索范围、订阅建议、保存回读、按配置隔离和空范围保护 " + status.Text + " " + String.Join("、", scopeTiming.Values));
            await SearchAll(sub, 1, ++version);
            if (scopeTiming.Count != 2 || scopeTiming.Values.Any(x => !x.StartsWith("缓存")))
                throw new IOException("缓存耗时标注错误");
            Log("PASS 重复检索标注缓存，未复用联网耗时");
            var film = titles.First(x => Origin(x) == "光影" && x.Title == "心诉");
            versions = titles.ToArray();
            parent = list;
            list = await ReadFilm(film);
            var deck = new Deck(this, list.First(), true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != "热播")
                    throw new IOException("未切换到指定片库");
                Log("PASS 搜索范围限定热播，光影模拟中断后主窗口实播");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            scopeLevels = before;
            sub = saved;
            list = oldList;
            parent = null;
            versions = null;
            recent.Clear();
            Filter();
        }
    }
}
