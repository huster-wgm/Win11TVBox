using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    WebView2 sharePage;
    Entry previewEntry;
    // Only a visible, user-selected link can create this one-level return path.
    WebView2 shareOrigin;
    Entry originEntry;
    string originMessage;
    void HoldShareOrigin()
    {
        ResetShareControls();
        var menu = Find<Button>("seedShares");
        if (menu.ContextMenu != null)
            menu.ContextMenu.IsOpen = false;
        menu.ContextMenu = null;
        shareOrigin = sharePage;
        originEntry = previewEntry;
        originMessage = Find<TextBlock>("shareStatus").Text;
        shareOrigin.Visibility = Visibility.Collapsed;
        sharePage = null;
        previewEntry = null;
    }

    void ReturnFromShare()
    {
        if (shareOrigin == null)
        {
            CloseSharePreview();
            return;
        }

        CloseSharePreview(true);
        sharePage = shareOrigin;
        previewEntry = originEntry;
        shareOrigin = null;
        originEntry = null;
        sharePage.Visibility = Visibility.Visible;
        ShareToolbar(previewEntry);
        if (previewEntry.LibWebsitePath != null)
            shareTimer.Start();
        Find<Button>("sharePrev").IsEnabled = sharePage.CoreWebView2.CanGoBack;
        Find<TextBlock>("shareStatus").Text = originMessage;
        originMessage = null;
    }

    static string ShareFolder
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTVBox", "SharePreview");
        }
    }

    internal static bool CanPreviewShare(string url)
    {
        if (String.IsNullOrEmpty(url) || url.Length > 2048 || !url.StartsWith("https://", StringComparison.Ordinal))
            return false;
        var row = new D
        {
            {
                "url",
                url
            }
        };
        for (int i = 0; i < panLabels.Length; i++)
            if (PanLink(row, i) == url)
                return true;
        return Regex.IsMatch(url, @"\Ahttps://pan\.xunlei\.com/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z");
    }

    static bool ShareNavigation(Uri start, string target)
    {
        Uri dest;
        return Uri.TryCreate(target, UriKind.Absolute, out dest) && dest.Scheme == "https" && dest.IsDefaultPort && dest.UserInfo == "" && dest.IdnHost == start.IdnHost;
    }

    static void CopyShare(Entry entry, TextBlock message)
    {
        if (entry == null || entry.ShareLink == null)
            return;
        try
        {
            Clipboard.SetText(entry.ShareLink);
            message.Text = "已复制资源链接。";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            message.Text = "剪贴板正忙，请重试。";
        }
    }

    static bool SafeShareTitle(string term)
    {
        return !String.IsNullOrWhiteSpace(term) && term.Length <= 100 && !term.Any(Char.IsControl) && !Regex.IsMatch(term, @"(?i)://|www\.|magnet:|提取码|访问码|密码|口令|(?:^|[?&])(?:pwd|passcode|token)=|(?:pan|drive)\.[a-z0-9.-]+/");
    }

    static string SeedVodTitle(string title, string keyword)
    {
        if (!SafeShareTitle(title) || keyword != null && !SafeShareTitle(keyword))
            return null;
        string term = Regex.Replace(title, @"\s*[(（](?:19|20)\d{2}[)）]\s*$", "").Trim();
        // The channel splits some continuous shows into yearly posts.
        string series = Regex.Replace(term, @"\s+年番\s*\d{1,3}$", "").Trim();
        if (keyword == null || Canon(series).Contains(Canon(keyword)))
            term = series;
        if (keyword != null && !Canon(term).Contains(Canon(keyword)))
            return keyword;
        return SafeShareTitle(term) ? term : null;
    }

    static string ResourceTitle(string title, string keyword)
    {
        if (!SafeShareTitle(keyword) || !SafeShareTitle(title) || Canon(keyword) == "")
            return null;
        string name = Regex.Replace(title.Trim(), @"^(?:🗄\uFE0F?\s*)?(?:(?:动漫|国漫|电影|电视剧|剧集|综艺|纪录片)\s*[:：]\s*)?", "");
        // Cut only at recognizable release metadata. Keep sequels and numbered seasons.
        name = Regex.Split(name, @"(?i)\s*(?:[（(](?:19|20)\d{2}[）)]|(?:\s+|【|\[)(?:[48]K|1080[pi]|2160p|720p|蓝光|更新(?:至)?\s*(?:EP)?\d+|更至?\d+集|全\d+集))")[0].Trim();
        if (name.StartsWith("《") && name.EndsWith("》"))
            name = name.Substring(1, name.Length - 2).Trim();
        if (!Regex.IsMatch(name, @"\A[\p{L}\p{N} ·:：!！?？'’\-，,（）()、]{1,60}\z") || !Canon(name).Contains(Canon(keyword)))
            return null;
        return SeedVodTitle(name, keyword);
    }

    static void PrepareShareTitles(IEnumerable<Entry> cards, string keyword)
    {
        foreach (var card in cards)
            if (card.Site != null && card.Site.Cloud && card.Site != seedCatalog && card.FilmId != null && card.ShareLink == null)
                card.SeedTitle = ResourceTitle(card.Title, keyword);
    }

    string ShareSearchTerm(Entry entry)
    {
        if (entry == null || entry.ShareLink == null || sub == null && !InSeedShelf && !InMacShelf)
            return null;
        if (entry == previewEntry && shareOrigin != null)
            entry = originEntry;
        if (entry.SeedQuery != null)
        {
            if (sub == null || (entry != previewEntry && entry != originEntry) || sub.Category != "all" || sub.Url != entry.SeedQuery || parent != null)
                return null;
        }
        else if (entry.DirectInput || parent == null || !list.Contains(entry) || !CloudResults)
            return null;
        if (InMacShelf && parent != null)
        {
            var item = parent.FirstOrDefault(x => x.Site == entry.Site && x.ShareRequest != null && x.ShareRequest.Status == TaskStatus.RanToCompletion && x.ShareRequest.Result.Contains(entry));
            return item == null ? null : item.SeedTitle;
        }

        if (entry.Site == seedCatalog && parent != null)
        {
            var card = parent.FirstOrDefault(x => x.Site == seedCatalog && x.PanShares != null && x.PanShares.Contains(entry));
            if (card == null)
                return null;
            return SeedVodTitle(card.Title, InSeedShelf ? null : sub.Url);
        }

        var term = sub == null ? null : (sub.Url ?? "").Trim();
        if (!SafeShareTitle(term))
            return null;
        if (entry.ShareTitle != null && Canon(entry.ShareTitle).Contains(Canon(term)))
            return entry.ShareTitle;
        return term;
    }

    void ShareVodButton(StackPanel strip)
    {
        var term = ShareSearchTerm(list.FirstOrDefault());
        if (term == null)
            return;
        var button = new Button
        {
            Content = "搜索同名影视",
            Margin = new Thickness(14, 0, 0, 0),
            Background = selected,
            ToolTip = "使用片名「" + term + "」搜索点播源，不打开网盘或发送分享链接"
        };
        button.Click += (s, e) =>
        {
            var item = rows.SelectedItem as Entry ?? rows.Items.Cast<Entry>().FirstOrDefault() ?? list.FirstOrDefault();
            if (sharePage == null)
                FindShareVod(item);
        };
        strip.Children.Add(button);
    }

    void FindShareVod(Entry selected)
    {
        string term = ShareSearchTerm(selected);
        if (term == null)
            return;
        bool fromSeed = selected.SeedQuery != null || shareOrigin != null;
        if (sharePage != null)
            CloseSharePreview();
        if (fromSeed)
        {
            sub.Section = null;
            ShowList(1);
            return;
        }

        SearchFromShare(selected, term);
    }

    void SearchFromShare(Entry selected, string term)
    {
        var scroll = ResultsScroll(rows);
        shelf = new ShelfPosition
        {
            Source = section,
            Search = sub,
            Items = list,
            Poster = selected,
            ShareParent = parent,
            ShareFilter = oldFilter,
            ShareHeading = Find<TextBlock>("heading").Text,
            ShareStatus = status.Text,
            ShareNext = Find<Button>("next").IsEnabled,
            Page = page,
            Filter = query.Text,
            Offset = scroll == null ? 0 : scroll.VerticalOffset,
            Prior = shelf != null && shelf.ShareStatus != null ? shelf.Prior : shelf
        };
        parent = null;
        versions = null;
        sub = new Source
        {
            Category = "all",
            Name = term,
            Url = term
        };
        ShowList(1);
    }

    async Task CheckResourceTitle()
    {
        if (ResourceTitle("🗄 仙逆 年番3（2026） 4K 更新至171集", "仙") != "仙逆" || ResourceTitle("电视剧：唐砖 (2018)【4K】", "唐") != "唐砖" || ResourceTitle("《庆余年 第二季》 1080P", "庆") != "庆余年 第二季" || ResourceTitle("唐人街探案2【4K】", "唐") != "唐人街探案2" || ResourceTitle("动漫：仙逆（2025）4K", "动漫") != null || ResourceTitle("唐砖（2018）提取码 abcd", "唐") != null || ResourceTitle("仙逆 https://pan.example.org/a", "仙") != null || ResourceTitle("仙逆 pwd=1234", "仙") != null || ResourceTitle("仙逆", "提取码1234") != null)
            throw new IOException("网盘片名清理或分享参数过滤错误");
        Log("PASS 资源片名保留季号及续集编号，去除发行备注并隔离分享参数");
        ChangeTab(true);
        await WaitShelf();
        var shortQuery = sub = new Source
        {
            Category = "all",
            Name = "唐",
            Url = "唐",
            Section = ZPanSection
        };
        parent = null;
        page = 1;
        var site = ManualSite(ZPanSection);
        await SearchManual(shortQuery, 1, ++version, (q, p, t) => Task.FromResult(PanResults(site, "唐", Json(@"{""results"":[{""title"":""唐砖（2018）【4K】"",""links"":[{""url"":""https://pan.baidu.com/s/demo?pwd=1234""}]}]}"))));
        var selectedCard = list.Single();
        await OpenShare(selectedCard, ++playing, version);
        var share = list.Single();
        if (ShareSearchTerm(share) != "唐砖" || selectedCard.SeedTitle != "唐砖")
            throw new IOException("未使用分享对应的完整片名");
        Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, "搜索同名影视")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sub == shortQuery || sub.Url != "唐砖" || sharePage != null)
            throw new IOException("分享参数混入影视检索");
        Back();
        if (sub != shortQuery || rows.SelectedItem != share || parent == null)
            throw new IOException("未返回短词搜索的分享行");
        Back();
        Log("PASS ZPan 本地样例从「唐」选中《唐砖》，只用完整片名检索，返回原分享行");
        var original = sub = new Source
        {
            Category = "all",
            Name = "仙逆",
            Url = "仙逆",
            Section = "cloud"
        };
        parent = null;
        ShowList(1);
        await WaitShelf();
        for (int i = 0; i < 160 && original.Searching; i++)
            await Task.Delay(100);
        var results = list;
        var film = results.First(x => x.Site.PanRoot == JPanRoot && x.SeedTitle == "仙逆" && x.Title != "仙逆");
        rows.ScrollIntoView(film);
        rows.UpdateLayout();
        var button = ShareButton(rows.ItemContainerGenerator.ContainerFromItem(film));
        if (button == null || !Equals(button.Tag, "seedFind"))
            throw new IOException("缺少盘搜直达入口");
        bool more = Find<Button>("next").IsEnabled;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sub == original || sub.Url != "仙逆" || sub.Section != null || parent != null || sharePage != null || film.ShareRequest != null)
            throw new IOException("盘搜直达参数错误或预先访问分享");
        await CheckSeedEpisode();
        Back();
        if (list != results || sub != original || rows.SelectedItem != film || Find<Button>("next").IsEnabled != more)
            throw new IOException("未返回原盘搜行");
        await OpenShare(film, ++playing, version);
        if (parent != results || ShareSearchTerm(list.First()) != "仙逆")
            throw new IOException("分享列表未沿用片名");
        Back();
        Log("PASS JPan 结果行直接检索点播，光影第 2 集主窗口实播，返回原行与分享列表");
    }

    async Task CheckShareVod(Entry entry, bool direct = false)
    {
        var links = list;
        var results = parent;
        var original = sub;
        var button = Find<Button>("shareFind");
        if (direct)
        {
            rows.SelectedItem = entry;
            if (sharePage != null)
                throw new IOException("直接搜索时打开了网盘");
            await Task.Delay(300);
            Capture(w, "share-find.png");
            button = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, "搜索同名影视"));
        }

        var term = original.Url;
        try
        {
            original.Url = "https://pan.quark.cn/s/example?pwd=abcd";
            if (ShareSearchTerm(entry) != null)
                throw new IOException("不应提交网盘链接");
        }
        finally
        {
            original.Url = term;
        }

        if (!button.IsVisible || ShareSearchTerm(entry) != "仙逆" || ShareSearchTerm(new Entry { DirectInput = true }) != null)
            throw new IOException("网盘找片入口状态异常");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sharePage != null || sub.Section != null || sub.Url != "仙逆" || parent != null)
            throw new IOException("未切换到同名影视搜索");
        for (int n = 0; n < 160 && sub.Searching; n++)
            await Task.Delay(100);
        var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == "仙逆" && x.Year == "2023" && x.Site != null && !x.Site.Cloud).ToList();
        Log("网盘找片 " + hits.Count + " 个同名同年份来源 " + status.Text);
        var film = hits.First(x => Origin(x) == "光影");
        Play(film);
        for (int n = 0; n < 200 && parent == null; n++)
            await Task.Delay(100);
        if (parent == null)
            throw new IOException("同名影片选集失败");
        var ep = list.First(x => EpisodeKey(x.Title) == EpisodeKey("2") && Origin(x) == "光影");
        await Watch(ep, true);
        Back();
        Back();
        if (parent != results || list != links || sub != original || rows.SelectedItem != entry || sharePage != null)
            throw new IOException("找片后未恢复原网盘列表");
        Log("PASS 从" + (direct ? "资源链接列表" : "聚剧夸克预览") + "到光影第 2 集主窗口播放并返回原分享行");
    }

    // Only control a single visible video the site has already started. No media URL or account data leaves the page.
    readonly System.Windows.Threading.DispatcherTimer shareTimer = new System.Windows.Threading.DispatcherTimer
    {
        Interval = TimeSpan.FromMilliseconds(700)
    };
    int shareRevision;
    bool sharePolling, shareDragging;
    void HideShareControls()
    {
        shareDragging = false;
        Find<Slider>("sharePosition").Visibility = Visibility.Collapsed;
        Find<StackPanel>("shareControls").Visibility = Visibility.Collapsed;
    }

    void ResetShareControls()
    {
        shareTimer.Stop();
        shareRevision++;
        sharePolling = false;
        var drive = Find<Button>("driveControls");
        drive.Content = "开启播放控制";
        drive.IsEnabled = false;
        HideShareControls();
        Find<TextBlock>("shareClock").Text = "";
    }

    static string ShareStamp(int seconds)
    {
        return (seconds >= 3600 ? seconds / 3600 + ":" : "") + (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00");
    }

    async Task ShareVideo(int command = 0, double target = 0)
    {
        var page = sharePage;
        if (page == null || previewEntry.SeedQuery != null || page.CoreWebView2 == null || !shareTimer.IsEnabled)
            return;
        if (command == 0 && sharePolling)
            return;
        var timeline = Find<Slider>("sharePosition");
        if (command == 2 && (!timeline.IsVisible || target < 0 || target > timeline.Maximum || double.IsNaN(target)))
            return;
        int revision = ++shareRevision;
        sharePolling = true;
        var controls = Find<StackPanel>("shareControls");
        try
        {
            var core = page.CoreWebView2;
            if (command == 3)
                core.IsMuted = !core.IsMuted;
            var json = await page.ExecuteScriptAsync(@"((cmd,target,expected)=>{
     const videos=Array.from(document.querySelectorAll('video')).filter(v=>{
       const r=v.getBoundingClientRect();
       return !v.error&&!v.ended&&v.readyState>=2&&(v.currentTime>0||v.played.length>0)&&
         Math.min(innerWidth,r.right)-Math.max(0,r.left)>=120&&Math.min(innerHeight,r.bottom)-Math.max(0,r.top)>=68&&
         v.checkVisibility({checkOpacity:true,checkVisibilityCSS:true});
     });
     if(videos.length!==1)return null;
     const v=videos[0],d=Number.isFinite(v.duration)?v.duration:0;
     if(cmd===1){if(v.paused)v.play().catch(()=>{});else v.pause();}
     const seek=d>0&&v.seekable.length>0;
     if(seek&&(Math.abs(cmd)===10||cmd===2&&Math.abs(expected-d)<.001)){
       const t=Math.min(d-0.1,Math.max(0,cmd===2?target:v.currentTime+cmd));
       for(let i=0;i<v.seekable.length;i++){
         if(t>=v.seekable.start(i)&&t<=v.seekable.end(i)){v.currentTime=t;break;}
       }
     }
     return {p:v.paused,t:v.currentTime,d,seek};
    })(" + String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1:R},{2:R}", command, target, timeline.Maximum) + ")");
            if (revision != shareRevision || page != sharePage)
                return;
            if (json == "null")
            {
                HideShareControls();
                return;
            }

            var data = Json(json);
            double t = Convert.ToDouble(data["t"]), d = Convert.ToDouble(data["d"]);
            Find<TextBlock>("shareClock").Text = ShareStamp((int)t) + (d > 0 ? " / " + ShareStamp((int)d) : "");
            Find<Button>("sharePause").Content = (bool)data["p"] ? "继续" : "暂停";
            Find<Button>("shareMute").Content = core.IsMuted ? "取消静音" : "静音";
            Find<Button>("shareRewind").IsEnabled = Find<Button>("shareForward").IsEnabled = (bool)data["seek"];
            bool canSeek = (bool)data["seek"];
            timeline.Visibility = canSeek ? Visibility.Visible : Visibility.Collapsed;
            if (!canSeek)
                shareDragging = false;
            if (canSeek && !shareDragging)
            {
                timeline.Maximum = d;
                timeline.Value = t;
            }

            controls.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            if (revision == shareRevision)
                HideShareControls();
        }
        finally
        {
            if (revision == shareRevision)
                sharePolling = false;
        }
    }

    void SetupSharePreview()
    {
        var drive = Find<Button>("driveControls");
        drive.Click += async (s, e) =>
        {
            if (!drive.IsEnabled || sharePage == null || previewEntry == null || previewEntry.DriveHome == null)
                return;
            var message = Find<TextBlock>("shareStatus");
            if (shareTimer.IsEnabled)
            {
                ResetShareControls();
                drive.IsEnabled = true;
                message.Text = "播放控制已关闭，可继续使用官网控件。";
            }
            else
            {
                drive.Content = "关闭播放控制";
                message.Text = "请在官网播放视频，识别到单个可见视频后显示控制栏。";
                shareTimer.Start();
                await ShareVideo();
            }
        };
        BindTimeline(Find<Slider>("sharePosition"), value => shareDragging = value, async target => await ShareVideo(2, target));
        shareTimer.Tick += async (s, e) => await ShareVideo();
        Find<Button>("sharePause").Click += async (s, e) => await ShareVideo(1);
        Find<Button>("shareRewind").Click += async (s, e) => await ShareVideo(-10);
        Find<Button>("shareForward").Click += async (s, e) => await ShareVideo(10);
        Find<Button>("shareMute").Click += async (s, e) => await ShareVideo(3);
        rows.PreviewMouseRightButtonDown += (s, e) =>
        {
            var node = e.OriginalSource as DependencyObject;
            while (node is System.Windows.Media.Visual && node != rows && !(node is Button))
                node = System.Windows.Media.VisualTreeHelper.GetParent(node);
            var button = node as Button;
            if (button != null && Equals(button.Tag, "czWebsite"))
            {
                e.Handled = true;
                ChooseCzWebsite(button);
            }
        };
        rows.AddHandler(Button.ClickEvent, new RoutedEventHandler(async (s, e) =>
        {
            var button = e.OriginalSource as Button;
            if (button != null && Equals(button.Tag, "seedFind"))
            {
                e.Handled = true;
                var card = button.DataContext as Entry;
                if (card != null && card.Site != null && card.Site.Cloud && card.ShareLink == null && SafeShareTitle(card.SeedTitle) && CloudResults && parent == null && list.Contains(card) && sharePage == null)
                    SearchFromShare(card, card.SeedTitle);
                return;
            }

            if (button == null || !Equals(button.Tag, "sharePreview") && !Equals(button.Tag, "czWebsite") && !Equals(button.Tag, "libWebsite"))
                return;
            e.Handled = true;
            if (Equals(button.Tag, "czWebsite") && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                ChooseCzWebsite(button);
                return;
            }

            await OpenSharePreview(button.DataContext as Entry);
        }));
        Find<Button>("shareReturn").Click += (s, e) => ReturnFromShare();
        Find<Button>("shareFind").Click += (s, e) =>
        {
            var card = previewEntry;
            if (card != null && card.IndexId != null)
            {
                CloseSharePreview();
                if (InIndex && list.Contains(card))
                    FindPoster(card);
            }
            else
                FindShareVod(card);
        };
        Find<Button>("shareCopy").Click += (s, e) => CopyShare(previewEntry, Find<TextBlock>("shareStatus"));
        Find<Button>("seedShares").Click += async (s, e) => await SeedMenu();
        Find<Button>("sharePrev").Click += (s, e) =>
        {
            if (sharePage != null && sharePage.CoreWebView2 != null && sharePage.CoreWebView2.CanGoBack)
                sharePage.CoreWebView2.GoBack();
        };
        Find<Button>("shareRefresh").Click += async (s, e) =>
        {
            if (sharePage == null)
                return;
            if (previewEntry.DriveHome != null || previewEntry.LibWebsitePath != null || previewEntry.SeedQuery != null || previewEntry.IndexId != null && sharePage.CoreWebView2 != null)
            {
                if (sharePage.CoreWebView2 != null)
                    sharePage.CoreWebView2.Reload();
                return;
            }

            var saved = previewEntry;
            CloseSharePreview(shareOrigin != null);
            await OpenSharePreview(saved);
        };
        w.Closed += (s, e) => CloseSharePreview();
    }

    void CloseSharePreview(bool keepOrigin = false)
    {
        if (!keepOrigin && shareOrigin != null)
        {
            var hidden = shareOrigin;
            shareOrigin = null;
            originEntry = null;
            originMessage = null;
            Find<Grid>("shareBrowser").Children.Remove(hidden);
            hidden.Dispose();
        }

        var page = sharePage;
        if (page == null)
            return;
        ResetShareControls();
        sharePage = null;
        previewEntry = null;
        Find<Button>("shareFind").Visibility = Visibility.Collapsed;
        Find<Button>("shareFind").ToolTip = null;
        var seedButton = Find<Button>("seedShares");
        if (seedButton.ContextMenu != null)
            seedButton.ContextMenu.IsOpen = false;
        seedButton.ContextMenu = null;
        seedButton.Visibility = Visibility.Collapsed;
        Find<Button>("shareCopy").Visibility = Visibility.Visible;
        Find<Grid>("shareBrowser").Children.Remove(page);
        page.Dispose();
        if (keepOrigin)
            return;
        Find<Grid>("shareView").Visibility = Visibility.Collapsed;
        Find<Grid>("libraryView").Visibility = Visibility.Visible;
        Find<TextBlock>("shareProvider").Text = "";
        if (w.IsVisible)
            rows.Focus();
    }

    static Button ShareButton(DependencyObject root)
    {
        if (root == null)
            return null;
        var button = root as Button;
        if (button != null && (Equals(button.Tag, "sharePreview") || Equals(button.Tag, "czWebsite") || Equals(button.Tag, "seedFind") || Equals(button.Tag, "libWebsite")) && button.IsVisible)
            return button;
        for (int n = 0; n < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); n++)
        {
            var child = ShareButton(System.Windows.Media.VisualTreeHelper.GetChild(root, n));
            if (child != null)
                return child;
        }

        return null;
    }

    async Task CheckShareTimeline()
    {
        var slider = Find<Slider>("sharePosition");
        for (int n = 0; n < 80 && !slider.IsVisible; n++)
            await Task.Delay(100);
        slider.UpdateLayout();
        if (!slider.IsVisible || slider.Maximum < 6)
            throw new IOException("WebM 未加载可定位区间");
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        double thumb = track.Thumb.ActualWidth;
        Task click = null;
        SetTimelinePoint(slider, track, new Point(thumb / 2 + (track.ActualWidth - thumb) * .75, 10), t => click = ShareVideo(2, t));
        await click;
        await CheckShareTime(.75);
        track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        slider.Value = slider.Maximum * .25;
        await ShareVideo();
        if (!shareDragging || Math.Abs(slider.Value - slider.Maximum * .25) > .01)
            throw new IOException("拖动被进度轮询覆盖");
        track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
        await CheckShareTime(.25);
        Log("PASS 网盘预览本机 WebM 暂停中点击 75%、拖动至 25%、原窗口定位");
    }

    async Task CheckShareTime(double fraction)
    {
        for (int n = 0; n < 60; n++)
        {
            string ok = await sharePage.ExecuteScriptAsync(@"((v,f)=>v.paused&&!v.seeking&&v.readyState>=2&&
    Math.abs(v.currentTime-v.duration*f)<.2)(document.querySelector('video')," + fraction.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
            if (ok == "true")
                return;
            await Task.Delay(100);
        }

        throw new IOException("预览视频定位失败 " + fraction);
    }

    async Task CheckSharePreview(bool online, bool file = false)
    {
        const string valid = "https://pan.quark.cn/s/sample";
        var origin = new Uri(valid);
        foreach (var test in new[]
        {
            "magnet:?xt=urn:btih:demo",
            "https://pan.quark.cn.example.org/s/example",
            "file:///C:/test",
            "https://example.org@pan.quark.cn/s/a",
            "https://pan.quark.cn:8080/s/a",
            "http://pan.quark.cn/s/t"
        }

        )
            if (CanPreviewShare(test) || ShareNavigation(origin, test))
                throw new IOException("分享链接校验失败");
        foreach (var link in new[]
        {
            valid,
            "https://pan.baidu.com/s/abc?pwd=1234",
            "https://drive.uc.cn/s/abc",
            "https://www.alipan.com/s/test",
            "https://pan.xunlei.com/s/test"
        }

        )
            if (!CanPreviewShare(link))
                throw new IOException("网盘未识别");
        var saved = list;
        var oldSub = sub;
        var oldParent = parent;
        bool oldLoading = loading;
        var originalHeading = Find<TextBlock>("heading").Text;
        try
        {
            var site = online ? cloudSites.First(x => x.DiskType == "QUARK") : new Catalog
            {
                Name = "预览样例",
                Cloud = true
            };
            sub = new Source
            {
                Name = "分享测试",
                Category = "all",
                Section = "cloud",
                Url = "仙逆"
            };
            parent = new System.Collections.Generic.List<Entry>();
            loading = false;
            var entry = new Entry
            {
                Site = site,
                Title = "测试片目",
                Label = "夸克",
                ShareLink = valid,
                Detail = "pan.quark.cn"
            };
            if (online)
            {
                var results = await PanPage(new Source { Site = site, Url = sub.Url }, 1, System.Threading.CancellationToken.None);
                entry = results.SelectMany(x => x.PanShares).FirstOrDefault(x => x.ShareLink.StartsWith("https://pan.quark.cn/s/"));
                if (entry == null)
                    throw new IOException("未收到夸克公开分享链接");
            }

            list = new System.Collections.Generic.List<Entry>
            {
                entry
            };
            Find<TextBlock>("heading").Text = "网盘分享";
            Filter();
            Adjust();
            rows.UpdateLayout();
            await Task.Delay(200);
            var button = ShareButton(rows.ItemContainerGenerator.ContainerFromIndex(0));
            if (button == null || !button.IsVisible)
                throw new IOException("缺少官网预览入口");
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var target = online ? AddressEntry(await PushFixture(entry.ShareLink), false) : entry;
            if (online)
            {
                if (target == null || target.ShareLink != entry.ShareLink)
                    throw new IOException("分享地址传输错误");
                rows.SelectedItem = entry;
            }

            var sample = file ? await HeaderSample(true) : null;
            await OpenSharePreview(target, core =>
            {
                core.IsMuted = true;
                core.NavigationCompleted += (s, e) => done.TrySetResult(e.HttpStatusCode);
                if (online)
                    return;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                {
                    if (file && e.Request.Uri.EndsWith("/sample.webm"))
                    {
                        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(sample), 200, "OK", "Content-Type: video/webm");
                        return;
                    }

                    string html = @"<!doctype html><video autoplay muted></video><script>
      const surface=document.createElement('canvas');surface.width=160;surface.height=90;
      const context=surface.getContext('2d'),v=document.querySelector('video');
      setInterval(()=>context.fillRect(0,0,160,90),80);
      v.srcObject=surface.captureStream(12);v.play();</script>";
                    if (file)
                        html = @"<!doctype html><video muted></video><script>
      const v=document.querySelector('video');
      fetch('/sample.webm').then(r=>r.blob()).then(b=>{
       v.onloadedmetadata=()=>{v.currentTime=Number.isFinite(v.duration)?1:1e8;};
       v.onseeked=()=>{v.onseeked=null;if(v.currentTime>2)v.currentTime=1;};
       v.src=URL.createObjectURL(b);
      });</script>";
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html");
                };
            });
            if (sharePage == null || sharePage.CoreWebView2 == null)
                throw new IOException("预览未启动");
            var view = sharePage.CoreWebView2;
            if (Window.GetWindow(sharePage) != w || Find<Grid>("libraryView").IsVisible || !view.Profile.IsInPrivateModeEnabled)
                throw new IOException("预览窗口或隔离错误");
            if (await Task.WhenAny(done.Task, Task.Delay(18000)) != done.Task || done.Task.Result != 200)
                throw new IOException("分享页未返回成功响应");
            if (online)
            {
                // Only check page state. Do not log or open individual file names.
                string state = "等待";
                for (int i = 0; i < 45 && state == "等待"; i++)
                {
                    await Task.Delay(250);
                    state = (await sharePage.ExecuteScriptAsync(@"(()=>{
      let text=document.body?.innerText||'';
      if(/已失效|不存在|已取消|已过期|禁止访问|已被删除/.test(text))return '失效';
      if(/提取码|访问码/.test(text))return '需要提取码';
      if(/保存到|转存|文件名|分享文件|全部文件/.test(text))return '已显示分享内容';
      if(/登录/.test(text))return '显示登录入口';
      return '等待';
     })()")).Trim('"');
                }

                Log("夸克分享页状态 " + state);
                if (state == "等待")
                    throw new IOException("官网返回成功但尚未显示分享界面");
            }
            else if (file)
            {
                await CheckShareTimeline();
            }
            else
            {
                for (int i = 0; i < 60; i++)
                {
                    if (await sharePage.ExecuteScriptAsync("document.querySelector('video').currentTime>0.5 && document.querySelector('video').videoWidth===160") == "true")
                        break;
                    if (i == 59)
                        throw new IOException("预览样片未播放");
                    await Task.Delay(100);
                }

                for (int n = 0; n < 30 && !Find<Button>("sharePause").IsVisible; n++)
                    await Task.Delay(50);
                var pause = Find<Button>("sharePause");
                var timeline = Find<Slider>("sharePosition");
                if (!pause.IsVisible || timeline.IsVisible || Find<Button>("shareForward").IsEnabled)
                    throw new IOException("流式控制栏状态错误");
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int n = 0; n < 40 && !Equals(pause.Content, "继续"); n++)
                    await Task.Delay(50);
                if (await sharePage.ExecuteScriptAsync("document.querySelector('video').paused") != "true" || !Equals(pause.Content, "继续"))
                    throw new IOException("原生暂停失败");
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int n = 0; n < 40 && !Equals(pause.Content, "暂停"); n++)
                    await Task.Delay(50);
                if (await sharePage.ExecuteScriptAsync("document.querySelector('video').paused") != "false")
                    throw new IOException("原生继续失败");
                var mute = Find<Button>("shareMute");
                mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (view.IsMuted)
                    throw new IOException("解除静音失败");
                mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!view.IsMuted)
                    throw new IOException("静音失败");
                Log("PASS 网盘样片主窗口暂停、继续、静音、实时流禁用跳转");
                // Keep the real video and emulate the time ranges of a seekable file.
                await sharePage.ExecuteScriptAsync(@"(()=>{
     const v=document.querySelector('video');
     Object.defineProperties(v,{duration:{value:32},currentTime:{value:7,writable:true},
      seekable:{value:{length:2,start:i=>i?16:0,end:i=>i?32:10}}});
    })()");
                await ShareVideo(10);
                if (!Find<Button>("shareForward").IsEnabled || Find<TextBlock>("shareClock").Text != "00:17 / 00:32")
                    throw new IOException("前进失败");
                await ShareVideo(-10);
                await ShareVideo(-10);
                if (Find<TextBlock>("shareClock").Text != "00:00 / 00:32" || !pause.IsVisible)
                    throw new IOException("后退起点错误");
                timeline.UpdateLayout();
                var track = (System.Windows.Controls.Primitives.Track)timeline.Template.FindName("PART_Track", timeline);
                if (!timeline.IsVisible || track == null || timeline.Maximum != 32)
                    throw new IOException("分享视频未显示进度条");
                Task clicked = null;
                SetTimelinePoint(timeline, track, new Point(track.Thumb.ActualWidth / 2 + (track.ActualWidth - track.Thumb.ActualWidth) * .75, 10), seconds => clicked = ShareVideo(2, seconds));
                await clicked;
                if (timeline.Value != 24)
                    throw new IOException("分享视频单击 75% 未定位到 24 秒");
                await ShareVideo(2, 13);
                if (timeline.Value != 24)
                    throw new IOException("越过不可定位区间");
                await ShareVideo(2, 4);
                if (timeline.Value != 4)
                    throw new IOException("分享视频后退失败");
                Log("PASS 分享进度条单击 75%、拒绝不可跳转位置并后退");
                await sharePage.ExecuteScriptAsync(@"(()=>{
     const v=document.querySelector('video'),other=document.createElement('video');
     v.currentTime=31;other.muted=true;other.srcObject=v.srcObject;document.body.appendChild(other);other.play();
    })()");
                for (int n = 0; n < 40 && pause.IsVisible; n++)
                    await Task.Delay(100);
                if (pause.IsVisible || timeline.IsVisible)
                    throw new IOException("多个视频时仍有控制栏");
                await ShareVideo(-10);
                if (await sharePage.ExecuteScriptAsync("document.querySelector('video').currentTime") != "31")
                    throw new IOException("多视频页面误操作");
                Log("PASS 模拟可跳转区间前进、后退到起点，多个可见视频时停用控制");
                var blocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                view.NewWindowRequested += (s, e) => blocked.TrySetResult(e.Handled);
                await sharePage.ExecuteScriptAsync("window.open('https://example.org/')");
                if (await Task.WhenAny(blocked.Task, Task.Delay(2000)) != blocked.Task || !blocked.Task.Result || view.Source != valid)
                    throw new IOException("弹窗未拦截");
            }

            Find<Button>("shareReturn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (sharePage != null || shareTimer.IsEnabled || !Find<Grid>("libraryView").IsVisible || rows.SelectedItem != entry || Find<Grid>("shareBrowser").Children.Count != 0)
                throw new IOException("预览未释放或选中项丢失");
            if (!online)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (sharePage == null)
                    throw new IOException("预览按钮未打开分享页");
                CloseSharePreview();
                await Task.Delay(200);
                if (sharePage != null || !Find<Grid>("libraryView").IsVisible)
                    throw new IOException("快速返回失效");
            }

            Log(online ? "PASS 夸克公开分享回环推送、主窗口 HTTP 200 和返回，未操作文件或验证播放" : "PASS 网盘域名校验、隐私模式、主窗口样片出画、弹窗拦截、返回和快速关闭");
        }
        finally
        {
            CloseSharePreview();
            sub = oldSub;
            parent = oldParent;
            list = saved;
            loading = oldLoading;
            Find<TextBlock>("heading").Text = originalHeading;
            Filter();
            Adjust();
        }
    }

    void ShareToolbar(Entry entry)
    {
        bool seed = entry.SeedQuery != null;
        var drive = Find<Button>("driveControls");
        drive.Visibility = entry.DriveHome == null ? Visibility.Collapsed : Visibility.Visible;
        drive.IsEnabled = false;
        string provider = entry.WoggWeb ? "玩偶" : "聚剧";
        var back = Find<Button>("shareReturn");
        back.Content = shareOrigin == null ? "‹  返回列表" : originEntry.LibWebsitePath != null ? "‹  返回立播" : originEntry.WoggWeb ? "‹  返回玩偶" : "‹  返回聚剧";
        back.ToolTip = shareOrigin == null ? "返回列表 (Esc)" : "返回影片详情，选择其他分享 (Esc)";
        bool cz = entry.IndexId != null;
        bool libPage = entry.LibWebsitePath != null;
        Find<TextBlock>("shareProvider").Text = entry.DriveHome != null ? entry.DriveHome + "   ·   " + new Uri(driveHomes[entry.DriveHome]).IdnHost : libPage ? "立播官网   ·   " + (entry.LibDiskPage == null ? entry.Title : entry.Series) : cz ? "厂长官网   ·   " + entry.Title : (seed ? provider + "   ·   " : "网盘预览   ·   ") + new Uri(entry.ShareLink).IdnHost;
        Find<Button>("seedShares").Visibility = seed ? Visibility.Visible : Visibility.Collapsed;
        var find = Find<Button>("shareFind");
        var term = ShareSearchTerm(entry);
        find.Visibility = !cz && term == null ? Visibility.Collapsed : Visibility.Visible;
        find.ToolTip = cz ? "在其他点播来源搜索「" + entry.Title + "」" : term == null ? null : "用片名「" + term + "」搜索已启用的点播源，不发送分享链接";
        Find<Button>("shareCopy").Visibility = cz || libPage || seed || entry.DriveHome != null ? Visibility.Collapsed : Visibility.Visible;
        back.Focus();
    }

    void CzFailure(WebView2 page, Entry card, int code)
    {
        if (!autoSwitch || page != sharePage || previewEntry != card || CzWebsite(card) == null)
            return;
        CloseSharePreview();
        status.Text = "厂长官网未能打开" + (code > 0 ? "（HTTP " + code + "）" : "") + "，已转到同名影视。";
        if (Environment.GetCommandLineArgs().Contains("--test"))
            Log("厂长官网首次加载失败 HTTP " + code + "，转到同名影视");
        Play(card);
    }

    void SeedFailure(WebView2 page, Entry card, Source original, int request, int code)
    {
        if (!autoSwitch || page != sharePage || card != previewEntry || shareOrigin != null || request != version || original != sub || activeDeck != null || ShareSearchTerm(card) == null)
            return;
        string name = card.WoggWeb ? "玩偶" : "聚剧";
        string reason = code > 0 ? "HTTP " + code : "加载失败";
        // Only reuse results already requested by this search. Never submit a new term to Telegram here.
        if (!card.WoggWeb && IncludeSeed && original.Section == "cloud" && original.SeedCache != null)
        {
            var pages = original.SeedCache.Rows;
            int at = this.page - 1;
            if (at < 0 || at >= pages.Count || pages[at].Count == 0)
                at = pages.FindIndex(items => items.Count > 0);
            if (at >= 0)
            {
                CloseSharePreview();
                original.Section = SeedPosts;
                ShowList(at + 1);
                Find<TextBlock>("heading").Text = original.Caption + "   ·   聚剧网页 " + reason + "，已切到聚剧频道";
                if (Environment.GetCommandLineArgs().Contains("--test"))
                    Log("聚剧网页 " + reason + "，复用公开频道第 " + (at + 1) + " 页");
                return;
            }
        }

        FindShareVod(card);
        if (sharePage != null || sub != original || sub.Section != null)
            return;
        Find<TextBlock>("heading").Text = original.Caption + "   ·   " + name + " " + reason + "，已切到影视";
        if (Environment.GetCommandLineArgs().Contains("--test"))
            Log(name + "首次打开失败 " + reason + "，切到同名影视");
    }

    bool OpenLibShare(WebView2 page, string url, bool user, Action<CoreWebView2> fixture = null)
    {
        if (!user || page != sharePage || shareOrigin != null || previewEntry.LibWebsitePath == null || !CanPreviewShare(url))
            return false;
        var card = previewEntry;
        w.Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (page != sharePage || previewEntry != card || shareOrigin != null)
                return;
            var target = AddressEntry(url, false);
            if (target == null || target.ShareLink == null)
                return;
            HoldShareOrigin();
            await OpenSharePreview(target, fixture);
        }));
        return true;
    }

    async Task OpenSharePreview(Entry entry, Action<CoreWebView2> fixture = null, bool stayOnSite = false, int czSite = 0)
    {
        if (sharePage != null || activeDeck != null || entry == null)
            return;
        bool seed = entry.SeedQuery != null;
        var original = sub;
        int request = version;
        string provider = entry.WoggWeb ? "玩偶" : "聚剧";
        bool cz = entry.IndexId != null;
        bool drive = entry.DriveHome != null;
        bool libPage = entry.LibWebsitePath != null;
        string pageUrl = cz ? CzWebsite(entry, czSite) : entry.ShareLink;
        if (libPage)
        {
            if (cz || seed || drive || entry.DirectInput || entry.ShareLink != null || !list.Contains(entry) || !Regex.IsMatch(entry.LibWebsitePath, @"\A/detail/[0-9]+\.html\z"))
                return;
            pageUrl = lib + entry.LibWebsitePath;
            ++playing;
        }
        else if (drive)
        {
            if (!InDrive || cz || seed || entry.DirectInput || entry.ShareLink != null || !driveHomes.TryGetValue(entry.DriveHome, out pageUrl))
                return;
        }
        else if (cz)
        {
            if (pageUrl == null)
                return;
            ++playing;
            rows.SelectedItem = entry;
        }
        else if (seed ? (!(entry.WoggWeb ? hasWoggWeb : hasSeed) || entry.ShareLink != SeedUrl(entry.SeedQuery, entry.WoggWeb) || entry.ShareLink == null) : !CanPreviewShare(entry.ShareLink))
            return;
        if (!libPage && !drive && !cz && !entry.DirectInput && (!CloudResults || parent == null || !list.Contains(entry)))
            return;
        var address = new Uri(pageUrl);
        var message = Find<TextBlock>("shareStatus");
        var prev = Find<Button>("sharePrev");
        if (!drive && !entry.DirectInput && (!libPage || entry.LibDiskPage == null))
            rows.SelectedItem = entry;
        previewEntry = entry;
        var page = sharePage = new WebView2
        {
            AllowExternalDrop = false
        };
        Find<Grid>("libraryView").Visibility = Visibility.Collapsed;
        Find<Grid>("shareView").Visibility = Visibility.Visible;
        Find<Grid>("shareBrowser").Children.Add(page);
        ShareToolbar(entry);
        prev.IsEnabled = false;
        message.Text = libPage ? "正在打开立播官网…" : cz ? "正在打开厂长官网…" : seed ? "正在打开" + provider + "…" : "正在打开网盘官网…";
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, ShareFolder);
            if (sharePage != page)
                return;
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            if (drive)
                options.ProfileName = "DriveHome";
            await page.EnsureCoreWebView2Async(env, options);
            if (sharePage != page)
                return;
            var core = page.CoreWebView2;
            if (seed)
                core.IsMuted = true;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.DownloadStarting += (s, e) =>
            {
                e.Cancel = true;
                if (page != sharePage)
                    return;
                message.Text = cz || drive ? "已阻止下载。" : "预览不下载文件，可复制链接。";
            };
            core.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
            core.LaunchingExternalUriScheme += (s, e) =>
            {
                e.Cancel = true;
                if (page != sharePage)
                    return;
                message.Text = "已阻止打开外部应用。";
            };
            ulong czNavigation = 0;
            bool firstPage = cz && autoSwitch && !stayOnSite;
            var initialPage = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationStarting += (s, e) =>
            {
                if (page != sharePage)
                {
                    e.Cancel = true;
                    return;
                }

                if (libPage && !ShareNavigation(address, e.Uri))
                {
                    e.Cancel = true;
                    if (!OpenLibShare(page, e.Uri, e.IsUserInitiated))
                        message.Text = "已阻止离开立播。仅支持手动选择的公开网盘分享。";
                    return;
                }

                if (seed)
                {
                    var button = Find<Button>("seedShares");
                    if (button.ContextMenu != null)
                        button.ContextMenu.IsOpen = false;
                    button.ContextMenu = null;
                }

                if (!ShareNavigation(address, e.Uri))
                {
                    e.Cancel = true;
                    message.Text = cz ? "已阻止离开厂长官网。" : seed ? "已阻止跨站跳转。请点「本页分享」选择网盘。" : "已阻止离开当前网盘站点。";
                }
                else
                {
                    if (cz)
                    {
                        if (firstPage && e.IsUserInitiated && e.Uri != address.AbsoluteUri)
                        {
                            firstPage = false;
                            initialPage.TrySetResult(-1);
                        }

                        czNavigation = e.NavigationId;
                    }

                    ResetShareControls();
                    message.Text = libPage ? "正在加载立播详情…" : drive ? "正在加载网盘官网…" : cz ? (firstPage ? "正在加载厂长官网 " + (czSite + 1) + " / " + czHosts.Length + "…" : "正在加载厂长官网…") : seed ? "正在加载" + provider + "…" : "正在加载分享页…";
                }
            };
            core.NewWindowRequested += (s, e) =>
            {
                e.Handled = true;
                if (page != sharePage)
                    return;
                if (libPage && OpenLibShare(page, e.Uri, e.IsUserInitiated))
                    return;
                if (e.IsUserInitiated && ShareNavigation(address, e.Uri))
                    core.Navigate(e.Uri);
                else
                    message.Text = cz ? "已阻止弹窗。" : seed ? "已阻止弹窗。请点「本页分享」选择网盘。" : "已阻止弹窗。预览范围由网盘决定。";
            };
            core.NavigationCompleted += (s, e) =>
            {
                if (page != sharePage)
                    return;
                if (cz && e.NavigationId != czNavigation)
                    return;
                if (drive)
                {
                    Find<Button>("driveControls").IsEnabled = e.IsSuccess && e.HttpStatusCode < 400;
                    message.Text = e.IsSuccess && e.HttpStatusCode < 400 ? "隐私会话   ·   请在官网内登录、选片和播放。返回后关闭会话。" : "网盘官网加载失败，可刷新或返回目录。";
                    return;
                }

                if (!seed && e.IsSuccess && e.HttpStatusCode < 400)
                    shareTimer.Start();
                if (libPage)
                {
                    message.Text = e.IsSuccess && e.HttpStatusCode < 400 ? "立播官网   ·   请自行选择网盘。登录、转存和播放由网盘提供。" : "立播详情加载失败，可刷新或返回列表。";
                    return;
                }

                if (cz)
                {
                    if (firstPage && autoSwitch && (e.HttpStatusCode >= 400 || !e.IsSuccess) && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    {
                        initialPage.TrySetResult(e.HttpStatusCode);
                        return;
                    }

                    firstPage = false;
                    initialPage.TrySetResult(-1);
                    message.Text = e.IsSuccess && e.HttpStatusCode < 400 ? "厂长官网   ·   请在页面内选集。无法播放时可搜索同名影视。" : "厂长官网暂不可用" + (e.HttpStatusCode > 0 ? "（HTTP " + e.HttpStatusCode + "）" : "") + "，可返回列表或搜索同名影视。";
                    return;
                }

                if (seed)
                {
                    bool failed = (!e.IsSuccess || e.HttpStatusCode >= 400) && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled;
                    initialPage.TrySetResult(failed ? e.HttpStatusCode : -1);
                    message.Text = e.IsSuccess && e.HttpStatusCode < 400 ? provider + "   ·   选择片名后可点「本页分享」。仅支持公开网盘链接。" : e.HttpStatusCode == 403 ? "站点要求验证或拒绝访问。请按页面提示操作，或点「搜索同名影视」。" : provider + "加载失败，可刷新或返回其他来源。";
                    return;
                }

                message.Text = e.IsSuccess && e.HttpStatusCode < 400 ? "仅在当前窗口预览。网盘可能要求登录或限制播放，可复制链接。" : "分享页加载失败，可刷新或复制链接。";
            };
            core.HistoryChanged += (s, e) =>
            {
                if (page == sharePage)
                    prev.IsEnabled = core.CanGoBack;
            };
            if (fixture != null)
                fixture(core);
            if (cz)
                Find<TextBlock>("shareProvider").Text = "厂长官网   ·   " + address.Host + "   ·   " + entry.Title;
            if ((seed || cz) && autoSwitch && !stayOnSite)
            {
                page.Unloaded += (s, e) => initialPage.TrySetResult(-1);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while (page == sharePage)
                {
                    core.Navigate(address.AbsoluteUri);
                    int left = Math.Max(1, 12000 - (int)elapsed.ElapsedMilliseconds);
                    int budget = cz ? Math.Max(1, left / (czHosts.Length - czSite)) : left;
                    await Task.WhenAny(initialPage.Task, Task.Delay(budget));
                    if (page != sharePage || !autoSwitch)
                        return;
                    int code = initialPage.Task.IsCompleted ? await initialPage.Task : 0;
                    if (code < 0)
                        return;
                    if (!cz)
                    {
                        SeedFailure(page, entry, original, request, code);
                        return;
                    }

                    if (!firstPage || previewEntry != entry || original != sub || request != version)
                        return;
                    if (Environment.GetCommandLineArgs().Contains("--test"))
                        Log("厂长官网 " + address.Host + " HTTP " + code + " " + elapsed.ElapsedMilliseconds + "ms");
                    string next = CzWebsite(entry, czSite + 1);
                    if (next == null || elapsed.ElapsedMilliseconds >= 12000)
                    {
                        CzFailure(page, entry, code);
                        return;
                    }

                    czSite++;
                    czNavigation = 0;
                    address = new Uri(next);
                    initialPage = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Find<TextBlock>("shareProvider").Text = "厂长官网   ·   " + address.Host + "   ·   " + entry.Title;
                }
            }
            else
                core.Navigate(address.AbsoluteUri);
        }
        catch (Exception ex)
        {
            if (cz && autoSwitch && !stayOnSite)
            {
                CzFailure(page, entry, 0);
                return;
            }

            if (seed && autoSwitch && !stayOnSite)
                SeedFailure(page, entry, original, request, 0);
            if (fixture != null && page == sharePage)
                Log("预览启动失败 " + ex.GetType().Name);
            if (page == sharePage)
                message.Text = drive ? "无法打开网盘官网，请检查系统 WebView2。" : cz ? "厂长官网加载失败，可返回列表或搜索同名影视。" : seed ? "无法打开" + provider + "，请检查系统 WebView2 或返回其他来源。" : "无法打开预览，请检查系统 WebView2，或复制链接。";
        }
    }
}
