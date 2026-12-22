using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class TV
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    static void DarkTitle(Window window)
    {
        window.SourceInitialized += (sender, args) =>
        {
            using (var icon = typeof(TV).Assembly.GetManifestResourceStream("WinTVBox.ico"))
            {
                var decoder = new IconBitmapDecoder(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                window.Icon = decoder.Frames.First(f => f.PixelWidth == 48);
            }

            int yes = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref yes, 4);
        };
    }

    readonly Brush selected = new SolidColorBrush(Color.FromRgb(45, 61, 79)), clear = Brushes.Transparent;
    bool loading, compact, wall;
    string line;
    bool EpisodeGrid
    {
        get
        {
            return !InMusic && parent != null && list.Any(x => x.PlayId != null || x.LibPath != null || x.Cid != null || x.EP != null);
        }
    }

    // Navigation contains one row per provider. Its sections carry the actual request.
    List<Source> VodNavigation()
    {
        return sources.Where(x => x.Category != null).GroupBy(x => x.Name).Select(g => g.First()).ToList();
    }

    Source section;
    int sectionPage = 1;
    List<Source> sections = new List<Source>();
    void SelectProvider(Source provider)
    {
        shelf = null;
        sub = null;
        parent = null;
        section = provider;
        if (provider != null && provider.Room != null)
        {
            provider.RoomGroup = 0;
            provider.RoomQuery = null;
        }

        sections.Clear();
        if (provider == null)
            return;
        if (provider.Category == SeedPosts)
            provider.SeedCache = null;
        if (provider.Category == "mounted")
            driveFolder = driveRoot;
        if (provider.Site != null && provider.Site.LineGroup != null)
            sections.Add(provider);
        else if (provider.Category != null)
            sections = sources.Where(x => x.Category != null && x.Name == provider.Name).ToList();
        ShowList(1, ballLanding: provider.Room == BallLabel);
    }

    void SelectSection(Source choice)
    {
        if (!sections.Contains(choice))
            return;
        if (choice.Category == SeedPosts)
            choice.SeedCache = null;
        bool refresh = section == choice && sub == null && parent == null && page == 1;
        shelf = null;
        section = choice;
        sub = null;
        parent = null;
        ShowList(1, refresh);
    }

    void ReadSections(Source provider)
    {
        if (ShortDrama(provider.Site))
        {
            sections = sources.Where(x => ShortDrama(x.Site)).ToList();
            return;
        }

        sections = new List<Source>
        {
            provider
        };
        if (Pd(provider.Site))
        {
            sections.Add(new Source { Name = provider.Name, Site = provider.Site, Section = "追剧周表", Category = "catalogCategory", Url = "week" });
            return;
        }

        if (provider.Site != null && provider.Site.Key == "糯米")
        {
            // Older home snapshots only contain the five top-level sections.
            sections.AddRange(NuomiTypes.Select(x => new Source { Name = provider.Name, Site = provider.Site, Section = x.Value, Category = "catalogCategory", Url = x.Key }));
            return;
        }

        sections.AddRange(list.Where(e => e.TypeId != null).Select(e => new Source { Name = provider.Name, Site = provider.Site, Section = e.Title, Category = "catalogCategory", Url = e.TypeId, CategoryParent = e.CategoryParent, FeedFilters = e.FeedFilters }));
    }

    void SetupLibrary()
    {
        DarkTitle(w);
        w.Width = Math.Min(w.Width, SystemParameters.WorkArea.Width);
        w.Height = Math.Min(w.Height, SystemParameters.WorkArea.Height);
        Find<Button>("feedLine").Click += (s, e) => ShowCategoryMenu((Button)s, FeedLineMenu());
        rows.SizeChanged += (s, e) =>
        {
            SizeArt();
            Shortcuts();
        };
        Find<Button>("view").Click += (s, e) =>
        {
            if (IsLive)
                compactLive = !compactLive;
            else
                compact = !compact;
            Filter();
        };
        Find<Button>("retry").Click += (s, e) =>
        {
            if (InDrive && driveRoot == "")
                PickDrive();
            else if (nav.SelectedItem == null)
                Find<Button>("reload").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else
                ShowList(page);
        };
        w.PreviewKeyDown += (s, e) =>
        {
            if (sharePage != null)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    ReturnFromShare();
                }

                return;
            }

            if (activeDeck != null)
            {
                activeDeck.HandleKey(e);
                return;
            }

            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                query.Focus();
                query.SelectAll();
                e.Handled = true;
            }

            if ((e.Key == Key.System && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) || e.Key == Key.Escape)
            {
                if (query.Text != "")
                    query.Clear();
                else if (InRooms && section.RoomQuery != null)
                {
                    section.RoomQuery = null;
                    ShowList(1);
                }
                else if (InDrive || sub != null || parent != null)
                    Back();
                e.Handled = true;
            }
        };
    }

    string channelGroup;
    int livePage;
    bool compactLive;
    List<Entry> liveQueue;
    const int batch = 48;
    bool IsLive
    {
        get
        {
            return nav.SelectedItem is Source && ((Source)nav.SelectedItem).Category == null;
        }
    }

    void TurnPage(int delta)
    {
        if (!IsLive || InRooms)
        {
            ShowList(Math.Max(1, page + delta));
            return;
        }

        livePage = Math.Max(0, livePage + delta);
        Filter();
    }

    bool InShelf
    {
        get
        {
            return InIndex || sub == null && parent == null && section != null && IsDiscovery(section.Site);
        }
    }

    void SizeArt()
    {
        double widthLive = Math.Max(300, rows.ActualWidth - 30);
        rows.Resources["ChannelWidth"] = Math.Floor(widthLive / Math.Max(3, Math.Round(widthLive / 182))) - 6;
        if (!wall)
            return;
        double available = Math.Max(300, rows.ActualWidth - 28);
        double width = Math.Floor(available / Math.Max(3, Math.Round(available / (InRooms || RoomResults || InBiliSearch || InClips || InRabbit ? 225 : 180))));
        rows.Resources["TileWidth"] = InShelf ? Math.Floor(available / (available >= 660 ? 2 : 1)) : width;
        rows.Resources["RoomHeight"] = Math.Round((width - 14) * 9 / 16);
        rows.Resources["ArtHeight"] = Math.Floor((width - 14) * (InMusic ? 1 : 1.39));
    }

    void Shortcuts()
    {
        if (!InBiliSearch)
            CloseTopicPanel();
        var strip = Find<StackPanel>("shortcuts");
        strip.Children.Clear();
        if (sub != null && sub.ReplayTerm != null)
        {
            ReplayButtons(strip);
            return;
        }

        if (InDrive)
        {
            DriveButtons(strip);
            return;
        }

        if (InDriveSearch && sub.Category == DriveSection)
        {
            strip.Children.Add(new TextBlock { Text = "我的云盘   ·   仅搜索所选目录及其子目录", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center });
            return;
        }

        if (InRooms)
        {
            RoomTabs(strip);
            return;
        }

        if (IsLive)
        {
            if (channelSearch != null)
            {
                ChannelButtons(strip);
                return;
            }

            var groups = list.Select(x => x.ChannelGroup).Distinct().ToList();
            var select = new Button
            {
                Content = (channelGroup ?? "全部频道") + "  ▾",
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
                foreach (var name in new string[]
                {
                    null
                }.Concat(groups))
                {
                    var item = new MenuItem
                    {
                        Header = name ?? "全部频道",
                        IsChecked = name == channelGroup
                    };
                    item.Click += (sender, ev) =>
                    {
                        channelGroup = name;
                        livePage = 0;
                        Filter();
                    };
                    menu.Items.Add(item);
                }

                menu.IsOpen = true;
            };
            strip.Children.Add(select);
            double free = rows.ActualWidth - 380 - (AddRoomSearchButton(strip) ? 120 : 0);
            if (MultipleStations(list))
            {
                var toggle = new Button
                {
                    Content = expandStations ? "合并频道" : "展开线路",
                    ToolTip = "同编号央视和同名卫视合并显示。播放时按 L 可切换同台线路。"
                };
                toggle.Click += (s, e) =>
                {
                    expandStations = !expandStations;
                    livePage = 0;
                    Filter();
                };
                strip.Children.Add(toggle);
                free -= 100;
            }

            foreach (var group in groups.Where(g => g != channelGroup))
            {
                var b = new Button
                {
                    Content = group,
                    FontSize = 13
                };
                b.Measure(new Size(double.PositiveInfinity, 36));
                free -= b.DesiredSize.Width;
                if (free < 0)
                    break;
                b.Click += (s, e) =>
                {
                    channelGroup = group;
                    livePage = 0;
                    Filter();
                };
                strip.Children.Add(b);
            }

            return;
        }

        if (parent == null && sub != null && sub.Category == "search" && sub.BiliFilters != null && sub.BiliFilters.Length > 0)
        {
            BiliButtons(strip, sub);
            return;
        }

        if (EpisodeGrid)
        {
            if (versions != null && versions.Length > 1)
            {
                // Only grouped titles have multiple providers.
                var select = new Button
                {
                    Content = Origin(list.First()) + "  ·  " + versions.Length + " 源  ▾",
                    ToolTip = "选择同名来源",
                    Background = selected,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                select.Click += (s, e) =>
                {
                    var menu = new ContextMenu
                    {
                        PlacementTarget = select,
                        Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
                    };
                    foreach (var film in versions)
                    {
                        var item = new MenuItem
                        {
                            Header = film.Detail,
                            IsChecked = Origin(film) == Origin(list.First())
                        };
                        item.Click += (sender, ev) => SelectVersion(film);
                        menu.Items.Add(item);
                    }

                    menu.IsOpen = true;
                };
                strip.Children.Add(select);
            }

            var lines = list.Select(x => x.Label).Distinct().ToList();
            bool collection = list.Any(x => x.IsBiliCollection);
            if (collection && lines.Count == 2)
            {
                foreach (var group in list.GroupBy(x => x.Label))
                {
                    var choose = new Button
                    {
                        Content = group.Key + "  " + group.Count(),
                        ToolTip = group.Key,
                        Tag = group.Key,
                        Background = line == group.Key ? selected : clear,
                        MaxWidth = 260,
                        Margin = new Thickness(0, 0, 6, 0)
                    };
                    choose.Click += (s, e) =>
                    {
                        line = group.Key;
                        query.Clear();
                        Filter();
                    };
                    strip.Children.Add(choose);
                }

                return;
            }

            bool audio = Listening(list.First().Site);
            var route = new Button
            {
                Content = (audio ? "章节    " : collection ? "选集    " : "播放线路    ") + line + "  ▾",
                Background = selected,
                ToolTip = audio ? "切换章节范围" : collection ? "切换分集或合集" : "切换线路"
            };
            route.Click += (s, e) =>
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = route,
                    MaxHeight = 440,
                    Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
                };
                foreach (var name in lines)
                {
                    var item = new MenuItem
                    {
                        Header = name,
                        IsChecked = line == name
                    };
                    item.Click += (sender, ev) =>
                    {
                        line = name;
                        if (collection)
                            query.Clear();
                        Filter();
                    };
                    menu.Items.Add(item);
                }

                menu.IsOpen = true;
            };
            strip.Children.Add(route);
            var libEntry = list.FirstOrDefault(x => x.LibDiskPage != null);
            if (libEntry != null)
            {
                var disks = new Button
                {
                    Content = "立播网盘",
                    ToolTip = "在主窗口查看立播官网的网盘选项",
                    Margin = new Thickness(8, 0, 0, 0)
                };
                disks.Click += async (s, e) => await OpenSharePreview(libEntry);
                strip.Children.Add(disks);
            }

            return;
        }

        if (parent == null && sub != null && sub.Category == "all" && (hasSeed || hasWoggWeb || cloudSites.Length > 0 || manualSites.Length > 0 || hasCz || CanSearchDrive))
        {
            SearchTabs(strip);
            return;
        }

        if (parent != null || sub != null || sections.Count < 2)
        {
            strip.Children.Add(new TextBlock { Text = parent != null ? (CloudResults ? "资源链接" : InMusic ? "专辑曲目" : "选择分集") : sub != null ? "搜索结果" : InClips ? "热门 · 3 分钟以内" : OnCatalog ? "为你推荐" : "全部节目", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center });
            if (parent != null && CloudResults)
                ShareVodButton(strip);
            return;
        }

        if (FeedShortcuts(strip))
            return;
        // Keep the selected category visible even when it came from the overflow menu.
        var buttons = sections.Select(type =>
        {
            var button = new Button
            {
                Content = type.Section,
                Background = type == section ? selected : clear,
                FontSize = 13,
                Padding = new Thickness(12, 6, 12, 6)
            };
            button.Click += (s, e) => SelectSection(type);
            button.Measure(new Size(double.PositiveInfinity, 36));
            return button;
        }).ToList();
        var active = buttons[sections.IndexOf(section)];
        double space = rows.ActualWidth - 210 - LineButtonWidth - active.DesiredSize.Width;
        foreach (var button in buttons)
        {
            if (button != active)
            {
                space -= button.DesiredSize.Width;
                if (space < 0)
                    continue;
            }

            strip.Children.Add(button);
        }
    }

    static ScrollViewer ResultsScroll(DependencyObject node)
    {
        if (node is ScrollViewer)
            return (ScrollViewer)node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var found = ResultsScroll(VisualTreeHelper.GetChild(node, i));
            if (found != null)
                return found;
        }

        return null;
    }

    void Filter(bool preserve = false)
    {
        var scroll = preserve ? ResultsScroll(rows) : null;
        double offset = scroll == null ? 0 : scroll.VerticalOffset;
        var selectedRow = preserve ? rows.SelectedItem : null;
        var src = nav.SelectedItem as Source;
        var term = query.Text.Trim();
        var candidates = IsLive && channelGroup != null ? list.Where(x => x.ChannelGroup == channelGroup).ToList() : list;
        if (EpisodeGrid)
        {
            if (line == null || !list.Any(x => x.Label == line))
                line = list.First().Label;
            candidates = list.Where(x => x.Label == line).ToList();
        }
        else
            line = null;
        bool shortcuts = parent == null && sub == null && sections.Count > 1;
        if (shortcuts && OnCatalog)
            candidates = list.Where(x => x.TypeId == null).ToList();
        Find<Button>("categories").Visibility = shortcuts ? Visibility.Visible : Visibility.Collapsed;
        RefreshLineButton();
        Shortcuts();
        var filtered = channelSearch != null ? channelSearch.Visible() : candidates.Where(x => (x.Title + " " + x.Detail).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        bool stationList = IsLive && !InRooms && channelSearch == null;
        int routeCount = filtered.Count;
        if (stationList)
            filtered = StationRows(filtered, expandStations, false);
        bool replay = (sub ?? section) != null && Replay((sub ?? section).Site);
        bool singleReplay = replay && !list.Any(CanRetryReplay);
        Find<Button>("auto").Visibility = CloudResults || InDrive || InDriveSearch || InClips || InMusic || singleReplay || section != null && sub == null && ShortDrama(section.Site) ? Visibility.Collapsed : Visibility.Visible;
        bool canSearch = InDrive || InDriveSearch ? CanSearchDrive : replay ? CanSearchReplay : InMusic ? parent == null : InLessons || InClips ? false : InRooms ? section.RoomSearch : IsLive ? !loading : (src != null && src.Category != null || sub != null && sub.Category == "all") && parent == null;
        bool matchCards = InRooms && (section.Room == BallLabel || section.Room == LiveGzLabel);
        string hint = InClips ? "筛选本页标题或作者" : CanSearchReplay ? "回车搜索本类回放" : replay || matchCards ? "筛选本页球队或赛事" : InMusic ? (parent == null ? "回车搜索歌名或歌手" : "筛选专辑曲目") : InLessons ? "筛选当前课程" : InDrive || InDriveSearch ? (canSearch ? "在我的云盘搜索" : "筛选当前目录") : InRooms ? (canSearch ? "搜索" + section.Room + "直播间" : "筛选本页直播间") : IsLive ? "回车搜索全部频道" : canSearch ? (CloudResults ? (InSeedShelf || sub != null && sub.Section == SeedPosts ? "聚剧频道搜索" : sub != null && sub.Section == WoggSection ? "玩偶搜索片名" : sub != null && ManualMode(sub.Section) ? (sub.Section == UcSection ? "优汐" : "ZPan") + "明文搜索" : "资源搜索片名") : InIndex ? "搜索厂长及影视源" : "全源搜索片名") : parent != null ? (CloudResults ? "筛选链接" : "筛选分集") : "筛选当前列表";
        Find<TextBlock>("hint").Text = query.Text == "" ? hint : "";
        Find<Button>("search").ToolTip = (InDrive || InDriveSearch) && canSearch ? "输入时筛选当前列表，回车搜索已选目录及子目录。仅在本机检索。" : hint + "  (Ctrl+F)";
        Find<Button>("search").IsEnabled = canSearch;
        bool hasArt = InClips || InBiliSearch || InRabbit || !CloudResults && parent == null && candidates.Any(x => x.Image != null && (x.RabbitVideo || x.FilmId != null || x.LibPath != null || x.Season != null));
        var view = Find<Button>("view");
        view.Visibility = hasArt || IsLive ? Visibility.Visible : Visibility.Collapsed;
        wall = InShelf || (IsLive ? !compactLive : hasArt && !compact);
        bool channels = IsLive && wall;
        view.Content = wall ? "\uE8FD" : "\uE80A";
        view.ToolTip = wall ? "切换到列表" : IsLive ? "切换到频道卡片" : "切换到海报";
        SizeArt();
        rows.ItemsPanel = (ItemsPanelTemplate)w.Resources[wall || EpisodeGrid ? "Wall" : "Column"];
        rows.ItemContainerStyle = (Style)w.Resources[channels && !InRooms && !RoomResults ? (object)"ChannelItem" : EpisodeGrid ? (object)"EpisodeItem" : wall ? (object)"Tile" : typeof(ListBoxItem)];
        rows.ItemTemplate = (DataTemplate)w.Resources[InShelf ? "Shelf" : matchCards ? "MatchCard" : channels && (InRooms || RoomResults) ? "Room" : channels ? "Channel" : EpisodeGrid ? "Episode" : wall ? InBiliSearch || InClips || InRabbit ? "BiliCard" : candidates.Any(x => x.RabbitVideo) ? "MixedVideo" : "Poster" : "Line"];
        if (InRooms)
        {
            liveQueue = matchCards ? filtered.Where(x => !x.Upcoming).ToList() : filtered;
            rows.ItemsSource = filtered;
            Find<StackPanel>("pager").Visibility = page > 1 || section.MoreRooms ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("prev").IsEnabled = !loading && page > 1;
            Find<Button>("next").IsEnabled = !loading && section.MoreRooms;
            Find<TextBlock>("page").Text = "第 " + page + " 页";
        }
        else if (IsLive)
        {
            liveQueue = filtered;
            int pages = Math.Max(1, (filtered.Count + batch - 1) / batch);
            livePage = Math.Min(livePage, pages - 1);
            Find<StackPanel>("pager").Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("prev").IsEnabled = livePage > 0;
            Find<Button>("next").IsEnabled = livePage + 1 < pages;
            Find<TextBlock>("page").Text = (livePage + 1) + " / " + pages;
            rows.ItemsSource = filtered.Skip(livePage * batch).Take(batch).ToList();
        }
        else
            rows.ItemsSource = filtered;
        if (InIndex)
            QueueIndexImages();
        if (scroll != null && offset > 0)
            scroll.ScrollToVerticalOffset(offset);
        else if (rows.Items.Count > 0)
            rows.ScrollIntoView(rows.Items[0]);
        if (selectedRow != null && rows.Items.Contains(selectedRow))
            rows.SelectedItem = selectedRow;
        else
            rows.SelectedIndex = -1;
        Find<TextBlock>("count").Text = channelSearch != null ? filtered.Count + (RoomResults ? " 个直播间" : channelSearch.Expanded ? " 条线路" : " 个频道") : loading ? "" : (term == "" ? "" : filtered.Count + " / ") + candidates.Count + " 项";
        if (stationList && !loading)
            Find<TextBlock>("count").Text = expandStations ? routeCount + " 条线路" : filtered.Count + " 个频道" + (filtered.Count < routeCount ? " · " + routeCount + " 条线路" : "");
        Find<StackPanel>("empty").Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Find<TextBlock>("emptyIcon").Text = InDrive ? "\uE8B7" : "\uE8B2";
        Find<Button>("retry").Content = InDrive && driveRoot == "" ? "选择视频目录" : "重新加载";
        Find<Button>("retry").Visibility = !loading && term == "" ? Visibility.Visible : Visibility.Collapsed;
        Find<TextBlock>("emptyText").Text = RoomResults ? (channelSearch.Pending ? "正在搜索直播间…" : channelSearch.Failed == channelSearch.Total ? "直播平台暂不可用" : "没有匹配的直播间") : channelSearch != null ? (channelSearch.Pending ? "正在搜索全部直播列表…" : "已加载的列表没有匹配频道") : loading ? "正在加载…" : IsLive && !InRooms && term != "" ? "当前分组无匹配，按回车搜索全部直播列表" : term != "" ? (CanSearchReplay ? "本页没有匹配项，按回车搜索本类全部回放" : canSearch ? (InMusic ? "本页没有匹配项，按回车搜索歌曲" : (InDrive || InDriveSearch) ? "当前列表无匹配，按回车在我的云盘搜索" : "当前列表无匹配，按回车搜索片名") : "当前列表无匹配") : status.Text;
    }

    static void Capture(Window window, string file)
    {
        var visual = (FrameworkElement)window.Content;
        visual.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using (var stream = File.Create(Path.Combine(root, file)))
            encoder.Save(stream);
    }

    async Task CheckNavigation()
    {
        ChangeTab(true);
        var providers = nav.Items.Cast<Source>().ToArray();
        Log("导航 " + String.Join("、", providers.Select(x => x.Caption)));
        if (providers.Select(x => x.Caption).Distinct().Count() != providers.Length)
            throw new Exception("重复片源");
        for (int n = 0; n < 250 && loading; n++)
            await Task.Delay(100);
        if (sections.Count < 2)
            throw new Exception("首页分类缺失");
        var last = sections.Last();
        SelectSection(last);
        if (section != last || !Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(x => (string)x.Content == GroupCaption(last) && x.Background == selected))
            throw new Exception("未显示末尾分类");
        foreach (var item in providers.Where(x => x.Site == null))
        {
            if (item.Category == "mounted")
            {
                var saved = driveRoot;
                try
                {
                    driveRoot = "";
                    nav.SelectedItem = item;
                    var choose = Find<Button>("retry");
                    if (!InDrive || Find<TextBlock>("heading").Text != item.Caption || Find<StackPanel>("pager").Visibility == Visibility.Visible || choose.Visibility != Visibility.Visible || !Equals(choose.Content, "选择视频目录") || Find<Button>("search").IsEnabled)
                        throw new Exception("云盘目录导航错误");
                    Log("PASS 我的云盘空目录选择入口及搜索隔离");
                }
                finally
                {
                    driveRoot = saved;
                }

                continue;
            }

            nav.SelectedItem = item;
            Log(item.Caption + " " + String.Join("、", sections.Select(x => x.Section)));
            if (sections.Count != sources.Count(x => x.Name == item.Name))
                throw new Exception("分类遗漏");
            var choice = item.Category == "lib" ? sections.Single(x => x.Section == "电影") : sections.Last();
            SelectSection(choice);
            for (int n = 0; n < 300 && loading; n++)
                await Task.Delay(100);
            if (section != choice || Find<TextBlock>("heading").Text != item.Caption || !Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(x => (string)x.Content == choice.Section && x.Background == selected))
                throw new Exception(item.Name + " 选中状态错误");
            Log(item.Name + " " + choice.Section + " " + list.Count + " 项 " + status.Text);
            if (item.Category == "lib")
            {
                await Task.Delay(1500);
                Capture(w, "navigation.png");
                if (Find<StackPanel>("pager").Visibility != Visibility.Visible)
                    throw new Exception("电影缺少翻页");
                TurnPage(1);
                for (int n = 0; n < 250 && loading; n++)
                    await Task.Delay(100);
                Log("电影第 2 页 " + list.Count + " 项");
                if (page != 2 || section != choice)
                    throw new Exception("翻页丢失分类");
                sub = new Source
                {
                    Category = "all",
                    Name = "测试"
                };
                Back();
                if (page != 2 || section != choice)
                    throw new Exception("返回丢失分类");
            }
        }

        ChangeTab(false);
        if (!IsLive || nav.Items.Count != sources.Count(x => x.Category == null))
            throw new Exception("直播源不匹配");
        ChangeTab(true);
        if (section != nav.SelectedItem || section.Site == null)
            throw new Exception("返回点播失败");
        Log("PASS 片源导航、分类、翻页、返回和直播切换");
    }

    async Task PreviewLive()
    {
        await Config();
        ChangeTab(false);
        for (int i = 0; i < 200 && loading; i++)
            await Task.Delay(150);
        await Task.Delay(2500);
        Capture(w, "channels.png");
        if (!IsLive || list.Count <= batch)
            throw new Exception("频道数量不足");
        TurnPage(1);
        if (rows.Items[0] != liveQueue[batch])
            throw new Exception("直播翻页失败");
        channelGroup = list[0].ChannelGroup;
        livePage = 0;
        Filter();
        if (liveQueue.Count == 0 || liveQueue.Any(x => x.ChannelGroup != channelGroup))
            throw new Exception("频道分组错误");
        query.Text = list[0].Title;
        if (rows.Items[0] != list[0] || liveQueue.Any(x => !(x.Title + " " + x.Detail).Contains(query.Text)))
            throw new Exception("频道搜索失败");
        Find<Button>("view").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (wall)
            throw new Exception("列表切换失败");
        Log("PASS 直播界面 " + list.Count + " 路，翻页、分组、筛选、切换列表");
    }

    async Task Preview()
    {
        await Refresh();
        for (int n = 0; n < 300 && loading; n++)
            await Task.Delay(200);
        await Task.Delay(3800);
        Capture(w, "library.png");
        if (list.Any(x => x.FilmId != null))
        {
            Play(list.First(x => x.FilmId != null));
            for (int n = 0; n < 100 && parent == null; n++)
                await Task.Delay(200);
            await Task.Delay(400);
            Capture(w, "episodes.png");
            Back();
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            await Task.Delay(500);
            Capture(w, "compact.png");
            Find<Button>("view").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(350);
            Capture(w, "list.png");
        }
    }
}
