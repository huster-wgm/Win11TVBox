using System;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string desktop = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36";
    const string api = "https://api.bilibili.com/";
    static IEnumerable<D> Items(D obj, string key)
    {
        return obj.ContainsKey(key) && obj[key] is System.Collections.IEnumerable ? ((System.Collections.IEnumerable)obj[key]).OfType<D>() : Enumerable.Empty<D>();
    }

    static async Task<D> Request(string path, string field)
    {
        var obj = Json(Encoding.UTF8.GetString(await Get(api + path, desktop)));
        if (Read(obj, "code") != "0" || !obj.ContainsKey(field) || !(obj[field] is D))
            throw new Exception("哔哩哔哩：" + Read(obj, "message", "暂时无法读取"));
        return (D)obj[field];
    }

    void AddVod(List<D> sites, bool force)
    {
        var s = new List<Source>();
        foreach (var k in new[]
        {
            "2电影",
            "5电视剧",
            "3纪录片",
            "4国创",
            "1番剧",
            "7综艺"
        }

        )
            s.Add(new Source { Name = "B 站", Section = k.Substring(1), Category = "pg", Url = k.Substring(0, 1) });
        foreach (var topic in sites.Select(BiliSource).Where(x => x != null))
        {
            topic.RefreshTopic = force && topic.Url != null;
            s.Add(topic);
        }

        s.AddRange(sources.OrderBy(x => x.Category == null ? 1 : 0));
        sources = s;
    }

    static string Cover(string url)
    {
        url = Regex.Replace(url, @"^(http:)?//", "https://");
        return Regex.IsMatch(url, @"^https://i\d+\.hdslb\.com/") ? url + "@180w_108h_1c.jpg" : null;
    }

    static async Task<List<Entry>> Catalog(Source src, int p)
    {
        if (src.Category == "pg")
        {
            var data = await Request("pgc/season/index/result?season_type=" + src.Url + "&order=2&sort=0&page=" + p + "&pagesize=20&type=1", "data");
            return Items(data, "list").Select(x => new Entry { Title = Read(x, "title"), Label = "片单", Season = Read(x, "season_id"), Image = Cover(Read(x, "cover")), Detail = Read(x, "index_show") + "   " + Read(x, "badge") + "   " + Read(x, "subTitle") + "   " + Read(x, "order") }).ToList();
        }

        if (src.Category == "bv")
            return await TopicPage(src, () => Get(src.Url, desktop));
        return await BiliSearch(src, p, System.Threading.CancellationToken.None);
    }

    static async Task<List<Entry>> Episodes(Entry e, bool collection = false)
    {
        if (e.Season != null)
        {
            string parameter = e.Season.StartsWith("ep") ? "ep_id=" + Uri.EscapeDataString(e.Season.Substring(2)) : "season_id=" + Uri.EscapeDataString(e.Season);
            var season = await Request("pgc/view/web/season?" + parameter, "result");
            return Items(season, "episodes").Where(x => Regex.IsMatch(Read(x, "id"), "^[0-9]+$")).Select(x => new Entry { Label = "正片", Number = Read(x, "title"), Title = Read(x, "title") + "   " + Read(x, "long_title"), Detail = e.Title + "   " + Read(x, "badge"), EP = Read(x, "id"), Cid = Read(x, "cid"), UA = desktop, Image = Cover(Read(x, "cover")) }).ToList();
        }

        var video = await Request("x/web-interface/view?bvid=" + e.BV, "data");
        var parts = Items(video, "pages").Select(x => new Entry { Label = "分集", Number = "P" + Read(x, "page"), Title = "P" + Read(x, "page") + "   " + Read(x, "part"), Detail = e.Title, BV = e.BV, Cid = Read(x, "cid"), Part = Read(x, "page"), UA = desktop }).ToList();
        if (collection && parts.Count > 0)
            parts.AddRange(BiliCollection(video, e.BV));
        return parts;
    }

    static List<string> BiliLines(D data)
    {
        var links = Items(data, "durl").ToList();
        if (links.Count != 1 || !Media(Read(links[0], "url")) || data.ContainsKey("is_preview") && SiteFlag(data, "is_preview") == "1")
            throw new Exception("请在官网查看播放权限");
        var main = new Uri(Read(links[0], "url"));
        var urls = new List<string>
        {
            main.OriginalString
        };
        object backups;
        if (links[0].TryGetValue("backup_url", out backups) && backups is System.Collections.IEnumerable && !(backups is string))
        {
            var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                main.IdnHost
            };
            foreach (var url in ((System.Collections.IEnumerable)backups).OfType<string>().Take(8))
            {
                if (!BiliCdn(url))
                    continue;
                var uri = new Uri(url);
                if (uri.AbsolutePath.EndsWith("/") || uri.Segments.Last() != main.Segments.Last() || !hosts.Add(uri.IdnHost))
                    continue;
                urls.Add(url);
                if (urls.Count == 3)
                    break;
            }
        }

        return urls;
    }

    static async Task<List<string>> BiliUrls(Entry e)
    {
        var data = await Request((e.EP != null ? "pgc/player/web/playurl?ep_id=" + e.EP : "x/player/playurl?bvid=" + e.BV + "&cid=" + Uri.EscapeDataString(e.Cid)) + "&qn=64&fnval=0", e.EP != null ? "result" : "data");
        return BiliLines(data);
    }

    partial class Deck
    {
        readonly HashSet<string> biliHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string biliHost;
        Entry biliPart;
        List<string> biliLinks;
        DateTime biliUntil;
        int biliRequests;
        bool HasBiliBackup(Entry part)
        {
            return biliPart == part && biliLinks != null && DateTime.UtcNow < biliUntil && biliLinks.Skip(1).Any(link => !biliHosts.Contains(new Uri(link).IdnHost));
        }

        async Task PlayBili(Entry ep, Func<bool> restored)
        {
            if (biliHost == null && engine != null)
            {
                Stop();
                clock.Text = "正在读取分集…";
            }

            bool recovering = biliHost != null;
            if (recovering && tv.autoSwitch && HasBiliBackup(ep))
            {
                if (testingDeck)
                    Log("B 站复用本集备用地址");
                if (await TryBiliLinks(ep, biliLinks, true, restored))
                    return;
            }

            if (closed || recovering && !tv.autoSwitch || restored != null && restored())
                throw new OperationCanceledException();
            biliRequests++;
            var links = await BiliUrls(ep);
            if (closed || recovering && !tv.autoSwitch || restored != null && restored())
                throw new OperationCanceledException();
            biliLinks = links;
            biliPart = ep;
            biliUntil = DateTime.UtcNow.AddSeconds(60);
            if (!await TryBiliLinks(ep, links, false, restored))
                throw new System.IO.IOException("B 站本集暂无其他可用线路");
        }

        async Task<bool> TryBiliLinks(Entry ep, List<string> links, bool cached, Func<bool> restored)
        {
            var ordered = cached ? links.Skip(1) : links.OrderBy(x => biliHost != null && x == links[0]);
            foreach (string link in ordered.Take(tv.autoSwitch ? 3 : 1))
            {
                if (closed || biliHost != null && !tv.autoSwitch || restored != null && restored())
                    throw new OperationCanceledException();
                if (cached && DateTime.UtcNow >= biliUntil)
                    break;
                string host = new Uri(link).IdnHost;
                if (!biliHosts.Add(host))
                    continue;
                try
                {
                    if (testingDeck)
                        Log("B 站" + (link == links[0] ? "首选" : "备用") + "线路 " + host);
                    await LoadTrack(ep, link);
                    biliHost = host;
                    return true;
                }
                catch (Exception)
                {
                    if (closed || !tv.autoSwitch)
                        throw;
                    generation++;
                    Stop();
                    clock.Text = "正在切换同集线路…";
                }
            }

            return false;
        }

        public async Task VerifyBiliRecovery()
        {
            var currentPart = queue[current];
            string host = biliHost;
            double before = pos;
            if (!testingDeck || before < 5 || !CanRecover())
                throw new Exception("B 站续播起点无效");
            tv.autoSwitch = false;
            try
            {
                await Recover(true);
                if (recoveries != 0 || biliHost != host || biliHosts.Count != 1)
                    throw new Exception("关闭自动换源时仍换线");
            }
            finally
            {
                tv.autoSwitch = true;
            }

            int requests = biliRequests;
            var until = biliUntil;
            biliUntil = DateTime.UtcNow.AddSeconds(-1);
            if (HasBiliBackup(currentPart))
                throw new Exception("过期备线仍可复用");
            biliUntil = until;
            bool cached = HasBiliBackup(currentPart);
            if (HasBiliBackup(new Entry { Cid = currentPart.Cid }))
                throw new Exception("备线跨队列复用");
            await Recover(true);
            if (queue[current] != currentPart || host == biliHost || !DecoderActive)
                throw new Exception("B 站换线失败 " + clock.Text);
            if (cached && biliRequests == requests)
                Log("PASS B 站中断后复用备用地址，未重复请求播放接口");
            await WaitFor(() => Math.Abs(pos - before) < 3, 15000, "B 站恢复进度");
            double resumed = pos;
            await WaitFor(() => pos > resumed + .8 && pos < before + 6, 10000, "B 站继续播放");
            AssertEmbedded();
            Log("PASS B 站关闭换源保护、同集换线 " + host + " -> " + biliHost + " " + Stamp(before) + " -> " + Stamp(pos));
        }
    }

    async Task CheckBiliBackup()
    {
        var data = Json(@"{'durl':[{'url':'https://a.bilivideo.com/item.mp4','backup_url':[
   'https://a.bilivideo.com/item.mp4?again','https://b.bilivideo.com/other.mp4','http://b.bilivideo.com/item.mp4',
   'https://b.bilivideo.com.example.org/item.mp4','https://b.bilivideo.com/item.mp4','https://c.bilivideo.com/item.mp4']}] }");
        if (!BiliLines(data).Select(x => new Uri(x).Host[0]).SequenceEqual("abc"))
            throw new Exception("备用地址过滤错误");
        var edge = Json(@"{'durl':[{'url':'https://a.bilivideo.com/item.mp4','backup_url':[
   'https://b.edge.mountaintoys.cn:4433/item.mp4','https://c.bilivideo.cn/item.mp4#bad',
   'https://d.yirujs.com/other.mp4','https://e.edge.mountaintoys.cn:4483/item.mp4','https://f.bilivideo.cn/item.mp4']}] }");
        if (!BiliLines(edge).Select(x => new Uri(x).Host[0]).SequenceEqual("aef"))
            throw new Exception("备用 CDN 地址范围错误");
        data["is_preview"] = true;
        bool denied = false;
        try
        {
            BiliLines(data);
        }
        catch (Exception)
        {
            denied = true;
        }

        if (!denied)
            throw new Exception("未排除试看");
        Log("PASS B 站备用地址排序、域名、文件、重复与试看隔离");
        var saved = list;
        var auto = autoSwitch;
        try
        {
            autoSwitch = true;
            list = await Episodes(new Entry { BV = "BV1xc411N7mT", Title = "B 站同集换线" });
            var deck = new Deck(this, list[0], true);
            try
            {
                await deck.Start(true);
                await deck.VerifyBiliRecovery();
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = saved;
            autoSwitch = auto;
        }
    }

    Source sub;
    List<Entry> parent;
    string oldFilter;
    void Adjust()
    {
        Find<Button>("back").Visibility = (sub != null || parent != null || InDrive && driveFolder != driveRoot) ? Visibility.Visible : Visibility.Collapsed;
        var current = sub ?? section;
        bool paged = (!InMusic || InMusicQuery) && !InDrive && !InDriveSearch && !InIndex && current != null && current.Url != GuideRoot && current.Category != null && current.Category != "bv" && (current.Category != "catalog" || Pd(current.Site) || Listening(current.Site) || IsMdd(current.Site) || Wasu(current.Site)) && !(current.Category == "lib" && current.Url == "0");
        Find<StackPanel>("pager").Visibility = parent == null && paged ? Visibility.Visible : Visibility.Collapsed;
    }

    void Back()
    {
        if (InDrive)
        {
            DriveUp();
            return;
        }

        if (parent == null)
        {
            if (RestoreShelf())
                return;
            sub = null;
            ShowList(sectionPage);
            return;
        }

        ++playing;
        if (sub == null || !sub.Searching || !OnResults && sub.Section != CzSection)
            ++version;
        list = parent;
        parent = null;
        loading = OnResults && sub.Searching;
        query.Text = oldFilter;
        Filter();
        Adjust();
        if (OnResults)
        {
            RestoreSearchPick(sub.SearchPick);
            if (rows.SelectedItem != null)
                rows.ScrollIntoView(rows.SelectedItem);
        }

        if (InIndex && sub.IndexSelected != null && list.Contains(sub.IndexSelected))
        {
            rows.SelectedItem = sub.IndexSelected;
            rows.UpdateLayout();
            var scroll = ResultsScroll(rows);
            if (scroll != null)
                scroll.ScrollToVerticalOffset(sub.IndexOffset);
        }

        Find<TextBlock>("heading").Text = (sub ?? section).Caption;
        status.Text = OnResults && sub.SearchSummary != null ? sub.SearchSummary : InIndex ? CzHint : InMusic ? MusicHint : CloudResults ? "选择节目查看资源链接" : "选择节目查看分集";
        if (sub != null && sub.Section == ZPanSection && sub.PanAlternative != null)
            Find<TextBlock>("heading").Text = sub.Caption + "   ·   JPan";
    }
}
