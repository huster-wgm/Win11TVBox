using System;
using System.Text;
using System.Net;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    async Task<List<Entry>> Load(Source src, int p)
    {
        if (src.Category == "catalogReplay" || src.Category == MusicQuery)
        {
            using (var batch = new System.Threading.CancellationTokenSource(12000))
            {
                subscriptionSearch = batch;
                try
                {
                    return src.Category == MusicQuery ? await SongPage(src, p, batch.Token) : await ReplayPage(src, p, batch.Token);
                }
                finally
                {
                    if (subscriptionSearch == batch)
                        subscriptionSearch = null;
                }
            }
        }

        if (src.Category == "clips")
            return await ClipPage(src, p);
        if (src.Category == "lesson")
            return await LessonPage(src, p);
        if (src.Category == "discover")
            return await DiscoverPage(src, p);
        if (src.Room != null)
            return await RoomPage(src, p);
        if (src.Category == "catalogCategory" && src.Site != null && src.Site.Key == "糯米")
        {
            var films = await NativePage(src, p);
            if (films.Count > 0)
                await RememberNmPage(src.Site, films);
            return films;
        }

        if (src.Category != null && src.Category.StartsWith("catalog"))
            return await NativePage(src, p);
        if (src.Category == "lib" && src.Url == "0" && p > 1)
            return new List<Entry>();
        if (src.Category == "lib" || src.Category == "libquery")
            return await LibPage(LibAddress(src, p));
        if (src.Category == "pg" || src.Category == "bv" || src.Category == "search")
            return await Catalog(src, p);
        if (src.Category == null)
        {
            using (var batch = new System.Threading.CancellationTokenSource(12000))
            {
                subscriptionSearch = batch;
                try
                {
                    return await ReadChannels(src, null, batch.Token);
                }
                catch (OperationCanceledException)
                {
                    throw new System.IO.IOException("直播列表读取超时，请重新加载。");
                }
                finally
                {
                    if (subscriptionSearch == batch)
                        subscriptionSearch = null;
                }
            }
        }

        return await RabbitPage(src, p);
    }

    static async Task<string> Resolve(Entry e)
    {
        if (e.Id == null)
            return e.Url;
        var html = Encoding.UTF8.GetString(await Get(home + "/play/" + Uri.EscapeDataString(e.Id)));
        var url = WebUtility.HtmlDecode(Regex.Match(html, "video-src=\"([^\"]+)").Groups[1].Value);
        if (!Media(url))
            throw new Exception("该节目没有可用的视频地址");
        return url;
    }

    Window w;
    ListBox nav, rows;
    TextBox query;
    TextBlock status;
    int page = 1, version, playing;
    List<Entry> list = new List<Entry>();
    T Find<T>(string n)
        where T : class
    {
        return (T)w.FindName(n);
    }

    bool bypassHome;
    async Task Refresh(bool force = false)
    {
        CancelSignals();
        ClearGzSearch();
        ClearVideoPage();
        w.Title = ConfigName(configUrl) + "  ·  WinTVBox";
        Find<Button>("settings").IsEnabled = false;
        Find<Button>("scope").IsEnabled = false;
        ClearChannelSearch();
        ResetIndex();
        recent.Clear();
        bypassHome = force;
        ++version;
        if (subscriptionSearch != null)
            subscriptionSearch.Cancel();
        loading = true;
        sub = null;
        parent = null;
        nav.ItemsSource = null;
        list = new List<Entry>();
        Filter();
        Find<Button>("reload").IsEnabled = false;
        status.Text = "正在读取片源配置…";
        try
        {
            await Config(force);
            if (force)
                ResetLibPages();
            ChangeTab(true);
        }
        catch (Exception ex)
        {
            loading = false;
            status.Text = "配置加载失败，请重试。" + ex.Message;
            Filter();
        }
        finally
        {
            Find<Button>("reload").IsEnabled = true;
            Find<Button>("settings").IsEnabled = true;
        }
    }

    async void ShowList(int p, bool refreshCategory = false, bool ballLanding = false)
    {
        CancelSignals();
        if (gzNames != null)
            gzNames.Cancel();
        CloseTopicPanel();
        ClearChannelSearch();
        int id = ++version;
        if (subscriptionSearch != null)
            subscriptionSearch.Cancel();
        var src = sub ?? section;
        if (src == null)
            return;
        if (sub == null)
            sectionPage = p;
        channelGroup = null;
        livePage = 0;
        loading = true;
        page = p;
        list = new List<Entry>();
        query.Clear();
        Filter();
        Find<TextBlock>("heading").Text = IsLive ? "直播  ·  " + src.Caption : InMusicQuery ? "歌曲  ·  " + src.Url : src.Caption;
        Adjust();
        Find<TextBlock>("page").Text = "第 " + p + " 页";
        Find<Button>("prev").IsEnabled = p > 1;
        Find<Button>("next").IsEnabled = false;
        if (InIndex)
        {
            if (hasCz && src.IndexVideos == null)
            {
                // A fresh query inside the index has no film page to inherit from the other tab.
                src.IndexVideos = new List<Entry>();
                await Task.WhenAll(SearchAll(src, 1, id), SearchIndex(src, id));
            }
            else
                await SearchIndex(src, id);
            return;
        }

        if (hasCz && src.Category == "all" && src.Section == null)
            StartIndex(src.Url);
        else if (indexCancel != null)
            ResetIndex();
        if (InDrive)
        {
            await ShowDrive(id);
            return;
        }

        if (InDriveSearch)
        {
            await SearchDrive(src, id);
            return;
        }

        if (src.Category == MacBrowse)
        {
            await LoadMacShelf(src, p, id);
            return;
        }

        if (InSeedShelf || src.Category == "all" && src.Section == SeedPosts)
        {
            await SearchSeed(src, p, id);
            return;
        }

        if (src.Category == "all" && ManualMode(src.Section))
        {
            await SearchManual(src, p, id);
            return;
        }

        if (src.Category == "all")
        {
            await SearchAll(src, p, id);
            return;
        }

        if (src.Category == "search")
        {
            await ShowBiliVideos(src, p, id);
            return;
        }

        bool homePage = src.Category == "catalog";
        var categoryKey = CategoryKey(src, p);
        if (categoryKey != null && !bypassHome)
        {
            bool fresh;
            var snapshot = CachedHome(src.Site, categoryKey, out fresh);
            if (snapshot != null)
            {
                loading = false;
                list = snapshot;
                Find<Button>("next").IsEnabled = HasNextPage(list, p);
                bool refresh = refreshCategory || !fresh;
                status.Text = refresh ? "本地分类片单   ·   正在后台更新" : "本地分类片单   ·   点击当前分类刷新";
                Filter();
                if (refresh)
                    await UpdateHome(src, id, p, categoryKey);
                return;
            }
        }

        if (homePage && p == 1 && !bypassHome && !Pd(src.Site) && !Music(src.Site) && !Listening(src.Site) && !IsMdd(src.Site) && !Wasu(src.Site))
        {
            bool fresh;
            var snapshot = CachedHome(src.Site, null, out fresh);
            if (snapshot != null)
            {
                loading = false;
                list = snapshot;
                ReadSections(src);
                Find<Button>("next").IsEnabled = HasNextPage(list, p);
                if (fresh)
                {
                    status.Text = "本地片单   ·   点击「刷新片源」可立即更新";
                    Filter();
                    return;
                }

                status.Text = "本地片单   ·   正在后台更新";
                Filter();
                await UpdateHome(src, id);
                return;
            }
        }

        bypassHome = false;
        status.Text = Music(src.Site) ? "正在读取一听音乐网…" : IsDiscovery(src.Site) ? "正在读取豆瓣片单…" : Listening(src.Site) ? "正在读取听友 FM 专辑…" : OnCatalog ? "正在读取" + src.Site.Name + "，可直接搜索片名…" : "正在获取列表…";
        try
        {
            var data = MacHome(src) ? await LoadFeedHome(src, p, id) : await Load(src, p);
            if (version != id || data == null)
                return;
            if (ballLanding && src.Room == BallLabel && src.RoomGroup == 0 && data.Count == 0 && src.BallScheduleRead != null && src.BallScheduleRead.Status == TaskStatus.RanToCompletion)
                data = UpcomingOnEntry(src, src.BallScheduleRead.Result, DateTime.UtcNow.AddHours(8));
            loading = false;
            list = data;
            if (categoryKey != null)
                RememberHome(src.Site, data, categoryKey);
            if (homePage && p == 1)
            {
                ReadSections(src);
                if (!Pd(src.Site) && !Music(src.Site) && !Listening(src.Site) && !IsMdd(src.Site) && !Wasu(src.Site))
                    RememberHome(src.Site, data);
            }

            Find<Button>("next").IsEnabled = Wasu(src.Site) ? src.MoreWasu : IsMdd(src.Site) ? src.MoreMdd : Lessons(src.Site) ? src.MoreLessons : Listening(src.Site) ? src.ListenMore : IsDiscovery(src.Site) ? data.Count >= PosterCount : HasNextPage(data, p);
            status.Text = InMusicQuery ? (data.Count == 0 ? "一听音乐网没有找到匹配的歌曲" : "一听音乐网   ·   单击歌曲试听，输入关键词筛选本页，回车重新搜索") : src.Site != null && src.Site.LineGroup != null ? src.Site.Name + "   ·   " + (src.Site.LineGroup == FyLabel ? "风云替代线路，按片名和年份匹配换源" : "多线片库") : Clips(src.Site) ? "B 站热门短视频   ·   爱刷替代   ·   三分钟以内，点击直接播放" : Replay(src.Site) ? ReplayHint(src, data.Count) : Lessons(src.Site) ? (src.Url == GuideRoot ? GuideHint : LessonHint) : IsDiscovery(src.Site) ? (data.Count == 0 ? "此分类没有更多影片" : ShelfHint) : src.Room == LiveGzLabel ? GzHint(src, data.Count) : src.Room == BallLabel ? BallHint(src.RoomGroup, data.Count) : InRooms ? (data.Count == 0 ? "未找到直播间，试试其他分类或关键词。" : src.RoomSearch ? "单击进入直播间   ·   右上角搜索主播   ·   Esc 返回" : "单击进入直播间   ·   右上角筛选本页主播或标题") : OnCatalog ? (data.Count == 0 ? sub != null ? "当前没有更多结果，请更换关键词或返回。" : src.Site.Name + " 暂无推荐，可在右上角搜索片名。" : CatalogHint(src.Site)) : OnLib ? (data.Count == 0 ? "立播没有找到更多内容。" : "立播   ·   点击片名选择在线分集。") : InRabbit ? "兔小贝   ·   单击播放，按当前列表连播。可在搜索范围中设置是否参与全源搜索。" : src.Category == "pg" ? "哔哩哔哩官方片库   ·   点击选集，部分节目需要会员或有地区限制。" : src.Category == "bv" ? "B 站分类   ·   点击查看对应的 B 站视频。" : data.Count == 0 ? "暂无内容，请换一个来源或返回上一页。" : "单击播放   ·   空格暂停   ·   F 全屏   ·   Esc 返回";
            Filter();
        }
        catch (Exception ex)
        {
            if (version == id)
            {
                loading = false;
                status.Text = "列表加载失败。" + ex.Message;
                Filter();
            }
        }
    }

    async void Play(Entry e)
    {
        if (e == null)
            return;
        int id = ++playing, v = version;
        CancelSignals();
        if (e.Room == LiveGzLabel && e.Upcoming)
        {
            if (e.MatchStart > DateTime.UtcNow)
            {
                status.Text = e.Title + "   ·   预计 " + e.Number + " 开赛（北京时间）";
                return;
            }

            e.Upcoming = false;
            Filter();
            if (!liveQueue.Contains(e))
                return;
        }

        if (e.Upcoming)
        {
            try
            {
                status.Text = "正在检查本场比赛是否开播…";
                var matches = await BallPage(0);
                if (id != playing || v != version || activeDeck != null || !rows.Items.Contains(e))
                    return;
                var current = LiveMatch(e, matches);
                if (current == null)
                {
                    status.Text = e.Title + "   ·   暂无直播信号，预计 " + e.Number + " 开赛（北京时间）";
                    return;
                }

                await Watch(current, false);
            }
            catch (Exception ex)
            {
                if (id == playing && v == version)
                    status.Text = ex.Message;
            }

            return;
        }

        if (InDrive && e.FolderPath != null)
        {
            driveFolder = e.FolderPath;
            ShowList(1);
            return;
        }

        if (InIndex && e.IndexCount > 0)
        {
            await CheckIndexEditions(e, v, id);
            return;
        }

        if (InIndex && e.IndexOptions != null)
        {
            ShowIndexMenu(e);
            return;
        }

        if (InIndex && e.IndexMatch != null)
        {
            RememberIndexSelection(e);
            e = e.IndexMatch;
        }

        if (e.IndexId != null || IsDiscovery(e.Site))
        {
            FindPoster(e);
            return;
        }

        if (e.Site != null && e.Site.Cloud)
        {
            await OpenShare(e, id, v);
            return;
        }

        if (e.TypeId != null)
        {
            SelectSection(sections.First(x => x.Url == e.TypeId));
            return;
        }

        if (e.Keyword != null)
        {
            sub = new Source
            {
                Name = e.Title,
                Url = e.Keyword,
                Category = "search",
                BiliFilters = e.BiliFilters
            };
            ShowList(1);
            return;
        }

        if (e.PlayId != null || (e.LibPath != null && e.LibPath.StartsWith("/w/")))
        {
            try
            {
                await Watch(e, false);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }

            return;
        }

        if (e.FilmId != null || e.LibPath != null || e.Season != null || (e.BV != null && e.Cid == null))
        {
            status.Text = InMusic ? "正在读取专辑…" : "正在读取分集…";
            try
            {
                var eps = e.FilmId != null || e.LibPath != null ? await OpenFilm(e, () => v != version || id != playing) : await Episodes(e, true);
                if (v != version || id != playing)
                    return;
                if (eps.Count == 0)
                    throw new Exception("暂无分集");
                loading = false;
                versions = PickSearchResult(e).Versions;
                parent = list;
                oldFilter = query.Text;
                list = eps;
                query.Clear();
                Filter();
                Adjust();
                Find<TextBlock>("heading").Text = e.Title;
                status.Text = InMusic ? "选择歌曲试听   ·   输入歌名筛选当前专辑" : Wasu(eps[0].Site) ? WasuHint : IsMdd(e.Site) ? MddHint : eps[0].Site != null ? eps[0].Site.Name + "   ·   选择分集播放" : eps[0].LibPath != null ? "立播   ·   选择线路和分集，在主窗口内播放。" : "选择分集播放   ·   如有会员或地区限制，请使用官网。";
            }
            catch (Exception ex)
            {
                if (v == version && id == playing)
                {
                    status.Text = ex.Message;
                }
            }

            return;
        }

        try
        {
            await Watch(e, false);
        }
        catch (Exception ex)
        {
            if (id == playing && v == version)
            {
                status.Text = ex.Message;
            }
        }
    }

    void ChangeTab(bool vod)
    {
        if (sources.Count == 0)
            return;
        if (!vod && !sources.Any(x => x.Category == null))
        {
            status.Text = "当前配置没有可用直播列表，请在设置中更换配置地址。";
            return;
        }

        nav.SelectedIndex = -1;
        nav.ItemsSource = vod ? VodNavigation() : sources.Where(x => x.Category == null).ToList();
        nav.SelectedIndex = 0;
        Find<TextBlock>("info").Text = ConfigName(configUrl) + "    /    " + (vod ? "点播源" : "直播源") + "   " + nav.Items.Count;
        Find<Button>("vod").Background = vod ? selected : clear;
        Find<Button>("live").Background = vod ? clear : selected;
    }
}
