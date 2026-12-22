using System;
using System.Linq;
using System.Windows.Controls;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

partial class TV
{
    const string MusicRoot = "https://www.1ting.com";
    const string MusicHint = "一听音乐网公开试听   ·   输入歌名或歌手筛选本页，按回车搜索曲库";
    const string MusicQuery = "catalogMusicQuery";
    static bool Music(Catalog site)
    {
        return site != null && site.Key == "1ting";
    }

    bool InMusic
    {
        get
        {
            return (sub ?? section) != null && Music((sub ?? section).Site);
        }
    }

    bool InMusicQuery
    {
        get
        {
            return sub != null && sub.Category == MusicQuery;
        }
    }

    void SearchSongs(string term)
    {
        if (!InMusic || parent != null)
            return;
        sub = new Source
        {
            Category = MusicQuery,
            Site = section.Site,
            Name = section.Site.Name,
            Url = term
        };
        ShowList(1);
    }

    static List<Entry> SongResults(Catalog site, string html, int page)
    {
        var meta = Regex.Match(html, @"<script>\s*var page\s*=\s*(\{[^{}]{1,2048}\})\s*;");
        if (!meta.Success)
            throw new IOException("一听音乐网未返回搜索分页");
        var data = Json(meta.Groups[1].Value);
        int pages;
        if (Read(data, "page") != page.ToString() || !Int32.TryParse(Read(data, "pages"), out pages) || pages < 0)
            throw new IOException("一听音乐网未返回所选页");
        var tracks = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match row in Regex.Matches(html, @"(?s)<tr\b[^>]*>(.{1,10000}?)</tr>"))
        {
            var body = row.Groups[1].Value;
            var song = Regex.Match(body, @"<td class=""song"">\s*<a href=""(?:https:)?//www\.1ting\.com(/player/[a-f0-9]{2}/player_\d{1,10}\.html)""[^>]*>(.{1,500}?)</a>", RegexOptions.Singleline);
            if (!song.Success)
                continue;
            string path = song.Groups[1].Value, title = RoomText(song.Groups[2].Value);
            if (title == "" || !seen.Add(path))
                continue;
            string artist = RoomText(Regex.Match(body, @"(?s)<td class=""singer"">(.{0,1600}?)</td>").Groups[1].Value);
            string album = RoomText(Regex.Match(body, @"(?s)<td class=""album"">(.{0,1600}?)</td>").Groups[1].Value);
            tracks.Add(new Entry { Site = site, PlayId = path, Title = title, ListenCredit = artist, Label = "歌曲", Series = album, Detail = String.Join("   ·   ", new[] { artist, album }.Where(x => x != "")), LastPage = Math.Max(page, pages) });
        }

