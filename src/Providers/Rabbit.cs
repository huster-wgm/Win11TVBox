using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    const string RabbitKey = "rabbit";
    bool InRabbit
    {
        get
        {
            return sub == null ? section != null && section.Name == "兔小贝" : OnResults && parent == null && list != null && list.Count > 0 && list.All(x => x.RabbitVideo);
        }
    }

    static Entry RabbitItem(string id, string title, string image, string duration, string info)
    {
        if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,11}\z") || String.IsNullOrWhiteSpace(title))
            return null;
        return new Entry
        {
            RabbitVideo = true,
            Id = id,
            Title = title.Trim(),
            Label = "兔小贝",
            Number = duration,
            UA = mobile,
            Image = image.StartsWith("https://resource-cdn.tuxiaobei.com/", StringComparison.Ordinal) && Media(image) ? image : null,
            Detail = info
        };
    }

    static async Task<List<Entry>> RabbitPage(Source src, int p)
    {
        if (src.Name != "兔小贝" || !Regex.IsMatch(src.Category, @"\A[0-9]+\z") || p < 1)
            throw new IOException("未知点播分类");
        string s = Encoding.UTF8.GetString(await Get(home + "/list/mip-data?typeId=" + src.Category + "&page=" + p + "&callback="));
        int start = s.IndexOf('{'), end = s.LastIndexOf('}');
        if (start < 0 || end <= start)
            throw new IOException("兔小贝未返回分类数据");
        var data = Field(Json(s.Substring(start, end - start + 1)), "data");
        if (!data.ContainsKey("items"))
            throw new IOException("兔小贝分类暂不可用");
        return Items(data, "items").Select(x => RabbitItem(Read(x, "video_id"), Read(x, "name"), Read(x, "image"), Read(x, "duration_string"), Read(x, "category_name") + "   ·   " + Read(x, "play_num") + " 次播放")).Where(x => x != null).GroupBy(x => x.Id).Select(g => g.First()).ToList();
    }

    static List<Entry> RabbitResults(string html)
    {
        int start = html.IndexOf("class=\"list-con\"", StringComparison.Ordinal);
        if (start < 0)
            throw new IOException("未收到兔小贝检索列表");
        int end = html.IndexOf("<footer", start, StringComparison.Ordinal);
        var body = html.Substring(start, (end < 0 ? html.Length : end) - start);
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var block in body.Split(new[] { "class=\"items\"" }, StringSplitOptions.None).Skip(1).Take(200))
        {
            var id = Regex.Match(block, @"href=""/play/([1-9][0-9]{0,11})""").Groups[1].Value;
            var image = Regex.Match(block, @"<mip-img\s+src=""([^""]{1,2048})""").Groups[1].Value;
            Func<string, string> field = name => RoomText(Regex.Match(block, "class=\"" + name + "\">(.{1,500}?)</(?:p|span)>", RegexOptions.Singleline).Groups[1].Value);
            var item = RabbitItem(id, field("title"), image, field("time"), field("sort") + "   ·   " + field("number"));
            if (item == null || !seen.Add(id))
                continue;
            item.LastPage = 1;
            rows.Add(item);
        }

        if (rows.Count == 0 && body.Contains("class=\"items\""))
            throw new IOException("兔小贝检索列表格式变化");
        return rows;
    }

    static async Task<List<Entry>> RabbitSearch(string term, int p, CancellationToken stop)
    {
        if (p != 1 || String.IsNullOrWhiteSpace(term) || term.Length > 100)
            return new List<Entry>();
        var html = Encoding.UTF8.GetString(await Get(home + "/search/index?key=" + Uri.EscapeDataString(term), mobile, stop));
        stop.ThrowIfCancellationRequested();
        return RabbitResults(html);
    }

    partial class Deck
    {
        internal async Task VerifyRabbitNext()
        {
            if (queue.Length < 2 || !queue.SequenceEqual(tv.rows.Items.Cast<Entry>().Where(x => x.RabbitVideo)))
                throw new IOException("兔小贝播放列表不一致");
            await Switch(1);
            if (current != 1 || engine == null || episodes.SelectedItem != queue[1] || width <= 0)
                throw new IOException("兔小贝下一条失败 " + clock.Text);
            double start = pos;
            await WaitFor(() => pos > start + .8, 8000, "兔小贝下一条出画");
            AssertEmbedded();
            Log("PASS 兔小贝切到 " + queue[1].Title + " " + width + "x" + height);
        }
    }

    async Task CheckRabbit()
    {
        var saved = scopeLevels;
        try
        {
            scopeLevels = new Dictionary<string, int>();
            if (!suggestedScope.ContainsKey(RabbitKey) || Providers("小兔子", true).Any(x => x.Category == RabbitKey) != (suggestedScope[RabbitKey] != 0))
                throw new IOException("未遵循订阅搜索开关");
            ChangeTab(true);
            nav.SelectedItem = nav.Items.Cast<Source>().Single(x => x.Name == "兔小贝");
            await WaitShelf();
            if (!InRabbit || !list.All(x => x.RabbitVideo) || !list.Any(x => x.Image != null))
                throw new IOException("兔小贝分类失败");
            var first = list[0];
            TurnPage(1);
            await WaitShelf();
            if (list[0].Id == first.Id || page != 2)
                throw new IOException("兔小贝翻页失败");
            Log("PASS 兔小贝分类 " + sections.Count + " 组，第 2 页 " + list.Count + " 条");
            string savedScope = null;
            var click = ScopeActions(true);
            EditScope(json =>
            {
                savedScope = json;
                return true;
            });
            await click;
            scopeLevels = ParseScope(savedScope);
            if (!scopeLevels.ContainsKey(RabbitKey) || scopeLevels[RabbitKey] != 1)
                throw new IOException("未保存兔小贝搜索开关");
            var demo = RabbitResults("<div class=\"list-con\"><div class=\"items\"><a href=\"/play/37\"><p class=\"title\">小兔子</p></a></div></div>").Single();
            var other = new Entry
            {
                Title = demo.Title,
                FilmId = "123",
                Site = new Catalog
                {
                    Name = "同名电影"
                }
            };
            if (GroupFilms(new List<Entry> { demo, other }, demo.Title).Count != 2)
                throw new IOException("儿童视频误合并同名片");
            if (Providers("小兔子", false).Any() || Providers("小兔子", true).Single().Category != RabbitKey)
                throw new IOException("兔小贝不应参加换源");
            recent.Remove("1|小兔子");
            query.Text = "小兔子";
            Find<Button>("search").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            await WaitShelf();
            if (list.Count < 2 || list.Any(x => !x.RabbitVideo || !x.Title.Contains("小兔子") || x.Number == "") || Find<Button>("next").IsEnabled)
                throw new IOException("统一搜索兔小贝结果异常 " + status.Text);
            var original = list;
            rows.SelectedItem = list[0];
            await Task.Delay(600);
            Capture(w, "rabbit.png");
            // A same-name non-rabbit row must stay visible but never enter the children's queue.
            other.Detail = "同名隔离测试";
            list = original.Concat(new[] { other }).ToList();
            Filter();
            if (rows.Items.Count != original.Count + 1)
                throw new IOException("混合检索遗漏结果");
            rows.SelectedItem = list[0];
            var deck = new Deck(this, list[0], true);
            try
            {
                await deck.Start(true);
                await deck.VerifyRabbitNext();
            }
            finally
            {
                deck.Close();
            }

            if (list.Count != original.Count + 1 || list.Last() != other)
                throw new IOException("未保留混合搜索结果");
            Back();
            await WaitShelf();
            if (!InRabbit || page != 2)
                throw new IOException("未保留兔小贝分类页码");
            Log("PASS 兔小贝搜索范围、真实检索、主窗口实播与返回原分类");
        }
        finally
        {
            scopeLevels = saved;
            recent.Remove("1|小兔子");
        }
    }
}
