using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    Catalog[] cloudSites = new Catalog[0];
    bool CloudResults
    {
        get
        {
            return sub == null ? InSeedShelf || section != null && section.Site != null && section.Site.Cloud : sub.Category == "all" && (sub.Section == "cloud" || sub.Section == SeedPosts || ManualMode(sub.Section));
        }
    }

    // A share is not a stream. Accept only the providers and link forms used by these adapters.
    static string ShareUrl(string value)
    {
        const string prefix = "mmshare://";
        if (value == null || value.Length > 2048 || !value.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        var raw = value.Substring(prefix.Length);
        if (!Regex.IsMatch(raw, @"\Ahttps://pan\.(?:baidu\.com|quark\.cn)/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8})?\z"))
            return null;
        return raw;
    }

    static async Task<List<Entry>> ShareRows(Entry film)
    {
        if (MacShare(film.Site))
            return await MacShareDetail(film);
        if (film.Site.PanRoot != null)
            return film.PanShares.ToList();
        if (film.Site.Key == SixKey)
            return await SixDetail(film);
        return new List<Entry>();
    }

    async Task OpenShare(Entry entry, int id, int v)
    {
        if (entry.ShareLink != null)
        {
            CopyShare(entry, status);
            return;
        }

        status.Text = "正在读取资源链接…";
        try
        {
            var links = await ShareRows(entry);
            if (id != playing || v != version || !CloudResults)
                return;
            if (links.Count == 0)
            {
                status.Text = "没有可识别的分享链接。";
                return;
            }

            foreach (var link in links)
                link.ShareTitle = entry.SeedTitle;
            loading = false;
            versions = null;
            PickSearchResult(entry);
            parent = list;
            oldFilter = query.Text;
            list = links;
            query.Clear();
            Filter();
            Adjust();
            Find<TextBlock>("heading").Text = entry.Title;
            status.Text = links.Any(x => CanPreviewShare(x.ShareLink)) ? "点击行复制链接，选择「官网预览」在主窗口查看分享页。" : "点击复制资源链接。链接有效期和访问权限由资源提供方决定。";
        }
        catch (Exception ex)
        {
            if (id == playing && v == version)
                status.Text = ex.Message;
        }
    }

    async Task CheckSearchRetry()
    {
        var original = cloudSites;
        var priorScope = scopeLevels;
        const string term = "盘搜重试样例", key = "cloud|1|" + term;
        var a = new Catalog
        {
            Name = "甲",
            PanRoot = JPanRoot,
            Cloud = true
        };
        var b = new Catalog
        {
            Name = "乙",
            PanRoot = JPanRoot,
            Cloud = true,
            PanTerm = term,
            PanUntil = DateTime.UtcNow.AddMinutes(1),
            PanHits = new List<Entry>
            {
                new Entry
                {
                    Site = null,
                    Title = term,
                    FilmId = "2",
                    Detail = "新增"
                }
            }
        };
        var prior = new Entry
        {
            Site = a,
            Title = term,
            FilmId = "1",
            Detail = "甲  ·  保留"
        };
        recent[key] = new SearchPage
        {
            Expires = DateTime.UtcNow.AddMinutes(1),
            Partial = new Dictionary<string, List<Entry>>
            {
                {
                    a.Name,
                    new List<Entry>
                    {
                        prior
                    }
                }
            }
        };
        try
        {
            scopeLevels = new Dictionary<string, int>(priorScope);
            scopeLevels.Remove(SeedOptIn);
            cloudSites = new[]
            {
                a,
                b
            };
            sub = new Source
            {
                Category = "all",
                Url = term,
                Section = "cloud"
            };
            await SearchAll(sub, 1, ++version);
            if (list.Count != 2 || list[0] != prior || prior.Detail != "甲  ·  保留" || list[1].Site != b || recent[key].Partial != null)
                throw new Exception("搜索重试异常");
            Log("PASS 搜索重试保留已返回结果，补齐缺失来源");
            if (!Find<Button>("next").IsEnabled)
                throw new Exception("未知总页数不应提前结束");
            int calls = 0;
            await SearchAll(sub, 2, ++version, (provider, p, stop) =>
            {
                calls++;
                if (provider.Site != a)
                    throw new Exception("已结束的盘搜再次请求");
                return Task.FromResult(new List<Entry> { new Entry { Site = a, Title = term, FilmId = "3", Detail = "末页", LastPage = 2 } });
            });
            if (calls != 1 || list.Single().FilmId != "3" || Find<Button>("next").IsEnabled)
                throw new Exception("网盘联搜未按各自末页停止");
            Log("PASS 盘搜联搜跳过已结束的来源，最后一个来源结束后关闭翻页");
        }
        finally
        {
            scopeLevels = priorScope;
            cloudSites = original;
            recent.Remove(key);
            recent.Remove("cloud|2|" + term);
            sub = null;
        }
    }

    async Task CheckCloud()
    {
        await CheckPanParser();
        await CheckSearchRetry();
        if (ShareUrl("mmshare://https://pan.baidu.com.example.org/s/test") != null || ShareUrl("mmshare://file:///example") != null || ShareUrl("mmshare://https://pan.baidu.com/s/example?pwd=1234") == null)
            throw new Exception("分享链接校验失败");
        if (!cloudSites.Any(x => x.PanRoot == JPanRoot && !x.Changeable) || cloudSites.Any(x => x.Changeable) || cloudSites.Count(x => x.DiskType != null) != 2 || Providers("仙逆", false).Any(s => s.Site != null && s.Site.Cloud))
            throw new Exception("网盘搜索范围错误");
        var pending = cloudSites.Where(x => x.PanRoot != null).ToList();
        foreach (string word in new[]
        {
            "仙逆",
            "唐"
        }

        )
        {
            sub = new Source
            {
                Name = word,
                Url = word,
                Category = "all",
                Section = "cloud"
            };
            page = 1;
            loading = true;
            await SearchAll(sub, 1, ++version);
            Log("资源搜索 " + word + " " + status.Text);
            foreach (var site in pending.ToArray())
            {
                var hits = list.Where(x => x.Site == site).ToList();
                Log(site.Name + " 检索 " + hits.Count + " 项");
                if (site.PanHits != null && site.PanTerm == word && site.PanHits.Count > 30)
                {
                    var cached = site.PanHits;
                    var next = await PanPage(new Source { Site = site, Url = word }, 2, System.Threading.CancellationToken.None);
                    if (site.PanHits != cached || next.Count == 0 || hits.Any(x => next.Any(y => y.FilmId == x.FilmId)))
                        throw new Exception("重复页或未使用缓存");
                    Log("PASS " + site.Name + " 第二页 " + next.Count + " 项，缓存共 " + cached.Count + " 项，" + cached.SelectMany(x => x.PanShares).Select(x => x.Label).Distinct().Count() + " 类网盘");
                }

                var saved = list;
                int index = 0;
                foreach (var film in hits.Take(5))
                {
                    index++;
                    await OpenShare(film, ++playing, version);
                    if (parent == saved)
                        break;
                }

                if (parent != saved)
                    continue;
                if (list.Count == 0 || list.Any(e => e.ShareLink == null || e.PlayId != null || e.Url != null))
                    throw new Exception(site.Name + " 分享数据异常");
                Log("PASS " + site.Name + " 第 " + index + " 项 " + list.Count + " 条分享 " + new Uri(list[0].ShareLink).Host);
                Back();
                if (list != saved)
                    throw new Exception("网盘返回失败");
                pending.Remove(site);
            }

            if (pending.Count == 0)
                break;
        }

        sub = null;
        if (pending.Count != 0)
            throw new Exception("未取得分享 " + String.Join("、", pending.Select(x => x.Name)));
    }
}
