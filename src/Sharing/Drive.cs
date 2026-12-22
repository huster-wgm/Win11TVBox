using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

partial class TV
{
    const string DriveStore = "mounted-folder.txt";
    static readonly Dictionary<string, string> driveHomes = new Dictionary<string, string>
    {
        {
            "夸克网盘",
            "https://pan.quark.cn/list"
        },
        {
            "阿里云盘",
            "https://www.alipan.com/drive/file/all"
        },
        {
            "百度网盘",
            "https://pan.baidu.com/disk/main"
        }
    };
    Button DriveWebButton()
    {
        var button = new Button
        {
            Content = "打开网盘官网  ▾",
            ToolTip = "在主窗口的隐私会话中打开，登录和播放由网盘提供",
            Background = selected,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var menu = new ContextMenu
        {
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        foreach (var pair in driveHomes)
        {
            var item = new MenuItem
            {
                Header = pair.Key,
                ToolTip = new Uri(pair.Value).IdnHost
            };
            item.Click += async (s, e) =>
            {
                menu.IsOpen = false;
                if (InDrive)
                    await OpenSharePreview(new Entry { DriveHome = pair.Key });
            };
            menu.Items.Add(item);
        }

        button.ContextMenu = menu;
        button.Click += (s, e) => menu.IsOpen = true;
        return button;
    }

    string driveRoot = CachedText(DriveStore, 5256000) ?? "";
    string driveFolder;
    bool InDrive
    {
        get
        {
            return section != null && section.Category == "mounted" && sub == null && parent == null;
        }
    }

    static readonly HashSet<string> videoTypes = new HashSet<string>(".mp4 .mkv .avi .ts .m2ts .mov .webm .wmv .flv .m4v .mpg .mpeg .y4m".Split(' '), StringComparer.OrdinalIgnoreCase);
    sealed class PickerOwner : Forms.IWin32Window
    {
        public IntPtr Handle { get; set; }
    }

    void PickDrive()
    {
        using (var picker = new Forms.FolderBrowserDialog
        {
            Description = "选择已同步或挂载的网盘视频目录，路径仅保存在本机",
            ShowNewFolderButton = false
        }

        )
        {
            if (picker.ShowDialog(new PickerOwner { Handle = new WindowInteropHelper(w).Handle }) == Forms.DialogResult.OK)
                SetDrive(picker.SelectedPath);
        }
    }

    void SetDrive(string path)
    {
        if (!SaveText(DriveStore, path))
        {
            status.Text = "无法保存目录设置";
            return;
        }

        driveRoot = driveFolder = path;
        ShowList(1);
    }

    void DriveButtons(StackPanel strip)
    {
        strip.Children.Add(DriveWebButton());
        if (driveRoot == "")
        {
            strip.Children.Add(new TextBlock { Text = "Windows 目录模式", VerticalAlignment = VerticalAlignment.Center, Foreground = System.Windows.Media.Brushes.LightGray });
            return;
        }

        var choose = new Button
        {
            Content = "更换目录",
            Background = selected,
            Margin = new Thickness(0, 0, 8, 0)
        };
        choose.Click += (s, e) => PickDrive();
        strip.Children.Add(choose);
        var refresh = new Button
        {
            Content = "刷新目录"
        };
        refresh.Click += (s, e) => ShowList(1);
        strip.Children.Add(refresh);
        var forget = new Button
        {
            Content = "断开目录",
            ToolTip = "仅忘记本机路径，不删除文件"
        };
        forget.Click += (s, e) => SetDrive("");
        strip.Children.Add(forget);
        strip.Children.Add(new TextBlock { Text = driveFolder, ToolTip = driveFolder, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(80, rows.ActualWidth - 550), Margin = new Thickness(12, 0, 0, 0), Foreground = System.Windows.Media.Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center });
    }

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    static extern int StrCmpLogicalW(string a, string b);
    static readonly IComparer<string> driveOrder = Comparer<string>.Create(StrCmpLogicalW);
    static Entry DriveVideo(FileInfo f)
    {
        var size = f.Length / 1048576d;
        return new Entry
        {
            Title = f.Name,
            Label = "云盘视频",
            LocalFile = f.FullName,
            Detail = f.Extension.Substring(1).ToUpperInvariant() + "   ·   " + (size < 1024 ? size.ToString("0.#") + " MB" : (size / 1024).ToString("0.##") + " GB")
        };
    }

    static List<Entry> DriveFiles(string folder)
    {
        var result = new List<Entry>();
        foreach (var f in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                continue;
            if (f is DirectoryInfo)
            {
                result.Add(new Entry { Title = f.Name, Label = "文件夹", Detail = "浏览子目录", FolderPath = f.FullName });
            }
            else if (videoTypes.Contains(f.Extension))
            {
                result.Add(DriveVideo((FileInfo)f));
            }
        }

        return result.OrderBy(x => x.FolderPath == null).ThenBy(x => x.Title, driveOrder).ToList();
    }

    async Task ShowDrive(int id)
    {
        string folder = driveFolder;
        if (String.IsNullOrEmpty(folder))
        {
            status.Text = "从上方打开网盘官网，或选择 Windows 已同步或挂载的视频目录。";
            loading = false;
            Filter();
            return;
        }

        status.Text = "正在读取 Windows 目录…";
        try
        {
            var entries = await Task.Run(() => DriveFiles(folder));
            if (version != id)
                return;
            list = entries;
            status.Text = list.Count == 0 ? "当前目录没有视频或子目录" : "本机目录   ·   " + (CanSearchDrive ? "回车搜索所选目录及子目录" : "仅筛选当前目录") + "   ·   播放在线文件可能触发网盘下载";
        }
        catch (Exception)
        {
            if (version == id)
                status.Text = "无法读取目录，请检查网盘连接和访问权限，或更换目录。";
        }
        finally
        {
            if (version == id)
            {
                loading = false;
                Filter();
            }
        }
    }

    void DriveUp()
    {
        if (driveFolder == driveRoot)
            return;
        string prefix = driveRoot.TrimEnd('\\') + "\\";
        var up = Path.GetDirectoryName(driveFolder);
        driveFolder = up != null && up.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? up : driveRoot;
        ShowList(1);
    }

    static void WriteTestVideo(string file)
    {
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            WriteTestVideo(stream);
    }

    static void WriteTestVideo(Stream stream)
    {
        using (var output = new BinaryWriter(stream, Encoding.ASCII, true))
        {
            output.Write(Encoding.ASCII.GetBytes("YUV4MPEG2 W160 H90 F10:1 Ip A1:1 C420jpeg\n"));
            var frame = Enumerable.Repeat((byte)128, 160 * 90 * 3 / 2).ToArray();
            for (int i = 0; i < 320; i++)
            {
                output.Write(Encoding.ASCII.GetBytes("FRAME\n"));
                for (int x = 0; x < 160 * 90; x++)
                    frame[x] = (byte)(30 + (x % 160 + i) % 190);
                output.Write(frame);
            }
        }
    }

    async Task CheckDriveWeb()
    {
        var savedRoot = driveRoot;
        var savedFolder = driveFolder;
        try
        {
            driveRoot = driveFolder = "";
            ChangeTab(true);
            nav.SelectedItem = nav.Items.Cast<Source>().Single(s => s.Category == "mounted");
            if (!InDrive || loading || list.Count != 0)
                throw new IOException("未进入空目录");
            await OpenSharePreview(new Entry { DriveHome = "https://example.org/" });
            if (sharePage != null)
                throw new IOException("未拒绝未知网盘");
            var menu = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => x.ContextMenu != null).ContextMenu;
            var items = menu.Items.OfType<MenuItem>().ToArray();
            if (items.Length != 3)
                throw new IOException("网盘入口数量异常");
            foreach (var item in items)
            {
                var label = (string)item.Header;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                bool ready = false;
                for (int i = 0; i < 150 && sharePage != null; i++)
                {
                    await Task.Delay(100);
                    if (sharePage == null)
                        break;
                    var core = sharePage.CoreWebView2;
                    if (core == null || !core.DocumentTitle.Contains(label) || !Find<TextBlock>("shareStatus").Text.StartsWith("隐私会话"))
                        continue;
                    if (!ShareNavigation(new Uri(driveHomes[label]), core.Source) || !core.Profile.IsInPrivateModeEnabled || Window.GetWindow(sharePage) != w || core.Settings.IsPasswordAutosaveEnabled || shareTimer.IsEnabled || Find<Button>("shareFind").IsVisible || Find<Button>("shareCopy").IsVisible || Find<Button>("seedShares").IsVisible)
                        throw new IOException("网盘会话隔离异常");
                    ready = true;
                    break;
                }

                if (!ready)
                    throw new IOException(label + " 未取得官网标题 " + Find<TextBlock>("shareStatus").Text);
                var controls = Find<Button>("driveControls");
                if (!controls.IsVisible || !controls.IsEnabled)
                    throw new IOException("网盘官网控制开关未启用");
                controls.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!shareTimer.IsEnabled)
                    throw new IOException("未启动网盘控制");
                controls.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (shareTimer.IsEnabled || Find<Slider>("sharePosition").IsVisible)
                    throw new IOException("网盘控制未关闭");
                Find<Button>("shareReturn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (sharePage != null || !InDrive || !Find<Grid>("libraryView").IsVisible || Find<Grid>("shareBrowser").Children.Count != 0)
                    throw new IOException("官网返回异常");
                Log("PASS " + label + " 主窗口打开官网、隐私会话及返回，未登录");
            }
        }
        finally
        {
            CloseSharePreview();
            driveRoot = savedRoot;
            driveFolder = savedFolder;
        }
    }

    async Task CheckDrive()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinTVBox-" + Guid.NewGuid().ToString("N"));
        const string ext = ".y4m";
        string child = Path.Combine(root, "测试目录"), file = Path.Combine(child, "样片 01" + ext), other = Path.Combine(child, "忽略.txt");
        string second = Path.Combine(child, "样片 2" + ext), tenth = Path.Combine(child, "样片 10" + ext);
        string savedRoot = driveRoot, savedFolder = driveFolder;
        Directory.CreateDirectory(child);
        try
        {
            WriteTestVideo(file);
            File.Copy(file, tenth);
            File.Copy(file, second);
            File.WriteAllText(other, "test");
            driveRoot = driveFolder = "";
            ChangeTab(true);
            nav.SelectedItem = nav.Items.Cast<Source>().Single(s => s.Category == "mounted");
            if (list.Count != 0 || Find<Button>("search").IsEnabled)
                throw new Exception("初始目录应为空");
            await Task.Delay(200);
            rows.UpdateLayout();
            Capture(w, "drive.png");
            driveRoot = driveFolder = root;
            ShowList(1);
            await WaitShelf();
            Play(list.Single());
            await WaitShelf();
            if (!InDrive || driveFolder != child || list.Count != 3 || list[0].LocalFile != file || list[1].Title != "样片 2" + ext)
                throw new Exception("目录或文件类型错误");
            query.Text = "不存在";
            if (rows.Items.Count != 0 || !Find<Button>("search").IsEnabled)
                throw new Exception("未启用本机搜索");
            section.DriveSearch = false;
            try
            {
                Filter();
                if (Find<Button>("search").IsEnabled)
                    throw new Exception("禁用检索时仍可搜索");
            }
            finally
            {
                section.DriveSearch = true;
                Filter();
            }

            query.Text = "样片 01";
            rows.UpdateLayout();
            var selected = rows.Items.Cast<Entry>().Single();
            rows.SelectedItem = selected;
            await Watch(selected, true);
            if (!InDrive || activeDeck != null || query.Text != "样片 01" || rows.SelectedItem != selected)
                throw new Exception("播放后目录丢失");
            Back();
            await WaitShelf();
            if (driveFolder != root || list.Single().FolderPath != child)
                throw new Exception("上级目录错误");
            Log("PASS 我的云盘 Windows 目录、筛选隔离、主窗口实播和返回");
            await CheckDriveSearch(root, file, second, tenth);
        }
        finally
        {
            driveRoot = savedRoot;
            driveFolder = savedFolder;
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    File.Delete(file);
                    File.Delete(second);
                    File.Delete(tenth);
                    File.Delete(other);
                    Directory.Delete(child);
                    Directory.Delete(root);
                    break;
                }
                catch (IOException)
                {
                    if (i == 19)
                        throw;
                    System.Threading.Thread.Sleep(50);
                }
            }
        }
    }
}
