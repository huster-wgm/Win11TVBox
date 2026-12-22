using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

partial class TV
{
    const string CzSection = "cz-index";
    const string CzHint = "厂长仅提供片目   ·   同名时可按年份和来源选择版本，未匹配时继续全源搜索";
    bool indexAvailable;
    string indexTiming;
    bool hasCz
    {
        get
        {
            return indexAvailable && ScopeLevel("index", 1) > 0;
        }
    }

    bool InIndex
    {
        get
        {
            return parent == null && sub != null && sub.Category == "all" && sub.Section == CzSection;
        }
    }

    static readonly string[] czHosts =
    {
        "www.4kcz.com",
        "czzy.top",
        "www.cz4k.com"
    };
    string CzWebsite(Entry card, int site = 0)
    {
        if (site < 0 || site >= czHosts.Length || !hasCz || !InIndex || card == null || !list.Contains(card) || !Regex.IsMatch(card.IndexId ?? "", @"\A[1-9][0-9]{0,11}\z"))
            return null;
        return "https://" + czHosts[site] + "/movie/" + card.IndexId + ".html";
    }

    void ChooseCzWebsite(Button button)
    {
        var card = button.DataContext as Entry;
        if (CzWebsite(card) == null)
            return;
        var menu = new ContextMenu
        {
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        for (int i = 0; i < czHosts.Length; i++)
        {
            int index = i;
            var item = new MenuItem
            {
                Header = czHosts[i],
                ToolTip = "手动打开此站，保留官网响应，本次不自动换源"
            };
            item.Click += async (s, e) =>
            {
                if (button.DataContext == card && CzWebsite(card, index) != null)
                    await OpenSharePreview(card, null, true, index);
            };
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    async Task CheckCzMirrors(Entry card)
    {
        var visited = new List<string>();
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Microsoft.Web.WebView2.Core.CoreWebView2> setup = core =>
        {
            core.IsMuted = true;
            core.NavigationCompleted += (s, e) => ready.TrySetResult(e.HttpStatusCode);
            core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (s, e) =>
            {
                bool document = e.ResourceContext == Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.Document;
                if (document)
                    visited.Add(e.Request.Uri);
                bool ok = document && e.Request.Uri == CzWebsite(card, 2);
                string html = ok ? @"<!doctype html><video muted autoplay></video><script>
     const c=document.createElement('canvas'),v=document.querySelector('video');
     c.width=160;c.height=90;setInterval(()=>c.getContext('2d').fillRect(0,0,160,90),80);
     v.srcObject=c.captureStream(12);v.play();</script>" : "denied";
                e.Response = core.Environment.CreateWebResourceResponse(new System.IO.MemoryStream(Encoding.UTF8.GetBytes(html)), ok ? 200 : 403, ok ? "OK" : "Forbidden", "Content-Type: text/html");
            };
        };
        autoSwitch = true;
        await OpenSharePreview(card, setup, true, 1);
        if (await Task.WhenAny(ready.Task, Task.Delay(5000)) != ready.Task || ready.Task.Result != 403 || sharePage == null || !visited.SequenceEqual(new[] { CzWebsite(card, 1) }) || !autoSwitch)
            throw new Exception("厂长手动选择异常");
        CloseSharePreview();
        visited.Clear();
        await OpenSharePreview(card, setup);
        if (sharePage == null || Window.GetWindow(sharePage) != w || !visited.SequenceEqual(czHosts.Select((host, i) => CzWebsite(card, i))) || sharePage.CoreWebView2.Source != CzWebsite(card, 2) || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled)
            throw new Exception("厂长备用官网顺序或片目编号异常 " + visited.Count);
        for (int i = 0; i < 60 && !Find<Button>("sharePause").IsVisible; i++)
            await Task.Delay(100);
        if (!Find<Button>("sharePause").IsVisible || await sharePage.ExecuteScriptAsync("document.querySelector('video').videoWidth===160") != "true")
            throw new Exception("厂长备用官网样片未播放");
        Find<Button>("shareReturn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sharePage != null || !InIndex || rows.SelectedItem != card)
            throw new Exception("备用官网返回时丢失片目");
        Log("PASS 厂长手动保留第二站、自动按原编号切到第三站，主窗口样片出画和返回（模拟响应）");
        visited.Clear();
        var delayed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool secondBeforeReply = false;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await OpenSharePreview(card, core =>
        {
            core.IsMuted = true;
            core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += async (s, e) =>
            {
                bool doc = e.ResourceContext == Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.Document;
                if (doc)
                    visited.Add(e.Request.Uri);
                bool slow = doc && e.Request.Uri == CzWebsite(card);
                if (doc && e.Request.Uri == CzWebsite(card, 1))
                    secondBeforeReply = !delayed.Task.IsCompleted;
                var response = core.Environment.CreateWebResourceResponse(new System.IO.MemoryStream(Encoding.UTF8.GetBytes("fixture")), slow ? 503 : 200, slow ? "Unavailable" : "OK", "Content-Type: text/plain");
                if (!slow)
                {
                    e.Response = response;
                    return;
                }

                var deferral = e.GetDeferral();
                try
                {
                    await Task.Delay(4900);
                    e.Response = response;
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                }
                finally
                {
                    try
                    {
                        deferral.Complete();
                    }
                    catch (System.Runtime.InteropServices.COMException)
                    {
                    }

                    delayed.TrySetResult(true);
                }
            };
        });
        if (await Task.WhenAny(delayed.Task, Task.Delay(6000)) != delayed.Task || !secondBeforeReply || sharePage == null || !visited.SequenceEqual(new[] { CzWebsite(card), CzWebsite(card, 1) }) || sharePage.CoreWebView2.Source != CzWebsite(card, 1) || watch.ElapsedMilliseconds >= 10000 || !Find<TextBlock>("shareStatus").Text.Contains("选集"))
            throw new Exception("厂长慢站未在预算内切换，或旧站影响了后续导航");
        CloseSharePreview();
        Log("PASS 厂长首站延迟响应，第二站主窗口加载后未被旧站覆盖（模拟响应）");
    }

    async Task CheckCzWeb(bool fixture = false)
    {
        ChangeTab(true);
        ResetIndex();
        sub = new Source
        {
            Category = "all",
            Section = CzSection,
            Url = "仙逆",
            Name = "仙逆"
        };
        ShowList(1);
        await WaitShelf();
        var card = list.Single(x => x.Title == "仙逆");
        bool saved = autoSwitch;
        autoSwitch = false;
        try
        {
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            await OpenSharePreview(card, core =>
            {
                core.IsMuted = true;
                core.NavigationCompleted += (s, e) => done.TrySetResult(e.HttpStatusCode);
                if (!fixture)
                    return;
                core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                {
                    e.Response = core.Environment.CreateWebResourceResponse(new System.IO.MemoryStream(Encoding.UTF8.GetBytes("denied")), 403, "Forbidden", "Content-Type: text/plain");
                };
            });
            if (sharePage == null || Window.GetWindow(sharePage) != w || !sharePage.CoreWebView2.Profile.IsInPrivateModeEnabled)
                throw new Exception("未在主窗口隔离打开厂长详情");
            if (await Task.WhenAny(done.Task, Task.Delay(15000)) != done.Task)
                throw new Exception("详情响应超时");
            if (fixture)
            {
                if (done.Task.Result != 403 || sharePage.CoreWebView2.Source != CzWebsite(card) || !Find<Button>("shareFind").IsVisible || Find<Button>("seedShares").IsVisible || Find<Button>("shareCopy").IsVisible)
                    throw new Exception("厂长官网错误状态或工具栏异常");
                Find<Button>("shareReturn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (sharePage != null || !InIndex || rows.SelectedItem != card || CzWebsite(card.CopyWebRow()) != null)
                    throw new Exception("未正确返回厂长列表");
                Log("PASS 厂长官网模拟 403，关闭换源时保留原页、手动返回和旧片目隔离");
                await CheckCzMirrors(card);
                return;
            }

            Log("厂长官网首次响应 HTTP " + done.Task.Result);
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(700);
                if (await sharePage.ExecuteScriptAsync("document.title.includes('仙逆')&&document.querySelectorAll('.paly_list_btn a').length>0") == "true")
                {
                    Log("PASS 厂长官网实际详情和分集，尚未验证播放");
                    return;
                }
            }

            throw new Exception("未取得厂长官网分集 " + Find<TextBlock>("shareStatus").Text);
        }
        finally
        {
            autoSwitch = saved;
            CloseSharePreview();
        }
    }

    static string CzImage(string raw)
    {
        var url = WebUtility.HtmlDecode(raw).Trim();
        return Regex.IsMatch(url, @"\Ahttps://gimg[0-9]\.baidu\.com/gimg/app=2001&n=0&g=0n&fmt=jpeg&src=img\.czzy66\.com/[0-9]{4}/[0-9]{2}/[A-Za-z0-9_-]{1,100}\.(?:jpg|jpeg|webp|png)\z") ? url : null;
    }

    static BitmapSource DecodeIndexImage(byte[] data)
    {
        if (data.Length < 128 || data[0] != 0xff || data[1] != 0xd8)
            return null;
        using (var stream = new System.IO.MemoryStream(data, false))
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = stream;
            image.EndInit();
            if (image.PixelHeight < 80 || image.PixelHeight > 240)
                return null;
            image.Freeze();
            return image;
        }
    }

    bool indexImagesQueued;
    int indexDownloads;
    void QueueIndexImages()
    {
        if (!InIndex || indexImagesQueued || indexDownloads >= 3)
            return;
        indexImagesQueued = true;
        rows.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            indexImagesQueued = false;
            if (!InIndex || !rows.IsVisible)
                return;
            for (int i = 0; i < rows.Items.Count && indexDownloads < 3; i++)
            {
                var item = rows.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
                if (item == null)
                    continue;
                double y = item.TranslatePoint(new Point(), rows).Y;
                if (y >= rows.ActualHeight)
                    break;
                if (y + item.ActualHeight <= 0)
                    continue;
                var card = item.Content as Entry;
                if (card == null || card.Picture == null || card.Picture.Url == null)
                    continue;
                LoadIndexImage(card.Picture);
            }
        }));
    }

