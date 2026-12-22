using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

partial class TV
{
    // Called only for paths returned by the Windows file picker.
    static Entry LocalSelection(string[] files)
    {
        var entries = files.Distinct(StringComparer.OrdinalIgnoreCase).Select(path =>
        {
            if (!Path.IsPathRooted(path) || !videoTypes.Contains(Path.GetExtension(path)) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
                throw new IOException("请选择视频文件");
            return new Entry
            {
                Title = Path.GetFileName(path),
                Label = "本地视频",
                LocalFile = Path.GetFullPath(path),
                Detail = Path.GetExtension(path).Substring(1).ToUpperInvariant() + "   ·   本地视频"
            };
        }).ToArray();
        foreach (var entry in entries)
            entry.DirectParts = entries;
        return entries.FirstOrDefault();
    }

    static Entry PickVideoFiles(System.Windows.Window owner)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择一个或多个视频",
            Multiselect = true,
            CheckFileExists = true,
            RestoreDirectory = true,
            Filter = "视频文件|" + String.Join(";", videoTypes.OrderBy(ext => ext).Select(ext => "*" + ext))
        };
        return picker.ShowDialog(owner) == true ? LocalSelection(picker.FileNames) : null;
    }

    async Task CheckLocalWebm()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinTVBox-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "样片 # 01.WebM");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllBytes(file, await HeaderSample(true));
            if (LocalSelection(new[] { file }).LocalFile != file || AddressEntry(file, false) != null)
                throw new IOException("本地文件选择与外部推送未隔离");
            var second = Path.Combine(root, "另一段.y4m");
            try
            {
                WriteTestVideo(second);
                var first = LocalSelection(new[] { file, file, second });
                if (first.DirectParts.Length != 2 || first.DirectParts[1].LocalFile != second || first.DirectInput || first.Url != null)
                    throw new IOException("本地文件队列错误");
                var deck = new Deck(this, first, true);
                try
                {
                    await deck.Start(true);
                    await deck.VerifyDirectNext();
                }
                finally
                {
                    deck.Close();
                }

                if (activeDeck != null)
                    throw new IOException("本地片单污染目录");
                Log("PASS 本地多选去重、WebM 切换 Y4M 和原窗返回");
            }
            finally
            {
                File.Delete(second);
            }
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(root);
        }
    }
}
