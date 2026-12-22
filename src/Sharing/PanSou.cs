using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string DiskRoot = "https://www.melost.cn/";
    const string ZPanRoot = "http://107.173.211.148/";
    const string JPanRoot = "https://so.252035.xyz/";
    static readonly string[] panTypes =
    {
        "quark",
        "baidu",
        "uc",
        "aliyun"
    };
    static readonly string[] panLabels =
    {
        "夸克",
        "百度",
        "UC",
        "阿里"
    };
    static string PanEndpoint(D site)
    {
        var ext = Field(site, "ext");
        var raw = Read(ext, "siteUrl").Trim();
        Uri uri;
        if (!Media(raw) || !Uri.TryCreate(raw, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || uri.Host.EndsWith(".local") || !uri.IsDefaultPort || uri.Query != "" || uri.Fragment != "" || Read(ext, "login") != "" || Read(ext, "searchApi") != "")
            return null;
        return uri.AbsoluteUri.TrimEnd('/') + "/";
    }

    static string PanLink(D row, int bucket)
    {
        var url = Read(row, "url").Trim();
        if (url == "")
            url = Read(row, "link").Trim();
        var host = new[]
        {
            @"pan\.quark\.cn",
            @"pan\.baidu\.com",
            @"(?:drive|fast)\.uc\.cn",
            @"(?:www\.)?(?:alipan|aliyundrive)\.com"
        }[bucket];
        if (url.Length > 2048 || !Regex.IsMatch(url, @"\Ahttps://" + host + @"/s/[a-zA-Z0-9_-]+/?(?:\?pwd=[a-zA-Z0-9]{4,8}" + (bucket == 2 ? @"|\?public=1" : "") + @")?\z"))
            return null;
        var pwd = Read(row, "password").Trim();
        if (pwd == "")
            pwd = Read(row, "pwd").Trim();
        if (bucket == 1 && !url.Contains("?") && Regex.IsMatch(pwd, @"\A[a-zA-Z0-9]{4}\z"))
            url += "?pwd=" + pwd;
        return url;
    }

    static List<Entry> PanResults(Catalog site, string word, D json)
    {
        var data = json.ContainsKey("data") ? Field(json, "data") : json;
        var merged = Field(data, "merged_by_type");
        var buckets = panTypes.Select(t => new List<D>()).ToArray();
        var unique = new Dictionary<string, D>(StringComparer.Ordinal);
        Action<D, string> add = (record, parentTitle) =>
        {
            for (int i = 0; i < panTypes.Length; i++)
            {
                var url = PanLink(record, i);
                if (url == null)
                    continue;
                string title = Read(record, "note");
                if (title == "")
                    title = Read(record, "title");
                if (title == "")
                    title = parentTitle;
                if (title.Length > 1024)
                    return;
                title = RoomText(title);
                if (title == "")
                    title = word;
                if (title.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
                    return;
                var key = url.Split('?')[0].TrimEnd('/');
                D prior;
                if (unique.TryGetValue(key, out prior))
                {
                    if (!Read(prior, "url").Contains("?") && url.Contains("?pwd="))
                        prior["url"] = Read(prior, "url") + url.Substring(url.IndexOf('?'));
                }
                else if (buckets[i].Count < 300)
                {
                    var normalized = new D
                    {
                        {
                            "note",
                            title
                        },
                        {
                            "url",
                            url
                        }
                    };
                    buckets[i].Add(normalized);
                    unique.Add(key, normalized);
                }

                return;
            }
        };
        // Both response shapes can occur together. Determine the provider from the validated URL.
        foreach (var type in merged.Keys.Take(32))
            foreach (var record in Items(merged, type).Take(300))
                add(record, "");
        foreach (var row in Items(data, "results").Take(300))
            foreach (var link in Items(row, "links").Take(32))
                add(link, Read(row, "title"));
        var groups = new Dictionary<string, List<Entry>>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        // Interleave the four providers so one large bucket cannot crowd out all others.
        for (int index = 0; index < buckets.Max(rows => rows.Count); index++)
        {
            for (int i = 0; i < buckets.Length; i++)
            {
                if (index >= buckets[i].Count)
                    continue;
                var row = buckets[i][index];
                var link = Read(row, "url");
                var title = Read(row, "note");
                List<Entry> shares;
                if (!groups.TryGetValue(title, out shares))
                {
                    ordered.Add(title);
                    groups.Add(title, shares = new List<Entry>());
                }

                shares.Add(new Entry { Site = site, Title = panLabels[i] + "网盘", Label = panLabels[i], ShareLink = link, Detail = ManualShare(site) ? link : new Uri(link).Host + (link.Contains("?pwd=") ? "   ·   含提取码" : "") });
            }
        }

        return ordered.Select(title => new Entry { Site = site, FilmId = title, Title = title, Label = site.Name, Detail = String.Join(" / ", groups[title].Select(x => x.Label).Distinct()) + "   ·   " + groups[title].Count + " 条分享", PanShares = groups[title].ToArray() }).ToList();
    }

    static async Task<List<Entry>> SearchDisk(Catalog site, string term, int page, CancellationToken stop)
    {
        var payload = new
        {
            page = page,
            q = term,
            size = 15,
            type = site.DiskType,
            exact = false,
            format = new string[0],
            user = "",
            share_time = ""
        };
        using (var req = new HttpRequestMessage(HttpMethod.Post, DiskRoot + "v1/search/disk"))
        {
            req.Headers.Add("Origin", DiskRoot.TrimEnd('/'));
            req.Headers.Referrer = new Uri(DiskRoot);
            req.Headers.Add("User-Agent", desktop);
            req.Content = new StringContent(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(payload), Encoding.UTF8, "application/json");
            using (var res = await http.SendAsync(req, stop).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                var data = Json(Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false)));
                if (Read(data, "code") != "200")
                    throw new IOException("网盘检索未返回成功状态");
                var bucket = site.DiskType == "QUARK" ? "quark" : "baidu";
                var rows = Items(Field(data, "data"), "list").Where(x => Read(x, "disk_type") == site.DiskType && Read(x, "enabled") != "False").Select(x => new D { { "note", Read(x, "disk_name") }, { "url", Read(x, "link") }, { "password", Read(x, "disk_pass") } }).ToArray();
                var films = PanResults(site, term, new D { { "merged_by_type", new D { { bucket, rows } } } });
                int total;
                var info = Field(data, "data");
                if (Read(info, "per_size") == "15" && Int32.TryParse(Read(info, "total"), out total) && total > 0)
                    foreach (var film in films)
                        film.LastPage = 1 + (total - 1) / 15;
                return films;
            }
        }
    }

    static async Task<List<Entry>> FetchPan(Catalog site, string term, CancellationToken stop)
    {
        var url = site.PanRoot + "api/search?kw=" + Uri.EscapeDataString(term) + "&cloud_types=baidu,quark,uc,aliyun&res=merge";
        using (var req = new HttpRequestMessage(HttpMethod.Get, url))
        {
            req.Headers.Add("Accept", "application/json");
            req.Headers.Add("User-Agent", desktop);
            var client = site.PanRoot == ZPanRoot ? shareClient : http;
            using (var res = await client.SendAsync(req, stop).ConfigureAwait(false))
            {
                if (!res.IsSuccessStatusCode && site.PanRoot == JPanRoot)
                {
                    int code = (int)res.StatusCode;
                    if (Environment.GetCommandLineArgs().Contains("--test"))
                        Log("JPan HTTP " + code);
                    if (res.Headers.Contains("Retry-After") || code != 500 && code != 502 && code != 503 && code != 504)
                        throw new IOException("JPan HTTP " + code);
                }

                res.EnsureSuccessStatusCode();
                var data = Json(Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false)));
                var payload = data.ContainsKey("data") ? Field(data, "data") : data;
                if (!payload.ContainsKey("merged_by_type") && !payload.ContainsKey("results") && Read(payload, "total") != "0")
                    throw new IOException("盘搜未返回可识别的结果");
                if (Read(data, "code", "0") != "0" && Read(data, "code") != "200")
                    throw new IOException("盘搜接口未返回成功状态");
                return PanResults(site, term, data);
            }
        }
    }

    // Retry one stalled, read-only request within SearchAll's existing 12 s deadline.
    static async Task<List<Entry>> PanPage(Source src, int page, CancellationToken stop)
    {
        if (!stop.CanBeCanceled || src.Site.DiskType != null || src.Site.WoggMirrors != null || ManualShare(src.Site))
            return await ReadPanPage(src, page, stop);
        bool reconnect = false;
        using (var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            // PanSou aggregates remote providers and can legitimately take over five seconds.
            // Leave enough of the shared 12 s budget for one retry.
            attempt.CancelAfter(src.Site.PanRoot == JPanRoot ? 6400 : 5200);
            try
            {
                return await ReadPanPage(src, page, attempt.Token);
            }
            catch (HttpRequestException)
            {
                // FetchPan reports non-retryable HTTP responses as IOException.
                if (src.Site.PanRoot != JPanRoot)
                    throw;
                if (Environment.GetCommandLineArgs().Contains("--test"))
                    Log("JPan 连接或网关错误，重试一次");
                reconnect = true;
            }
            catch (OperationCanceledException)
            {
                stop.ThrowIfCancellationRequested();
                if (!attempt.IsCancellationRequested)
                    throw;
            }
        }

        if (reconnect)
            await Task.Delay(250, stop);
        stop.ThrowIfCancellationRequested();
        return await ReadPanPage(src, page, stop);
    }

    static async Task<List<Entry>> ReadPanPage(Source src, int page, CancellationToken stop)
    {
        var site = src.Site;
        if (MacShare(site))
            return await MacSharePage(src, page, stop);
        if (site.DiskType != null)
            return await SearchDisk(site, src.Url, page, stop).ConfigureAwait(false);
        if (site.PanTerm != src.Url || site.PanUntil <= DateTime.UtcNow)
        {
            var all = await FetchPan(site, src.Url, stop);
            stop.ThrowIfCancellationRequested();
            site.PanHits = all;
            site.PanTerm = src.Url;
            site.PanUntil = DateTime.UtcNow.AddMinutes(3);
        }

        return site.PanHits.Skip((page - 1) * 30).Take(30).Select(x => new Entry { Site = site, FilmId = x.FilmId, Title = x.Title, Detail = x.Detail, Label = x.Label, PanShares = x.PanShares, LastPage = (site.PanHits.Count + 29) / 30 }).ToList();
    }

    static async Task CheckPanParser()
    {
        var site = new Catalog
        {
            Name = "盘搜",
            PanRoot = JPanRoot,
            Cloud = true,
            Changeable = false
        };
        var merged = new D();
        string[] hosts =
        {
            "pan.quark.cn",
            "pan.baidu.com",
            "drive.uc.cn",
            "www.alipan.com"
        };
        for (int i = 0; i < hosts.Length; i++)
        {
            string prefix = "https://" + hosts[i];
            var records = new List<D>();
            for (int n = 0; n < 35; n++)
                records.Add(new D { { "note", "<em>测试</em>" + n }, { "url", prefix + "/s/id" + n }, { "password", "abcd" } });
            records.Add(new D { { "note", "测试重复" }, { "url", prefix + "/s/id0" } });
            records.Add(new D { { "note", "测试伪造" }, { "url", prefix + ".example.org/s/id" } });
            records.Add(new D { { "note", "测试跳转" }, { "url", prefix + "/s/id?redirect=bad" } });
            merged.Add(panTypes[i], records);
        }

        var hits = PanResults(site, "测试", new D { { "merged_by_type", merged } });
        if (hits.Count != 35 || hits.Any(x => x.PanShares.Length != 4 || !x.PanShares[1].ShareLink.EndsWith("?pwd=abcd")))
            throw new Exception("盘搜校验、分组或去重错误");
        site.PanHits = hits;
        site.PanTerm = "测试";
        site.PanUntil = DateTime.UtcNow.AddMinutes(1);
        var src = new Source
        {
            Site = site,
            Url = site.PanTerm
        };
        var first = await PanPage(src, 1, CancellationToken.None);
        var second = await PanPage(src, 2, CancellationToken.None);
        if (first.Count != 30 || second.Count != 5 || !HasNextPage(first, 1) || HasNextPage(second, 2) || first.Concat(second).Select(x => x.FilmId).Distinct().Count() != 35)
            throw new Exception("盘搜缓存分页错误");
        var mixed = Json(@"{""data"":{""merged_by_type"":{""misc"":[{""title"":""测试片名"",""link"":""https://pan.baidu.com/s/id""}]},
   ""results"":[{""title"":""测试片名"",""links"":[{""url"":""https://pan.baidu.com/s/id/"",""pwd"":""a1B2""},
   {""url"":""https://drive.uc.cn/s/demo?public=1""},{""url"":""https://pan.quark.cn.invalid/s/demo""},
   {""url"":""https://www.alipan.com/s/123""},{""url"":""https://pan.quark.cn/s/test""}]},
   {""title"":""不相关"",""links"":[{""url"":""https://pan.quark.cn/s/other""}]}]}}");
        var result = PanResults(site, "测试", mixed).Single();
        if (result.PanShares.Length != 4 || !result.PanShares.Any(x => x.ShareLink == "https://pan.baidu.com/s/id?pwd=a1B2"))
            throw new Exception("混合盘搜格式或提取码合并错误");
        Log("PASS 盘搜两种响应、四类域名、提取码、去重和缓存分页");
    }

    static async Task<int> ProbePan(string key)
    {
        if (key == "KkSs")
        {
            var mirror = new Catalog
            {
                Key = MacShareKey + "probe",
                Name = "抠搜",
                PanRoot = KkMirror,
                Cloud = true,
                Changeable = false
            };
            var found = await PanPage(new Source { Site = mirror, Url = "仙逆" }, 1, CancellationToken.None);
            var film = found.FirstOrDefault(x => x.Title == "仙逆");
            if (film == null)
                return 2;
            var resources = await ShareRows(film);
            if (!resources.Any() || resources.Any(x => x.PlayId != null || x.Url != null || x.ShareLink == null))
                return 2;
            return 10 + resources.Select(x => x.Label).Distinct().Count();
        }

        if (key != "JPan" && key != "YpanSo" && key != "BpanSo")
            return 1;
        var site = new Catalog
        {
            Name = key,
            PanRoot = key == "JPan" ? JPanRoot : DiskRoot,
            Cloud = true,
            Changeable = false,
            DiskType = key == "JPan" ? null : key == "YpanSo" ? "QUARK" : "BDY"
        };
        foreach (var term in new[]
        {
            "仙逆",
            "唐"
        }

        )
        {
            var src = new Source
            {
                Site = site,
                Url = term
            };
            var hits = await PanPage(src, 1, CancellationToken.None);
            if (hits.Count == 0)
                continue;
            var links = hits.SelectMany(x => x.PanShares).ToList();
            if (links.Any(x => x.PlayId != null || x.Url != null || x.ShareLink == null))
                return 1;
            return 10 + links.Select(x => x.Label).Distinct().Count();
        }

        return 2;
    }
}
