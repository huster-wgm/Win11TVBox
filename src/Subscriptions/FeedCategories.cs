using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    static D[] ReadFilters(D data, string id)
    {
        var result = new List<D>();
        var keys = new HashSet<string>();
        foreach (var filter in Items(data, id).Take(24))
        {
            string key = Read(filter, "key").Trim(), name = Read(filter, "name", key).Trim();
            if (key.Length == 0 || key.Length > 48 || name.Length == 0 || name.Length > 48 || keys.Contains(key))
                continue;
            var values = Items(filter, "value").Take(300).Where(x => x.ContainsKey("v") && Read(x, "n").Length > 0 && Read(x, "n").Length <= 64 && Read(x, "v").Length <= 128).GroupBy(x => Read(x, "v")).Select(g => new D { { "v", g.Key }, { "n", Read(g.First(), "n") } }).ToArray();
            if (values.Length == 0)
                continue;
            string init = Read(filter, "init");
            if (!values.Any(x => Read(x, "v") == init))
                init = "";
            result.Add(new D { { "key", key }, { "name", name }, { "init", init }, { "value", values } });
            keys.Add(key);
        }

        return result.Count == 0 ? null : result.ToArray();
    }

    static IEnumerable<Entry> FeedCategories(Catalog site, D data, bool native)
    {
        var types = Items(data, "class").Where(t => Read(t, "type_name").Trim() != "" && Read(t, "type_id") != "" && (!native || Regex.IsMatch(Read(t, "type_id"), @"\A[0-9]+\z"))).GroupBy(t => Read(t, "type_id")).ToDictionary(g => g.Key, g => g.First());
        var filters = Field(data, "filters");
        foreach (var pair in types)
        {
            var type = pair.Value;
            string name = Read(type, "type_name").Trim(), pid = Read(type, "type_pid");
            if (native && Regex.IsMatch(name, "^(电影片|连续剧|综艺片|动漫片|伦理片|理论片)$"))
                continue;
            string group = pid != "" && pid != "0" && pid != pair.Key && types.ContainsKey(pid) ? Read(types[pid], "type_name").Trim() : null;
            yield return new Entry
            {
                Site = site,
                Title = name,
                TypeId = pair.Key,
                Label = "分类",
                Detail = site.Name,
                CategoryParent = group,
                FeedFilters = site.Format == "4" ? ReadFilters(filters, pair.Key) : null
            };
        }
    }

    static string FilterValue(Source src, D filter)
    {
        string value;
        return src.FilterChoice.TryGetValue(Read(filter, "key"), out value) ? value : Read(filter, "init");
    }

    static string FeedExt(Source src)
    {
        var fields = new Dictionary<string, string>();
        if (src.FeedFilters != null)
            foreach (var filter in src.FeedFilters)
            {
                string value = FilterValue(src, filter);
                if (value != "")
                    fields[Read(filter, "key")] = value;
            }

        return Uri.EscapeDataString(Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(fields))));
    }

    ContextMenu FilterMenu(Source src, Action reload)
    {
        var menu = new ContextMenu();
        foreach (var filter in src.FeedFilters)
        {
            string key = Read(filter, "key"), current = FilterValue(src, filter);
            var options = Items(filter, "value").ToList();
            if (!options.Any(x => Read(x, "v") == ""))
                options.Insert(0, new D { { "n", "全部" }, { "v", "" } });
            var active = options.First(x => Read(x, "v") == current);
            var group = new MenuItem
            {
                Header = Read(filter, "name") + "    " + Read(active, "n")
            };
            foreach (var option in options)
            {
                var item = new MenuItem
                {
                    Header = Read(option, "n"),
                    IsChecked = option == active
                };
                item.Click += (s, e) =>
                {
                    src.FilterChoice[key] = Read(option, "v");
                    reload();
                };
                group.Items.Add(item);
            }

            menu.Items.Add(group);
        }

        var reset = new MenuItem
        {
            Header = "恢复默认筛选"
        };
        reset.Click += (s, e) =>
        {
            src.FilterChoice.Clear();
            reload();
        };
        menu.Items.Add(reset);
        return menu;
    }

    MenuItem CategoryItem(Source src)
    {
        var item = new MenuItem
        {
            Header = src.Section,
            IsChecked = src == section
        };
        item.Click += (s, e) => SelectSection(src);
        return item;
    }

    static string GroupCaption(Source src)
    {
        return String.IsNullOrEmpty(src.CategoryParent) ? src.Section : src.CategoryParent + " · " + src.Section + "  ▾";
    }

    void FillCategories(ContextMenu menu)
    {
        var groups = new Dictionary<string, MenuItem>();
        foreach (var src in sections)
        {
            if (String.IsNullOrEmpty(src.CategoryParent))
            {
                menu.Items.Add(CategoryItem(src));
                continue;
            }

            MenuItem group;
            if (!groups.TryGetValue(src.CategoryParent, out group))
            {
                group = new MenuItem
                {
                    Header = src.CategoryParent,
                    IsChecked = section.CategoryParent == src.CategoryParent
                };
                groups.Add(src.CategoryParent, group);
                menu.Items.Add(group);
            }

            group.Items.Add(CategoryItem(src));
        }
    }

    static void ShowCategoryMenu(Button button, ContextMenu menu)
    {
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.MaxHeight = 480;
        menu.IsOpen = true;
    }

    bool FeedShortcuts(StackPanel strip)
    {
        if (section == null || (!sections.Any(x => !String.IsNullOrEmpty(x.CategoryParent)) && section.FeedFilters == null))
            return false;
        double space = rows.ActualWidth - 215 - LineButtonWidth;
        Action<Button, bool> add = (button, required) =>
        {
            button.FontSize = 13;
            button.Padding = new Thickness(10, 6, 10, 6);
            button.MaxWidth = 145;
            button.Measure(new Size(double.PositiveInfinity, 36));
            if (!required && space < button.DesiredSize.Width)
                return;
            space -= button.DesiredSize.Width;
            strip.Children.Add(button);
        };
        foreach (var src in new[]
        {
            sections.First(),
            section
        }.Distinct().Where(x => String.IsNullOrEmpty(x.CategoryParent)))
        {
            var b = new Button
            {
                Content = src.Section,
                Background = src == section ? selected : clear
            };
            b.Click += (s, e) => SelectSection(src);
            add(b, true);
        }

        if (section.FeedFilters != null)
        {
            var src = section;
            var count = src.FeedFilters.Count(x => FilterValue(src, x) != "");
            var b = new Button
            {
                Content = (count == 0 ? "筛选" : "筛选 " + count) + "  ▾",
                Background = selected
            };
            b.Click += (s, e) => ShowCategoryMenu(b, FilterMenu(src, () =>
            {
                if (section == src && sub == null && parent == null)
                    ShowList(1);
            }));
            add(b, true);
        }

        var grouped = sections.Where(x => !String.IsNullOrEmpty(x.CategoryParent)).GroupBy(x => x.CategoryParent);
        foreach (var group in grouped.OrderByDescending(g => g.Key == section.CategoryParent))
        {
            bool current = group.Key == section.CategoryParent;
            var b = new Button
            {
                Content = current ? GroupCaption(section) : group.Key + "  ▾",
                Background = current ? selected : clear
            };
            b.Click += (s, e) =>
            {
                var menu = new ContextMenu();
                var root = sections.Skip(1).FirstOrDefault(x => String.IsNullOrEmpty(x.CategoryParent) && x.Section == group.Key);
                if (root != null)
                    menu.Items.Add(CategoryItem(root));
                foreach (var src in group)
                    menu.Items.Add(CategoryItem(src));
                ShowCategoryMenu(b, menu);
            };
            add(b, current);
        }

        foreach (var src in sections.Skip(1).Where(x => x != section && String.IsNullOrEmpty(x.CategoryParent) && !grouped.Any(g => g.Key == x.Section)))
        {
            var b = new Button
            {
                Content = src.Section,
                Background = clear
            };
            b.Click += (s, e) => SelectSection(src);
            add(b, false);
        }

        return true;
    }

    async Task CheckFeedCategories()
    {
        var doc = Json(@"{""class"":[{""type_id"":""movie"",""type_name"":""电影""}],""filters"":{""movie"":[
    {""key"":""area"",""name"":""地区"",""value"":[{""n"":""全部"",""v"":""""},{""n"":""大陆"",""v"":""中国大陆""}]},
    {""key"":""year"",""name"":""年份"",""init"":""2025"",""value"":[{""n"":""2025"",""v"":""2025""}]}
   ]}}");
        var row = FeedCategories(new Catalog { Key = "fixture", Format = "4", Api = "https://example.org/catalog" }, doc, false).Single();
        var demo = new Source
        {
            Category = "catalogCategory",
            Url = row.TypeId,
            Site = row.Site,
            FeedFilters = row.FeedFilters
        };
        string initial = CategoryKey(demo, 1);
        Func<D> args = () => Json(Encoding.UTF8.GetString(Convert.FromBase64String(Uri.UnescapeDataString(FeedExt(demo)))));
        int calls = 0;
        var menu = FilterMenu(demo, () => calls++);
        ((MenuItem)((MenuItem)menu.Items[0]).Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (calls != 1 || Read(args(), "area") != "中国大陆" || Read(args(), "year") != "2025")
            throw new IOException("筛选值编码错误");
        var pageTwo = System.Web.HttpUtility.ParseQueryString(FeedQuery(demo, 2));
        if (pageTwo["t"] != "movie" || pageTwo["pg"] != "2" || Read(Json(Encoding.UTF8.GetString(Convert.FromBase64String(pageTwo["ext"]))), "area") != "中国大陆")
            throw new IOException("翻页丢失筛选条件");
        var search = new Source
        {
            Category = "catalogSearch",
            Url = "电影 & 剧集",
            Site = demo.Site,
            FeedFilters = demo.FeedFilters
        };
        var key = CategoryKey(demo, 1);
        if (key == null || key == initial || key == CategoryKey(demo, 2) || CategoryKey(search, 1) != null || CategoryKey(demo, 4) != null)
            throw new IOException("分类缓存未隔离筛选、翻页或搜索");
        demo.Site.Agent = "other";
        if (CategoryKey(demo, 1) == key)
            throw new IOException("分类缓存未隔离请求头");
        var fixture = new Entry
        {
            Site = demo.Site,
            Title = "样例",
            FilmId = "123",
            Year = "2025",
            LastPage = 2,
            WorkType = "电影",
            Image = "https://example.org/p.jpg?private=1",
            NativeRow = new D
            {
                {
                    "vod_play_url",
                    "private"
                }
            }
        };
        string file = "test-" + Guid.NewGuid().ToString("N") + ".json";
        try
        {
            RememberHome(demo.Site, new List<Entry> { fixture }, file);
            bool fresh;
            var saved = CachedHome(demo.Site, file, out fresh);
            if (!fresh || saved == null || saved.Single().FilmId != "123" || saved[0].WorkType != "电影" || !HasNextPage(saved, 1) || HasNextPage(saved, 2) || CachedText(file, 1).Contains("private"))
                throw new IOException("分类缓存内容异常");
            File.SetLastWriteTimeUtc(Path.Combine(cachePath, file), DateTime.UtcNow.AddMinutes(-11));
            if (CachedHome(demo.Site, file, out fresh) == null || fresh)
                throw new IOException("旧分类未进入后台更新");
            File.SetLastWriteTimeUtc(Path.Combine(cachePath, file), DateTime.UtcNow.AddHours(-25));
            if (CachedHome(demo.Site, file) != null)
                throw new IOException("过期分类仍可见");
        }
        finally
        {
            File.Delete(Path.Combine(cachePath, file));
        }

        Log("PASS 分类缓存隔离页码、请求头和筛选，恢复末页，不保存播放字段或带参数海报");
        if (FeedQuery(search, 1).Contains("ext=") || System.Web.HttpUtility.ParseQueryString(FeedQuery(search, 1))["wd"] != search.Url)
            throw new IOException("搜索参数混入分类");
        ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (calls != 2 || args().Count != 1 || FeedExt(new Source()) != "e30%3D")
            throw new IOException("默认筛选错误");
        Log("PASS T4 分类、地区、年份、默认值、翻页、搜索隔离、重置、UTF-8 及 Base64 编码（本地样例）");
        ChangeTab(true);
        foreach (string name in new[]
        {
            "光影",
            "热播",
            "奶酪"
        }

        )
        {
            var provider = nav.Items.Cast<Source>().Single(x => x.Name == name);
            nav.SelectedItem = provider;
            await WaitShelf();
            var categories = new ContextMenu();
            FillCategories(categories);
            var series = categories.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "连续剧") && x.Items.Count > 0);
            var choice = series.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "国产剧"));
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitShelf();
            if (section.CategoryParent != "连续剧" || section.Section != "国产剧" || page != 1 || !list.Any(x => x.FilmId != null))
                throw new IOException("分组跳转错误");
            var first = list.First().FilmId;
            TurnPage(1);
            await WaitShelf();
            if (section.Section != "国产剧" || page != 2 || list.First().FilmId == first)
                throw new IOException("分类翻页错误");
            var ids = list.Select(x => x.FilmId).ToArray();
            bool next = Find<Button>("next").IsEnabled;
            ShowList(2);
            if (loading || !status.Text.StartsWith("本地分类片单") || !list.Select(x => x.FilmId).SequenceEqual(ids) || Find<Button>("next").IsEnabled != next)
                throw new IOException(name + " 第二页未从分类缓存还原");
            Log("PASS " + name + " 第二页直接从本地恢复 " + ids.Length + " 项");
            var snapshot = CachedHome(provider.Site);
            if (snapshot == null || !snapshot.Any(x => x.Title == "国产剧" && x.CategoryParent == "连续剧"))
                throw new IOException("分类缓存错误");
            Log("PASS " + name + " · " + series.Items.Count + " 个剧集分类，国产剧第二页 " + list.Count + " 项");
            if (name == "光影")
            {
                await Task.Delay(2000);
                Capture(w, "feed-categories.png");
                var before = list;
                var category = section;
                var film = list.First(x => x.FilmId != null);
                Play(film);
                for (int n = 0; parent == null && n < 160; n++)
                    await Task.Delay(100);
                if (parent != before || list.Count == 0 || list[0].Site != provider.Site)
                    throw new IOException("未进入原片源选集 " + status.Text);
                try
                {
                    await Watch(list[0], true);
                }
                finally
                {
                    Back();
                }

                if (list != before || section != category || page != 2)
                    throw new IOException("播放返回后分类异常");
                Log("PASS 光影分组列表主窗口实播并返回第二页");
            }
        }
    }
}
