using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Threading.Tasks;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    // Keys of built-in providers are independent of the display names supplied by feeds.
    static readonly Dictionary<string, string> nativeRules = new Dictionary<string, string>
    {
        {
            "光影",
            "csp_T4Guard"
        },
        {
            "热播",
            "csp_AppTTGuard"
        },
        {
            "奶酪",
            "csp_T4Guard"
        },
        {
            "韩剧",
            "csp_HanquanGuard"
        },
        {
            "糯米",
            "csp_NmyswvGuard"
        }
    };
    async Task CheckPluginNames()
    {
        var original = Items(Json(LastConfig(configUrl) ?? await FetchConfig(configUrl)), "sites").ToList();
        var plain = original.Select(site =>
        {
            var copy = new D(site);
            var api = Read(site, "api");
            if (api.EndsWith("Guard", StringComparison.Ordinal) && plainPlugins.Contains(api.Substring(0, api.Length - 5)))
                copy["api"] = api.Substring(0, api.Length - 5);
            return copy;
        }).ToList();
        var expected = Scan(configUrl, original);
        var actual = Scan(configUrl, plain);
        if (!expected.Details.SequenceEqual(actual.Details) || !expected.NativeScope.OrderBy(x => x.Key).SequenceEqual(actual.NativeScope.OrderBy(x => x.Key)))
            throw new IOException("插件别名改变适配结果");
        Log("PASS 当前 " + original.Count + " 项配置在 " + original.Zip(plain, (a, b) => Read(a, "api") != Read(b, "api")).Count(x => x) + " 项移除 Guard 后映射与开关一致");
        var renamed = siteRules.Select(r => new D { { "type", 3 }, { "key", "备用" + r.Key }, { "api", r.Api }, { "changeable", 0 } }).ToList();
        renamed.Add(new D { { "type", 3 }, { "api", "csp_AppTT" }, { "key", "新热播" }, { "searchable", 0 } });
        renamed.Add(new D { { "type", 3 }, { "api", "csp_T4" }, { "key", "未知" } });
        renamed.Add(new D { { "type", 3 }, { "api", "csp_Jpys" }, { "key", "瓜子" } });
        var mapped = Scan(DefaultAddress, renamed);
        if (mapped.Resources.Count != siteRules.Length || mapped.Resources.Any(x => x.Changeable) || mapped.NativeScope["热播"] != 0 || mapped.Unsupported != 2 || Scan("https://example.org/", renamed).Mapped != 0)
            throw new IOException("改名、冲突或站点隔离失败");
        const string topic = "{'json':{'class':[{'type_id':'示例','type_name':'测试专题'},{'type_id':'peizhi','type_name':'说明'}]}}";
        var pretty = topic.Replace("'", "\"").Replace("{", "{\n ");
        foreach (var field in new object[]
        {
            Json(topic),
            topic,
            Convert.ToBase64String(Encoding.UTF8.GetBytes(topic)),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(pretty))
        }

        )
        {
            var row = new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Bili"
                },
                {
                    "key",
                    "示例"
                },
                {
                    "ext",
                    field
                }
            };
            var src = BiliSource(PluginSite(row));
            if (src == null || src.Url != null || (await Catalog(src, 1)).Single().Keyword != "示例" || Read(row, "api") != "csp_Bili")
                throw new IOException("内嵌专题解析错误 " + field.ToString().Substring(0, 3));
        }

        Log("PASS 改名、冲突隔离、共享 T4 不猜测、内嵌专题对象、JSON 字符串与 Base64");
    }

    async Task CheckImport(bool fallback = false)
    {
        var conf = Json(LastConfig(configUrl) ?? await FetchConfig(configUrl));
        var rows = Items(conf, "sites").ToList();
        var actual = Scan(configUrl, rows);
        Log("配置 " + rows.Count + " 原生映射 " + actual.Mapped + " 标准 " + actual.Feeds.Count + " 公开替代 " + actual.Alternatives + " 挂载目录 " + actual.Mounted + " 官网试看 " + actual.Previews + " 仅检索 " + actual.Indexes + " 提示 " + actual.Notices + " 待验证 " + actual.Pending + " 未适配 " + actual.Unsupported);
        foreach (var text in actual.Details)
            Log(text);
        var samples = siteRules.SelectMany(r => new[] { r.Api, r.Api + "Guard" }.Select(api => new D { { "key", r.Key }, { "api", api }, { "type", 3 }, { "changeable", 0 }, { "searchable", 1 } })).ToList();
        samples.Add(new D { { "key", "文采" }, { "api", "csp_NotJpysGuard" }, { "type", 3 } });
        var mapped = Scan("https://www.xn--sss604efuw.cc/tv", samples);
        if (mapped.Resources.Count != siteRules.Length || siteRules.Any(r => !mapped.Resources.Any(s => s.Key == r.Id && s.Name == r.Label && !s.Changeable && s.Searchable)) || Scan("https://example.org/tv", samples).Resources.Count != 0 || !mapped.Details.Last().Contains("需要插件"))
            throw new IOException("官网片库匹配、去重或开关异常");
        Log("PASS 官网片库 " + siteRules.Length + " 项，原名、Guard、去重、订阅隔离与搜索换源开关");
        var xml = XmlFeed("<rss><list><video><id>7</id><name>样例</name><dl><dd flag='一'>01$https://example.org/1.m3u8</dd></dl></video></list><class><ty id='1'>电影</ty></class></rss>");
        if (Items(xml, "list").Single()["vod_play_url"].ToString().Length == 0 || Items(xml, "class").Count() != 1)
            throw new Exception("XML 解析失败");
        const string endpoint = "https://bfzyapi.com/api.php/provide/vod/";
        foreach (string blocked in new[]
        {
            "http://0.0.0.0/a.m3u8",
            "http://169.254.169.254/latest",
            "http://[::ffff:127.0.0.1]/a.m3u8",
            "http://[fe80::1]/a.m3u8"
        }

        )
            if (Media(blocked))
                throw new Exception("未拒绝本机或链路本地地址 " + blocked);
        var test = new List<D>
        {
            new D
            {
                {
                    "name",
                    "测试甲"
                },
                {
                    "type",
                    1
                },
                {
                    "api",
                    endpoint
                }
            },
            new D
            {
                {
                    "name",
                    "重复"
                },
                {
                    "type",
                    1
                },
                {
                    "api",
                    endpoint
                }
            },
            new D
            {
                {
                    "name",
                    "测试乙"
                },
                {
                    "type",
                    1
                },
                {
                    "api",
                    "https://api.dyttcj.com/api.php/provide/vod/"
                },
                {
                    "changeable",
                    0
                }
            },
            new D
            {
                {
                    "name",
                    "测试丙"
                },
                {
                    "type",
                    4
                },
                {
                    "api",
                    "./t4"
                },
                {
                    "searchable",
                    0
                }
            },
            new D
            {
                {
                    "name",
                    "内网"
                },
                {
                    "type",
                    1
                },
                {
                    "api",
                    "http://192.168.1.1/api.php/provide/vod/"
                }
            },
            new D
            {
                {
                    "name",
                    "域名内网"
                },
                {
                    "type",
                    1
                },
                {
                    "api",
                    "http://nas.local/api.php/provide/vod/"
                }
            },
            new D
            {
                {
                    "name",
                    "脚本"
                },
                {
                    "type",
                    3
                },
                {
                    "api",
                    "./test.js"
                }
            }
        };
        var plan = Scan("https://example.org/config.json", test);
        if (plan.Feeds.Count != 3 || plan.Unsupported != 1 || plan.Feeds.Last().Api != "https://example.org/t4")
            throw new Exception("站点识别失败");
        var original = sources;
        var savedCloud = cloudSites;
        var savedManual = manualSites;
        try
        {
            sources = new List<Source>();
            AddCatalogs(plan);
            sources = sources.Where(x => x.Site.Api != null).ToList();
            var providers = Providers("心诉", true).Where(x => x.Site != null).ToList();
            if (providers.Count != 2 || Providers("心诉", false).Single().Name != "测试甲")
                throw new Exception("搜索或换源开关错误");
            Log("PASS XML、重复站点、相对地址及开关");
            var results = await Task.WhenAll(providers.Select(s => FeedPage(s, 1)));
            if (results.Length != 2)
                throw new Exception("订阅源数量异常");
            foreach (var f in results)
                Log("返回 " + f.Count + " 项 " + String.Join("、", f.Take(2).Select(x => x.Title)));
            var matches = results.Select(f => f.First(x => x.Title == "心诉")).ToList();
            Log("批量搜索 " + String.Join("、", matches.Select(Origin)));
            foreach (var film in matches)
            {
                list = await ReadFilm(film);
                Log(Origin(film) + " 分集 " + list.Count);
            }

            list = await ReadFilm(matches[0]);
            if (fallback)
            {
                matches[1].Site.Changeable = true;
                var first = list.First();
                first.PlayId = "forced-failure";
                list = new List<Entry>
                {
                    first
                };
                var deck = new Deck(this, first, true);
                try
                {
                    await deck.Start(true, true);
                    if (deck.Actual != Origin(matches[1]))
                        throw new Exception("未切换到第二个标准接口");
                    Log("PASS 标准接口 心诉 " + first.Title + " 测试甲 -> " + deck.Actual);
                }
                finally
                {
                    deck.Close();
                }

                return;
            }

            await Watch(list.First(), true);
            Log("PASS 通用接口导入及实播");
        }
        finally
        {
            sources = original;
            cloudSites = savedCloud;
            manualSites = savedManual;
        }
    }

    // Normalize data declarations only. Unknown plugin classes remain untouched.
    static readonly HashSet<string> plainPlugins = new HashSet<string>(StringComparer.Ordinal)
    {
        "csp_Bili",
        "csp_Libvio",
        "csp_Alllive",
        "csp_SixV",
        "csp_Bttwoo",
        "csp_Dm84",
        "csp_YueTing",
        "csp_YpanSo",
        "csp_BpanSo",
        "csp_T4",
        "csp_AppTT",
        "csp_Hanquan",
        "csp_Nmyswv",
        "csp_LiveGz"
    };
    static D PluginSite(D raw)
    {
        if (Read(raw, "type") != "3")
            return raw;
        string api = Read(raw, "api").Trim();
        if (!api.StartsWith("csp_", StringComparison.Ordinal))
            return raw;
        object field;
        string text = raw.TryGetValue("ext", out field) ? field as string : null;
        D ext = null;
        if (text != null && text.Length <= 1048576)
        {
            text = text.Trim();
            try
            {
                if (text.Length >= 4 && text[0] == 'e' && text[1] >= 'w' && text[1] <= 'z') // Base64 of a leading {, including pretty-printed JSON
                    text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(text)).Trim();
                if (text.StartsWith("{") && text.EndsWith("}"))
                    ext = Json(text);
            }
            catch (FormatException)
            {
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        if (plainPlugins.Contains(api))
            api += "Guard";
        if (api == Read(raw, "api") && ext == null)
            return raw;
        var result = new D(raw);
        result["api"] = api;
        if (ext != null)
            result["ext"] = ext;
        return result;
    }

    static string NativeLabel(string key, string api)
    {
        string expected;
        if (nativeRules.TryGetValue(key, out expected))
            return api == expected ? (key == "韩剧" ? "韩迷" : key) : null;
        if (siteRules.Any(x => x.Key == key))
            return null;
        // T4 is shared by several incompatible catalogues. Never infer it from the class alone.
        var candidates = nativeRules.Where(x => x.Value == api).Select(x => x.Key).ToArray();
        return candidates.Length == 1 ? (candidates[0] == "韩剧" ? "韩迷" : candidates[0]) : null;
    }

    static Source BiliSource(D site)
    {
        if (Read(site, "type") != "3" || Read(site, "api") != "csp_BiliGuard")
            return null;
        var ext = Field(site, "ext");
        var data = Field(ext, "json");
        if (data.Count == 0)
            data = ext;
        string link = Read(ext, "json", Read(site, "ext")).Trim();
        string key = Read(site, "key").Trim();
        string label = key == "Bili" ? "精选合集" : key == "Biliych" ? "演唱会" : key == "MTV" ? "明星 MV" : key;
        if (label == "")
            label = Read(site, "name", "专题");
        var source = new Source
        {
            Name = "B 站",
            Section = label,
            Category = "bv"
        };
        if (Items(data, "class").Any(ValidBiliTopic))
            source.TopicData = data;
        else if (link.StartsWith("https://nos.netease.com/", StringComparison.Ordinal) && Media(link))
            source.Url = link;
        else
            return null;
        return source;
    }

    class ImportPlan
    {
        public readonly List<Catalog> Resources = new List<Catalog>();
        public readonly List<Catalog> Feeds = new List<Catalog>();
        public readonly List<string> Details = new List<string>();
        public bool DriveSearch, Seed, WoggWeb;
        public readonly Dictionary<string, int> NativeScope = new Dictionary<string, int>();
        public int SkippedCloud, Pending, Previews, FeedRows, Mounted, Mapped, Unsupported, Alternatives, Notices, Indexes;
    }

    // Only select locally implemented adapters. An arbitrary remote class name never loads code.
    sealed class SiteRule
    {
        public readonly string Key, Api, Id, Label, Description;
        public SiteRule(string key, string api, string id, string label, string description)
        {
            Key = key;
            Api = api;
            Id = id;
            Label = label;
            Description = description;
        }

        public bool Matches(string key, string api)
        {
            return (api == Api || api == Api + "Guard") && (Key == key || !siteRules.Any(x => x.Key == key) && !nativeRules.ContainsKey(key));
        }
    }

    static readonly SiteRule[] siteRules =
    {
        new SiteRule("文采", "csp_Jpys", "jpys-web", "文采", "追剧影视官网"),
        new SiteRule("剧迷", "csp_JumiTv", "gimytw", "橘猫", "剧迷多线"),
        new SiteRule("瓜子", "csp_Appgz", "gz360", "瓜子", "gz360.tv 官网片库与播放")
    };
    internal static readonly bool IncludeCloudSources = Environment.GetEnvironmentVariable("WINTVBOX_CLOUD") == "1";
    void CheckOnlineSources()
    {
        var sites = Items(Json(LastConfig(configUrl)), "sites").ToList();
        var plan = Scan(configUrl, sites, null, false);
        if (IncludeCloudSources || plan.SkippedCloud == 0 || plan.Resources.Any(x => x.Cloud) || plan.Seed || plan.WoggWeb || plan.Mounted != 0 || hasSeed || hasWoggWeb || manualSites.Length != 0 || cloudSites.Length != 0 || sources.Any(x => x.Category == "mounted" || x.Site != null && x.Site.Cloud) || !sources.Any(x => x.Category == "lib") || new Entry
        {
            LibPath = "/detail/1.html"
        }.LibWebsiteVisibility == System.Windows.Visibility.Visible)
            throw new IOException("在线片源过滤或立播保留失败");
        Log("PASS 跳过网盘 " + plan.SkippedCloud + " / " + sites.Count + "，保留立播，联搜及手动盘搜入口均已关闭");
    }

    static bool CloudPlugin(string api)
    {
        return WoggApi(api) || WobgApi(api) || Regex.IsMatch(api, @"\Acsp_(MyDrive|SixV|Seedhub|S_zps|KkSs|UuSs|YpanSo|BpanSo)(Guard)?\z", RegexOptions.IgnoreCase);
    }

    static ImportPlan Scan(string address, List<D> sites, string wogg = null, bool includeCloud = true)
    {
        var plan = new ImportPlan();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "光影",
            "热播",
            "奶酪",
            "糯米",
            "韩迷",
            "立播",
            "B 站",
            "兔小贝"
        };
        if (sites.Any(x => Read(x, "type") == "3" && (Read(x, "api") == "csp_MyDrive" || Read(x, "api") == "csp_MyDriveGuard")))
            used.Add("我的云盘");
        var urls = new HashSet<string>();
        D fy = null;
        foreach (var site in sites.Select(PluginSite))
        {
            var key = Read(site, "key").Trim();
            var name = Read(site, "name").Trim();
            if (name == "")
                name = key;
            var api = Read(site, "api").Trim();
            string type = Read(site, "type"), rule, reason = null;
            if (!includeCloud && type == "3" && CloudPlugin(api))
            {
                plan.SkippedCloud++;
                plan.Details.Add(name + "    /    已跳过网盘资源");
                continue;
            }

            SiteRule adapter;
            if (type == "3" && name != "")
            {
                var links = DeclaredFeeds(address, api, site).Take(8).ToArray();
                if (links.Length > 0)
                {
                    int before = plan.Feeds.Count;
                    var info = links.Select(link => RegisterFeed(plan, used, urls, link.Settings(), link.Name == null ? name : name + " · " + link.Name, link.Format, link.Url)).ToArray();
                    if (plan.Feeds.Count > before)
                        plan.FeedRows++;
                    GroupFeedLines(plan.Feeds.Skip(before).ToArray(), name, used);
                    plan.Details.Add(name + "    /    声明接口 · " + String.Join("、", info));
                    continue;
                }
            }

            if (FyPlaceholder(address, site))
            {
                if (fy == null)
                    fy = site;
                plan.Unsupported++;
                plan.Details.Add(name + "    /    原站未确认 · 豪华资源和虎牙资源（替代）");
                continue;
            }

            if (ClipAlternative(site, address))
            {
                if (used.Add(ClipLabel))
                    plan.Resources.Add(new Catalog { Key = ClipKey, Name = ClipLabel, Searchable = false, Changeable = false });
                plan.Unsupported++;
                plan.Details.Add(name + "    /    原插件未适配 · B 站热门短视频（替代）");
                continue;
            }

            if (BallAlternative(site) && ConfigName(address) == "饭太硬")
            {
                plan.Unsupported++;
                if (GzSite(site) && PluginPackage.Available)
                {
                    plan.Details.Add(name + "    /    原插件赛程 · 直播信号待验证");
                    continue;
                }

                plan.Details.Add(name + "    /    原站未验证 · 88 看球（直播页替代）");
                continue;
            }

            if (type == "3" && key == "皮蛋" && ConfigName(address) == "饭太硬" && (api == "csp_PianDi" || api == "csp_PianDiGuard") && !site.ContainsKey("ext"))
            {
                if (used.Add(PdLabel))
                    plan.Resources.Add(new Catalog { Key = PdKey, Name = PdLabel, Searchable = AllowsSearch(site), Changeable = AllowsSwitch(site) });
                plan.Unsupported++;
                plan.Details.Add(name + "    /    原站待确认 · 懂片帝推荐与周表（替代）");
                continue;
            }

            if (type == "3" && key == "AiDj" && ConfigName(address) == "饭太硬" && (api == "csp_AiDj" || api == "csp_AiDjGuard") && !site.ContainsKey("ext"))
            {
                if (used.Add(ShortLabel))
                    plan.Resources.Add(ShortSource(AllowsSearch(site)));
                plan.Unsupported++;
                plan.Details.Add(name + "    /    原站未适配 · 360 合集与三条短剧分集片库（替代） · 仅分集短剧间换源");
                continue;
            }

            if (type == "3" && (api == "csp_DoubaoGuard" || api == "csp_Doubao"))
            {
                string endpoint = ReplayEndpoint(site);
                bool fallback = endpoint == null && ConfigName(address) == "饭太硬" && key == "多多" && !site.ContainsKey("ext");
                if (endpoint != null || fallback)
                {
                    string label = fallback ? "赛事回放 · 暴风" : key == "" ? "赛事回放" : key;
                    if (used.Add(label))
                        plan.Resources.Add(new Catalog { Key = ReplayKey, Name = label, PlaybackUrl = endpoint, Searchable = false, Changeable = endpoint != null && AllowsSwitch(site, true) });
                    if (fallback)
                        plan.Unsupported++;
                    else
                        plan.Mapped++;
                    plan.Details.Add(name + "    /    " + (fallback ? "原站未适配 · 提供暴风赛事回放（替代）" : "回放接口 · " + new Uri(endpoint).Host + " · 足球、篮球"));
                    continue;
                }
            }

            if (type == "3" && key == "ZPan" && (api == "csp_S_zpsGuard" || api == "csp_S_zps") && ConfigName(address) == "饭太硬" && Read(Field(site, "ext"), "siteUrl").TrimEnd('/') + "/" == ZPanRoot && Read(Field(site, "ext"), "login") == "" && Read(Field(site, "ext"), "searchApi") == "")
            {
                bool enabled = AllowsSearch(site);
                if (urls.Add(ZPanRoot) && used.Add(key))
                    plan.Resources.Add(new Catalog { Key = ZPanSection, Name = key, PanRoot = ZPanRoot, Cloud = true, Searchable = enabled, Changeable = false });
                plan.Pending++;
                plan.Details.Add(name + "    /    ZPan · 已接入 PanSou，原站待验证" + (enabled ? " · 仅手动明文 HTTP" : " · 已关闭搜索"));
                continue;
            }

            if (type == "3" && (rule = NativeLabel(key, api)) != null && (nativeRules.ContainsKey(key) || ConfigName(address) == "饭太硬"))
            {
                string label = rule;
                int mode = !AllowsSearch(site) ? 0 : !AllowsSwitch(site, true) ? 1 : 2;
                plan.NativeScope[label] = mode;
                reason = "内置片库 · " + label + " · 订阅建议" + (mode == 0 ? "仅浏览" : mode == 1 ? "仅搜索" : "搜索和换源");
            }
            else if (type == "3" && (api == "csp_DouDouGuard" || api == "csp_DouDou"))
            {
                if (used.Add("豆瓣片单"))
                {
                    plan.Resources.Add(new Catalog { Key = DiscoveryKey, Name = "豆瓣片单", Searchable = false, Changeable = false });
                    reason = "豆瓣片单 · 分类推荐和全源找片";
                }
                else
                    reason = "重复片单，已合并";
            }
            else if (type == "3" && api == "csp_SixVGuard" && Read(site, "ext").TrimEnd('/') == SixRoot)
            {
                if (used.Add("新6V"))
                {
                    var resource = new Catalog
                    {
                        Key = SixKey,
                        Name = "新6V",
                        Cloud = true,
                        Searchable = AllowsSearch(site),
                        Changeable = false
                    };
                    plan.Resources.Add(resource);
                    reason = "新6V · 资源目录" + (resource.Searchable ? "和检索" : "") + " · 复制链接或预览网盘";
                }
                else
                    reason = "重复片源，已合并";
            }
            else if (type == "3" && (api == "csp_PushGuard" || api == "csp_Push"))
                reason = "手机推送 · Ctrl+O · 媒体直链、TVBox 片单、网盘分享和 B 站分集";
            else if (BiliSource(site) != null)
                reason = "B 站专题";
            else if (IsLibSite(site))
                reason = "立播片库";
            else if (RoomRule(site) != null)
                reason = "原生直播间 · " + RoomRule(site);
            else if (IsRabbit(site))
                reason = "兔小贝分类、原窗连播" + (!AllowsSearch(site) ? " · 默认仅浏览" : " · 支持检索");
            else if (SeedSite(address, site))
            {
                plan.Seed = true;
                plan.Unsupported++;
                plan.Details.Add(name + "    /    聚剧 · SeedHub 公开频道可分类浏览、单独检索或加入网盘联搜，原插件未适配");
                continue;
            }
            else if (type == "3" && (WoggApi(api) || WobgApi(api)))
            {
                bool explicitOnly = WobgApi(api);
                var endpoints = WoggRoots(site, explicitOnly ? null : wogg ?? CachedText(WoggSetting(address), 5256000));
                string endpoint = endpoints.FirstOrDefault(), label = key == "" ? name : key;
                if (endpoint == null)
                {
                    bool web = !explicitOnly && NeedsWoggAddress(site) && key == "玩偶" && ConfigName(address) == "饭太硬" && AllowsSearch(site);
                    plan.WoggWeb |= web;
                    plan.Unsupported++;
                    plan.Details.Add(name + "    /    " + (explicitOnly ? "Wobg 缺少可用的公开 HTTPS 站点" : web ? "可手动搜索玩偶公开站点，原插件未适配" : NeedsWoggAddress(site) ? "可填写玩偶 HTTPS 站点以启用资源搜索" : "玩偶站点无效或需要登录、自定义搜索"));
                    continue;
                }

                if (label != "" && urls.Add(endpoint) && used.Add(label))
                {
                    var pan = new Catalog
                    {
                        Key = MacShareKey + FileKey(endpoint),
                        Name = label,
                        PanRoot = endpoint,
                        Cloud = true,
                        Wogg = true,
                        Searchable = AllowsSearch(site),
                        Changeable = false
                    };
                    if (endpoints.Length > 1)
                        pan.WoggMirrors = endpoints.Select(root => new Catalog { Key = MacShareKey + FileKey(root), Name = label, PanRoot = root, Cloud = true, Wogg = true, Searchable = pan.Searchable, Changeable = false }).ToArray();
                    plan.Resources.Add(pan);
                    reason = (explicitOnly ? "Wobg" : "玩偶") + " · " + String.Join(" → ", endpoints.Select(x => new Uri(x).Host)) + (pan.Searchable ? " · 仅搜索分享链接" : " · 已关闭搜索");
                }
                else
                    reason = "重复盘搜或名称无效";
            }
            else if (type == "3" && ShareMirror(address, api, site) != null)
            {
                string endpoint = ShareMirror(address, api, site), label = key == "" ? name : key;
                if (endpoint == UcOrigin)
                    label = "优汐";
                if (label != "" && urls.Add(endpoint) && used.Add(label))
                {
                    var pan = new Catalog
                    {
                        Key = MacShareKey + FileKey(endpoint),
                        Name = label,
                        PanRoot = endpoint,
                        Cloud = true,
                        Searchable = AllowsSearch(site),
                        Changeable = false
                    };
                    plan.Resources.Add(pan);
                    reason = "原生盘搜 · " + label + " · " + new Uri(endpoint).Host + (pan.Searchable ? (ManualShare(pan) ? " · 手动搜索 · 明文 HTTP" : " · 仅搜索") : " · 已关闭搜索");
                }
                else
                    reason = "重复盘搜或名称无效";
            }
            else if (type == "3" && (api == "csp_S_zpsGuard" || api == "csp_S_zps") && PanEndpoint(site) != null)
            {
                string endpoint = PanEndpoint(site), label = key == "" ? name : key;
                if (label != "" && urls.Add(endpoint) && used.Add(label))
                {
                    var pan = new Catalog
                    {
                        Key = FileKey(endpoint),
                        Name = label,
                        PanRoot = endpoint,
                        Cloud = true,
                        Searchable = AllowsSearch(site),
                        Changeable = false
                    };
                    plan.Resources.Add(pan);
                    reason = "原生盘搜 · " + label + (pan.Searchable ? " · 仅搜索" : " · 已关闭搜索");
                }
                else
                    reason = "重复盘搜或名称无效";
            }
            else if (type == "3" && (api == "csp_YpanSoGuard" || api == "csp_BpanSoGuard") && ConfigName(address) == "饭太硬")
            {
                bool quark = api == "csp_YpanSoGuard";
                string label = quark ? "YpanSo" : "BpanSo";
                if (used.Add(label))
                {
                    var disk = new Catalog
                    {
                        Key = label,
                        Name = label,
                        PanRoot = DiskRoot,
                        DiskType = quark ? "QUARK" : "BDY",
                        Cloud = true,
                        Searchable = AllowsSearch(site),
                        Changeable = false
                    };
                    plan.Resources.Add(disk);
                    reason = "原生盘搜 · " + label + (disk.Searchable ? " · 仅搜索" : " · 已关闭搜索");
                }
                else
                    reason = "重复盘搜，已合并";
            }
            else if (type == "3" && ConfigName(address) == "饭太硬" && (adapter = siteRules.FirstOrDefault(x => x.Matches(key, api))) != null)
            {
                if (used.Add(adapter.Label))
                {
                    var web = new Catalog
                    {
                        Key = adapter.Id,
                        Name = adapter.Label,
                        Searchable = AllowsSearch(site),
                        Changeable = AllowsSwitch(site)
                    };
                    plan.Resources.Add(web);
                    reason = adapter.Label + " · " + adapter.Description + (web.Searchable ? (web.Changeable ? " · 搜索和换源" : " · 仅搜索") : " · 仅浏览");
                }
                else
                    reason = "重复片源，已合并";
            }
            else if (type == "3" && (api == "csp_JPJGuard" || api == "csp_JPJ") && ConfigName(address) == "饭太硬")
            {
                if (used.Add("荐片"))
                {
                    var jp = new Catalog
                    {
                        Key = JpKey,
                        Name = "荐片",
                        Searchable = AllowsSearch(site),
                        Changeable = AllowsSwitch(site)
                    };
                    plan.Resources.Add(jp);
                    reason = "荐片 · 原生 HLS 多线" + (jp.Searchable ? (jp.Changeable ? " · 搜索和换源" : " · 搜索") : " · 仅浏览");
                }
                else
                    reason = "重复片源，已合并";
            }
            else if (type == "3" && (api == "csp_BttwooGuard" || api == "csp_Dm84Guard") && ConfigName(address) == "饭太硬")
            {
                bool bt = api == "csp_BttwooGuard";
                string label = bt ? "比特" : "巴士动漫";
                if (used.Add(label))
                {
                    var web = new Catalog
                    {
                        Key = bt ? "bttwoo" : "dm84",
                        Name = label,
                        Searchable = AllowsSearch(site),
                        Changeable = AllowsSwitch(site)
                    };
                    plan.Resources.Add(web);
                    reason = "原生片库 · " + label + (web.Searchable ? (web.Changeable ? " · 搜索和换源" : " · 搜索") : " · 仅浏览");
                }
                else
                    reason = "重复片源，已合并";
            }
            else if (type == "3" && api == "csp_YueTingGuard" && ConfigName(address) == "饭太硬")
            {
                if (used.Add("有声小说"))
                {
                    plan.Resources.Add(new Catalog { Key = ListenKey, Name = "有声小说", Searchable = false, Changeable = false });
                    reason = "有声小说 · 听友 FM · 仅浏览和收听";
                }
                else
                    reason = "重复片源，已合并";
            }

            if (type == "3" && (api == "csp_MaiDuiDuiGuard" || api == "csp_MaiDuiDui"))
            {
                if (used.Add("粤迷"))
                    plan.Resources.Add(new Catalog { Key = "mdd-preview", Name = "粤迷", Changeable = false, Searchable = AllowsSearch(site) });
                reason = "埋堆堆官网试看 · 仅手动选择";
                plan.Previews++;
            }
            else if (type == "3" && (api == "csp_MyDriveGuard" || api == "csp_MyDrive"))
            {
                plan.Mounted++;
                plan.DriveSearch |= AllowsSearch(site);
                reason = "Windows 目录模式 · 已同步或挂载的网盘" + (plan.DriveSearch ? " · 可在本机检索" : " · 仅浏览");
            }
            else if (type == "3" && (api == "csp_NewCzGuard" || api == "csp_NewCz") && AllowsSearch(site) && ConfigName(address) == "饭太硬")
            {
                plan.Indexes++;
                reason = "仅检索 · 厂长片目 · 由其他来源播放";
            }
            else if (type == "3" && api == "csp_XPathGuard" && key == "cc" && name == "请勿信视频中任何广告" && !site.ContainsKey("ext"))
            {
                plan.Notices++;
                reason = "订阅提示 · 不参与播放";
            }
            else if (type == "3" && (api == "csp_MusicGuard" || api == "csp_Music") && ConfigName(address) == "饭太硬")
            {
                if (used.Add("易听 · 音乐"))
                    plan.Resources.Add(new Catalog { Key = "1ting", Name = "易听 · 音乐", Searchable = false, Changeable = false });
                plan.Alternatives++;
                reason = "公开替代 · 一听音乐网专辑和曲风试听";
            }
            else if (type == "3" && (api == "csp_HuashuGuard" || api == "csp_Huashu") && ConfigName(address) == "饭太硬")
            {
                if (used.Add("花生 · 华数"))
                    plan.Resources.Add(new Catalog { Key = "wasu", Name = "花生 · 华数", Searchable = AllowsSearch(site), Changeable = AllowsSwitch(site) });
                plan.Alternatives++;
                reason = "公开替代 · 华数 TV 官网免费分集";
            }
            else if (type == "3" && (api == "csp_FirstAidGuard" || api == "csp_FirstAid"))
            {
                if (used.Add("急救教学"))
                    plan.Resources.Add(new Catalog { Key = "sz-aid", Name = "急救教学", Searchable = false, Changeable = false });
                plan.Alternatives++;
                reason = "公开替代片库 · 有来医生及深圳市卫健委 · 非原插件";
            }
            else if (reason != null)
                plan.Mapped++;
            else if (type == "0" || type == "1" || type == "4")
            {
                int before = plan.Feeds.Count;
                string resolved = api.StartsWith("csp_") ? "" : AbsoluteUrl(address, api);
                reason = RegisterFeed(plan, used, urls, site, name, type, ValidFeedUrl(address, resolved) ? resolved : "");
                if (plan.Feeds.Count > before)
                    plan.FeedRows++;
            }
            else
            {
                plan.Unsupported++;
                reason = api.StartsWith("csp_") ? "需要插件 · " + api : type == "3" ? "需要脚本引擎" : "未支持的类型 " + type;
            }

            plan.Details.Add((name == "" ? "未命名" : name) + "    /    " + reason);
        }

        if (fy != null)
            AddFyLines(plan, fy, used, urls);
        return plan;
    }

    static bool IsRabbit(D site)
    {
        return Uri.UnescapeDataString(Read(site, "ext")).EndsWith("/兔小贝.js");
    }

    static bool IsLibSite(D site)
    {
        return Read(site, "type") == "3" && Read(site, "api") == "csp_LibvioGuard" && site.ContainsKey("ext") && site["ext"] is D && Read((D)site["ext"], "siteUrl").TrimEnd('/') == lib;
    }

    static D XmlFeed(string text)
    {
        var options = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 8000000
        };
        XDocument doc;
        using (var reader = XmlReader.Create(new StringReader(text), options))
            doc = XDocument.Load(reader);
        if (doc.Root == null || doc.Root.Element("list") == null)
            throw new IOException("未返回 XML 片单");
        var films = new List<D>();
        foreach (var v in doc.Descendants("video"))
        {
            var lines = v.Descendants("dd").ToArray();
            films.Add(new D { { "vod_id", (string)v.Element("id") }, { "vod_name", (string)v.Element("name") }, { "type_id", (string)v.Element("tid") }, { "type_name", (string)v.Element("type") }, { "vod_year", (string)v.Element("year") }, { "vod_pic", (string)v.Element("pic") }, { "vod_remarks", (string)v.Element("note") }, { "vod_play_from", String.Join("$$$", lines.Select(x => (string)x.Attribute("flag") ?? "默认")) }, { "vod_play_url", String.Join("$$$", lines.Select(x => x.Value.Trim())) } });
        }

        return new D
        {
            {
                "pagecount",
                (string)doc.Root.Element("list").Attribute("pagecount")
            },
            {
                "list",
                films
            },
            {
                "class",
                doc.Descendants("ty").Select(t => new D { { "type_id", (string)t.Attribute("id") }, { "type_name", t.Value } }).ToArray()
            }
        };
    }

    static readonly SemaphoreSlim feedSlots = new SemaphoreSlim(6);
    static async Task<D> QueryFeed(Catalog site, string query, CancellationToken stop = default(CancellationToken))
    {
        var uri = new UriBuilder(site.Api);
        // Preserve tokens already present in the endpoint and UTF-8 escaping of search terms.
        var keys = new HashSet<string>(query.Split('&').Select(part => part.Split('=')[0]), StringComparer.OrdinalIgnoreCase);
        var keep = uri.Query.TrimStart('?').Split('&').Where(part => part != "" && !keys.Contains(part.Split('=')[0]));
        uri.Query = String.Join("&", keep.Concat(new[] { query }));
        await feedSlots.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            var bytes = await Get(uri.Uri.AbsoluteUri, site.Agent ?? "Mozilla/5.0", stop, site.Referer).ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\n', '\r', '\t');
            return text.StartsWith("<") ? XmlFeed(text) : Json(text);
        }
        finally
        {
            feedSlots.Release();
        }
    }

    static string FeedQuery(Source src, int p)
    {
        bool home = src.Category == "catalog", search = src.Category == "catalogSearch";
        var site = src.Site;
        if (ShortDrama(site))
            return "ac=detail&t=" + site.ShortType + "&pg=" + p + (search ? "&wd=" + Uri.EscapeDataString(src.Url) : "");
        if (search && site.Format == "1" && FeedFormat(site.Api) == "1")
            return "ac=detail&pg=" + p + "&wd=" + Uri.EscapeDataString(src.Url);
        if (search && site.Format == "0" && FeedFormat(site.Api) == "0" && new Uri(site.Api).AbsolutePath.IndexOf("/api.php/provide/vod", StringComparison.OrdinalIgnoreCase) >= 0)
            return "ac=videolist&pg=" + p + "&wd=" + Uri.EscapeDataString(src.Url);
        string q = home ? (site.Format == "4" ? "filter=true" : "ac=list") : search ? "wd=" + Uri.EscapeDataString(src.Url) : "ac=" + (site.Format == "0" ? "videolist" : "detail") + "&t=" + Uri.EscapeDataString(src.Url) + (site.Format == "4" ? "&ext=" + FeedExt(src) : "");
        return q + "&pg=" + p;
    }

    static bool MacHome(Source src)
    {
        var site = src.Site;
        return src.Category == "catalog" && StandardFeed(site) && !ShortDrama(site) && (site.Format == "1" && site.LineGroup != null || FeedFormat(site.Api) == site.Format);
    }

    static async Task<List<Entry>> FeedPage(Source src, int p, CancellationToken stop = default(CancellationToken), Action<D> preview = null)
    {
        var site = src.Site;
        bool home = src.Category == "catalog";
        var query = FeedQuery(src, p);
        bool index = StandardFeed(site) && !ShortDrama(site);
        var data = MacHome(src) ? await LineHome(site, p, stop, preview) : index && src.Category == "catalogSearch" ? await SearchFeed(src, p, t => QueryFeed(site, query, t), stop) : await QueryFeed(site, query, stop);
        if (!data.ContainsKey("list") && !data.ContainsKey("class"))
            throw new IOException("未返回片库数据");
        if (ShortDrama(site))
            return ShortCards(site, data);
        var films = CatalogFilms(site, data);
        if (site.Format == "1" || site.Format == "0")
            AttachFeedDetails(films, data);
        if (home)
            films.AddRange(FeedCategories(site, data, false));
        if (index)
            IndexFeed(site, films);
        return films;
    }

    // Some MacCMS list and search replies already contain the full episode list.
    // Retain only playback fields in memory. The disk shelf still stores metadata only.
    static void AttachFeedDetails(List<Entry> films, D data)
    {
        var byId = Items(data, "list").ToLookup(x => Read(x, "vod_id"));
        int remaining = 1000000;
        foreach (var film in films)
        {
            var rows = byId[film.FilmId];
            if (rows.Count() != 1)
                continue;
            var row = rows.First();
            string links = Read(row, "vod_play_url"), flags = Read(row, "vod_play_from");
            if (links.Length == 0 || links.Length + flags.Length > remaining || Canon(Read(row, "vod_name")) != Canon(film.Title) || YearOf(Read(row, "vod_year")) != film.Year)
                continue;
            var compact = new D
            {
                {
                    "vod_id",
                    film.FilmId
                },
                {
                    "vod_name",
                    film.Title
                },
                {
                    "vod_year",
                    film.Year
                },
                {
                    "type_name",
                    Read(row, "type_name")
                },
                {
                    "vod_play_from",
                    flags
                },
                {
                    "vod_play_url",
                    links
                }
            };
            if (!ParseEpisodes(film, compact).Any(ep => FeedMedia(ep.PlayId) || FeedAudio(ep) || FeedGateway(ep)))
                continue;
            film.NativeRow = compact;
            remaining -= links.Length + flags.Length;
        }
    }

    static bool FeedMedia(string url)
    {
        url = url.Split('|')[0].Trim();
        return Media(url) && new[]
        {
            ".m3u8",
            ".mp4",
            ".mkv",
            ".webm",
            ".flv"
        }.Contains(Path.GetExtension(new Uri(url).AbsolutePath), StringComparer.OrdinalIgnoreCase);
    }

    static bool HlsGatewayPath(string url)
    {
        if (String.IsNullOrEmpty(url) || !ExtraEndpoint(url))
            return false;
        string path = new Uri(url).AbsolutePath;
        var ext = Path.GetExtension(path);
        return !path.EndsWith("/") && (ext == "" || ext.Equals(".php", StringComparison.OrdinalIgnoreCase));
    }

    static bool FeedGateway(Entry ep)
    {
        if (!StandardFeed(ep.Site) || ep.ShortForm || ShortDrama(ep.Site) || String.IsNullOrEmpty(ep.PlayId))
            return false;
        return HlsHint(ep.Label) && HlsGatewayPath(ep.PlayId.Split('|')[0].Trim());
    }

    static bool FeedAudio(Entry ep)
    {
        if (!StandardFeed(ep.Site) || ep.ShortForm || ShortDrama(ep.Site) || ep.PlayId == null)
            return false;
        string url = ep.PlayId.Split('|')[0].Trim();
        return AudioUrl(url) && ExtraEndpoint(url);
    }

    static async Task<List<Entry>> FeedEpisodes(Entry film, CancellationToken stop = default(CancellationToken))
    {
        var row = film.Site.Format == "4" ? null : film.NativeRow;
        if (row == null || Read(row, "vod_id") != film.FilmId)
        {
            var data = await QueryFeed(film.Site, "ac=" + (film.Site.Format == "0" ? "videolist" : "detail") + "&ids=" + Uri.EscapeDataString(film.FilmId), stop);
            row = Items(data, "list").FirstOrDefault(x => Read(x, "vod_id") == film.FilmId);
        }

        if (ShortDrama(film.Site) && !ShortRow(row, film.Site.ShortType))
            throw new IOException("短剧分类不匹配");
        if (row == null || Canon(Read(row, "vod_name")) != Canon(film.Title) || !SameYear(film.Year, YearOf(Read(row, "vod_year"))))
            throw new IOException("片库详情不匹配");
        var episodes = new List<Entry>();
        foreach (var entry in ParseEpisodes(film, row))
        {
            if (String.IsNullOrWhiteSpace(entry.PlayId))
                continue;
            entry.FeedSound = FeedAudio(entry);
            if (film.Site.Format == "4" || FeedMedia(entry.PlayId) || entry.FeedSound || FeedGateway(entry))
                episodes.Add(entry);
        }

        return episodes;
    }

    static string FeedStream(Entry ep, PlaybackHeaders headers)
    {
        headers.Agent = ep.Site.Agent ?? headers.Agent;
        headers.Referer = ep.Site.Referer ?? headers.Referer;
        if (ep.Site.Format != "4" && (FeedMedia(ep.PlayId) || FeedAudio(ep) || FeedGateway(ep)))
            return headers.MediaPath(ep.PlayId);
        throw new IOException("该线路未提供可直接播放的媒体地址");
    }
}
