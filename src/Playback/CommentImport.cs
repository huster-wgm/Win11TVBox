using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    static Entry CommentLink(string link)
    {
        link = (link ?? "").Trim();
        Uri uri;
        if (link.Length > 2048 || !Uri.TryCreate(link, UriKind.Absolute, out uri) || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo != "" || !Regex.IsMatch(uri.Host, @"^(www\.|m\.)?bilibili\.com$"))
            return null;
        var ep = AddressEntry(link, false);
        return ep != null && ep.BV != null ? ep : null;
    }

    static async Task<byte[]> LinkedComments(Entry ep, CancellationToken token)
    {
        var data = Json(Encoding.UTF8.GetString(await TV.Get(api + "x/web-interface/view?bvid=" + ep.BV, desktop, token)));
        var video = Field(data, "data");
        if (Read(data, "code") != "0" || video == null || Read(video, "bvid") != ep.BV)
            throw new IOException();
        var page = Items(video, "pages").Single(p => Read(p, "page") == ep.Part);
        var cid = Read(page, "cid");
        if (!Regex.IsMatch(cid ?? "", @"\A[1-9][0-9]{0,18}\z"))
            throw new IOException();
        return await TV.Get(api + "x/v1/dm/list.so?oid=" + cid, desktop, token);
    }

    static Task<byte[]> LocalComments(string path, CancellationToken token)
    {
        return Task.Run(() =>
        {
            if (!Regex.IsMatch(path, @"^[A-Za-z]:\\") || !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException();
            using (var file = File.OpenRead(path))
            {
                if (file.Length < 1 || file.Length > 3000000)
                    throw new IOException();
                var bytes = new byte[(int)file.Length];
                for (int offset = 0; offset < bytes.Length;)
                {
                    token.ThrowIfCancellationRequested();
                    int n = file.Read(bytes, offset, bytes.Length - offset);
                    if (n == 0)
                        throw new EndOfStreamException();
                    offset += n;
                }

                return bytes;
            }
        }, token);
    }

    partial class Deck
    {
        Button commentSources;
        ContextMenu imports;
        MenuItem removeComments;
        void SetupCommentSources()
        {
            commentSources = Get<Button>("commentSources");
            imports = new ContextMenu
            {
                PlacementTarget = commentSources,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            var file = new MenuItem
            {
                Header = "导入本地弹幕 XML…"
            };
            var link = new MenuItem
            {
                Header = "使用剪贴板中的 B 站视频链接"
            };
            removeComments = new MenuItem
            {
                Header = "移除本集弹幕"
            };
            imports.Items.Add(file);
            imports.Items.Add(link);
            imports.Items.Add(removeComments);
            commentSources.Click += (s, e) => ShowImports();
            file.Click += async (s, e) =>
            {
                int run = generation;
                try
                {
                    var picker = new Microsoft.Win32.OpenFileDialog
                    {
                        Filter = "B 站弹幕 XML|*.xml",
                        CheckFileExists = true,
                        Multiselect = false
                    };
                    if (picker.ShowDialog(win) == true && !closed && run == generation)
                        await ImportComments(t => LocalComments(picker.FileName, t), "本地 XML");
                }
                catch
                {
                    if (!closed && run == generation)
                        ImportError("文件读取失败");
                }
            };
            link.Click += async (s, e) =>
            {
                try
                {
                    var ep = CommentLink(Clipboard.GetText());
                    if (ep == null)
                    {
                        ImportError("请复制 B 站 BV 视频的完整 HTTPS 链接");
                        return;
                    }

                    await ImportComments(t => LinkedComments(ep, t), "B 站 P" + ep.Part);
                }
                catch
                {
                    ImportError("剪贴板不可用");
                }
            };
            removeComments.Click += (s, e) =>
            {
                if (!closed && commentId == null && commentTrack && commentSources.IsEnabled)
                {
                    Send("sub-remove");
                    ClearComments();
                    commentSources.Visibility = Visibility.Visible;
                }
            };
            ResetImport();
        }

        void ResetImport()
        {
            imports.IsOpen = false;
            commentSources.Visibility = Visibility.Collapsed;
            commentSources.IsEnabled = true;
            commentSources.Content = "弹幕源 ▾";
            commentSources.ToolTip = "导入本集弹幕，切集或换源后清除 (D)";
        }

        void ShowImports()
        {
            if (closed || commentSources.Visibility != Visibility.Visible || !commentSources.IsEnabled)
                return;
            removeComments.IsEnabled = commentTrack;
            imports.IsOpen = true;
        }

        void ImportError(string message)
        {
            if (!commentTrack)
                comments.Visibility = Visibility.Collapsed;
            commentSources.Content = "导入失败 ▾";
            commentSources.ToolTip = message;
        }

        async Task ImportComments(Func<CancellationToken, Task<byte[]>> read, string label)
        {
            if (closed || commentSources.Visibility != Visibility.Visible || !commentSources.IsEnabled || !DecoderActive)
                return;
            int run = generation;
            commentSources.IsEnabled = false;
            commentSources.Content = "加载中…";
            using (var cancel = new CancellationTokenSource(12000))
            {
                pendingComments = cancel;
                try
                {
                    var bytes = await read(cancel.Token);
                    var ass = await Task.Run(() => BiliComments(bytes, cancel.Token), cancel.Token);
                    cancel.Token.ThrowIfCancellationRequested();
                    if (closed || generation != run || pendingComments != cancel)
                        return;
                    if (ass == null)
                        throw new InvalidDataException();
                    if (commentTrack)
                        Send("sub-remove");
                    commentTrack = false;
                    comments.Visibility = Visibility.Visible;
                    CommentState("弹幕 …", "加载中");
                    SetTrack(ass, "导入弹幕");
                    wantComments = true;
                    Send("set", "sub-visibility", true);
                    commentSources.Content = label + " ▾";
                    commentSources.ToolTip = "仅本集有效，点击更换或移除";
                }
                catch
                {
                    if (!closed && generation == run && pendingComments == cancel)
                    {
                        commentSources.IsEnabled = true;
                        ImportError("请检查 XML 格式和大小（最多 3 MB），或确认 B 站分集有公开弹幕");
                    }
                }
                finally
                {
                    if (pendingComments == cancel)
                        pendingComments = null;
                }
            }
        }

        public async Task VerifyImported()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N") + ".xml");
            var bytes = Encoding.UTF8.GetBytes("<i>" + String.Concat(Enumerable.Range(0, 150).Select(i => "<d p=\"" + i + ",1,25,16777215\">测试弹幕</d>")) + "</i>");
            try
            {
                File.WriteAllBytes(path, bytes);
                await ImportComments(t => LocalComments(path, t), "本地 XML");
                await WaitFor(() => Equals(comments.Content, "弹幕 开") && CommentProperty("sub-text").Contains("测试弹幕"), 8000, "本地弹幕");
                AssertEmbedded();
                ToggleComments();
                await WaitFor(() => CommentProperty("sub-visibility") == "no", 3000, "隐藏");
                ToggleComments();
                var before = pos;
                await ImportComments(t => Task.FromResult(Encoding.UTF8.GetBytes("<!DOCTYPE i><i/>")), "异常");
                await WaitFor(() => commentSources.IsEnabled && commentTrack && pos > before + .3 && CommentProperty("sub-text").Contains("测试弹幕"), 5000, "损坏文件隔离");
                Log("PASS 本地弹幕、开关、损坏导入保留原弹幕");
                var ep = CommentLink("https://www.bilibili.com/video/BV1GJ411x7h7/?p=1");
                await ImportComments(t => LinkedComments(ep, t), "B 站 P1");
                await WaitFor(() => Equals(comments.Content, "弹幕 开") && commentSources.IsEnabled && CommentProperty("sub-text") != "" && !CommentProperty("sub-text").Contains("测试弹幕"), 15000, "指定分集弹幕");
                Log("PASS 指定 BV 分集替换弹幕");
                var late = new TaskCompletionSource<byte[]>();
                var request = ImportComments(t => late.Task, "过期");
                await Switch(1);
                late.SetResult(bytes);
                await request;
                if (current != 1 || !DecoderActive || commentTrack || wantComments || pendingComments != null || comments.IsVisible || !commentSources.IsEnabled)
                    throw new IOException("切集状态错误");
                AssertEmbedded();
                Log("PASS 原窗切集清除弹幕并丢弃迟到请求");
                await ImportComments(t => LocalComments(path, t), "本地 XML");
                await WaitFor(() => commentSources.IsEnabled && CommentProperty("sub-text").Contains("测试弹幕"), 5000, "重新导入");
                removeComments.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await WaitFor(() => !commentTrack && CommentProperty("sub-text") == "", 4000, "移除");
                late = new TaskCompletionSource<byte[]>();
                request = ImportComments(t => late.Task, "过期");
                Close();
                late.SetResult(bytes);
                await request;
                if (engine != null || pendingComments != null || commentTrack)
                    throw new IOException("关闭后弹幕未释放");
                Log("PASS 移除与关闭时取消弹幕");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    async Task CheckImportedComments()
    {
        if (CommentLink("https://example.org/video/BV1GJ411x7h7") != null || CommentLink("https://www.bilibili.com/video/BV1GJ411x7h7?p=2").Part != "2")
            throw new IOException("链接检查失败");
        // Exercise the real subtitle track without depending on a third-party video host.
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "WinTVBox-" + Guid.NewGuid().ToString("N")));
        var files = new[]
        {
            Path.Combine(dir.FullName, "1.y4m"),
            Path.Combine(dir.FullName, "2.y4m")
        };
        try
        {
            foreach (var file in files)
                WriteTestVideo(file);
            var deck = new Deck(this, LocalSelection(files), true);
            try
            {
                await deck.Start(false);
                await deck.VerifyImported();
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            foreach (var file in files)
                File.Delete(file);
            dir.Delete();
        }
    }
}
