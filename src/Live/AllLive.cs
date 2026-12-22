using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string AllLive = "一直播", BiliLive = "哔哩", LiveApi = "https://api.live.bilibili.com/room/v1/Room/";
    static readonly string[] platforms =
    {
        Huya,
        Douyu,
        BiliLive
    };
    static async Task<D> LiveRequest(string action, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
    {
        var response = Json(Encoding.UTF8.GetString(await Get(LiveApi + action, desktop, stop)));
        if (Read(response, "code") != "0")
            throw new Exception("哔哩直播请求失败（" + Read(response, "code") + "）");
        return response;
    }

    static async Task<List<Entry>> BiliRooms(Source src, int page)
    {
        const int size = 20;
        var data = await LiveRequest("get_user_recommend?page=" + page + "&page_size=" + size);
        var items = Items(data, "data").ToList();
        src.MoreRooms = items.Count >= size;
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var row in items)
        {
            var id = Read(row, "roomid");
            if (!Regex.IsMatch(id, @"\A[1-9][0-9]{0,14}\z") || !seen.Add(id))
                continue;
            var image = new[]
            {
                "user_cover",
                "system_cover",
                "face"
            }.Select(k => Read(row, k)).FirstOrDefault(u => Media(u) && new Uri(u).Scheme == "https" && new Uri(u).Host.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase));
            var nick = RoomText(Read(row, "uname"));
            var title = RoomText(Read(row, "title"));
            result.Add(new Entry { Room = BiliLive, Id = id, Number = id, Label = "LIVE", Title = nick == "" ? title : nick, Detail = title, ChannelGroup = BiliLive, Image = image, Url = "https://live.bilibili.com/" + id, UA = desktop });
        }

        return result;
    }

    static async Task<List<string>> BiliLiveStreams(Entry room, bool flv = false, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
    {
        if (!Regex.IsMatch(room.Id ?? "", @"\A[1-9][0-9]{0,14}\z"))
            throw new Exception("哔哩房间编号无效");
        var block = Field(await LiveRequest("playUrl?cid=" + room.Id + "&quality=0&platform=" + (flv ? "web" : "h5"), stop), "data");
        return Items(block, "durl").Select(x => Read(x, "url")).Where(u => Media(u) && new Uri(u).Host.EndsWith(".bilivideo.com", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
    }

    async Task<List<Entry>> PlatformPage(Source src, int page)
    {
        int request = version;
        var child = new Source
        {
            Room = platforms[src.RoomGroup]
        };
        var result = child.Room == BiliLive ? await BiliRooms(child, page) : await RoomPage(child, page);
        if (request == version)
            src.MoreRooms = child.MoreRooms;
        return result;
    }

    async Task CheckNativeRoom(string platform, bool switchLine = false, bool requireFlv = false)
    {
        const string flv = "https://cdn.bilivideo.com/live/a.flv?t=1";
        if (PlatformFlv(BiliLive, flv) != flv || PlatformFlv(BiliLive, flv.Replace(".com/", ".com.invalid/")) != null)
            throw new Exception("哔哩 FLV 房间、线路或请求参数错误");
        const string hu = "https://hs.flv.huya.com/a.flv?x=a%2Bb&y=7";
        if (PlatformFlv(Huya, hu.Replace("https:", "http:")) != hu || PlatformFlv(Huya, hu.Replace(".com/", ".com.invalid/")) != null || PlatformFlv(Huya, hu.Replace(".com/", ".com:8000/")) != null || PlatformFlv(Huya, hu.Replace(".flv?", ".m3u8?")) != null)
            throw new Exception("虎牙直播地址错误");
        const string first = "https://a.bilivideo.com/live.m3u8", other = "https://b.bilivideo.com/live.m3u8";
        var links = new List<string>
        {
            first + "?t=2",
            other
        };
        if (RoomOrder(links, first + "?t=1").First() != other)
            throw new Exception("直播间未优先切换站点");
        var saved = list;
        var prior = liveQueue;
        try
        {
            ChangeTab(false);
            var rooms = platform == BallLabel ? await BallPage(0) : platform == Douyu || platform == Huya ? await RoomPage(new Source { Room = platform }, 1) : await BiliRooms(new Source(), 1);
            list = rooms;
            liveQueue = rooms;
            Log("原生直播间候选 " + rooms.Count);
            foreach (var ep in rooms.Take(3))
            {
                var deck = new Deck(this, ep, true);
                try
                {
                    await deck.Start(true);
                    deck.AssertFrames();
                    if (requireFlv)
                        deck.AssertLiveFlv();
                    if (switchLine)
                        await deck.CheckRoomSwitch(ep);
                    Log("PASS " + ep.Room + " Windows 直播间出画");
                    return;
                }
                catch (Exception ex)
                {
                    Log("直播间检查失败 " + ex.Message);
                }
                finally
                {
                    deck.Close();
                }
            }

            throw new Exception("没有通过原生出画验证的直播间");
        }
        finally
        {
            list = saved;
            liveQueue = prior;
        }
    }

    async Task CheckAllLive()
    {
        ChangeTab(false);
        nav.SelectedItem = sources.Single(x => x.Room == AllLive);
        await WaitRoomList();
        for (int i = 0; i < platforms.Length; i++)
        {
            var platform = platforms[i];
            if (i > 0)
            {
                var tab = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(x => x.Content.ToString() == platform);
                tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitRoomList();
            }

            if (platform == BiliLive)
            {
                var first = list.Select(x => x.Id).ToList();
                if (!Find<Button>("next").IsEnabled)
                    throw new Exception("哔哩缺少下一页");
                TurnPage(1);
                await WaitRoomList();
                if (page != 2 || !list.Any(x => !first.Contains(x.Id)))
                    throw new Exception("哔哩翻页没有新内容");
                query.Text = list[0].Title;
                if (rows.Items.Count == 0 || rows.Items.Count == list.Count)
                    throw new Exception("直播间筛选失败");
                query.Clear();
                await Task.Delay(700);
                Capture(w, "一直播.png");
            }

            if (list.Any(x => x.Room != platform) || liveQueue != rows.ItemsSource)
                throw new Exception("直播平台或队列错误");
            var before = list;
            int originalPage = page;
            Log(AllLive + " " + platform + " 第 " + page + " 页 " + list.Count + " 个房间");
            await WatchRooms(platform, list);
            if (list != before || section.RoomGroup != i || activeDeck != null || page != originalPage || !Find<FrameworkElement>("libraryView").IsVisible)
                throw new Exception("未返回原平台");
        }

        Log("PASS 一直播 三平台、翻页、筛选、实播和返回");
    }
}
