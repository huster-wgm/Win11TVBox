using System;
using D = System.Collections.Generic.Dictionary<string, object>;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV
{
    const string UcSection = "uc-manual";
    const string UcLabel = "优汐 · HTTP";
    const string UcOrigin = "http://xsayang.fun:12512/";
    const string UcRelay = "http://103.205.254.65:15153/";
    const string ZPanSection = "zpan-manual", ZPanLabel = "ZPan · HTTP";
    Catalog[] manualSites = new Catalog[0];
    static bool ManualShare(Catalog site)
    {
        return site != null && (site.PanRoot == UcOrigin || site.PanRoot == ZPanRoot);
    }

    static bool ManualMode(string mode)
    {
        return mode == WoggSection || mode == UcSection || mode == ZPanSection;
    }

    static string ManualSection(Catalog site)
    {
        return site.PanRoot == UcOrigin ? UcSection : ZPanSection;
    }

    Catalog ManualSite(string mode)
    {
        return manualSites.FirstOrDefault(x => ManualSection(x) == mode);
    }

    static readonly HttpClient shareClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 2000000
    };
    static bool SameSharePage(Uri target, Uri original)
    {
        return target != null && target.IsAbsoluteUri && target.UserInfo == "" && target.Fragment == "" && target.GetLeftPart(UriPartial.Authority) + "/" == UcRelay && target.AbsolutePath == original.AbsolutePath && Uri.UnescapeDataString(target.Query) == Uri.UnescapeDataString(original.Query);
    }

    static async Task<byte[]> SharePageBytes(Catalog site, string path, CancellationToken stop)
    {
        if (site.PanRoot != UcOrigin)
            return await Get(site.PanRoot + path, desktop, stop);
        var original = new Uri(UcOrigin + path);
        var target = original;
        for (int n = 0; n < 2; n++)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, target))
            {
                req.Headers.Add("User-Agent", desktop);
                using (var res = await shareClient.SendAsync(req, stop))
                {
                    if (n == 0 && (int)res.StatusCode >= 300 && (int)res.StatusCode < 400)
                    {
                        target = res.Headers.Location;
                        if (!SameSharePage(target, original))
                            throw new IOException("优汐跳转地址已变化，已停止访问");
                        continue;
                    }

                    res.EnsureSuccessStatusCode();
                    return await res.Content.ReadAsByteArrayAsync();
                }
            }
        }

        throw new IOException("优汐未返回资源页");
    }

    Catalog JPanAlternative(string term)
    {
        return SafeShareTitle(term) ? cloudSites.FirstOrDefault(x => x.PanRoot == JPanRoot && x.Searchable && x.Cloud) : null;
    }

    async Task SearchManual(Source src, int p, int id, Func<Source, int, CancellationToken, Task<List<Entry>>> load = null)
    {
        if (src.Section == WoggSection)
        {
            await SearchWogg(src, p, id, MacSharePage);
            return;
        }

        var manualShare = ManualSite(src.Section);
        if (manualShare == null)
        {
            loading = false;
            status.Text = "手动盘搜未启用";
            Filter();
            return;
        }

        if (load == null)
            load = PanPage;
        var backup = manualShare.PanRoot == ZPanRoot ? JPanAlternative(src.Url) : null;
        bool switched = backup != null && src.PanAlternative == backup;
        string name = switched ? "JPan" : manualShare.Name;
        status.Text = switched ? "正在读取 JPan 结果…" : name + " · 正在通过明文 HTTP 搜索…";
        using (var batch = new CancellationTokenSource(12000))
        {
            subscriptionSearch = batch;
            try
            {
                var request = new Source
                {
                    Site = switched ? backup : manualShare,
                    Url = src.Url
                };
                List<Entry> data = null;
                if (!switched && backup != null && autoSwitch && p == 1)
                {
                    using (var first = CancellationTokenSource.CreateLinkedTokenSource(batch.Token))
                    {
                        first.CancelAfter(5000);
                        try
                        {
                            data = await load(request, p, first.Token);
                        }
                        catch (Exception ex)
                        {
                            if (!(ex is OperationCanceledException || ex is HttpRequestException || ex is IOException || ex is ArgumentException || ex is InvalidOperationException))
                                throw;
                            if (batch.IsCancellationRequested || version != id || sub != src || src.Section != ZPanSection)
                                return;
                            if (!autoSwitch || JPanAlternative(src.Url) != backup)
                                throw;
                            name = "JPan";
                            switched = true;
                            request = new Source
                            {
                                Site = backup,
                                Url = src.Url
                            };
                            status.Text = "ZPan 暂不可用，正在查询 JPan（HTTPS）…";
                        }
                    }
                }

                if (data == null)
                    data = await load(request, p, batch.Token);
                if (version != id || batch.IsCancellationRequested || sub != src)
                    return;
                if (switched)
                {
                    src.PanAlternative = backup;
                    Find<TextBlock>("heading").Text = src.Caption + "   ·   JPan";
                }

                if (manualShare.PanRoot == ZPanRoot)
                    request.MoreShares = HasNextPage(data, p);
                PrepareShareTitles(data, src.Url);
                list = data;
                Find<Button>("next").IsEnabled = request.MoreShares;
                status.Text = switched ? "ZPan 暂不可用，已切到 JPan（HTTPS）" + (list.Count == 0 ? "，未找到更多结果" : "") : name + (list.Count == 0 ? " 未找到更多结果" : " · 明文 HTTP   ·   选择片名查看网盘链接，复制前请核对地址");
            }
            catch (Exception ex)
            {
                if (version == id)
                    status.Text = name + (ex is OperationCanceledException ? " 响应超时" : " 暂不可用") + (cloudSites.Length > 0 ? "   ·   可点「网盘与磁力」搜索其他来源" : "   ·   " + ex.Message);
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

    async Task CheckPanSwitch(bool online)
    {
        ChangeTab(true);
        await WaitShelf();
        var backup = JPanAlternative("仙逆");
        var primary = ManualSite(ZPanSection);
        if (primary == null || backup == null || JPanAlternative("提取码1234") != null)
            throw new IOException("盘搜线路或片名隔离错误");
        bool saved = autoSwitch;
        try
        {
            var src = sub = new Source
            {
                Category = "all",
                Name = "仙逆",
                Url = "仙逆",
                Section = ZPanSection
            };
            int id = ++version;
            page = 1;
            parent = null;
            list = new List<Entry>();
            Filter();
            Adjust();
            int calls = 0;
            Func<Source, int, CancellationToken, Task<List<Entry>>> search = (q, p, t) =>
            {
                calls++;
                if (q.Site == primary)
                {
                    if (online && calls == 3)
                        return PanPage(q, p, t);
                    throw new HttpRequestException("模拟 ZPan 不可用");
                }

                if (q.Site != backup || q.Url != "仙逆")
                    throw new IOException("盘搜请求越界");
                return PanPage(q, p, t);
            };
            autoSwitch = false;
            await SearchManual(src, 1, id, search);
            autoSwitch = true;
            await SearchManual(src, 2, id, search);
            await SearchManual(src, 1, id, (q, p, t) => Task.FromResult(new List<Entry>()));
            if (calls != 2 || src.PanAlternative != null || list.Count != 0)
                throw new IOException("关闭换源、翻页失败或空结果误切换");
            Log("PASS ZPan 关闭换源、翻页失败、空结果与提取码隔离");
            if (online)
            {
                primary.PanTerm = null;
                backup.PanTerm = null;
            }

            await SearchManual(src, 1, id, search);
            if (online && calls == 3 && src.PanAlternative == null && list.Count > 0 && list.All(x => x.Site == primary))
            {
                Log("PASS ZPan 原站本次已返回结果，未触发 JPan");
                return;
            }

            if (calls != 4 || src.PanAlternative != backup || list.Count == 0 || list.Any(x => x.Site != backup) || !status.Text.Contains("JPan"))
                throw new IOException("JPan 换源失败 " + status.Text);
            int n = list.Count;
            if (Find<Button>("next").IsEnabled)
            {
                var ids = list.Select(x => x.FilmId).ToArray();
                await SearchManual(src, 2, id, search);
                if (calls != 5 || list.Count == 0 || list.Any(x => x.Site != backup || ids.Contains(x.FilmId)))
                    throw new IOException("JPan 翻页重复或串源");
                Log("PASS JPan 第二页 " + list.Count + " 项，未再次访问 ZPan");
            }

            int previous = calls;
            await SearchManual(src, 1, id, search);
            if (calls != previous + 1 || list.Count != n || list.Any(x => x.Site != backup))
                throw new IOException("重复访问 ZPan");
            var before = list;
            await OpenShare(list.First(), ++playing, version);
            if (parent != before || list.Count == 0 || list.Any(x => !CanPreviewShare(x.ShareLink) || x.PlayId != null))
                throw new IOException("分享列表无效");
            Back();
            if (parent != null || list != before || sub != src || !Find<TextBlock>("heading").Text.Contains("JPan"))
                throw new IOException("未返回 JPan 结果");
            Log("PASS " + (online ? "原站" : "模拟") + " ZPan 请求失败，JPan 实际检索 " + n + " 项，分享校验及返回");
        }
        finally
        {
            autoSwitch = saved;
            sub = null;
        }
    }

    async Task CheckZPan(bool live)
    {
        bool savedSwitch = autoSwitch;
        var site = ManualSite(ZPanSection);
        if (site == null || site.PanRoot != ZPanRoot || site.Changeable || cloudSites.Any(ManualShare) || Providers("仙逆", true).Any(x => ManualShare(x.Site)))
            throw new IOException("ZPan 手动检索未隔离");
        string term = live ? "仙逆" : "协议样例";
        try
        {
            autoSwitch = false;
            ChangeTab(true);
            site.PanTerm = null;
            if (!live)
            {
                await CheckPanParser();
                var ext = new D
                {
                    {
                        "siteUrl",
                        ZPanRoot
                    }
                };
                var fixture = new List<D>
                {
                    new D
                    {
                        {
                            "key",
                            "ZPan"
                        },
                        {
                            "type",
                            3
                        },
                        {
                            "api",
                            "csp_S_zpsGuard"
                        },
                        {
                            "ext",
                            ext
                        },
                        {
                            "searchable",
                            0
                        }
                    }
                };
                if (Scan(DefaultAddress, fixture).Resources.Single().Searchable || Scan("https://example.org/config", fixture).Resources.Any())
                    throw new IOException("手动搜索范围错误");
                ext["login"] = "yes";
                if (Scan(DefaultAddress, fixture).Resources.Any())
                    throw new IOException("误接入登录接口");
                var raw = Enumerable.Range(1, 33).Select(n => new D { { "title", term + n }, { "links", new[] { new D { { "url", "https://pan.quark.cn/s/demo" + n } } } } }).ToArray();
                site.PanHits = PanResults(site, term, new D { { "results", raw } });
                site.PanTerm = term;
                site.PanUntil = DateTime.UtcNow.AddMinutes(1);
            }

            sub = new Source
            {
                Name = term,
                Url = term,
                Category = "all",
                Section = "cloud"
            };
            Shortcuts();
            var tab = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b => Equals(b.Content, ZPanLabel));
            tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int n = 0; loading && n < 150; n++)
                await Task.Delay(100);
            if (live)
            {
                Log("ZPan 原站 " + status.Text);
                Capture(w, "zpan.png");
            }

            if (loading || !CloudResults || list.Count == 0 || list.Any(x => x.Site != site))
                throw new IOException(status.Text);
            if (!live)
            {
                if (list.Count != 30 || !Find<Button>("next").IsEnabled)
                    throw new IOException("首页错误");
                TurnPage(1);
                await WaitShelf();
                if (list.Count != 3 || Find<Button>("next").IsEnabled)
                    throw new IOException("尾页错误");
            }

            var saved = list;
            await OpenShare(list.First(), ++playing, version);
            if (parent != saved || list.Count == 0 || list.Any(x => x.ShareLink == null || x.PlayId != null || x.Url != null))
                throw new IOException("分享隔离错误");
            Back();
            if (parent != null || list != saved || sub.Section != ZPanSection)
                throw new IOException("返回失败");
            Log(live ? "PASS ZPan 原站检索与分享" : "PASS ZPan 本地样例、入口隔离、分页、分享和返回");
        }
        finally
        {
            autoSwitch = savedSwitch;
            site.PanTerm = null;
            site.PanHits = null;
            site.PanUntil = DateTime.MinValue;
            sub = null;
        }
    }

    async Task CheckManualShare()
    {
        var manualShare = ManualSite(UcSection);
        if (manualShare == null || cloudSites.Any(ManualShare) || Providers("仙逆", true).Any(x => ManualShare(x.Site)) || manualShare.Changeable)
            throw new Exception("优汐手动搜索未隔离");
        var url = new Uri(UcOrigin + "index.php/vod/search.html?wd=test");
        if (!SameSharePage(new Uri(UcRelay + url.PathAndQuery.TrimStart('/')), url) || SameSharePage(new Uri("http://example.org" + url.PathAndQuery), url) || SameSharePage(new Uri(UcRelay + "other"), url))
            throw new Exception("跳转过滤错误");
        ChangeTab(true);
        sub = new Source
        {
            Name = "仙逆",
            Url = "仙逆",
            Category = "all",
            Section = "cloud"
        };
        Shortcuts();
        var tab = Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b => Equals(b.Content, UcLabel));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        if (!CloudResults || list.Count == 0 || list.Any(x => x.Site != manualShare))
            throw new Exception(status.Text);
        Log("优汐 搜索 " + list.Count + " 项 " + timer.ElapsedMilliseconds + "ms");
        var film = list.First(x => x.Title == "仙逆");
        var saved = list;
        Capture(w, "uc-search.png");
        var pending = MacShareDetail(film);
        if (MacShareDetail(film) != pending)
            throw new Exception("重复请求优汐详情");
        await OpenShare(film, ++playing, version);
        if (parent != saved || list.Count == 0 || list.Any(x => x.ShareLink == null || x.PlayId != null || x.Url != null))
            throw new Exception(status.Text);
        Log("优汐 分享 " + String.Join("、", list.Select(x => x.Label).Distinct()) + " 总计 " + timer.ElapsedMilliseconds + "ms");
        if (MacShareDetail(film) != pending)
            throw new Exception("未复用优汐详情");
        Back();
        if (parent != null || list != saved || sub.Section != UcSection)
            throw new Exception("优汐未返回原列表");
        Log("PASS 优汐手动检索、详情、链接过滤和返回");
    }
}
