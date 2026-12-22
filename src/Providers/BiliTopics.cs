using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    static List<Entry> BiliCollection(D video, string selectedBv)
    {
        var result = new List<Entry>();
        var season = Field(video, "ugc_season");
        string id = Read(season, "id"), name = RoomText(Read(season, "title"));
        if (Read(video, "bvid") != selectedBv || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,17}\z") || id != Read(video, "season_id") || !video.ContainsKey("is_season_display") || SiteFlag(video, "is_season_display") != "1" || name == "")
            return result;
        int sectionNumber = 0;
        var sections = Items(season, "sections").Take(100).ToList();
        foreach (var section in sections)
        {
            string group = RoomText(Read(section, "title"));
            string label = sections.Count == 1 ? "合集 · " + name : "合集 " + (++sectionNumber) + " · " + (group == "" ? name : group);
            var seen = new HashSet<string>();
            foreach (var ep in Items(section, "episodes").Take(1000))
            {
                string bv = Read(ep, "bvid"), title = RoomText(Read(ep, "title"));
                if (!Regex.IsMatch(bv, @"\ABV[A-Za-z0-9]{10}\z") || title == "" || Read(ep, "season_id", id) != id || Read(ep, "section_id", Read(section, "id")) != Read(section, "id"))
                    continue;
                var pages = Items(ep, "pages").Take(500).ToList();
                if (pages.Count == 0)
                    pages.Add(Field(ep, "page"));
                foreach (var part in pages)
                {
                    string cid = Read(part, "cid"), p = Read(part, "page");
                    if (!Regex.IsMatch(cid, @"\A[1-9][0-9]{0,17}\z") || !Regex.IsMatch(p, @"\A[1-9][0-9]{0,4}\z") || !seen.Add(bv + ":" + cid))
                        continue;
                    result.Add(new Entry { IsBiliCollection = true, Label = label, Number = seen.Count.ToString(), Title = title + (pages.Count > 1 ? "   P" + p + " " + RoomText(Read(part, "part")) : ""), Detail = name, BV = bv, Cid = cid, Part = p, UA = desktop });
                    if (result.Count >= 2000)
                        break;
                }

                if (result.Count >= 2000)
                    break;
            }

            if (result.Count >= 2000)
                break;
        }

        if (!result.Any(x => x.BV == selectedBv) || !result.Any(x => x.BV != selectedBv))
            result.Clear();
        return result;
    }

    // Read only the public page's serialized data. Never evaluate script expressions.
    const string BiliString = @"""(?:[^""\\]|\\.)*""";
    static readonly Regex BiliArguments = new Regex(@"\G(" + BiliString + @"|void 0|null|true|false|-?[0-9.]+(?:[eE][+-]?\d+)?)(?:,|$)", RegexOptions.None, TimeSpan.FromSeconds(1));
    static readonly Regex BiliFields = new Regex(BiliString + @"|(?:\{|,)(type|author|bvid|title|pic|duration|play|numPages|page):(" + BiliString + @"|[\w$]+)", RegexOptions.None, TimeSpan.FromSeconds(1));
    static string BiliDuration(string raw)
    {
        var split = raw.Split(':');
        int min, sec;
        if (split.Length != 2 || !Int32.TryParse(split[0], out min) || !Int32.TryParse(split[1], out sec) || min < 0 || sec < 0 || sec >= 60)
            return raw;
        return (min < 60 ? "" : (min / 60) + ":") + (min % 60).ToString("00") + ":" + sec.ToString("00");
    }

    static List<Entry> OfficialCards(string html)
    {
        var list = new List<Entry>();
        var seen = new HashSet<string>();
        // Only use the main poster link. Movies commonly point to an episode instead of a season.
        foreach (Match card in Regex.Matches(html, @"<a class=""media-card-image"" href=""https://www\.bilibili\.com/bangumi/play/((?:ss|ep)[1-9][0-9]{0,11})(?:\?[^""]*)?""[^>]*>(.{1,5000}?)</a>", RegexOptions.Singleline, TimeSpan.FromSeconds(1)))
        {
            string link = card.Groups[1].Value, body = card.Groups[2].Value;
            string id = link.StartsWith("ss") ? link.Substring(2) : link;
            var img = Regex.Match(body, @"<img src=""([^""]+)"" alt=""([^""]+)""");
            string title = RoomText(System.Net.WebUtility.HtmlDecode(img.Groups[2].Value));
            if (title.Length == 0 || !seen.Add(id))
                continue;
            string badge = RoomText(Regex.Match(body, @"class=""media-card-image-tag""[^>]*>([^<]+)").Groups[1].Value);
            list.Add(new Entry { Season = id, Title = title, Label = "B 站", Image = Cover(img.Groups[1].Value.Split('@')[0]), Detail = badge == "" ? "官方片库" : badge });
        }

        return list;
    }

    static async Task<List<Entry>> OfficialSearch(Source src, int page, CancellationToken stop)
    {
        string kind = src.Category == "biliAnime" ? "bangumi" : "pgc";
        string url = "https://search.bilibili.com/" + kind + "?keyword=" + Uri.EscapeDataString(src.Url) + "&page=" + page;
        var html = Encoding.UTF8.GetString(await Get(url, desktop, stop));
        stop.ThrowIfCancellationRequested();
        bool more;
        var cards = BiliResults(html, page, out more, true);
        if (!more)
            foreach (var card in cards)
                card.LastPage = page;
        return cards;
    }

    static List<Entry> BiliResults(string html, int page, out bool more, bool official = false)
    {
        more = false;
        int start = html.IndexOf("window.__pinia=(function(", StringComparison.Ordinal);
        if (start < 0)
            throw new IOException("未收到 B 站公开搜索页");
        start += "window.__pinia=(function(".Length;
        int args = html.IndexOf("){return", start, StringComparison.Ordinal);
        int end = html.IndexOf("))</script>", start, StringComparison.Ordinal);
        int data = html.IndexOf("searchTypeResponse:{searchTypeResponse:{", start, StringComparison.Ordinal);
        if (args < start || data < args || end < data || args - start > 32000)
            throw new IOException("B 站页面结构已变化");
        int tail = html.LastIndexOf("}(", end, StringComparison.Ordinal);
        if (tail < data)
            throw new IOException("未收到 B 站视频列表");
        var names = html.Substring(start, args - start).Split(',');
        var tokens = html.Substring(tail + 2, end - tail - 2);
        var values = new Dictionary<string, string>();
        var decoder = new JavaScriptSerializer();
        Func<string, string> literal = s => s.StartsWith("\"") ? decoder.Deserialize<string>(s) : s == "null" || s == "void 0" ? "" : s;
        int n = 0;
        foreach (Match m in BiliArguments.Matches(tokens))
        {
            if (n >= names.Length)
                break;
            values[names[n++]] = literal(m.Groups[1].Value);
        }

        if (n != names.Length)
            throw new IOException("未识别 B 站页面参数");
        var seen = new HashSet<string>();
        var list = new List<Entry>();
        var row = new D();
        Action finish = () =>
        {
            string bv = Read(row, "bvid"), title = RoomText(Read(row, "title"));
            if (Read(row, "type") != "video" || !Regex.IsMatch(bv, @"\ABV[A-Za-z0-9]{10}\z") || title.Length == 0 || !seen.Add(bv))
                return;
            list.Add(new Entry { Title = title, Label = "视频", Number = BiliDuration(Read(row, "duration")), BV = bv, Image = Cover(Read(row, "pic")), Detail = RoomText(Read(row, "author")) + "   " + Read(row, "play") + " 次播放" });
        };
        int pages = -1, current = -1;
        foreach (Match m in BiliFields.Matches(html.Substring(data, tail - data)))
        {
            if (!m.Groups[1].Success)
                continue;
            string key = m.Groups[1].Value, raw = m.Groups[2].Value, value;
            if (!values.TryGetValue(raw, out value))
                value = literal(raw);
            if (key == "page" && current < 0)
            {
                Int32.TryParse(value, out current);
                continue;
            }

            if (key == "numPages" && pages < 0)
            {
                Int32.TryParse(value, out pages);
                if (official && current >= 0)
                    break;
                continue;
            }

            if (key == "type")
            {
                finish();
                row.Clear();
            }

            row[key] = value;
        }

        if (official)
            list = OfficialCards(html.Substring(0, start));
        else
            finish();
        if (current != page || pages < 0 || list.Count == 0 && page <= pages)
            throw new IOException("B 站未返回所选页");
        more = page < pages;
        return list;
    }

    static async Task<List<Entry>> BiliSearch(Source src, int page, CancellationToken stop)
    {
        var choice = src.BiliChoice;
        string word = choice.ContainsKey("tid") && choice["tid"] != "0" ? choice["tid"] : src.Url;
        string url = "https://search.bilibili.com/video?keyword=" + Uri.EscapeDataString(word) + "&page=" + page;
        foreach (string key in new[]
        {
            "duration",
            "order"
        }

        )
            if (choice.ContainsKey(key) && choice[key] != "0")
                url += "&" + key + "=" + Uri.EscapeDataString(choice[key]);
        var html = Encoding.UTF8.GetString(await Get(url, desktop, stop));
        stop.ThrowIfCancellationRequested();
        bool more;
        var videos = BiliResults(html, page, out more);
        stop.ThrowIfCancellationRequested();
        src.MoreBili = more;
        if (!more)
            foreach (var video in videos)
                video.LastPage = page;
        return videos;
    }

    bool InBiliSearch
    {
        get
        {
            return sub != null && sub.Category == "search" && parent == null;
        }
    }

    async Task ShowBiliVideos(Source src, int p, int id)
    {
        status.Text = "正在读取 B 站视频…";
        using (var batch = new CancellationTokenSource(12000))
        {
            subscriptionSearch = batch;
            try
            {
                var videos = await BiliSearch(src, p, batch.Token);
                if (id != version)
                    return;
                list = videos;
                Find<Button>("next").IsEnabled = src.MoreBili;
                status.Text = videos.Count > 0 ? "B 站   ·   点击视频选集，在主窗口播放" : "暂无视频，可更换筛选条件";
            }
            catch (Exception ex)
            {
                if (id == version)
                    status.Text = "B 站搜索暂不可用，可重试或返回专题。" + ex.Message;
            }
            finally
            {
                if (subscriptionSearch == batch)
                    subscriptionSearch = null;
                if (version == id)
                {
                    loading = false;
                    Filter();
                }
            }
        }
    }

    static bool ValidBiliTopic(D row)
    {
        string word = Read(row, "type_id").Trim();
        return word.Length > 0 && word.Length <= 100 && word != "peizhi" && !word.Any(Char.IsControl) && !String.IsNullOrWhiteSpace(Read(row, "type_name"));
    }

    // Only persist the public topic names and the three controls understood by this client.
    static D TopicDocument(string text)
    {
        var data = Json(text.TrimStart('\uFEFF'));
        var classes = Items(data, "class").Where(ValidBiliTopic).Take(1000).Select(x => new D { { "type_id", Read(x, "type_id") }, { "type_name", Read(x, "type_name") } }).ToList();
        if (classes.Count == 0)
            throw new IOException("B 站专题没有可用分类");
        var filters = new D();
        var source = Field(data, "filters");
        foreach (var topic in classes)
        {
            var key = Read(topic, "type_id");
            var controls = Items(source, key).Where(f => new[] { "tid", "duration", "order" }.Contains(Read(f, "key"))).GroupBy(f => Read(f, "key")).Select(g => g.First()).Select(f => new D { { "key", Read(f, "key") }, { "name", Read(f, "name") }, { "value", Items(f, "value").Where(o => Read(o, "n") != "" && Read(o, "v") != "" && Read(o, "v").Length <= 100).Take(500).Select(o => new D { { "n", Read(o, "n") }, { "v", Read(o, "v") } }).ToArray() } }).ToArray();
            if (controls.Length > 0)
                filters[key] = controls;
        }

        return new D
        {
            {
                "class",
                classes
            },
            {
                "filters",
                filters
            }
        };
    }

    static async Task<List<Entry>> TopicPage(Source src, Func<Task<byte[]>> download)
    {
        if (src.TopicData != null)
            return BiliTopics(src, src.TopicData);
        string key = "bili-topics-v1-" + FileKey(src.Url);
        D cached = null;
        var fresh = src.RefreshTopic ? null : CachedText(key, 360);
        var text = fresh ?? CachedText(key, 30 * 24 * 60);
        if (text != null)
            try
            {
                cached = TopicDocument(text);
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (IOException)
            {
            }

        if (cached != null && fresh != null)
            src.TopicData = cached;
        else
        {
            try
            {
                var bytes = await download();
                if (bytes.Length > 2000000)
                    throw new IOException("专题分类文件过大");
                var data = TopicDocument(Encoding.UTF8.GetString(bytes));
                SaveText(key, new JavaScriptSerializer { MaxJsonLength = 8000000 }.Serialize(data));
                src.TopicData = data;
            }
            catch (Exception)
            {
                if (cached == null)
                    throw;
                src.TopicData = cached;
            }
        }

        src.RefreshTopic = false;
        return BiliTopics(src, src.TopicData);
    }

    static List<Entry> BiliTopics(Source src, D data)
    {
        var filters = Field(data, "filters");
        var classes = Items(data, "class").Where(ValidBiliTopic).Take(1000).GroupBy(x => Read(x, "type_id")).Select(g => g.First()).ToList();
        // Only share identical sort and duration controls within this topic document.
        // Category choices contain search terms specific to a single class.
        var declared = classes.SelectMany(x => Items(filters, Read(x, "type_id"))).ToList();
        var common = new List<D>();
        foreach (string key in new[]
        {
            "order",
            "duration"
        }

        )
        {
            var controls = declared.Where(f => Read(f, "key") == key).ToList();
            if (controls.Count == 0)
                continue;
            Func<D, IEnumerable<Tuple<string, string>>> signature = f => Items(f, "value").Select(o => Tuple.Create(Read(o, "v") == "0" ? "" : Read(o, "n"), Read(o, "v")));
            var first = signature(controls[0]).ToList();
            if (first.Count > 0 && first[0].Item2 == "0" && controls.All(f => signature(f).SequenceEqual(first)))
                common.Add(controls[0]);
        }

        return classes.Select(x => new Entry { Title = Read(x, "type_name"), Label = "分类", Detail = src.Name + "   /   " + src.Section, Keyword = Read(x, "type_id"), BiliFilters = Items(filters, Read(x, "type_id")).Concat(common).Where(f => new[] { "tid", "duration", "order" }.Contains(Read(f, "key"))).GroupBy(f => Read(f, "key")).Select(g => g.First()).ToArray() }).ToList();
    }

    void CloseTopicPanel()
    {
        var panel = Find<Grid>("topicPanel");
        if (panel.Visibility != Visibility.Visible)
            return;
        panel.Visibility = Visibility.Collapsed;
        Find<WrapPanel>("topicOptions").Children.Clear();
        Find<TextBox>("topicQuery").Clear();
    }

    void FilterTopicPanel()
    {
        string term = Find<TextBox>("topicQuery").Text.Trim();
        Find<TextBlock>("topicHint").Visibility = term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        int count = 0;
        foreach (Button button in Find<WrapPanel>("topicOptions").Children)
        {
            bool match = ((string)button.Content).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
            button.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match)
                count++;
        }

        Find<TextBlock>("topicCount").Text = count == 0 ? "没有匹配项" : "分类  ·  " + count + " 项";
        Find<ScrollViewer>("topicScroll").ScrollToTop();
    }

    void SetupTopicPanel()
    {
        var panel = Find<Grid>("topicPanel");
        Find<Button>("topicClose").Click += (s, e) => CloseTopicPanel();
        Find<Border>("topicShade").MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            CloseTopicPanel();
        };
        var input = Find<TextBox>("topicQuery");
        input.TextChanged += (s, e) => FilterTopicPanel();
        panel.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape)
            {
                e.Handled = true;
                CloseTopicPanel();
            }

            if (e.Key == System.Windows.Input.Key.Enter && input.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                var hit = Find<WrapPanel>("topicOptions").Children.OfType<Button>().FirstOrDefault(b => b.Visibility == Visibility.Visible);
                if (hit != null)
                    hit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
    }

    void OpenTopicPanel(List<D> options, D active, Action<D> apply)
    {
        CloseTopicPanel();
        var wrap = Find<WrapPanel>("topicOptions");
        foreach (var opt in options)
        {
            var button = new Button
            {
                Content = Read(opt, "n"),
                ToolTip = Read(opt, "v"),
                Background = opt == active ? selected : clear,
                Margin = new Thickness(0, 0, 5, 5),
                MaxWidth = 300
            };
            button.Click += (s, e) =>
            {
                CloseTopicPanel();
                apply(opt);
            };
            wrap.Children.Add(button);
        }

        Find<Grid>("topicPanel").Visibility = Visibility.Visible;
        FilterTopicPanel();
        Find<TextBox>("topicQuery").Focus();
    }

    void BiliButtons(StackPanel strip, Source src)
    {
        foreach (var filter in src.BiliFilters)
        {
            string key = Read(filter, "key");
            var options = Items(filter, "value").Where(x => Read(x, "n") != "" && Read(x, "v") != "" && Read(x, "v").Length <= 100).Take(500).ToList();
            if (options.Count == 0)
                continue;
            if (key == "tid" && Read(options[0], "v") != "0" && Read(options[0], "v") != src.Url)
                options.Insert(0, new D { { "n", "原分类" }, { "v", "0" } });
            Action<D> apply = opt =>
            {
                if (sub != src || parent != null)
                    return;
                src.BiliChoice[key] = Read(opt, "v");
                ShowList(1);
            };
            var active = src.BiliChoice.ContainsKey(key) ? options.FirstOrDefault(x => Read(x, "v") == src.BiliChoice[key]) : null;
            var label = Read(active ?? options[0], "n");
            if (label == "全部")
                label = "全部" + Read(filter, "name");
            var button = new Button
            {
                Content = label + "  ▾",
                ToolTip = Read(filter, "name"),
                Background = selected,
                MaxWidth = 154,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Func<ContextMenu> buildMenu = () =>
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = button,
                    MaxHeight = 440,
                    Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
                };
                foreach (var opt in options)
                {
                    var item = new MenuItem
                    {
                        Header = Read(opt, "n"),
                        IsChecked = opt == (active ?? options[0])
                    };
                    item.Click += (sender, ev) => apply(opt);
                    menu.Items.Add(item);
                }

                return menu;
            };
            button.Tag = buildMenu;
            button.Click += (s, e) =>
            {
                if (options.Count > 20)
                    OpenTopicPanel(options, active ?? options[0], apply);
                else
                {
                    CloseTopicPanel();
                    buildMenu().IsOpen = true;
                }
            };
            strip.Children.Add(button);
        }
    }

    async Task CheckOfficialSearch()
    {
        const string sample = @"<a class=""media-card-image"" href=""https://www.bilibili.com/bangumi/play/ss123?story_mode=1""><img src=""//i0.hdslb.com/a.jpg@362w"" alt=""&lt;em&gt;片名&lt;/em&gt;""><div class=""media-card-image-tag"">大会员</div></a>";
        var cards = OfficialCards(sample + sample + sample.Replace("ss123", "ss124") + sample.Replace("www.bilibili.com", "other.example"));
        cards.Add(new Entry { Title = "片名", FilmId = "1" });
        if (cards.Count != 3 || cards[0].Detail != "大会员" || cards[1].Season != "124" || cards[0].Title != "片名" || GroupFilms(cards, "片名").Count != 3)
            throw new IOException("官方片库同名分季、角标或站点限制错误");
        var oldScope = ParseScope("{\"search\":0}");
        if (oldScope["biliAnime"] != 0 || oldScope["biliMedia"] != 0)
            throw new IOException("旧配置中关闭的 B 站被启用");
        ChangeTab(true);
        await WaitShelf();
        var saved = scopeLevels;
        try
        {
            scopeLevels = AvailableProviders("", true).Select(ScopeKey).Distinct().ToDictionary(k => k, k => k == "biliAnime" || k == "biliMedia" ? 1 : 0);
            if (Providers("", true).Count() != 2 || Providers("", false).Any())
                throw new IOException("官方片库搜索范围错误");
            var provider = Providers("中国", true).Single(s => s.Category == "biliMedia");
            var first = await SearchProvider(provider, 1, CancellationToken.None);
            var second = await SearchProvider(provider, 2, CancellationToken.None);
            if (!HasNextPage(first, 1) || second.Count == 0 || second.All(x => first.Any(y => y.Season == x.Season)))
                throw new IOException("官方影视翻页错误");
            Log("PASS 官方影视 中国 第 1、2 页 " + first.Count + " / " + second.Count + " 项");
            var movie = first.Concat(second).First(x => x.Season.StartsWith("ep"));
            var parts = await Episodes(movie);
            if (!parts.Any(x => "ep" + x.EP == movie.Season))
                throw new IOException("电影分集编号错误");
            Log("PASS 官方电影 " + movie.Title + " " + movie.Season + " 详情匹配");
            foreach (var term in new[]
            {
                "我在故宫修文物",
                "那年那兔那些事儿"
            }

            )
            {
                recent.Clear();
                parent = null;
                versions = null;
                query.Clear();
                sub = new Source
                {
                    Category = "all",
                    Name = term,
                    Url = term
                };
                await SearchAll(sub, 1, ++version);
                Log(term + " " + String.Join(" / ", scopeTiming.Select(x => x.Key + " " + x.Value)) + " " + String.Join("、", list.Take(5).Select(x => x.Title + " " + x.Season)));
                string expected = term == "我在故宫修文物" ? "B 站影视" : "B 站番剧";
                var film = list.First(x => x.Detail.StartsWith(expected) && x.Title.Contains(term) && x.Season != null && x.Image != null && x.Versions == null);
                if (term == "我在故宫修文物")
                    continue;
                var old = list;
                Play(film);
                for (int i = 0; i < 150 && parent == null; i++)
                    await Task.Delay(100);
                if (parent != old || list.Count == 0 || list[0].EP == null)
                    throw new IOException("官方分集读取失败 " + status.Text);
                var deck = new Deck(this, list[0], true);
                try
                {
                    await deck.Start(true);
                    deck.AssertFrames();
                }
                finally
                {
                    deck.Close();
                }

                Back();
                if (parent != null || !list.Contains(film))
                    throw new IOException("未返回官方片库结果");
            }

            Log("PASS 官方影视和番剧统一检索、选集、原生实播和返回");
        }
        finally
        {
            scopeLevels = saved;
            recent.Clear();
        }
    }

    async Task CheckBiliOptions()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => x.Name == "B 站");
        SelectSection(sections.Single(x => x.Section == "明星 MV"));
        await WaitShelf();
        var mv = list.Single(x => x.Keyword == "MV");
        var artist = list.Single(x => x.Keyword == "阿黛尔MV");
        if (!artist.BiliFilters.Any(f => Read(f, "key") == "duration") || !artist.BiliFilters.Any(f => Read(f, "key") == "order") || artist.BiliFilters.Any(f => Read(f, "key") == "tid"))
            throw new IOException("歌手分类筛选继承不正确");
        Play(mv);
        await WaitShelf();
        Action show = () =>
        {
            var button = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.ToolTip, "分类"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Find<Grid>("topicPanel").Visibility != Visibility.Visible)
                throw new IOException("长分类选择器未打开");
        };
        show();
        var input = Find<TextBox>("topicQuery");
        var choices = Find<WrapPanel>("topicOptions").Children.OfType<Button>();
        int total = choices.Count();
        if (total < 21 || !choices.Any(x => Equals(x.Content, "原分类")))
            throw new IOException("缺少原分类");
        var before = list;
        int id = version;
        input.Text = "无法匹配的歌手123";
        if (choices.Any(x => x.Visibility == Visibility.Visible))
            throw new IOException("空结果错误");
        input.Text = "周";
        await Task.Delay(280);
        Capture(w, "bili-options.png");
        input.Text = "周杰伦";
        var pick = choices.Single(x => x.Visibility == Visibility.Visible);
        if (list != before || version != id)
            throw new IOException("本地筛选触发了请求");
        pick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (sub.BiliChoice["tid"] != "周杰伦MV4K" || !list.Any(x => x.Title.Contains("周杰伦")))
            throw new IOException("选择歌手失败");
        Log("MV 选项 " + total + " 项，周杰伦 " + list.Count + " 条");
        show();
        choices.Single(x => Equals(x.Content, "原分类")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (sub.BiliChoice["tid"] != "0" || sub.Url != "MV" || input.Text != "")
            throw new IOException("还原 MV 分类失败");
        show();
        Back();
        await WaitShelf();
        if (Find<Grid>("topicPanel").Visibility != Visibility.Collapsed)
            throw new IOException("返回后仍显示分类选择器");
        Log("PASS 长分类本地筛选、歌手搜索、还原关键词与返回");
    }

    async Task CheckBiliCollection()
    {
        var sample = Json(@"{'bvid':'BV1234567890','season_id':7,'is_season_display':true,'ugc_season':{'id':7,'title':'示例','sections':[
   {'id':8,'title':'同名','episodes':[
    {'bvid':'BV1234567890','title':'当前','pages':[{'page':1,'cid':11},{'page':2,'cid':12},{'page':1,'cid':11}]},
    {'bvid':'BV1234567891','title':'错组','section_id':9,'page':{'page':1,'cid':13}}]},
   {'id':9,'title':'同名','episodes':[
    {'bvid':'BV1234567891','title':'下一条','page':{'page':1,'cid':14}},
    {'bvid':'BV1234567892','title':'无效','page':{'page':1,'cid':'-1'}}]}]}}");
        var groups = BiliCollection(sample, "BV1234567890");
        if (!groups.Select(x => x.Cid).SequenceEqual(new[] { "11", "12", "14" }) || groups[0].Label == groups[2].Label || groups[1].Part != "2" || BiliCollection(sample, "BV1234567891").Count != 0)
            throw new IOException("合集分区或去重错误");
        sample["is_season_display"] = false;
        if (BiliCollection(sample, "BV1234567890").Count != 0)
            throw new IOException("错误显示隐藏合集");
        Log("PASS 同名合集分区、分集去重、视频归属与隐藏状态");
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => x.Name == "B 站");
        SelectSection(sections.Single(x => x.Section == "明星 MV"));
        await WaitShelf();
        var video = new Entry
        {
            Title = "葡萄成熟时",
            BV = "BV1NwSwzWEFd"
        };
        var direct = await Episodes(video);
        if (direct.Any(x => x.BV != video.BV || x.IsBiliCollection))
            throw new IOException("合集混入单条视频");
        var old = list;
        Play(video);
        for (int i = 0; i < 150 && parent == null; i++)
            await Task.Delay(100);
        if (parent != old || rows.Items.Count != direct.Count || !list.Any(x => x.IsBiliCollection))
            throw new IOException("未加载独立合集 " + status.Text);
        var first = list.First(x => x.IsBiliCollection);
        Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => Equals(x.Tag, first.Label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var shown = rows.Items.Cast<Entry>().ToArray();
        if (shown.Length < 2 || shown.Any(x => !x.IsBiliCollection || x.Label != first.Label) || shown[0].BV == shown[1].BV)
            throw new IOException("合集队列或分区异常");
        Log("B 站 " + first.Label + " " + shown.Length + " 项，原分集 " + direct.Count + " 项");
        var deck = new Deck(this, shown[0], true);
        try
        {
            await deck.Start(true);
            await deck.VerifyBiliNext();
        }
        finally
        {
            deck.Close();
        }

        if (line != first.Label || rows.Items.Count != shown.Length)
            throw new IOException("未保留合集");
        Back();
        if (list != old)
            throw new IOException("未返回专题");
        Log("PASS B 站合集跨 BV 主窗连播、弹幕切换、原分集隔离与返回");
    }

    async Task CheckTopicCache()
    {
        var topics = sources.Where(s => s.Category == "bv" && s.Url != null).ToList();
        if (topics.Count == 0)
            throw new IOException("缺少远程专题");
        Func<Source, Source> clone = s => new Source
        {
            Name = s.Name,
            Section = s.Section,
            Category = "bv",
            Url = s.Url
        };
        Func<List<Entry>, string> signature = items => new JavaScriptSerializer().Serialize(items.Select(x => new { x.Title, x.Keyword, x.BiliFilters }));
        var fresh = await Task.WhenAll(topics.Select(s =>
        {
            var copy = clone(s);
            copy.RefreshTopic = true;
            return Catalog(copy, 1);
        }));
        int calls = 0;
        Func<Task<byte[]>> offline = () =>
        {
            calls++;
            throw new TaskCanceledException();
        };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var restored = await Task.WhenAll(topics.Select(s => TopicPage(clone(s), offline)));
        long ms = timer.ElapsedMilliseconds;
        if (calls != 0 || !fresh.Select(signature).SequenceEqual(restored.Select(signature)))
            throw new IOException("专题缓存未复用或筛选项不符");
        var test = clone(topics[0]);
        test.RefreshTopic = true;
        var fallback = await TopicPage(test, offline);
        var invalid = clone(topics[0]);
        invalid.RefreshTopic = true;
        var prior = await TopicPage(invalid, () => Task.FromResult(Encoding.UTF8.GetBytes("{'class':[]}")));
        if (calls != 1 || signature(fallback) != signature(fresh[0]) || signature(prior) != signature(fresh[0]) || signature(await TopicPage(clone(test), offline)) != signature(fresh[0]) || calls != 1)
            throw new IOException("无效响应覆盖专题缓存");
        Log("PASS B 站专题重建 " + topics.Count + " 组 " + restored.Sum(x => x.Count) + " 分类 " + ms + "ms，零网络请求，强制刷新、超时和空分类隔离");
    }

    async Task CheckBiliTopics()
    {
        var topics = sources.Where(s => s.Category == "bv").ToList();
        if (topics.Count == 0)
            throw new IOException("无 B 站专题");
        var groups = await Task.WhenAll(topics.Select(s => Catalog(s, 1)));
        var failures = new List<string>();
        foreach (var group in groups)
        {
            if (group.Count == 0 || group.Any(x => x.Keyword == "peizhi") || !group.Any(x => x.BiliFilters.Length > 0))
                throw new IOException("专题分类错误");
            var topic = group[0];
            try
            {
                var videos = await Catalog(new Source { Category = "search", Url = topic.Keyword }, 1);
                if (videos.Count == 0 || videos.Any(x => String.IsNullOrEmpty(x.BV) || String.IsNullOrEmpty(x.Title)))
                    throw new IOException("视频列表无效");
                Log("PASS " + topic.Detail + " " + group.Count + " 分类，" + topic.Keyword + " " + videos.Count + " 项");
            }
            catch (Exception ex)
            {
                failures.Add(topic.Detail);
                Log("专题失败 " + topic.Detail + " " + ex.Message);
            }
        }

        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => x.Name == "B 站");
        SelectSection(topics.Single(x => x.Section == "小学课堂"));
        await WaitShelf();
        Play(list.First(x => x.Keyword == "1年级语文"));
        await WaitShelf();
        var src = sub;
        if (!InBiliSearch || !Find<Button>("next").IsEnabled)
            throw new IOException("未找到视频");
        var first = list;
        Log("专题首页 " + first.Count + " " + first.First().Detail);
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.First().BV == first.First().BV)
            throw new IOException("专题翻页失败");
        Log("专题第二页 " + list.Count);
        foreach (string filter in new[]
        {
            "人教版",
            "60分钟以上"
        }

        )
        {
            var menu = Find<StackPanel>("shortcuts").Children.OfType<Button>().Select(b => ((Func<ContextMenu>)b.Tag)());
            var choice = menu.SelectMany(m => m.Items.OfType<MenuItem>()).Single(i => Equals(i.Header, filter));
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitShelf();
        }

        if (page != 1 || src.BiliChoice["duration"] != "4" || src.BiliChoice["tid"] != "人教版1年级语文")
            throw new IOException("筛选参数错误");
        var filtered = list;
        await Task.Delay(800);
        Capture(w, "bili-topics.png");
        Log("时长 " + String.Join(",", filtered.Take(8).Select(x => x.Number)));
        Log("专题筛选 " + filtered.Count + " " + filtered.First().Title + " " + filtered.First().Detail);
        bool played = false;
        foreach (var video in filtered.Take(6))
        {
            try
            {
                var parts = await Episodes(video);
                if (parts.Count < 2)
                    continue;
                parent = filtered;
                list = parts;
                oldFilter = "";
                Filter();
                Adjust();
                Log("专题分集 " + parts.Count);
                var deck = new Deck(this, parts[0], true);
                try
                {
                    await deck.Start(true);
                    await deck.VerifyBiliNext();
                }
                finally
                {
                    deck.Close();
                }

                Back();
                if (list != filtered || !InBiliSearch || sub != src)
                    throw new IOException("返回筛选结果失败");
                played = true;
                Log("PASS B 站专题加载、翻页、筛选和主窗分集实播");
                break;
            }
            catch (Exception ex)
            {
                Log("专题分集 " + ex.Message);
            }
        }

        if (parent != null || list != filtered || !played)
            throw new IOException("未能验证 B 站分集实播");
        if (failures.Count != 0)
            throw new IOException("未通过 " + String.Join("、", failures));
    }
}
