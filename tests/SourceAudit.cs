using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    bool auditPlayback;

    partial class Deck
    {
        Stopwatch auditClock;

        async Task ConfirmPlayback()
        {
            double start = pos;
            await WaitFor(() => width > 0 && height > 0 && pos > start + .65, 12000, "视频未持续出画");
            Log("AUDIT frames " + width + "x" + height);
        }
    }

    // Non-film entries use their own channel, topic or audio catalogue instead of SearchProvider.
    async Task AuditCatalog(string key)
    {
        Source source;
        switch (key)
        {
            case "虎牙js":
            case "斗鱼js":
                source = new Source { Room = key == "虎牙js" ? Huya : Douyu, RoomQuery = "英雄联盟", RoomSearch = true };
                break;
            case "alllive": source = sources.First(s => s.Room == AllLive); break;
            case "九五": source = sources.First(s => s.Room == BallLabel); break;
            case "吃瓜": source = sources.First(s => s.Room == LiveGzLabel); break;
            case "MTV1":
                source = new Source { Site = sources.First(s => Music(s.Site)).Site, Category = MusicQuery, Url = "周深" };
                break;
            case "多多":
                source = sources.First(s => s.Category == "catalogReplay" && s.Url == "football");
                source = new Source { Site = source.Site, Category = source.Category, Url = source.Url, Section = source.Section, ReplayTerm = "曼城" };
                break;
            case "有声小说":
                source = new Source { Site = sources.First(s => Listening(s.Site)).Site, Category = "catalogCategory", Url = "评书" };
                break;
            case "Aid": source = sources.First(s => s.Category == "lesson" && s.Url == GuideRoot); break;
            case "爱刷": source = sources.First(s => s.Category == "clips"); break;
            case "点我切源": source = sources.First(s => s.Category == "discover" && s.Section == "热门电影"); break;
            default: throw new ArgumentException("没有专用目录 " + key);
        }
        var timer = Stopwatch.StartNew();
        var rows = await Load(source, 1);
        if (key == "九五" && rows.Count == 0 && source.BallScheduleRead != null)
        {
            rows = UpcomingOnEntry(source, source.BallScheduleRead.Result, DateTime.UtcNow.AddHours(8));
            Log("AUDIT upcoming " + rows.Count);
        }
        Log("AUDIT search " + timer.ElapsedMilliseconds + " " + rows.Count);
        if (rows.Count == 0)
            throw new Exception("目录为空 " + key);
        if (key == "有声小说")
        {
            var book = rows.First(x => x.Title.Contains("乱世枭雄"));
            timer.Restart();
            var chapters = await ListenEpisodes(book);
            Log("AUDIT detail " + timer.ElapsedMilliseconds + " " + chapters.Count);
            if (chapters.Count == 0)
                throw new Exception("专辑无章节");
        }
    }

    async Task AuditSource(string request)
    {
        if (request.StartsWith("接替/"))
        {
            await AuditRoute(request.Substring(3));
            return;
        }
        if (request.StartsWith("目录/"))
        {
            await AuditCatalog(request.Substring(3));
            return;
        }
        if (request == "提示")
        {
            var notice = Items(Json(LastConfig(configUrl)), "sites").Single(s => Read(s, "key") == "cc");
            var plan = Scan(configUrl, new[] { notice }.ToList(), null, false);
            if (plan.Notices != 1 || plan.Resources.Count != 0 || plan.Feeds.Count != 0)
                throw new Exception("订阅提示被误识别为播放入口");
            Log("PASS 订阅提示已隔离");
            return;
        }

        if (request == "清单")
        {
            var sites = Items(Json(LastConfig(configUrl)), "sites").Select(PluginSite)
                .Where(s => Read(s, "type") != "3" || !CloudPlugin(Read(s, "api")));
            foreach (var site in sites)
                Log("AUDIT key " + Read(site, "key"));
            var search = Providers("测试", true).Select(s => s.Name).ToArray();
            var routes = Providers("测试", false).Select(s => s.Name).ToArray();
            Log("搜索 " + String.Join("、", search));
            Log("换源 " + String.Join("、", routes));
            if (routes.Except(search).Any() || routes.Contains("粤迷") || routes.Contains("厂长"))
                throw new Exception("检索与自动换源范围不匹配");
            return;
        }

        var parts = request.Split(new[] { '/' }, 2);
        string name = parts[0], term = parts.Length == 2 ? parts[1] : "";
        var timer = Stopwatch.StartNew();
        Entry film;
        if (name == "专题")
        {
            var topic = sources.First(s => s.Category == "bv" && s.Section == term);
            var groups = await Catalog(topic, 1);
            string keyword = groups.First(x => !String.IsNullOrEmpty(x.Keyword)).Keyword;
            Log("AUDIT category " + timer.ElapsedMilliseconds + " " + keyword);
            timer.Restart();
            var videos = await Catalog(new Source { Category = "search", Url = keyword }, 1);
            Log("AUDIT search " + timer.ElapsedMilliseconds + " " + videos.Count);
            film = videos.First(x => x.BV != null);
            timer.Restart();
            list = await Episodes(film, true);
        }
        else
        {
            var provider = AvailableProviders(term, true).FirstOrDefault(s => s.Name == name);
            if (provider == null)
                throw new Exception("无检索入口 " + name);
            if (term == "")
            {
                if (provider.Site == null)
                    throw new ArgumentException("请指定检索词");
                var home = sources.First(s => s.Site == provider.Site && s.Category == "catalog");
                var latest = await NativePage(home, 1);
                term = latest.First(x => x.FilmId != null).Title;
                provider.Url = term;
                Log("AUDIT category " + timer.ElapsedMilliseconds + " " + term);
                timer.Restart();
            }
            Log("AUDIT scope " + Providers(term, true).Any(s => s.Name == name) + " " +
                Providers(term, false).Any(s => s.Name == name));
            var hits = await SearchProvider(provider, 1, CancellationToken.None);
            Log("AUDIT search " + timer.ElapsedMilliseconds + " " + hits.Count);
            // Guazi also lists a vertical short drama with the same title.
            film = term == "仙逆" && ParseInBackground(provider.Site)
                ? hits.SingleOrDefault(x => x.Title == term && x.Year == "2023")
                : hits.FirstOrDefault(x => Canon(x.Title) == Canon(term)) ?? hits.FirstOrDefault(x => x.Title.Contains(term));
            if (film == null)
                throw new Exception("未找到匹配片名");
            timer.Restart();
            list = film.RabbitVideo ? new List<Entry> { film } : await ReadFilm(film);
        }

        Log("AUDIT detail " + timer.ElapsedMilliseconds + " " + list.Count + " " + film.Title + " " + film.Year);
        bool saved = autoSwitch;
        autoSwitch = false;
        auditPlayback = true;
        try
        {
            foreach (var episode in list.GroupBy(x => x.Label).Select(g => g.First()).Take(3))
            {
                try
                {
                    await Watch(episode, true);
                    Log("PASS 实测 " + name + " " + episode.Label);
                    return;
                }
                catch (Exception error)
                {
                    Log("实测线路失败 " + error.Message);
                }
            }
            throw new Exception("没有通过实播的线路");
        }
        finally
        {
            autoSwitch = saved;
            auditPlayback = false;
        }
    }

    // Keep just the target as a backup so another working site cannot mask failure.
    async Task AuditRoute(string target)
    {
        const string title = "仙逆";
        var backup = Providers(title, false).Single(s => s.Name == target);
        var primary = Providers(title, true).Single(s => s.Name == (target == "光影" ? "热播" : "光影"));
        var hits = await SearchProvider(primary, 1, CancellationToken.None);
        var film = hits.First(f => f.Title == title && f.Year == "2023");
        var start = (await ReadFilm(film)).First(e => EpisodeKey(e.Title) == EpisodeKey("1"));
        var saved = sources;
        var previous = list;
        var grouped = versions;
        bool enabled = autoSwitch;
        try
        {
            sources = saved.Where(s => backup.Site != null ? s.Site == backup.Site : s.Category == "lib").ToList();
            list = new List<Entry> { start };
            versions = null;
            autoSwitch = auditPlayback = true;
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != target)
                    throw new Exception("实际来源 " + deck.Actual);
                Log("PASS 模拟中断 " + primary.Name + " -> " + deck.Actual);
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            autoSwitch = enabled;
            auditPlayback = false;
            sources = saved;
            list = previous;
            versions = grouped;
        }
    }
}
