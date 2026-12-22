using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Input;
using System.Reflection;

partial class TV
{
    static string root = AppDomain.CurrentDomain.BaseDirectory;
    void Init()
    {
        w = (Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"));
        nav = Find<ListBox>("nav");
        rows = Find<ListBox>("rows");
        query = Find<TextBox>("query");
        status = Find<TextBlock>("status");
        rows.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => QueueIndexImages()));
        SetupLibrary();
        SetupSharePreview();
        SetupTopicPanel();
        w.Closed += (s, e) =>
        {
            if (signalScan != null)
                signalScan.Cancel();
            ClearGzSearch();
            ClearVideoPage();
            if (subscriptionSearch != null)
                subscriptionSearch.Cancel();
            if (activeDeck != null)
                activeDeck.Close(true);
        };
        Find<Button>("openUrl").Click += (s, e) => OpenAddress("");
        w.PreviewKeyDown += (s, e) =>
        {
            if (sharePage == null && activeDeck == null && e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                OpenAddress("");
            }
        };
        Find<Button>("settings").Click += (s, e) => Settings();
        Find<Button>("scope").Click += (s, e) => EditScope();
        Find<Button>("auto").Click += (s, e) =>
        {
            autoSwitch = !autoSwitch;
            Find<Button>("auto").Content = autoSwitch ? "自动换源  开" : "自动换源  关";
            if (!autoSwitch && gzNames != null)
            {
                gzNames.Cancel();
                status.Text = "已取消队名核对";
            }

            if (InRooms && section.Room == LiveGzLabel)
                Shortcuts();
        };
        Find<Button>("vod").ToolTip = "点播片库";
        Find<Button>("search").Click += async (s, e) =>
        {
            if (!Find<Button>("search").IsEnabled)
                return;
            string term = query.Text.Trim();
            if (InDrive || InDriveSearch)
            {
                StartDriveSearch(term);
                return;
            }

            if (term.Contains("://"))
            {
                query.Clear();
                OpenAddress(term);
                return;
            }

            if (term == "" || term.Length > 100)
            {
                status.Text = InMusic ? "请输入 1 到 100 字的歌名或歌手名" : IsLive ? "请输入 1 到 100 字的直播关键词" : "请在右上角输入 1 到 100 字的片名";
                return;
            }

            if (InMusic)
            {
                SearchSongs(term);
                return;
            }

            if (CanSearchReplay)
            {
                StartReplaySearch(sub ?? section, term);
                return;
            }

            if (IsLive && !InRooms)
            {
                await SearchChannels(term);
                return;
            }

            if (InRooms)
            {
                section.RoomQuery = term;
                ShowList(1);
                return;
            }

            if (loading && sub != null && sub.Category == "all" && sub.Url == term)
            {
                query.Clear();
                return;
            }

            parent = null;
            sub = new Source
            {
                Name = term,
                Url = term,
                Category = "all",
                Section = InSeedShelf ? SeedPosts : CloudResults ? (sub != null && (ManualMode(sub.Section) || sub.Section == SeedPosts) ? sub.Section : "cloud") : InIndex ? CzSection : null
            };
            ShowList(1);
        };
        query.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
                Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        Find<Button>("categories").Click += (s, e) =>
        {
            var menu = new ContextMenu();
            menu.PlacementTarget = (Button)s;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            FillCategories(menu);
            menu.IsOpen = true;
        };
        Find<Button>("back").Click += (s, e) => Back();
        nav.SelectionChanged += (s, e) => SelectProvider(nav.SelectedItem as Source);
        query.TextChanged += (s, e) =>
        {
            CancelSignals();
            ClearChannelSearch();
            livePage = 0;
            Filter();
        };
        Find<Button>("vod").Click += (s, e) => ChangeTab(true);
        Find<Button>("live").Click += (s, e) => ChangeTab(false);
        Find<Button>("reload").Click += async (s, e) => await Refresh(true);
        Find<Button>("prev").Click += (s, e) => TurnPage(-1);
        Find<Button>("next").Click += (s, e) => TurnPage(1);
        rows.PreviewMouseLeftButtonUp += (s, e) =>
        {
            if (Mouse.Captured is Button)
                return;
            var item = ItemsControl.ContainerFromElement(rows, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (item != null && e.ClickCount == 1)
                Play(item.Content as Entry);
        };
        rows.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter && !(e.OriginalSource is Button))
                Play(rows.SelectedItem as Entry);
        };
    }

    static void EnableTls()
    {
        try
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
        }
        catch (NotSupportedException)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }
    }

    static void Log(string s)
    {
        string line = s + Environment.NewLine;
        try
        {
            File.AppendAllText(Path.Combine(root, "check.log"), line);
        }
        catch (UnauthorizedAccessException)
        {
            try
            {
                string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTVBox");
                Directory.CreateDirectory(fallback);
                File.AppendAllText(Path.Combine(fallback, "check.log"), line);
            }
            catch (Exception)
            {
            }
        }
        catch (IOException)
        {
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (!HasMpv)
        {
            const string error = "缺少 libmpv-2.dll，请将 WinTVBox.zip 完整解压到同一目录后再启动。";
            Environment.ExitCode = 2;
            if (args.Contains("--test"))
                Log(error);
            else if (!args.Any(x => x.StartsWith("--probe-")))
                MessageBox.Show(error, "WinTVBox");
            return;
        }

        if (args.Contains("--test"))
            Environment.ExitCode = 1;
        if (args.Length == 2 && args[0] == "--probe-media")
        {
            Environment.ExitCode = ProbeMedia(args[1] == "audio");
            return;
        }

        bool probeRoom = args.Length == 2 && args[0] == "--probe-room";
        bool probeVod = args.Length == 2 && args[0] == "--probe-webvod";
        bool probeMusic = args.Length == 1 && args[0] == "--probe-music";
        bool probeAudio = probeMusic || args.Length == 1 && args[0] == "--probe-listen";
        bool probeLessons = args.Length == 1 && args[0] == "--probe-lessons";
        bool probeWasu = args.Length == 1 && args[0] == "--probe-wasu";
        bool probeMdd = args.Length == 1 && args[0] == "--probe-mdd";
        bool probeDrive = args.Length == 1 && args[0] == "--probe-drive";
        bool probeIndex = args.Length == 1 && args[0] == "--probe-cz";
        bool probeZPan = args.Length == 1 && args[0] == "--probe-zpan-format";
        bool probeReplay = args.Length == 1 && args[0] == "--probe-replays";
        bool probeGz = args.Length == 1 && args[0] == "--probe-guazi";
        bool probeGimy = args.Length == 1 && args[0] == "--probe-gimy";
        bool probeWc = args.Length == 1 && args[0] == "--probe-wencai";
        bool probeShort = args.Length == 1 && args[0] == "--probe-short";
        bool probePd = args.Length == 1 && args[0] == "--probe-piandi";
        bool probeShelf = probePd || probeShort || probeWc || probeGimy || probeGz || probeReplay || probeZPan || probeWasu || probeMdd || probeDrive || probeIndex || probeLessons || args.Length == 1 && args[0] == "--probe-shelf";
        if (probeShelf || probeRoom || probeVod || probeAudio)
            Environment.ExitCode = 1;
        try
        {
            EnableTls();
            ServicePointManager.DefaultConnectionLimit = 12;
            if (args.Length == 2 && args[0] == "--probe-pan")
            {
                Environment.ExitCode = 1;
                try
                {
                    Environment.ExitCode = ProbePan(args[1]).GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                }

                return;
            }

            if (args.Length == 1 && args[0] == "--probe-phone")
            {
                try
                {
                    CheckPhone().GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    Environment.ExitCode = 1;
                }

                return;
            }

            if (args.Length == 1 && args[0] == "--probe-six")
            {
                Environment.ExitCode = ProbeSix().GetAwaiter().GetResult();
                return;
            }

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };
            var tv = new TV();
            tv.Init();
            tv.w.Loaded += async (s, e) =>
            {
                if (probeShelf || probeRoom || probeVod || probeAudio)
                {
                    try
                    {
                        await tv.Config();
                        if (probePd)
                            await tv.CheckPianDi();
                        else if (probeShort)
                            await tv.CheckShortDrama();
                        else if (probeWc)
                            await tv.CheckWencai();
                        else if (probeGimy)
                            await tv.CheckGimy();
                        else if (probeGz)
                            await tv.CheckGz();
                        else if (probeReplay)
                            await tv.CheckReplays();
                        else if (probeZPan)
                            await tv.CheckZPan(false);
                        else if (probeWasu)
                            await tv.CheckWasu();
                        else if (probeMdd)
                            await tv.CheckMdd();
                        else if (probeDrive)
                            await tv.CheckDrive();
                        else if (probeIndex)
                            await tv.CheckCz();
                        else if (probeLessons)
                            await tv.CheckLessons();
                        else if (probeShelf)
                            await tv.CheckDiscovery();
                        else if (probeRoom)
                            await tv.CheckRooms(args[1]);
                        else if (probeMusic)
                            await tv.CheckMusic();
                        else if (probeAudio)
                            await tv.CheckListen();
                        else
                            await tv.ProbeWebVod(args[1]);
                        Environment.ExitCode = 0;
                    }
                    catch (Exception ex)
                    {
                        Log(ex.Message);
                    }

                    app.Shutdown();
                    return;
                }

                if (args.Contains("--preview"))
                {
                    if (args.Contains("live"))
                        await tv.PreviewLive();
                    else
                        await tv.Preview();
                    app.Shutdown();
                }
                else if (args.Contains("--test"))
                {
                    bool passed = false;
                    try
                    {
                        passed = await tv.VerifySources(args.Skip(1).ToArray());
                    }
                    catch (Exception ex)
                    {
                        Log(ex.ToString());
                    }

                    Log("done");
                    Environment.ExitCode = passed ? 0 : 1;
                    app.Shutdown();
                }
                else
                    await tv.Refresh();
            };
            if (probeShelf || probeRoom || probeVod || probeAudio || args.Contains("--test") || args.Contains("--preview"))
            {
                tv.w.ShowInTaskbar = false;
                tv.w.ShowActivated = false;
                tv.w.Opacity = 0;
            }

            app.MainWindow = tv.w;
            try
            {
                app.Run(tv.w);
            }
            finally
            {
                CloseGzWorker();
                PluginPackage.Release();
            }
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
        }
    }
}
