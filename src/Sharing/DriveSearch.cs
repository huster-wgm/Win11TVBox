using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    const string DriveSection = "drive-search";
    bool CanSearchDrive
    {
        get
        {
            return driveRoot != "" && sources.Any(x => x.Category == "mounted" && x.DriveSearch);
        }
    }

    bool InDriveSearch
    {
        get
        {
            return parent == null && sub != null && sub.Section == DriveSection;
        }
    }

    void StartDriveSearch(string term)
    {
        if (!CanSearchDrive)
            return;
        if (term.Length == 0 || term.Length > 100)
        {
            status.Text = "请在右上角输入 1 到 100 字的片名";
            return;
        }

        // A new keyword typed in the drive view stays local, including on subsequent searches.
        sub = new Source
        {
            Category = DriveSection,
            Section = DriveSection,
            Name = term,
            Url = term
        };
        ShowList(1);
    }

    // WIN32_FIND_DATAW.dwReserved0 contains the reparse tag. Permit cloud placeholders,
    // but never recurse into junctions or symbolic links during a directory search.
    [StructLayout(LayoutKind.Explicit, Size = 592)]
    struct DriveFileData
    {
        [FieldOffset(36)]
        public uint Tag;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr FindFirstFileW(string path, out DriveFileData data);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool FindClose(IntPtr handle);
    static bool DriveCloudTag(uint tag)
    {
        return (tag & 0xFFFF0FFFu) == 0x9000001Au;
    }

    static bool IncludeDriveItem(FileSystemInfo item)
    {
        var attr = item.Attributes;
        if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0)
            return false;
        if ((attr & FileAttributes.ReparsePoint) == 0)
            return true;
        DriveFileData data;
        var handle = FindFirstFileW(item.FullName, out data);
        if (handle == new IntPtr(-1))
            return false;
        try
        {
            return DriveCloudTag(data.Tag);
        }
        finally
        {
            FindClose(handle);
        }
    }

    sealed class DriveMatches
    {
        internal readonly List<Entry> Videos = new List<Entry>();
        internal int Skipped;
        internal bool Limited;
    }

    async Task CheckDriveSearch(string root, string file, string second, string tenth)
    {
        var rule = Json("{\"type\":3,\"key\":\"MDrive\",\"api\":\"csp_MyDriveGuard\",\"searchable\":0}");
        if (Scan(DefaultAddress, new[] { rule }.ToList()).DriveSearch)
            throw new IOException("忽略订阅搜索开关");
        if (DriveCloudTag(0xa0000003u) || DriveCloudTag(0xa000000cu) || !DriveCloudTag(0x9000301au))
            throw new IOException("重解析点分类错误");
        var search = Find<Button>("search");
        var before = recent.Count;
        if (Find<Button>("auto").IsVisible)
            throw new IOException("本机目录不应提供网络换源");
        var priorIndex = indexRequest;
        query.Text = "测试 目录";
        search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (!InDriveSearch || sub.Category != DriveSection || list.Count != 3 || list[0].LocalFile != file || list[1].LocalFile != second || list[2].LocalFile != tenth || Find<StackPanel>("pager").IsVisible || Find<StackPanel>("shortcuts").Children.OfType<Button>().Any())
            throw new IOException("目录检索、顺序或本机隔离失败");
        rows.UpdateLayout();
        Capture(w, "drive-search.png");
        rows.SelectedItem = list[1];
        await Watch(list[1], true);
        if (rows.SelectedItem != list[1] || activeDeck != null || !InDriveSearch)
            throw new IOException("本地检索播放后位置丢失");
        await driveSlot.WaitAsync();
        try
        {
            query.Text = "样片 01";
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var first = subscriptionSearch.Token;
            query.Text = "样片 10";
            search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!first.IsCancellationRequested)
                throw new IOException("未取消旧查询");
        }
        finally
        {
            driveSlot.Release();
        }

        await WaitShelf();
        if (list.Single().LocalFile != tenth || recent.Count != before || indexRequest != priorIndex)
            throw new IOException("本机搜索被旧结果覆盖或触发网络检索");
        Back();
        await WaitShelf();
        if (!InDrive || driveFolder != root)
            throw new IOException("未返回目录");
        sub = new Source
        {
            Category = "all",
            Name = "样片",
            Url = "样片"
        };
        Filter();
        Adjust();
        var tab = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, "我的云盘"));
        tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (!InDriveSearch || list.Count != 3 || list.Any(x => x.LocalFile == null))
            throw new IOException("统一搜索未显示本机结果");
        Back();
        await WaitShelf();
        Log("PASS 云盘跨目录检索、自然排序、播放队列、取消、统一检索入口与本机隔离");
    }

    static readonly SemaphoreSlim driveSlot = new SemaphoreSlim(1, 1);
    static DriveMatches FindDriveVideos(string root, string term, CancellationToken stop)
    {
        var result = new DriveMatches();
        var todo = new Queue<DirectoryInfo>();
        var top = new DirectoryInfo(root);
        string prefix = top.FullName.TrimEnd('\\') + "\\";
        todo.Enqueue(top);
        string word = Canon(term);
        int entries = 0;
        while (todo.Count != 0)
        {
            stop.ThrowIfCancellationRequested();
            var dir = todo.Dequeue();
            try
            {
                foreach (var item in dir.EnumerateFileSystemInfos())
                {
                    stop.ThrowIfCancellationRequested();
                    if (++entries > 30000 || result.Videos.Count >= 1000)
                    {
                        result.Limited = true;
                        return result;
                    }

                    if (!IncludeDriveItem(item))
                        continue;
                    if (item is DirectoryInfo)
                    {
                        todo.Enqueue((DirectoryInfo)item);
                        continue;
                    }

                    if (!videoTypes.Contains(item.Extension))
                        continue;
                    string relative = item.FullName.Substring(prefix.Length);
                    if (!Canon(relative).Contains(word))
                        continue;
                    var video = DriveVideo((FileInfo)item);
                    var folder = Path.GetDirectoryName(relative);
                    if (!String.IsNullOrEmpty(folder))
                        video.Detail = folder + "   ·   " + video.Detail;
                    result.Videos.Add(video);
                }
            }
            catch (UnauthorizedAccessException)
            {
                if (dir == top)
                    throw;
                result.Skipped++;
            }
            catch (IOException)
            {
                if (dir == top)
                    throw;
                result.Skipped++;
            }
        }

        return result;
    }

    static async Task<DriveMatches> ScanDrive(string root, string term, CancellationToken stop)
    {
        await driveSlot.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => FindDriveVideos(root, term, stop), stop).ConfigureAwait(false);
        }
        finally
        {
            driveSlot.Release();
        }
    }

    async Task SearchDrive(Source src, int id)
    {
        string root = driveRoot;
        if (!CanSearchDrive)
        {
            loading = false;
            status.Text = "请先在「我的云盘」选择视频目录。";
            Filter();
            return;
        }

        status.Text = "正在本机搜索已选目录和子目录…";
        using (var batch = new CancellationTokenSource())
        {
            subscriptionSearch = batch;
            try
            {
                var pending = ScanDrive(root, src.Url, batch.Token);
                if (await Task.WhenAny(pending, Task.Delay(12000, batch.Token)) != pending)
                {
                    if (id == version)
                        status.Text = "读取目录超时，请检查映射盘连接或选择更小的目录。";
                    return;
                }

                var hits = await pending;
                if (id != version || driveRoot != root || batch.IsCancellationRequested)
                    return;
                list = hits.Videos.OrderBy(x => x.LocalFile, driveOrder).ToList();
                status.Text = (list.Count == 0 ? "未找到本机视频" : "我的云盘   ·   " + list.Count + " 个视频") + (hits.Limited ? "   ·   仅显示部分结果，请缩小目录" : "") + (hits.Skipped > 0 ? "   ·   " + hits.Skipped + " 个目录不可访问" : "") + "   ·   仅本机检索";
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                if (id == version)
                    status.Text = "无法搜索目录，请检查连接和读取权限。";
            }
            finally
            {
                if (subscriptionSearch == batch)
                    subscriptionSearch = null;
                batch.Cancel();
                if (id == version)
                {
                    loading = false;
                    Filter();
                }
            }
        }
    }
}