        if (tracks.Count == 0 && pages >= page)
            throw new IOException("一听音乐网未返回可识别的歌曲");
        return tracks;
    }

    static async Task<List<Entry>> SongPage(Source src, int page, System.Threading.CancellationToken stop)
    {
        string url = "https://so.1ting.com/all.do?q=" + Uri.EscapeDataString(src.Url) + "&page=" + page;
        var cached = RecallWeb(src.Site, url);
        if (cached != null)
            return cached;
        var bytes = await Get(url, desktop, stop).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return SaveWeb(src.Site, url, SongResults(src.Site, Encoding.UTF8.GetString(bytes), page));
    }

    static readonly string[] charts =
    {
        "新歌推荐",
        "编辑推荐",
        "经典老歌"
    };
    static async Task<string> MusicHtml(string path)
    {
        return Encoding.UTF8.GetString(await Get(MusicRoot + path, desktop).ConfigureAwait(false));
    }

    static List<Entry> MusicTracks(Catalog site, string html, string group)
    {
        var items = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a href=""(/player/[a-f0-9]{2}/player_\d{1,10}\.html)""[^>]*>([^<]{1,230})</a>(?:\s*-\s*<a href=""/singer/[^""]+""[^>]*>([^<]{1,140})</a>)?"))
        {
            string path = m.Groups[1].Value, name = RoomText(m.Groups[2].Value), artist = RoomText(m.Groups[3].Value);
            if (name == "" || !seen.Add(path))
                continue;
            items.Add(new Entry { Title = name, ListenCredit = artist, Detail = artist == "" ? group : artist + "   ·   " + group, Label = group, Site = site, Series = group, Number = (items.Count + 1).ToString("D2"), PlayId = path });
        }

        if (items.Count == 0)
            throw new IOException("一听音乐网暂无可试听曲目");
        return items;
    }

    static async Task<List<Entry>> MusicPage(Source src)
    {
        var site = src.Site;
        bool home = src.Category == "catalog";
        string key = home ? "/" : src.Url;
        var cached = RecallWeb(site, key);
        if (cached != null)
            return cached;
        if (!home && Regex.IsMatch(key, @"\A/genre/g\d{1,5}p0\.html\z"))
            return SaveWeb(site, key, MusicTracks(site, await MusicHtml(key), src.Section));
        if (!home && !charts.Contains(key))
            throw new IOException("未知歌单");
        var html = await MusicHtml("/");
        var result = new List<Entry>();
        foreach (Match m in Regex.Matches(html, @"<li>\s*<a href=""(/album/[a-f0-9]{2}/album_\d{1,10}\.html)"" class=""albumPic""><img src=""(//img\.1ting\.com/images/special/[\w./-]+)""[^>]*></a>(.{0,1200}?)</li>", RegexOptions.Singleline))
        {
            var card = m.Groups[3].Value;
            var title = RoomText(Regex.Match(card, @"class=""albumName""[^>]*>([^<]+)").Groups[1].Value);
            var singer = RoomText(Regex.Match(card, @"class=""singerName""[^>]*>([^<]+)").Groups[1].Value);
            if (title != "")
                result.Add(new Entry { Site = site, Title = title, FilmId = m.Groups[1].Value, Image = "https:" + m.Groups[2].Value.Replace("/s100_", "/s300_"), Label = "专辑", Detail = singer });
        }

        var sections = Regex.Split(html, @"<h2>");
        foreach (var name in charts)
        {
            var part = sections.FirstOrDefault(x => x.StartsWith(name + "</h2>"));
            if (part == null)
                continue;
            var tracks = MusicTracks(site, part, name);
            SaveWeb(site, name, tracks);
            if (key == name)
                return tracks;
            result.Add(new Entry { Site = site, Title = name, TypeId = name, Detail = "歌单" });
        }

        var titles = new HashSet<string>(charts);
        foreach (Match g in Regex.Matches(html, @"<a href=""(/genre/g\d{1,5}p0\.html)"">([^<]{1,24})</a>"))
        {
            string name = RoomText(g.Groups[2].Value);
            if (titles.Add(name))
                result.Add(new Entry { Site = site, Title = name, TypeId = g.Groups[1].Value, Detail = "曲风" });
        }

        if (!home || !result.Any(x => x.FilmId != null))
            throw new IOException("一听音乐网未返回专辑");
        return SaveWeb(site, key, result);
    }

    static async Task<List<Entry>> MusicAlbum(Entry album)
    {
        if (!Regex.IsMatch(album.FilmId, @"\A/album/[a-f0-9]{2}/album_\d{1,10}\.html\z"))
            throw new IOException("专辑编号无效");
        var tracks = MusicTracks(album.Site, await MusicHtml(album.FilmId), album.Title);
        foreach (var track in tracks)
        {
            track.Image = album.Image;
            var parts = track.Title.Split(new[] { " - " }, StringSplitOptions.None);
            track.ListenCredit = parts.Length > 1 ? parts.Last() : album.Detail;
            track.Detail = track.ListenCredit + "   ·   " + album.Title;
        }

        return tracks;
    }

    static async Task StartMusic(SiteParser view, Entry ep, Func<bool> cancelled)
    {
        if (!Regex.IsMatch(ep.PlayId, @"\A/player/[a-f0-9]{2}/player_\d{1,10}\.html\z"))
            throw new IOException("曲目编号无效");
        await view.Start(MusicRoot);
        if (cancelled())
            return;
        var core = view.web.CoreWebView2;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(@"(()=>{
   if(window!==window.top||location.origin!=='https://www.1ting.com')return;
   const play=HTMLMediaElement.prototype.play;
   HTMLMediaElement.prototype.play=function(...args){
    if(this instanceof HTMLAudioElement&&window.tvAudio!==this){
     window.tvAudio=this;this.addEventListener('ended',()=>window.tvEnded=true,{once:true});
    }
    return play.apply(this,args);
   };
  })()");
        if (cancelled())
            return;
        core.Navigate(MusicRoot + ep.PlayId);
        await ListenWait(view, @"if(location.pathname!=='" + ep.PlayId + @"')return;
   const a=window.tvAudio||document.querySelector('audio'),button=document.querySelector('#play-pause');
   if(a?.error)return {error:'该歌曲暂时无法试听'};
   if(a&&!a.paused)return {playing:true};
   if(!button||window.clicked)return;
   window.clicked=true;button.click();", cancelled, "一听音乐网");
    }

    partial class Deck
    {
        public async Task VerifyNextSong()
        {
            var prior = bookPlayer;
            if (!skip.IsEnabled || queue.Length < 2)
                throw new IOException("未启用下一曲");
            await Switch(1);
            if (current != 1 || !prior.closed || !previous.IsEnabled || bookPlayer == null || bookPlayer == prior || Get<Grid>("musicPanel").DataContext != queue[1] || !opened.Task.IsCompleted || opened.Task.IsFaulted || pos <= 0 || paused)
                throw new IOException("切歌失败");
            AssertEmbedded();
            Log("PASS 下一曲 " + queue[1].Title + "，已释放上首播放页");
        }
    }

    async Task CheckSongSearch()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Music(x.Site));
        await WaitShelf();
        var home = section;
        var button = Find<Button>("search");
        Action<string> search = term =>
        {
            query.Text = term;
            if (!button.IsEnabled)
                throw new IOException("音乐搜索未启用");
            button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        };
        search("雪");
        await WaitShelf();
        if (!InMusicQuery || !Find<Button>("next").IsEnabled || !Find<StackPanel>("pager").IsVisible || list.Any(x => !Music(x.Site) || x.PlayId == null) || Providers("雪", true).Any(x => Music(x.Site)))
            throw new IOException("歌曲搜索分页或范围错误 " + status.Text);
        var first = list.First().PlayId;
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || sub.Url != "雪" || list.First().PlayId == first)
            throw new IOException("歌曲搜索翻页失败");
        TurnPage(-1);
        await WaitShelf();
        if (page != 1 || list.First().PlayId != first)
            throw new IOException("歌曲搜索返回第一页失败");
        Log("PASS 歌名检索、翻页、缓存返回及影视搜索隔离");
        search("爱");
        search("周深");
        await WaitShelf();
        var song = list.First(x => x.ListenCredit.Contains("周深") && x.Title.Contains("七夜雪"));
        query.Text = "七夜雪";
        Filter();
        rows.SelectedItem = song;
        int count = rows.Items.Count;
        if (!InMusicQuery || sub.Url != "周深" || count == 0 || count >= list.Count || rows.SelectedItem != song)
            throw new IOException("歌曲筛选错误");
        await Watch(song, true);
        if (rows.SelectedItem != song || query.Text != "七夜雪" || rows.Items.Count != count || sub.Url != "周深")
            throw new IOException("试听返回错误");
        Back();
        await WaitShelf();
        if (sub != null || section != home || !InMusic || Find<StackPanel>("pager").IsVisible)
            throw new IOException("未恢复音乐专辑页");
        Log("PASS 快速重搜歌手、筛选队列、主窗口试听及返回 " + song.Title);
    }

    async Task CheckMusic()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Music(x.Site));
        await WaitShelf();
        if (!InMusic || Providers("七夜雪", true).Any(x => Music(x.Site)))
            throw new Exception("音乐误入影视检索");
        var home = sections.First();
        Log("音乐 专辑 " + list.Count(x => x.FilmId != null) + " 组别 " + sections.Count);
        SelectSection(sections.Single(x => x.Section == "钢琴"));
        await WaitShelf();
        if (list.Count == 0 || list.Any(x => x.PlayId == null))
            throw new IOException("钢琴歌单加载失败");
        Log("钢琴 " + list.Count + " 首");
        SelectSection(sections.Single(x => x.Section == "新歌推荐"));
        await WaitShelf();
        if (list.Count == 0)
            throw new IOException("推荐歌单为空");
        Log("新歌推荐 " + list.Count + " 首");
        SelectSection(home);
        await WaitShelf();
        await Task.Delay(1700);
        Capture(w, "music.png");
        var prior = list;
        var album = list.First(x => x.FilmId != null && x.Title.Contains("七夜雪"));
        Play(album);
        for (int i = 0; i < 190 && parent == null; i++)
            await Task.Delay(100);
        if (parent != prior || list.Count < 2 || list.Select(x => x.PlayId).Distinct().Count() != list.Count)
            throw new Exception("专辑曲目错误 " + status.Text);
        Log("音乐 " + album.Title + " 共 " + list.Count + " 首");
        query.Text = "解男";
        Filter();
        if (rows.Items.Count < 2 || rows.Items.Count >= list.Count)
            throw new Exception("曲目筛选错误");
        var deck = new Deck(this, (Entry)rows.Items[0], true);
        try
        {
            await deck.Start(true);
            await deck.VerifyNextSong();
        }
        finally
        {
            deck.Close();
        }

        Back();
        if (list != prior || activeDeck != null || parent != null)
            throw new Exception("音乐返回错误");
        Log("PASS 音乐专辑、曲风、歌单、筛选、主窗口试听和返回");
    }
}
