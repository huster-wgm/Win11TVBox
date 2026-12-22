using System;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    bool OnCatalog
    {
        get
        {
            return nav.SelectedItem is Source && ((Source)nav.SelectedItem).Category == "catalog";
        }
    }

    static string CatalogHint(Catalog site)
    {
        if (Pd(site))
            return "懂片帝   ·   检索当天推荐和追剧周表，不发起 AI 会话";
        if (ShortDrama(site))
            return site.Key == "short-360" ? "360 合集   ·   整部播放，其他片库可按集选择" : site.Name + "   ·   标有集数的短剧可选集，开启自动换源后会核对年份和完整集号";
        if (Wencai(site))
            return "文采   ·   追剧影视，选择片名查看分集";
        if (Gimy(site))
            return "橘猫   ·   剧迷多线，自动选择可用线路";
        if (Gz(site))
            return "瓜子   ·   官网片库，选择片名查看分集";
        if (Music(site))
            return MusicHint;
        if (Wasu(site))
            return WasuHint;
        if (Jianpian(site))
            return "荐片  ·  选择节目和线路，仅显示可直接播放的 HLS 分集";
        if (IsMdd(site))
            return MddHint;
        if (site.Key == SixKey)
            return "新6V  ·  选择节目查看资源链接，点击链接行即可复制。";
        if (Listening(site))
            return "听友 FM   ·   点击专辑选择章节";
        if (IsWebVod(site))
            return site.Name + "  ·  Windows 原生检索和选集";
        if (site.Api != null)
            return site.Name + "  ·  订阅片库";
        if (site.Key == "糯米")
            return "糯米  ·  站内搜索不可用时，检索公开目录和最近浏览的分类页";
        return site.Name + "  ·  Windows 原生  ·  " + (site.Key == "热播" ? "ff / lz 直连" : site.Key == "韩迷" ? "云播直连" : "专线直连");
    }

    void AddCatalogs(ImportPlan plan)
    {
        int index = 0;
        var builtins = nativeRules.Keys.Select(k => k == "韩剧" ? "韩迷" : k).Select(k => new Catalog { Key = k, Name = k });
        manualSites = plan.Resources.Where(x => ManualShare(x) && x.Searchable).ToArray();
        cloudSites = plan.Resources.Where(x => x.Cloud && x.Searchable && !ManualShare(x)).ToArray();
        foreach (var site in builtins.Concat(plan.Resources.Where(x => x.PanRoot == null && !IsDiscovery(x) && x.LineGroup == null && !ShortDrama(x) && !Lessons(x) && !Replay(x) && !Clips(x))).Concat(plan.Feeds.Where(x => x.LineGroup == null)))
            sources.Insert(index++, new Source { Site = site, Name = site.Name, Section = Wencai(site) ? "电影" : Gimy(site) ? "电视剧" : Gz(site) ? "动漫 · 冒险" : Music(site) ? "专辑" : IsMdd(site) ? "精选" : "推荐", Category = "catalog" });
        foreach (var site in plan.Resources.Where(ShortDrama))
            foreach (var src in ShortSections(site))
                sources.Insert(index++, src);
        foreach (var site in plan.Resources.Concat(plan.Feeds).Where(x => x.LineGroup != null))
            sources.Insert(index++, new Source { Category = "catalog", Name = site.LineGroup, Site = site, Section = "推荐" });
        foreach (var site in plan.Resources.Where(Clips))
            sources.Insert(index++, new Source { Category = "clips", Name = site.Name, Site = site, Section = "热门短视频" });
        foreach (var site in plan.Resources.Where(Replay))
        {
            foreach (var sport in ReplaySports.Where(x => site.PlaybackUrl == null || x.Id <= 55))
                sources.Insert(index++, new Source { Category = "catalogReplay", Name = site.Name, Site = site, Section = sport.Name + "回放", Url = sport.Key });
        }

        foreach (var site in cloudSites.Where(MacShare))
            sources.Insert(index++, new Source { Category = MacBrowse, Site = site, Name = site.Name + " · 网盘", Section = "首页" });
        if (plan.Seed)
            sources.InsertRange(index, SeedSections());
        if (plan.Mounted > 0)
            sources.Insert(index, new Source { Name = "我的云盘", Category = "mounted", DriveSearch = plan.DriveSearch });
        foreach (var site in plan.Resources.Where(Lessons))
            sources.InsertRange(index, LessonSections(site));
        foreach (var site in plan.Resources.Where(IsDiscovery))
            sources.InsertRange(1, DiscoverSections(site).OrderBy(x => x.Section == "热门电影" ? 0 : x.Section == "热门剧集" ? 1 : x.Section == "综艺" ? 2 : 3));
    }

    static bool HasNextPage(List<Entry> data, int page)
    {
        var first = data.FirstOrDefault(x => x.TypeId == null);
        return first != null ? (first.LastPage <= 0 || page < first.LastPage) : data.Count > 0;
    }

    static string WorkTypeOf(string category)
    {
        var name = Canon(category);
        if (Regex.IsMatch(name, @"^(?:电影|影片|电影版|电影片|剧情片|喜剧片|动作片|恐怖片|科幻片|爱情片|动画片|战争片|悬疑片|惊悚片|犯罪片|冒险片|奇幻片|动漫电影|动画电影)$"))
            return "电影";
        if (Regex.IsMatch(name, @"^(?:剧集|电视剧|连续剧|国产剧|内地剧|香港剧|台湾剧|港剧|台剧|美剧|欧美剧|日剧|日本剧|韩剧|韩国剧|泰剧|海外剧|网剧|网络剧)$"))
            return "剧集";
        return null;
    }

    static bool CompatibleType(string left, string right)
    {
        return left == null || right == null || left == right;
    }

    static List<Entry> CatalogFilms(Catalog site, D data)
    {
        int lastPage;
        Int32.TryParse(Read(data, "pagecount"), out lastPage);
        if (site.Key == "热播")
            lastPage = 0; // The alternate feed may have additional pages.
        return Items(data, "list").Where(x => Read(x, "vod_id") != "").Select(x => new Entry { WorkType = WorkTypeOf(Read(x, "type_name")), ShortForm = ShortDrama(site) || Read(x, "type_name").Contains("短剧"), LastPage = lastPage, Site = site, Year = YearOf(Read(x, "vod_year")), FilmId = Read(x, "vod_id"), Title = Read(x, "vod_name"), Label = site.Name, Detail = Read(x, "vod_remarks") + "   " + Read(x, "vod_year"), Image = Read(x, "vod_pic").StartsWith("https://") ? Read(x, "vod_pic") : null }).ToList();
    }

    static IEnumerable<Entry> ParseEpisodes(Entry film, D detail)
    {
        if (detail == null)
            throw new Exception(film.Site.Name + " 未返回详情，当前没有可播放的分集。");
        var kind = WorkTypeOf(Read(detail, "type_name"));
        if (!CompatibleType(kind, film.WorkType))
            yield break;
        var title = Read(detail, "vod_name").Trim();
        var year = YearOf(Read(detail, "vod_year"));
        if (title == "")
            title = film.Title;
        if (year == "")
            year = film.Year;
        var split = new[]
        {
            "$$$"
        };
        var flags = Read(detail, "vod_play_from").Split(split, StringSplitOptions.None);
        var lines = Read(detail, "vod_play_url").Split(split, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            var flag = i < flags.Length ? flags[i] : "";
            foreach (var pair in lines[i].Split('#'))
            {
                if (String.IsNullOrWhiteSpace(pair))
                    continue;
                int cut = pair.IndexOf('$');
                yield return new Entry
                {
                    WorkType = kind ?? film.WorkType,
                    ShortForm = film.ShortForm || Read(detail, "type_name").Contains("短剧"),
                    Series = title,
                    Year = year,
                    Site = film.Site,
                    Title = cut > 0 ? pair.Substring(0, cut) : "正片",
                    Detail = title + "   ·   " + flag,
                    Label = flag,
                    PlayId = pair.Substring(cut + 1)
                };
            }
        }
    }

    static string DirectStream(Entry ep)
    {
        if (Replay(ep.Site) && FeedMedia(ep.PlayId))
            return new Uri(ep.PlayId).AbsoluteUri;
        if (!Hls(ep.PlayId))
            throw new Exception("不是 HLS 地址");
        return new Uri(ep.PlayId).AbsoluteUri;
    }
}
