using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    internal const string DiscoveryKey = "douban-lists";
    const int PosterCount = 20;
    static readonly string[] movieTags =
    {
        "热门",
        "最新",
        "经典",
        "豆瓣高分",
        "冷门佳片",
        "华语",
        "欧美",
        "韩国",
        "日本",
        "动作",
        "喜剧",
        "爱情",
        "科幻",
        "悬疑",
        "恐怖",
        "文艺"
    };
    static readonly string[] tvTags =
    {
        "热门",
        "国产剧",
        "港剧",
        "美剧",
        "英剧",
        "韩剧",
        "日剧",
        "日本动画",
        "综艺",
        "纪录片"
    };
    static bool IsDiscovery(Catalog site)
    {
        return site != null && site.Key == DiscoveryKey;
    }

    static IEnumerable<Source> DiscoverSections(Catalog site)
    {
        foreach (string type in new[]
        {
            "movie",
            "tv"
        }

        )
        {
            foreach (string tag in type == "movie" ? movieTags : tvTags)
            {
                var label = tag == "热门" ? (type == "movie" ? "热门电影" : "热门剧集") : tag;
                yield return new Source
                {
                    Site = site,
                    Name = site.Name,
                    Section = label,
                    Category = "discover",
                    Url = type + "|" + tag
                };
            }
        }
    }

    static async Task<List<Entry>> DiscoverPage(Source src, int p)
    {
        var spec = src.Url.Split('|');
        if (spec.Length != 2 || p < 1 || !(spec[0] == "movie" ? movieTags : tvTags).Contains(spec[1]))
            throw new IOException("无效的片单分类");
        string url = "https://movie.douban.com/j/search_subjects?type=" + spec[0] + "&tag=" + Uri.EscapeDataString(spec[1]) + "&sort=recommend&page_limit=" + PosterCount + "&page_start=" + ((p - 1) * PosterCount);
        var data = Json(Encoding.UTF8.GetString(await Get(url, desktop).ConfigureAwait(false)));
        if (!data.ContainsKey("subjects"))
            throw new IOException("豆瓣没有返回片单，请稍后刷新");
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var row in Items(data, "subjects"))
        {
            string id = Read(row, "id"), title = Read(row, "title").Trim(), rating = Read(row, "rate");
            if (!Regex.IsMatch(id, @"\A\d{1,16}\z") || title == "" || title.Length > 100 || !seen.Add(id))
                continue;
            string detail = Regex.IsMatch(rating, @"\A(?:10|[0-9])(?:\.\d)?\z") ? "豆瓣 " + rating + " 分" : "暂无评分";
            string episode = RoomText(Read(row, "episodes_info"));
            result.Add(new Entry { Site = src.Site, Title = title, FilmId = id, Label = "片单", Number = ((p - 1) * PosterCount + result.Count + 1).ToString("D2"), Detail = detail + (episode == "" ? "" : "   ·   " + episode) });
        }

        return result;
    }

    sealed class ShelfPosition
    {
        public List<Entry> Items;
        public List<Entry> ShareParent;
        public string ShareHeading, ShareFilter, ShareStatus;
        public bool ShareNext;
        public Source Source, Search;
        public ShelfPosition Prior;
        public Entry Poster;
        public string Filter;
        public double Offset;
        public int Page;
    }

    ShelfPosition shelf;
    const string ShelfHint = "豆瓣片单   ·   点击片名即可全源搜索，返回可继续浏览";
    void FindPoster(Entry item)
    {
        var scroll = ResultsScroll(rows);
        shelf = new ShelfPosition
        {
            Items = list,
            Poster = item,
            Source = section,
            Search = sub,
            Prior = InIndex && shelf != null ? (shelf.Search == null ? shelf : shelf.Prior) : null,
            Filter = query.Text,
            Page = page,
            Offset = scroll == null ? 0 : scroll.VerticalOffset
        };
        parent = null;
        sub = new Source
        {
            Name = item.Title,
            Url = item.Title,
            Category = "all"
        };
        ShowList(1);
    }

    bool RestoreShelf()
    {
        var prior = shelf;
        shelf = null;
        if (prior == null || section != prior.Source)
            return false;
        ++version;
        if (subscriptionSearch != null)
            subscriptionSearch.Cancel();
        loading = false;
        sub = prior.Search;
        shelf = prior.Prior;
        parent = null;
        versions = null;
        list = prior.Items;
        page = prior.Page;
        if (sub == null)
            sectionPage = page;
        if (prior.ShareStatus != null)
        {
            parent = prior.ShareParent;
            oldFilter = prior.ShareFilter;
            if (sub != null)
                sub.Searching = false;
        }

        query.Text = prior.Filter;
        Find<TextBlock>("heading").Text = prior.ShareHeading ?? (sub ?? section).Caption;
        Find<TextBlock>("page").Text = "第 " + page + " 页";
        Find<Button>("prev").IsEnabled = page > 1;
        Find<Button>("next").IsEnabled = prior.ShareStatus != null ? prior.ShareNext : !InIndex && list.Count >= PosterCount;
        status.Text = prior.ShareStatus ?? (InIndex ? CzHint : ShelfHint);
        Adjust();
        Filter();
        rows.SelectedItem = prior.Poster;
        rows.UpdateLayout();
        var scroll = ResultsScroll(rows);
        if (scroll != null)
            scroll.ScrollToVerticalOffset(prior.Offset);
        return true;
    }

    async Task WaitShelf()
    {
        for (int n = 0; n < 210 && loading; n++)
            await Task.Delay(100);
        if (loading || list.Count == 0)
            throw new Exception("片单加载失败 " + status.Text);
    }

    async Task CheckDiscovery()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => IsDiscovery(x.Site));
        await WaitShelf();
        if (Providers("测试", true).Any(x => IsDiscovery(x.Site)) || sections.Count != movieTags.Length + tvTags.Length)
            throw new Exception("片单不应作为播放源");
        var homeIds = list.Select(x => x.FilmId).ToArray();
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || !list.Any(x => !homeIds.Contains(x.FilmId)))
            throw new Exception("片单分页失败");
        var second = list;
        rows.UpdateLayout();
        var viewer = ResultsScroll(rows);
        viewer.ScrollToBottom();
        await Task.Delay(180);
        double offset = viewer.VerticalOffset;
        Play(second.Last());
        Back();
        await Task.Delay(250);
        if (page != 2 || list != second || rows.SelectedItem != second.Last() || Math.Abs(viewer.VerticalOffset - offset) > 1)
            throw new Exception("返回第二页失败");
        Log("PASS 片单第二页立即返回，保留滚动位置 " + offset);
        SelectSection(sections.Single(x => x.Section == "热门剧集"));
        await WaitShelf();
        Log("豆瓣 热门剧集 " + list.Count);
        SelectSection(sections.Single(x => x.Section == "经典"));
        await WaitShelf();
        await Task.Delay(1200);
        Capture(w, "discovery.png");
        var poster = list.First(x => x.Title == "星际穿越");
        var previous = list;
        query.Text = "星际";
        Play(poster);
        await WaitShelf();
        Log("片单搜索 " + poster.Title + " " + list.Count + " 项");
        var match = list.First(x => x.Title == poster.Title && x.Site != null);
        Play(match);
        for (int i = 0; i < 450 && parent == null; i++)
            await Task.Delay(100);
        if (parent == null || !EpisodeGrid)
            throw new Exception("未进入选集 " + status.Text);
        var track = list.First(x => x.PlayId != null);
        if (Canon(track.Series) != Canon(poster.Title))
            throw new Exception("影片不匹配");
        var deck = new Deck(this, track, true);
        try
        {
            await deck.Start(true, true);
            Log("片单实际来源 " + deck.Actual);
        }
        finally
        {
            deck.Close();
        }

        Back();
        Back();
        if (list != previous || section.Section != "经典" || rows.SelectedItem != poster || query.Text != "星际" || sub != null)
            throw new Exception("片单返回失败");
        query.Clear();
        Log("PASS 豆瓣分类、翻页、片名聚合、主窗实播和原位置返回");
    }
}
