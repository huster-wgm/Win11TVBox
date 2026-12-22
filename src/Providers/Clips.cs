using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string ClipKey = "bili-popular-clips", ClipLabel = "短视频 · B 站";
    static bool Clips(Catalog site)
    {
        return site != null && site.Key == ClipKey;
    }

    bool InClips
    {
        get
        {
            return section != null && sub == null && Clips(section.Site);
        }
    }

    static bool ClipAlternative(D site, string address)
    {
        return ConfigName(address) == "饭太硬" && Read(site, "type") == "3" && Read(site, "key") == "爱刷" && (Read(site, "api") == "csp_SsspGuard" || Read(site, "api") == "csp_Sssp");
    }

    static async Task<List<Entry>> ClipPage(Source src, int page)
    {
        string key = "popular-" + page;
        var cached = RecallWeb(src.Site, key);
        if (cached != null)
            return cached;
        var data = await Request("x/web-interface/popular?ps=50&pn=" + page, "data");
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var item in Items(data, "list"))
        {
            string bv = Read(item, "bvid"), cid = Read(item, "cid"), title = RoomText(Read(item, "title"));
            int seconds;
            if (!Regex.IsMatch(bv, @"\ABV[0-9a-zA-Z]{10}\z") || !Regex.IsMatch(cid, @"\A[1-9]\d{0,18}\z") || title == "" || Read(item, "videos") != "1" || !Int32.TryParse(Read(item, "duration"), out seconds) || seconds < 1 || seconds > 180 || !seen.Add(bv))
                continue;
            rows.Add(new Entry { Site = src.Site, Title = title, BV = bv, Cid = cid, Label = "短视频", Image = Cover(Read(item, "pic")), Number = TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"), Detail = RoomText(Read(Field(item, "owner"), "name")), LastPage = Read(data, "no_more") == "True" ? page : page + 1 });
        }

        return SaveWeb(src.Site, key, rows);
    }

    partial class Deck
    {
        int nextClipPage;
        bool autoClipPage;
        void ShowClipOptions(WrapPanel strip)
        {
            bool more = nextClipPage > 0;
            skip.IsEnabled = current + 1 < queue.Length || more;
            skip.ToolTip = more && current + 1 == queue.Length ? "播放下一页首条" : "下一条";
            if (!more)
                return;
            var toggle = new Button
            {
                ToolTip = "本次播放有效。播完末条时加载下一页，保留最近 200 条。"
            };
            Action refresh = () =>
            {
                toggle.Content = autoClipPage ? "跨页连播  开" : "跨页连播  关";
                toggle.Background = autoClipPage ? tv.selected : tv.clear;
            };
            toggle.Click += (s, e) =>
            {
                if (!changing)
                {
                    autoClipPage = !autoClipPage;
                    refresh();
                }
            };
            refresh();
            strip.Visibility = Visibility.Visible;
            strip.Children.Add(toggle);
        }

        async Task AdvanceClipPage()
        {
            if (closed || changing || nextClipPage < 1 || current + 1 != queue.Length)
                return;
            changing = true;
            skip.IsEnabled = false;
            clock.Text = "正在加载下一页…";
            try
            {
                var next = await ClipPage(tv.section, nextClipPage);
                if (closed)
                    return;
                var seen = new HashSet<string>(queue.Select(x => x.BV));
                var added = next.Where(x => seen.Add(x.BV)).ToArray();
                if (added.Length == 0)
                {
                    nextClipPage = 0;
                    clock.Text = "没有更多短视频";
                    return;
                }

                nextClipPage = HasNextPage(next, nextClipPage) ? nextClipPage + 1 : 0;
                var retained = queue.Skip(Math.Max(0, queue.Length + added.Length - 200)).ToArray();
                queue = pool = retained.Concat(added).ToArray();
                current = retained.Length;
                episodes.ItemsSource = queue;
                episodes.SelectedIndex = current;
                episodes.ScrollIntoView(queue[current]);
                Get<TextBlock>("queueTitle").Text = "播放列表  ·  " + queue.Length;
            }
            catch (Exception)
            {
                if (!closed)
                    clock.Text = "加载失败，点下一条重试";
                return;
            }
            finally
            {
                changing = false;
                if (!closed)
                    ShowDirectRoutes();
            }

            await Next();
        }

        public async Task VerifyClipPage(bool filtered)
        {
            if (filtered)
            {
                if (nextClipPage != 0 || autoClipPage)
                    throw new IOException("短视频筛选队列仍允许跨页");
                return;
            }

            if (nextClipPage != tv.page + 1 || autoClipPage || current != queue.Length - 1 || !skip.IsEnabled || length < 4)
                throw new IOException("短视频末条或翻页状态错误");
            int size = queue.Length;
            var last = queue[current];
            ShowQueue();
            Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ShowQueue();
            if (!autoClipPage)
                throw new IOException("未开启跨页连播");
            Send("seek", length - 2, "absolute");
            await WaitFor(() => !changing && current == size && width > 0 && pos > .5, 42000, "跨页连播");
            if (episodes.SelectedItem != queue[current] || commentId != queue[current].Cid || queue.Distinct().Count() != queue.Length || queue.Select(x => x.BV).Distinct().Count() != queue.Length || queue[current - 1] != last)
                throw new IOException("跨页队列、去重或弹幕错误");
            AssertEmbedded();
            Log("PASS 短视频跨页 " + size + " → " + queue.Length + " 条，首条出画 " + width + "x" + height + "，队列去重和弹幕更新");
        }
    }

    async Task CheckClipPage()
    {
        ChangeTab(true);
        nav.SelectedItem = sources.Single(x => Clips(x.Site));
        await WaitShelf();
        var first = list;
        var last = first.Last();
        query.Text = last.Title;
        Filter();
        var filtered = new Deck(this, last, true);
        try
        {
            await filtered.VerifyClipPage(true);
        }
        finally
        {
            filtered.Close();
        }

        query.Clear();
        Filter();
        rows.SelectedItem = last;
        var deck = new Deck(this, last, true);
        try
        {
            await deck.Start(true);
            await deck.VerifyClipPage(false);
        }
        finally
        {
            deck.Close();
        }

        if (list != first || page != 1 || rows.SelectedItem != last)
            throw new IOException("跨页后未保留原页和选中项");
        Log("PASS 筛选队列禁用跨页，跨页后返回原页和原选中项");
    }

    async Task CheckClips()
    {
        var sample = new D
        {
            {
                "key",
                "爱刷"
            },
            {
                "api",
                "csp_SsspGuard"
            },
            {
                "type",
                3
            }
        };
        var imports = Scan(DefaultAddress, new List<D> { sample, sample });
        if (imports.Resources.Count(Clips) != 1 || Scan("https://example.org/tv", new List<D> { sample }).Resources.Any(Clips))
            throw new IOException("短视频去重或订阅隔离失败");
        var provider = sources.Single(x => Clips(x.Site));
        if (provider.Site.Searchable || provider.Site.Changeable || Providers("测试", true).Any(x => Clips(x.Site)))
            throw new IOException("短视频误入全源检索");
        ChangeTab(true);
        nav.SelectedItem = provider;
        await WaitShelf();
        if (!Find<Button>("next").IsVisible || !Find<Button>("next").IsEnabled)
            throw new IOException("短视频翻页不可用");
        var first = list[0].BV;
        Log("短视频首页 " + list.Count + " 项");
        Find<Button>("next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (page != 2 || list[0].BV == first || list.Any(x => x.Cid == null || x.BV == null))
            throw new IOException("短视频翻页失败");
        Log("短视频第二页 " + list.Count + " 项");
        await Task.Delay(1200);
        Capture(w, "clips.png");
        query.Text = list[0].Title;
        Filter();
        if (rows.Items.Count == 0 || rows.Items.Count >= list.Count)
            throw new IOException("短视频筛选失败");
        query.Clear();
        Filter();
        var deck = new Deck(this, list[0], true);
        try
        {
            await deck.Start(true);
            await deck.VerifyBiliNext();
            await deck.VerifyClipEnd();
        }
        finally
        {
            deck.Close();
        }

        Log("PASS 短视频翻页、筛选、主窗口播放与切换下一条");
    }
}