    async void LoadIndexImage(Entry.IndexPicture picture)
    {
        var url = picture.Url;
        picture.Url = null;
        indexDownloads++;
        try
        {
            using (var limit = new CancellationTokenSource(4500))
            using (var response = await feedProbe.GetAsync(url, limit.Token))
            {
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType == null || response.Content.Headers.ContentType.MediaType != "image/jpeg")
                    return;
                var bytes = await response.Content.ReadAsByteArrayAsync();
                var image = await Task.Run(() => DecodeIndexImage(bytes));
                if (image != null)
                    picture.Brush.ImageSource = image;
            }
        }
        catch (Exception)
        { /* Keep the numbered card if the artwork is unavailable. */
        }
        finally
        {
            indexDownloads--;
            QueueIndexImages();
        }
    }

    static List<Entry> CzTitles(string text)
    {
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (string line in text.Trim().Split(new[] { "$$$" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|');
            if (parts.Length < 2)
                continue;
            string id = parts[0].Trim(), name = WebUtility.HtmlDecode(parts[1]).Trim();
            if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,11}\z") || name.Length == 0 || name.Length > 100 || Regex.IsMatch(name, @"[\x00-\x1f<>]|://") || !seen.Add(id))
                continue;
            string detail = parts.Length > 3 ? WebUtility.HtmlDecode(parts[3]).Trim() : "";
            rows.Add(new Entry { Title = name, Label = "厂长", Number = (rows.Count + 1).ToString("D2"), IndexId = id, Picture = new Entry.IndexPicture { Url = parts.Length > 2 ? CzImage(parts[2]) : null }, Detail = detail.Length > 0 && detail.Length <= 48 ? detail : "厂长片目" });
            if (rows.Count >= 200)
                break;
        }

        if (rows.Count == 0 && !String.IsNullOrWhiteSpace(text) && text.Trim() != "$$")
            throw new Exception("厂长没有返回片目数据");
        return rows;
    }

    // Keep title metadata separate from playable providers and their 12-second search batch.
    string indexedTerm;
    DateTime indexExpires;
    Task<List<Entry>> indexRequest;
    CancellationTokenSource indexCancel;
    void ResetIndex()
    {
        var stop = indexCancel;
        indexRequest = null;
        indexCancel = null;
        indexedTerm = null;
        indexTiming = null;
        if (stop != null)
            stop.Cancel();
    }

    async Task<List<Entry>> FetchTitles(string term, CancellationTokenSource stop)
    {
        using (stop)
        {
            try
            {
                var bytes = await Get("https://czzy.xn--t75a.eu.org/czzysearch.php?wd=" + Uri.EscapeDataString(term), desktop, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                return CzTitles(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (indexCancel == stop)
                    indexCancel = null;
            }
        }
    }

    async void StartIndex(string term)
    {
        var pending = PrepareIndex(term);
        if (!pending.IsCompleted)
            Shortcuts();
        await pending;
    }

    async Task PrepareIndex(string term)
    {
        if (indexRequest != null && indexedTerm == term && DateTime.UtcNow < indexExpires && (!indexRequest.IsCompleted || indexRequest.Result != null))
            return;
        ResetIndex();
        indexedTerm = term;
        indexExpires = DateTime.UtcNow.AddMinutes(3);
        indexCancel = new CancellationTokenSource(10000);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        indexTiming = "正在检索…";
        var request = indexRequest = FetchTitles(term, indexCancel);
        await request;
        if (indexRequest == request)
            indexTiming = request.Result == null ? "未响应" : timer.ElapsedMilliseconds + " 毫秒 · " + request.Result.Count + " 项";
        if (indexRequest == request && sub != null && sub.Url == term && sub.Section == null && parent == null)
            Shortcuts();
    }

    string IndexCaption()
    {
        if (indexRequest == null || sub.Url != indexedTerm)
            return "厂长片目";
        if (!indexRequest.IsCompleted)
            return "厂长片目 …";
        var items = indexRequest.Result;
        return items == null ? "厂长片目 · 重试" : "厂长片目 " + items.Count;
    }

    static List<Entry> MatchTitles(List<Entry> titles, List<Entry> films)
    {
        var cards = titles.Select(x => x.CopyWebRow()).ToList();
        if (films == null)
            return cards;
        var playable = films.Where(x => x.IndexId == null && !IsMdd(x.Site) && (x.FilmId != null && x.Site != null && !x.Site.Cloud || x.LibPath != null)).ToArray();
        var candidates = playable.ToLookup(x => Canon(x.Title));
        var dated = playable.Where(x => Canon(WithoutReleaseYear(x.Title, x.Year)) != Canon(x.Title)).ToLookup(x => Canon(WithoutReleaseYear(x.Title, x.Year)));
        foreach (var g in cards.GroupBy(x => Canon(x.Title)))
        {
            if (g.Key == "")
                continue;
            if (g.Count() != 1)
            {
                if (candidates.Contains(g.Key) || dated.Contains(g.Key))
                {
                    foreach (var version in g.GroupBy(CzCount).Where(x => x.Key > 0 && x.Count() == 1))
                    {
                        var row = version.First();
                        row.IndexCount = version.Key;
                        row.Detail += "  ·  核对同名版本";
                    }
                }

                continue;
            }

            var card = g.First();
            var count = CzCount(card);
            string kind = count == 0 ? null : count == 1 ? "电影" : "剧集";
            var hits = candidates[g.Key].Where(x => CompatibleType(x.WorkType, kind)).ToArray();
            // The index has no reliable year. A year-suffixed result always needs a choice.
            bool byYear = hits.Length == 0;
            if (byYear)
                hits = dated[g.Key].Where(x => CompatibleType(x.WorkType, kind)).ToArray();
            if (hits.Length == 0)
                continue;
            if (byYear || hits.Length > 1 || hits[0].ShortForm)
            {
                card.IndexOptions = hits;
                card.Detail = hits.Length + (byYear ? " 个带年份候选" : " 个同名结果") + "  ·  选择版本  /  " + card.Detail;
                continue;
            }

            var match = hits[0];
            card.IndexMatch = match;
            card.Detail = Origin(match) + (match.Versions == null ? "" : " 等 " + match.Versions.Length + " 源") + (String.IsNullOrEmpty(match.Year) ? "" : "  ·  " + match.Year) + "  /  " + card.Detail;
        }

        return cards;
    }

    static int CzCount(Entry row)
    {
        var m = Regex.Match(row.Detail ?? "", @"^全\s*([1-9][0-9]{0,2})\s*集$");
        return m.Success ? Int32.Parse(m.Groups[1].Value) : 0;
    }

    static List<Entry> CzEdition(Entry film, List<Entry> parts, int count)
    {
        var result = new List<Entry>();
        if (!CompatibleType(film.WorkType, count == 1 ? "电影" : "剧集"))
            return result;
        foreach (var line in parts.GroupBy(e => e.Label))
        {
            var items = line.ToArray();
            if (items.Length != count || items.Any(e => e.ShortForm || !SameWork(e.Series, e.Year, film.Title, film.Year)))
                continue;
            if (count == 1)
            {
                var part = items[0];
                if (!part.Single || !(Canon(part.Title) == Canon(film.Title) || Regex.IsMatch(Canon(part.Title), @"^(?:HD|BD|高清|蓝光|正片|1080P|4K|超清)(?:中字|国语版?|原声|完整版)?$")))
                    continue;
            }
            else
            {
                var ids = new HashSet<string>(items.Select(e => EpisodeKey(e.Title)));
                if (!Enumerable.Range(1, count).All(n => ids.Contains("集" + n)))
                    continue;
            }

            result.AddRange(items);
        }

        return result;
    }

    async Task CheckIndexEditions(Entry card, int generation, int click)
    {
        var owner = sub;
        Func<bool> current = () => InIndex && sub == owner && version == generation && playing == click && list.Contains(card);
        var matching = (owner.IndexVideos ?? new List<Entry>()).SelectMany(x => x.Versions ?? new[] { x }).Where(x => Canon(x.Title) == Canon(card.Title) || Canon(WithoutReleaseYear(x.Title, x.Year)) == Canon(card.Title)).ToArray();
        // Gz can return the same title and release year for both a film and a series.
        var candidates = matching.Where(x => !Gz(x.Site) || !matching.Any(other => other != x && other.Site == x.Site && other.Year == x.Year)).Where(x => !x.ShortForm && !IsMdd(x.Site) && (x.FilmId != null && x.Site != null && !x.Site.Cloud || x.LibPath != null)).OrderByDescending(x => Regex.IsMatch(x.FilmId ?? "", @"^(gy|nl|ff|lz):")).ThenByDescending(x => x.NativeRow != null).Take(8).ToArray();
        int count = card.IndexCount;
        var verified = new Dictionary<Entry, List<Entry>>();
        status.Text = "正在核对《" + card.Title + "》的 " + count + " 集版本…";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using (var stop = new CancellationTokenSource(5000))
        {
            var jobs = candidates.Select(async film =>
            {
                try
                {
                    var parts = CzEdition(film, await ReadFilm(film, stop.Token), count);
                    if (parts.Count > 0 && !stop.IsCancellationRequested && current())
                    {
                        if (verified.Count == 0 && timer.ElapsedMilliseconds < 4500)
                            stop.CancelAfter(500);
                        verified[film] = parts;
                    }
                }
                catch (Exception)
                { /* Unavailable lines do not establish an edition. */
                }
            }).ToArray();
            await Task.WhenAny(Task.WhenAll(jobs), Task.Delay(5000, stop.Token));
            stop.Cancel();
        }

        if (!current() || sharePage != null || activeDeck != null)
            return;
        if (Environment.GetCommandLineArgs().Contains("--test"))
            Log("厂长分集核对 " + timer.ElapsedMilliseconds + "ms");
        if (verified.Count == 0)
        {
            FindPoster(card);
            return;
        }

        status.Text = "已核对分集，选择年份和来源";
        ShowIndexMenu(card, verified);
    }

    void RememberIndexSelection(Entry card)
    {
        var scroll = ResultsScroll(rows);
        sub.IndexSelected = card;
        sub.IndexOffset = scroll == null ? 0 : scroll.VerticalOffset;
        rows.SelectedItem = card;
    }

    ContextMenu openIndexMenu;
    void ShowIndexMenu(Entry card, Dictionary<Entry, List<Entry>> verified = null)
    {
        if (openIndexMenu != null)
            openIndexMenu.IsOpen = false;
        var menu = openIndexMenu = IndexMenu(card, verified);
        menu.Closed += (s, e) =>
        {
            if (openIndexMenu == menu)
                openIndexMenu = null;
        };
        menu.IsOpen = true;
    }

    ContextMenu IndexMenu(Entry card, Dictionary<Entry, List<Entry>> verified = null)
    {
        var owner = sub;
        int generation = version;
        Func<bool> current = () => InIndex && sub == owner && version == generation && list.Contains(card);
        var menu = new ContextMenu
        {
            PlacementTarget = rows.ItemContainerGenerator.ContainerFromItem(card) as UIElement ?? rows,
            MaxHeight = 440,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        foreach (var option in verified == null ? card.IndexOptions : verified.Keys.ToArray())
        {
            var label = (String.IsNullOrEmpty(option.Year) ? "年份未知" : option.Year + " 年") + (option.ShortForm ? "  ·  短剧" : option.WorkType == null ? "" : "  ·  " + option.WorkType) + "  ·  " + Origin(option) + (option.Versions == null ? "" : " 等 " + option.Versions.Length + " 源");
            if (verified != null)
                label = "全" + card.IndexCount + "集  ·  " + label;
            else if (Canon(option.Title) != Canon(card.Title))
                label = option.Title + "  ·  " + label;
            var item = new MenuItem
            {
                Header = label,
                Tag = option,
                ToolTip = option.Detail
            };
            item.Click += (s, e) =>
            {
                if (!current())
                    return;
                RememberIndexSelection(card);
                if (verified == null)
                {
                    Play(option);
                    return;
                }

                ++playing;
                sub.SearchPick = null;
                loading = false;
                versions = null;
                parent = list;
                oldFilter = query.Text;
                list = verified[option];
                query.Clear();
                Filter();
                Adjust();
                Find<TextBlock>("heading").Text = card.Title;
                status.Text = Origin(option) + "   ·   已核对 " + card.IndexCount + " 集，选择分集播放";
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var search = new MenuItem
        {
            Header = "继续全源查找"
        };
        search.Click += (s, e) =>
        {
            if (current())
                FindPoster(card);
        };
        menu.Items.Add(search);
        return menu;
    }

    // The title index and the in-flight first page belong to one query.
    async Task SwitchIndexTab(string mode)
    {
        var src = sub;
        bool shared = page == 1 && src.Searching && subscriptionSearch != null && parent == null && (src.Section == null && mode == CzSection || src.Section == CzSection && mode == null);
        if (src.Section == null)
            src.IndexVideos = list;
        src.PanAlternative = null;
        src.Section = mode;
        if (!shared)
        {
            ShowList(1);
            return;
        }

        ++playing;
        loading = true;
        query.Clear();
        list = mode == null ? src.IndexVideos : new List<Entry>();
        Find<Button>("next").IsEnabled = false;
        Filter();
        Adjust();
        if (mode == null)
        {
            status.Text = src.SearchSummary;
            return;
        }

        await SearchIndex(src, version);
    }

    void RefreshIndexMatches(Source src, List<Entry> films)
    {
        src.IndexVideos = films;
        if (sub != src || indexRequest == null || indexedTerm != src.Url || !indexRequest.IsCompleted || indexRequest.Result == null)
            return;
        var cards = parent ?? list;
        if (cards.Count == 0 || cards.Any(x => x.IndexId == null))
            return;
        var matched = MatchTitles(indexRequest.Result, films);
        if (matched.Count != cards.Count)
            return;
        var selectedRow = rows.SelectedItem as Entry;
        bool changed = false;
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var updated = matched[i];
            if (card.IndexId != updated.IndexId)
                continue;
            changed |= card.Detail != updated.Detail || (card.IndexMatch == null) != (updated.IndexMatch == null);
            card.IndexCount = updated.IndexCount;
            card.IndexOptions = updated.IndexOptions;
            card.IndexMatch = updated.IndexMatch;
            card.Detail = updated.Detail;
        }

        if (parent == null)
        {
            if (!changed)
                return;
            Filter(true);
            if (selectedRow != null && rows.Items.Contains(selectedRow))
                rows.SelectedItem = selectedRow;
        }
        else if (src.IndexSelected != null)
        {
            var picked = FindCard(films, src.SearchPick);
            if (picked != null && picked.Versions != versions)
            {
                versions = picked.Versions;
                Shortcuts();
            }
        }
    }

    async Task SearchIndex(Source src, int id)
    {
        status.Text = "正在搜索厂长片目…";
        await PrepareIndex(src.Url);
        if (id != version || sub != src || !InIndex || indexedTerm != src.Url || indexRequest == null)
            return;
        var request = indexRequest;
        var titles = await request;
        if (id != version || sub != src || !InIndex || request != indexRequest)
            return;
        loading = false;
        src.IndexSelected = null;
        if (titles == null)
            status.Text = "厂长检索暂不可用，可重新加载或切换到影视";
        else
        {
            list = MatchTitles(titles, src.IndexVideos);
            status.Text = list.Count > 0 ? CzHint : "厂长未找到匹配片目，可切换到影视继续查找";
        }

        Filter();
    }

    void AddSiteOptions(StackPanel strip, Button choice, bool wogg)
    {
        string name = wogg ? "玩偶" : "聚剧";
        string host = wogg ? "www.wogg.net" : "sidhub.cc";
        var origin = sub;
        string term = origin.Url;
        var menu = new ContextMenu();
        var manual = new MenuItem
        {
            Header = "留在" + name + "网页，手动操作",
            IsEnabled = SafeShareTitle(term) && SeedUrl(term, wogg) != null,
            ToolTip = "向 " + host + " 发送片名。仅这次打开网页时暂停自动换源，返回后关闭隐私会话。"
        };
        manual.Click += async (s, e) =>
        {
            if (sub != origin || origin.Url != term || !manual.IsEnabled)
                return;
            await OpenSeed(term, null, wogg, true);
        };
        menu.Items.Add(manual);
        choice.Margin = new Thickness(0, 0, 1, 0);
        choice.Padding = new Thickness(5, 7, 5, 7);
        var more = new Button
        {
            Content = "▾",
            ToolTip = name + "网页选项",
            Padding = new Thickness(4, 5, 4, 5),
            Margin = new Thickness(0, 0, 4, 0),
            ContextMenu = menu,
            Background = choice.Background
        };
        menu.PlacementTarget = more;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        more.Click += (s, e) => menu.IsOpen = true;
        strip.Children.Add(choice);
        strip.Children.Add(more);
    }

    void SearchTabs(StackPanel strip)
    {
        var modes = new List<string>
        {
            null
        };
        if (hasCz)
            modes.Add(CzSection);
        if (CanSearchDrive)
            modes.Add(DriveSection);
        if (cloudSites.Length > 0)
            modes.Add("cloud");
        if (hasSeed && (sub.Section == "cloud" || sub.Section == SeedPosts || cloudSites.Length == 0))
        {
            modes.Add(SeedPosts);
            modes.Add(SeedSection);
        }

        if (hasWoggWeb && (sub.Section == WoggSection || sub.Section == "cloud" || sub.Section == SeedPosts || cloudSites.Length == 0))
            modes.Add(WoggSection);
        if (ManualSite(UcSection) != null)
            modes.Add(UcSection);
        if (ManualSite(ZPanSection) != null)
            modes.Add(ZPanSection);
        foreach (string mode in modes)
        {
            var choice = new Button
            {
                Content = mode == null ? "影视" : mode == SeedPosts ? SeedPostsLabel : mode == WoggSection ? WoggLabel : mode == SeedSection ? SeedLabel : mode == CzSection ? IndexCaption() : mode == DriveSection ? "我的云盘" : mode == UcSection ? UcLabel : mode == ZPanSection ? ZPanLabel : "网盘与磁力",
                Background = sub.Section == mode ? selected : clear,
                Margin = new Thickness(0, 0, 6, 0)
            };
            if (modes.Count > 5 && rows.ActualWidth < 850)
            {
                choice.Padding = new Thickness(5, 7, 5, 7);
                choice.Margin = new Thickness(0, 0, 2, 0);
                choice.FontSize = 13;
                if (rows.ActualWidth > 0 && rows.ActualWidth < 715)
                {
                    if (mode == WoggSection)
                        choice.Content = "玩偶";
                    if (mode == SeedSection)
                        choice.Content = "聚剧网页";
                    if (mode == SeedPosts)
                        choice.Content = "聚剧频道";
                    if (mode == DriveSection)
                        choice.Content = "云盘";
                    if (mode == CzSection)
                        choice.Content = "厂长片目";
                    if (mode == "cloud")
                        choice.Content = "资源";
                }
            }

            if (mode == WoggSection)
            {
                if (sub.Section == mode)
                    choice.Content = "玩偶网页";
                choice.ToolTip = "手动将片名发送至 www.wogg.net，站点可能要求验证。" + (autoSwitch ? "首次加载失败时，自动用原片名搜索已启用的点播源。" : "");
                choice.Click += async (s, e) =>
                {
                    if (sub == null || !hasWoggWeb)
                        return;
                    if (sub.Section != mode)
                        await SwitchIndexTab(mode);
                    else if (!loading && SafeShareTitle(sub.Url))
                        await OpenSeed(sub.Url, null, true);
                };
                AddSiteOptions(strip, choice, true);
                continue;
            }

            if (mode == SeedSection)
            {
                choice.ToolTip = "手动将片名发送至 sidhub.cc，站点可能要求验证。" + (autoSwitch ? "首次加载失败时，自动用原片名搜索已启用的点播源。" : "");
                choice.Click += async (s, e) =>
                {
                    if (sub != null && hasSeed)
                        await OpenSeed(sub.Url);
                };
                AddSiteOptions(strip, choice, false);
                continue;
            }

            if (mode == "cloud" && IncludeSeed)
                choice.ToolTip = "包含聚剧频道，会将片名发送到 t.me。可在「搜索范围」关闭。";
            if (mode == SeedPosts)
                choice.ToolTip = "将片名发送到 t.me，检索 SeedHub 公开频道的网盘分享。";
            if (ManualMode(mode))
                choice.ToolTip = "手动通过明文 HTTP 向 " + ManualSite(mode).Name + " 发送片名。仅查看和复制分享链接。";
            if (mode == ZPanSection && autoSwitch && JPanAlternative(sub.Url) != null)
                choice.ToolTip += " 首次请求失败时用同一片名查询 JPan（HTTPS）。";
            if (mode == CzSection)
                choice.ToolTip = CzHint;
            if (mode == DriveSection)
                choice.ToolTip = "使用当前片名在已选 Windows 目录及其子目录中搜索";
            choice.Click += async (s, e) =>
            {
                if (sub == null || sub.Section == mode)
                    return;
                await SwitchIndexTab(mode);
            };
            strip.Children.Add(choice);
        }
    }

    void CheckIndexChoice(Entry card)
    {
        if (card.IndexOptions == null)
        {
            Play(card);
            return;
        }

        var menu = openIndexMenu ?? IndexMenu(card);
        var chosen = menu.Items.OfType<MenuItem>().Single(x =>
        {
            var film = x.Tag as Entry;
            return film != null && film.Year == "2023" && !film.ShortForm && film.Versions != null;
        });
        Log("同名结果 " + card.IndexOptions.Length + "，选择 " + chosen.Header);
        chosen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
    }

    async Task CheckCzEditions()
    {
        if (EpisodeKey("第10集.") != "集10" || EpisodeKey("第10集预告") == "集10" || WithoutReleaseYear("样片2 2024", "2024") != "样片2" || WithoutReleaseYear("样片22024", "2024") != "样片22024")
            throw new Exception("尾点或年份识别错误");
        var movie = new Entry
        {
            Title = "样片",
            Year = "2020"
        };
        var demo = new List<Entry>
        {
            new Entry
            {
                Series = "样片",
                Title = "第01集",
                Single = true,
                Label = "样例"
            }
        };
        if (CzEdition(movie, demo, 1).Count > 0)
            throw new Exception("误将剧集第一集作为电影");
        demo[0].Title = "HD";
        if (CzEdition(movie, demo, 1).Count != 1)
            throw new Exception("未识别单片");
        demo[0].Title = "第01集";
        demo.Add(new Entry { Series = "样片", Title = "第03集", Label = "样例" });
        if (CzEdition(movie, demo, 2).Count > 0)
            throw new Exception("未排除缺集版本");
        ChangeTab(true);
        ResetIndex();
        query.Text = "唐人街探案2";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        for (int i = 0; i < 150 && sub.Searching; i++)
            await Task.Delay(100);
        await SwitchIndexTab(CzSection);
        await WaitShelf();
        var cards = list;
        var selected = sub.IndexVideos.Where(x => x.Title == "唐人街探案2").ToArray();
        foreach (var group in selected)
        {
            if (group.Versions != null && group.Versions.Any(x => !CompatibleType(x.WorkType, group.WorkType)))
                throw new Exception("真实搜索结果片剧混组");
        }

        var gz = selected.SelectMany(x => x.Versions ?? new[] { x }).Where(x => Gz(x.Site)).ToArray();
        if (gz.Length > 0)
            Log("瓜子同名结果 " + String.Join(" / ", gz.Select(x => x.Year + " " + (x.WorkType ?? "类型未知"))));
        foreach (int count in new[]
        {
            16,
            1
        }

        )
        {
            var card = cards.Single(x => x.IndexCount == count);
            Play(card);
            for (int i = 0; i < 70 && InIndex && openIndexMenu == null; i++)
                await Task.Delay(100);
            var menu = openIndexMenu;
            if (menu == null || !menu.IsOpen)
                throw new Exception("未匹配 " + count + " 集版本 " + status.Text);
            var options = menu.Items.OfType<MenuItem>().Where(x => x.Tag is Entry).ToArray();
            Log("厂长全" + count + "集匹配 " + String.Join(" / ", options.Select(x => x.Header.ToString())));
            var chosen = options.OrderByDescending(x => Origin((Entry)x.Tag) == "光影").First();
            if (((Entry)chosen.Tag).Year != (count == 16 ? "2024" : "2018"))
                throw new Exception("年份不符");
            chosen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            if (parent != cards || !EpisodeGrid || list.GroupBy(e => e.Label).Any(g => g.Count() != count))
                throw new Exception("选集不符");
            await Watch(count == 1 ? list.First() : list.First(e => EpisodeKey(e.Title) == "集2"), true);
            Back();
            if (!InIndex || list != cards || rows.SelectedItem != card)
                throw new Exception("未返回原厂长片目");
        }

        Log("PASS 厂长同名电影、剧集核对和主窗口实播，返回原片目");
    }

    async Task CheckCzUnified(bool website = false, bool inside = false)
    {
        var demo = CzTitles("1|电影|||");
        var one = new Entry
        {
            Title = "电影",
            Site = new Catalog
            {
                Name = "样例"
            },
            FilmId = "1",
            Year = "2000"
        };
        var conflict = new Entry
        {
            Title = "电影",
            Site = one.Site,
            FilmId = "2",
            Year = "2022"
        };
        var ambiguous = MatchTitles(demo, new List<Entry> { one, conflict }).Single();
        if (ambiguous.IndexOptions == null || !ambiguous.IndexOptions.SequenceEqual(new[] { one, conflict }) || MatchTitles(demo, new List<Entry> { one }).Single().IndexMatch != one || ambiguous.IndexMatch != null || MatchTitles(CzTitles("1|电影|||$$$2|电影|||"), new List<Entry> { one }).Any(x => x.IndexMatch != null) || demo[0].IndexMatch != null)
            throw new Exception("同名或缓存隔离错误");
        Log("PASS 厂长同名冲突、重复片目和缓存隔离");
        var series = one.CopyWebRow();
        series.WorkType = "剧集";
        var movie = conflict.CopyWebRow();
        movie.WorkType = "电影";
        var dated = series.CopyWebRow();
        dated.Title += "2000";
        var multiple = CzTitles("1|电影||全12集");
        var single = CzTitles("2|电影||全1集");
        var choices = new List<Entry>
        {
            series,
            movie,
            dated
        };
        var suggested = MatchTitles(multiple, new List<Entry> { movie, dated }).Single();
        if (MatchTitles(multiple, choices).Single().IndexMatch != series || MatchTitles(single, choices).Single().IndexMatch != movie || MatchTitles(multiple, new List<Entry> { movie }).Single().IndexMatch != null || suggested.IndexMatch != null || suggested.IndexOptions == null || suggested.IndexOptions.Single() != dated || MatchTitles(single, new List<Entry> { dated }).Single().IndexOptions != null)
            throw new Exception("厂长集数、年份候选隔离错误");
        dated.Year = "2001";
        if (MatchTitles(multiple, new List<Entry> { dated }).Single().IndexOptions != null)
            throw new Exception("错误截断片名");
        Log("PASS 厂长按集数过滤片剧冲突，带年份候选仅供手动选择");
        ChangeTab(true);
        ResetIndex();
        if (inside)
        {
            recent.Remove("1|仙逆");
            sub = new Source
            {
                Category = "all",
                Section = CzSection,
                Name = "仙",
                Url = "仙",
                IndexVideos = new List<Entry>()
            };
            ShowList(1);
            await WaitShelf();
        }

        query.Text = "仙逆";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (indexRequest == null || indexedTerm != "仙逆")
            throw new Exception("未并行发起片目检索");
        var request = indexRequest;
        await WaitShelf();
        if (inside)
        {
            if (!InIndex || sub.Url != "仙逆" || list.Any(x => x.IndexId == null) || sub.IndexVideos == null)
                throw new Exception("厂长再搜时列表或关键词错误");
            var original = list;
            var first = original.Single(x => x.Title == "仙逆");
            for (int n = 0; n < 300 && sub.Searching && first.IndexMatch == null && first.IndexOptions == null; n++)
                await Task.Delay(50);
            if (first.IndexMatch == null && first.IndexOptions == null)
                throw new Exception("厂长页内未匹配到影视来源");
            Log("厂长再搜首个可选版本 " + timer.ElapsedMilliseconds + "ms，后台检索" + (sub.Searching ? "进行中" : "已完成"));
            for (int n = 0; n < 150 && sub.Searching; n++)
                await Task.Delay(100);
            if (list != original || sub.Searching)
                throw new Exception("后到的片库替换了厂长片目或未完成检索");
            Log("PASS 厂长页内重新搜索，保留 " + list.Count + " 个片目，并行返回 " + sub.IndexVideos.Count + " 个影视候选");
        }

        var matches = (inside ? sub.IndexVideos : list).Where(x => Canon(x.Title) == "仙逆" && x.Site != null).ToArray();
        var expected = matches.Single(x => x.Year == "2023" && !x.ShortForm && x.Versions != null);
        var titles = await request;
        if (titles == null || titles.Count == 0 || !IndexCaption().EndsWith(" " + titles.Count))
            throw new Exception("未取得厂长片目");
        Log("统一检索完成 " + timer.ElapsedMilliseconds + "ms，" + IndexCaption());
        timer.Restart();
        if (!inside)
            Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Content, IndexCaption())).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (request != indexRequest || !InIndex)
            throw new Exception("未复用厂长检索请求");
        Log("切到片目 " + timer.ElapsedMilliseconds + "ms");
        var previous = list;
        var card = list.Single(x => x.Title == "仙逆");
        if ((card.IndexOptions == null ? card.IndexMatch != expected : card.IndexMatch != null || !card.IndexOptions.Contains(expected)) || card.PlayId != null || card.Site != null)
            throw new Exception("片目和可播放源混淆");
        Capture(w, "cz-unified.png");
        if (website)
        {
            rows.UpdateLayout();
            var button = ShareButton(rows.ItemContainerGenerator.ContainerFromItem(card));
            if (button == null || !Equals(button.Tag, "czWebsite"))
                throw new Exception("缺少厂长官网入口");
            bool saved = autoSwitch;
            autoSwitch = true;
            try
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (sharePage == null || Window.GetWindow(sharePage) != w)
                    throw new Exception("未在原窗口打开官网");
                for (int n = 0; n < 180 && sharePage != null; n++)
                    await Task.Delay(100);
                if (sharePage != null)
                    throw new Exception("官网未触发回退，请单独验证官网可用性");
                if (card.IndexOptions != null)
                {
                    if (openIndexMenu == null || !openIndexMenu.IsOpen)
                        throw new Exception("官网失败未提示选择版本");
                    CheckIndexChoice(card);
                }
            }
            finally
            {
                autoSwitch = saved;
                CloseSharePreview();
            }
        }
        else
            CheckIndexChoice(card);
        for (int i = 0; i < 300 && parent == null; i++)
            await Task.Delay(100);
        if (parent != previous || !EpisodeGrid || sub.Section != CzSection)
            throw new Exception("未直接进入选集 " + status.Text);
        var track = list.First(x => x.Series == card.Title && EpisodeKey(x.Title) == EpisodeKey("01"));
        var deck = new Deck(this, track, true);
        try
        {
            await deck.Start(true, true);
            if (String.IsNullOrEmpty(deck.Actual) || deck.Actual == "厂长")
                throw new Exception("实际来源错误");
            Log("厂长同名直接选集，主窗口实播 " + deck.Actual);
        }
        finally
        {
            deck.Close();
        }

        Back();
        if (!InIndex || list != previous || rows.SelectedItem != card)
            throw new Exception("未返回厂长原片目");
        Log("PASS 厂长并行检索、复用同名分组、主窗口实播和返回");
    }

    async Task CheckCzImages()
    {
        const string sample = "https://gimg0.baidu.com/gimg/app=2001&n=0&g=0n&fmt=jpeg&src=img.czzy66.com/2025/05/demo-270x380.jpg";
        if (CzImage(sample) != sample || CzImage(sample.Replace(".com/gimg", ".com.invalid/gimg")) != null || CzImage(sample.Replace("img.czzy66.com", "other.example.org")) != null || CzImage(sample + "?q=2") != null || DecodeIndexImage(new byte[] { 71, 73, 70, 56 }) != null)
            throw new Exception("厂长海报校验失败");
        ChangeTab(true);
        sub = new Source
        {
            Category = "all",
            Section = CzSection,
            Url = "仙逆",
            Name = "仙逆"
        };
        ShowList(1);
        await WaitShelf();
        var cards = list;
        for (int n = 0; n < 80 && (indexImagesQueued || indexDownloads > 0 || !cards.Any(x => x.IndexArt.ImageSource != null)); n++)
            await Task.Delay(100);
        int loaded = cards.Count(x => x.IndexArt.ImageSource != null);
        if (!InIndex || loaded == 0 || cards.Any(x => x.PlayId != null || x.Number == null))
            throw new Exception("厂长海报未加载或片目误入播放队列");
        Filter(true);
        await Task.Delay(300);
        if (cards != list || cards.Count(x => x.IndexArt.ImageSource != null) != loaded)
            throw new Exception("刷新匹配时丢失海报");
        Capture(w, "cz-images.png");
        Log("PASS 厂长真实片目海报 " + loaded + " / " + cards.Count + "，占位图过滤、地址限制和刷新保留");
        if (MatchTitles(indexRequest.Result, null).Any(x => x.Picture.Url != null) || indexRequest.Result.Count(x => x.IndexArt.ImageSource != null) != loaded)
            throw new Exception("重复打开未复用海报");
        var old = sub;
        try
        {
            sub = new Source
            {
                Category = "all",
                Section = CzSection,
                Name = "滚动测试",
                Url = "滚动测试"
            };
            var raw = CzTitles("900|末行|https://gimg0.baidu.com/gimg/app=2001&n=0&g=0n&fmt=jpeg&src=img.czzy66.com/2025/05/e74733459f6762-270x380.jpg|全1集").Single();
            list = Enumerable.Range(1, 80).Select(n => new Entry { Title = "位置" + n, IndexId = n.ToString() }).Concat(new[] { raw }).ToList();
            Filter();
            await Task.Delay(350);
            if (raw.Picture.Url == null)
                throw new Exception("屏幕外海报提前加载");
            rows.ScrollIntoView(raw);
            for (int n = 0; n < 30 && raw.Picture.Url != null; n++)
                await Task.Delay(100);
            if (raw.Picture.Url != null)
                throw new Exception("未触发末行海报请求");
            Log("PASS 厂长海报仅在滚入可见区域时请求，重复打开复用结果");
        }
        finally
        {
            sub = old;
            list = cards;
            Filter();
        }
    }

    async Task CheckCz()
    {
        if (!hasCz || Providers("仙", false).Any(x => x.Name == "厂长"))
            throw new Exception("厂长检索范围错误");
        if (CzTitles("7|正常|||$$$7|重复|||$$$8|https://example.org|||$$$x|无效|||").Count != 1)
            throw new Exception("片目校验失败");
        ChangeTab(true);
        query.Text = "仙";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var tab = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => x.Content.ToString().StartsWith("厂长片目"));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        Log("厂长原始检索 仙 " + list.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        var previous = list;
        var poster = list.Single(x => x.Title == "仙逆");
        if (poster.PlayId != null || poster.FilmId != null || !InIndex)
            throw new Exception("片目误作播放源");
        await Task.Delay(350);
        Capture(w, "changzhang.png");
        timer.Restart();
        bool direct = poster.IndexMatch != null || poster.IndexOptions != null;
        CheckIndexChoice(poster);
        if (!direct)
        {
            for (int n = 0; loading && n < 160 && !list.Any(x => x.Title == poster.Title && x.Site != null); n++)
                await Task.Delay(100);
            Log("厂长片名转影视首条匹配 " + timer.ElapsedMilliseconds + "ms");
            var hit = list.First(x => x.Title == poster.Title && x.Site != null);
            Play(hit);
        }

        for (int i = 0; i < 450 && parent == null; i++)
            await Task.Delay(100);
        if (parent == null || !EpisodeGrid)
            throw new Exception("未进入选集 " + status.Text);
        var track = list.First(x => x.Series == poster.Title && EpisodeKey(x.Title) == EpisodeKey("01"));
        var deck = new Deck(this, track, true);
        try
        {
            await deck.Start(true, true);
            if (String.IsNullOrEmpty(deck.Actual) || deck.Actual == "厂长")
                throw new Exception("未识别实际播放源");
            Log("厂长片目 仙逆 第1集 实际播放 " + deck.Actual);
        }
        finally
        {
            deck.Close();
        }

        Back();
        if (!direct)
            Back();
        if (!InIndex || list != previous || rows.SelectedItem != poster || sub.Url != "仙")
            throw new Exception("片目返回失败");
        Log("PASS 厂长仅检索、跨源选集、主窗实播、返回片目");
    }
}
