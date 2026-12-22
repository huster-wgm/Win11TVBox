using System;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    static string SiteFlag(D row, string name)
    {
        string value = Read(row, name, "1").Trim();
        bool enabled;
        return Boolean.TryParse(value, out enabled) ? (enabled ? "1" : "0") : value;
    }

    static bool AllowsSearch(D row)
    {
        return SiteFlag(row, "searchable") != "0";
    }

    static bool AllowsSwitch(D row, bool nativeSuggestion = false)
    {
        var value = SiteFlag(row, "changeable");
        return nativeSuggestion ? value != "0" : value == "1";
    }

    // A type 3 declaration is only a data source here. Never execute the site's api or ext.
    sealed class FeedEndpoint
    {
        public string Url, Name, Format;
        public PlaybackHeaders Headers;
        public bool Searchable, Changeable;
        public FeedEndpoint(D row, FeedEndpoint parent = null)
        {
            Headers = parent == null ? new PlaybackHeaders() : parent.Headers.Copy();
            Headers.Fields(row);
            Searchable = (parent == null || parent.Searchable) && AllowsSearch(row);
            Changeable = (parent == null || parent.Changeable) && AllowsSwitch(row);
            Name = parent == null ? null : parent.Name;
            string title = Read(row, "name").Trim();
            if (parent != null && title.Length > 0 && title.Length <= 40 && !title.Any(Char.IsControl))
                Name = title;
        }

        public FeedEndpoint At(string url, string format = null)
        {
            var copy = (FeedEndpoint)MemberwiseClone();
            copy.Url = url;
            copy.Format = format;
            return copy;
        }

        public D Settings()
        {
            return new D
            {
                {
                    "ua",
                    Headers.Agent
                },
                {
                    "referer",
                    Headers.Referer
                },
                {
                    "searchable",
                    Searchable ? 1 : 0
                },
                {
                    "changeable",
                    Changeable ? 1 : 0
                }
            };
        }
    }

    static readonly string[] endpointKeys =
    {
        "api",
        "url",
        "host",
        "site",
        "urls",
        "lines",
        "sites",
        "siteUrl",
        "siteUrls"
    };
    static readonly HashSet<string> endpointSettings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "type",
        "key",
        "searchable",
        "changeable",
        "filterable",
        "header",
        "headers",
        "ua",
        "user-agent",
        "referer",
        "cookie",
        "token",
        "ext",
        "script",
        "jar"
    };
    static IEnumerable<FeedEndpoint> EndpointFields(object field, FeedEndpoint options, int depth = 0, bool line = false, bool named = false)
    {
        if (field == null || depth > 3)
            yield break;
        var map = field as D;
        if (map != null)
        {
            var nested = new FeedEndpoint(map, options);
            // A named collection is accepted only under an explicit collection field.
            // A single endpoint record and its request settings keep their existing meaning.
            if (named && !endpointKeys.Any(map.ContainsKey))
            {
                foreach (var pair in map.Take(24))
                {
                    string label = pair.Key.Trim();
                    if (label == "" || label.Length > 40 || label.Any(Char.IsControl) || label.Contains("://") || endpointSettings.Contains(label))
                        continue;
                    var route = new FeedEndpoint(new D { { "name", label } }, nested);
                    foreach (var item in EndpointFields(pair.Value, route, depth + 1, line))
                        yield return item;
                }

                yield break;
            }

            // Only a site/line record with an explicit api can opt into a nonstandard path.
            // A plugin's own numeric type often means something entirely different.
            var format = Read(map, "type");
            if (line && map.ContainsKey("api") && (format == "0" || format == "1" || format == "4"))
            {
                string api = Read(map, "api").Trim();
                if (api.Length > 0 && api.Length <= 2048)
                    yield return nested.At(api, format);
                yield break;
            }

            foreach (string key in endpointKeys)
            {
                object value;
                bool sites = key == "sites" || key == "lines";
                if (map.TryGetValue(key, out value))
                    foreach (var item in EndpointFields(value, nested, depth + 1, sites, sites || key == "urls" || key == "siteUrls"))
                        yield return item;
            }

            yield break;
        }

        var sequence = field as System.Collections.IEnumerable;
        if (sequence != null && !(field is string))
        {
            foreach (var value in sequence.Cast<object>().Take(24))
                foreach (var item in EndpointFields(value, options, depth + 1, line || depth == 0))
                    yield return item;
            yield break;
        }

        string text = field as string;
        if (String.IsNullOrWhiteSpace(text) || text.Length > 32768)
            yield break;
        text = text.Trim();
        if (depth == 0 && Regex.IsMatch(text, @"^(?:[eW][w-z]|aHR0c)"))
        {
            try
            {
                text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(text)).Trim();
            }
            catch (FormatException)
            {
                text = "";
            }
            catch (DecoderFallbackException)
            {
                text = "";
            }
        }

        if (text.StartsWith("{") || text.StartsWith("["))
        {
            object parsed = null;
            try
            {
                parsed = Json("{\"value\":" + text + "}")["value"];
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            // A serialized container has the same nesting depth as its inline equivalent.
            if (parsed is D || parsed is System.Collections.IEnumerable && !(parsed is string))
                foreach (var value in EndpointFields(parsed, options, depth, line, named))
                    yield return value;
            yield break;
        }

        foreach (var part in Regex.Split(text, @"\s*[$,|;]\s*(?=https?://)|\s+(?=https?://)", RegexOptions.IgnoreCase).Take(24))
            yield return options.At(part.Trim());
    }

    static string FeedFormat(string url)
    {
        if (!Media(url))
            return null;
        var uri = new Uri(url);
        if (uri.Fragment != "" || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            return null;
        string path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
        if (path.EndsWith("/inc/apijson.php", StringComparison.Ordinal))
            return "1";
        if (path.EndsWith("/inc/api.php", StringComparison.Ordinal))
            return "0";
        var mac = Regex.Match(path, @"/api\.php/provide/vod(?:/from/[\w-]+(?:/at/(xml|json))?|/at/(xml|json)(?:/from/[\w-]+)?)?$");
        if (mac.Success)
        {
            string kind = mac.Groups[1].Value + mac.Groups[2].Value;
            var at = System.Web.HttpUtility.ParseQueryString(uri.Query)["at"];
            if (at != null)
            {
                at = at.ToLowerInvariant();
                if (kind != "" && at != kind)
                    return null;
                kind = at;
            }

            return kind == "xml" ? "0" : kind == "" || kind == "json" ? "1" : null;
        }

        return null;
    }

    static IEnumerable<FeedEndpoint> DeclaredFeeds(string address, string api, D site)
    {
        var options = new FeedEndpoint(site);
        if (!api.StartsWith("csp_", StringComparison.OrdinalIgnoreCase))
        {
            var direct = AbsoluteUrl(address, api);
            var format = FeedFormat(direct);
            if (format != null)
                yield return options.At(direct, format);
            yield break;
        }

        object field;
        if (!site.TryGetValue("ext", out field))
            yield break;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in EndpointFields(field, options).Take(64))
        {
            string text = endpoint.Url;
            if (!Regex.IsMatch(text, @"^(?:https?://|/[^/]|\.{1,2}/)", RegexOptions.IgnoreCase))
                continue;
            string link = AbsoluteUrl(address, text);
            var format = endpoint.Format ?? FeedFormat(link);
            if (format == null)
                continue;
            if (endpoint.Format != null && (!ExtraEndpoint(link) || new Uri(link).AbsolutePath == "/" && new Uri(link).Query == ""))
                continue;
            if (seen.Add(link))
                yield return endpoint.At(link, format);
        }
    }

    static string RegisterFeed(ImportPlan plan, HashSet<string> used, HashSet<string> urls, D site, string name, string type, string link)
    {
        if (link == "" || name == "")
            return "地址或名称无效";
        if (!urls.Add(link))
            return "重复接口，已合并";
        string label = name;
        for (int n = 2; !used.Add(label); n++)
            label = name + " (" + n + ")";
        var item = new Catalog
        {
            Key = FileKey(type + "|" + link),
            Name = label,
            Api = link,
            Format = type,
            Searchable = AllowsSearch(site),
            Changeable = AllowsSwitch(site)
        };
        var headers = new PlaybackHeaders();
        headers.Fields(site);
        item.Agent = headers.Agent;
        item.Referer = headers.Referer;
        plan.Feeds.Add(item);
        return (type == "0" ? "XML" : type == "1" ? "JSON" : "T4") + " 接口 · " + (item.Searchable ? (item.Changeable ? "搜索和换源" : "仅搜索") : "仅浏览");
    }

    async Task CheckDeclared(bool mixed = false, bool named = false)
    {
        const string url = "https://example.org/tv/config.json";
        const string first = "https://bfzyapi.com/api.php/provide/vod/";
        const string next = "https://api.dyttcj.com/api.php/provide/vod/";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"api\":\"../inc/api.php?token=sample\"}"));
        var sample = new List<D>
        {
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Example"
                },
                {
                    "name",
                    "双接口"
                },
                {
                    "ext",
                    new D
                    {
                        {
                            "urls",
                            new object[]
                            {
                                first,
                                new D
                                {
                                    {
                                        "url",
                                        next
                                    }
                                }
                            }
                        }
                    }
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Example"
                },
                {
                    "name",
                    "重复"
                },
                {
                    "ext",
                    first + "|" + next
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Other"
                },
                {
                    "name",
                    "只浏览"
                },
                {
                    "ext",
                    encoded
                },
                {
                    "searchable",
                    0
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Other"
                },
                {
                    "name",
                    "只搜索"
                },
                {
                    "ext",
                    "{\"host\":\"/inc/apijson.php\"}"
                },
                {
                    "changeable",
                    0
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "./api.php/provide/vod/at/xml/"
                },
                {
                    "name",
                    "XML"
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "./engine.js"
                },
                {
                    "name",
                    "脚本"
                },
                {
                    "ext",
                    first
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Other"
                },
                {
                    "name",
                    "普通主页"
                },
                {
                    "ext",
                    "https://example.org/"
                }
            },
            new D
            {
                {
                    "type",
                    3
                },
                {
                    "api",
                    "csp_Other"
                },
                {
                    "name",
                    "无效"
                },
                {
                    "ext",
                    "http://127.0.0.1/api.php/provide/vod/"
                }
            }
        };
        var nested = Json(@"{'name':'多线','type':3,'api':'csp_Demo','ua':'Default/1','changeable':0,
   'ext':{'headers':{'Referer':'https://example.org/','Cookie':'private'},'lines':[
    {'name':'甲','siteUrl':'https://example.org/inc/apijson.php','ua':'First/1','changeable':1},
    {'name':'乙','url':'https://example.org/inc/api.php','searchable':0}]}}");
        var variants = new List<D>
        {
            nested
        };
        var serialized = Json(@"{'name':'数组','type':3,'api':'csp_Example','changeable':true}");
        var external = new[]
        {
            new D
            {
                {
                    "type",
                    1
                },
                {
                    "api",
                    "https://example.org/data"
                },
                {
                    "searchable",
                    false
                }
            },
            new D
            {
                {
                    "type",
                    4
                },
                {
                    "api",
                    "https://example.org/t4"
                },
                {
                    "changeable",
                    " False "
                }
            }
        };
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        serialized["ext"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(serializer.Serialize(external).Insert(1, "\n  ")));
        var sampleList = new List<D>
        {
            serialized
        };
        var arrayFeeds = Scan(url, sampleList).Feeds;
        var arrayImport = ParseSupplements(SupplementJson(sampleList));
        if (arrayFeeds.Count != 2 || arrayFeeds[0].Searchable || !arrayFeeds[0].Changeable || !arrayFeeds[1].Searchable || arrayFeeds[1].Changeable || arrayImport.Count != 2 || Read(arrayImport[0], "searchable") != "0" || Read(arrayImport[1], "changeable") != "0")
            throw new Exception("Base64 数组或布尔权限错误");
        serialized["searchable"] = false;
        serialized["ext"] = serializer.Serialize(new D { { "lines", new[] { new D { { "url", first }, { "searchable", true } }, new D { { "url", next } } } } });
        var serialImport = ParseSupplements(SupplementJson(sampleList));
        if (serialImport.Count != 2 || serialImport.Any(x => Read(x, "searchable") != "0") || Scan(url, sampleList).Feeds.Count != 2 || Scan(url, sampleList).Feeds.Any(x => x.Searchable))
            throw new Exception("序列化多线或上层检索限制错误");
        Log("PASS 带缩进的 Base64 数组、内嵌多线字符串、布尔权限和补充片库导入");
        var typed = Scan(url, variants).Feeds;
        var imported = ParseSupplements(SupplementJson(variants));
        var restored = new ImportPlan();
        AddSupplements(restored, ParseSupplements(SupplementJson(imported)));
        if (restored.Feeds.Count != 2 || restored.Feeds.Any(x => x.LineGroup != "补充 · 多线" || x.Changeable) || restored.Feeds[1].Searchable)
            throw new Exception("补充线路分组或权限未保留");
        if (typed.Count != 2 || typed.Any(x => x.Changeable || x.Referer != "https://example.org/") || typed[0].Agent != "First/1" || typed[1].Agent != "Default/1" || !typed[0].Searchable || typed[1].Searchable || imported.Count != 2 || Read(imported[0], "name") != "多线 · 甲" || Read(imported[1], "ua") != "Default/1" || Read(imported[0], "changeable") != "0" || Read(imported[1], "searchable") != "0" || SupplementJson(imported).Contains("private"))
            throw new Exception("嵌套线路设置未保留");
        var fixture = Json(@"{'list':[{'vod_name':'样例','vod_id':'7','vod_play_url':'1$https://example.org/1.m3u8','cookie':'private'},
    {'vod_name':'外链','vod_id':'8','vod_play_url':'1$https://example.org/page'}]}");
        var cards = CatalogFilms(typed[0], fixture);
        AttachFeedDetails(cards, fixture);
        if (cards[0].NativeRow == null || cards[0].NativeRow.ContainsKey("cookie") || cards[1].NativeRow != null || (await ReadFilm(cards[0])).Single().PlayId != "https://example.org/1.m3u8")
            throw new Exception("详情复用错误");
        var xml = XmlFeed("<rss><list><video><id>7</id><name>同编号</name><dl><dd flag='线路乙'>1$https://example.org/b.mp4</dd></dl></video></list></rss>");
        var video = CatalogFilms(typed[1], xml);
        AttachFeedDetails(video, xml);
        if (video[0].NativeRow == null || (await ReadFilm(video[0])).Single().PlayId != "https://example.org/b.mp4")
            throw new Exception("XML 同编号串源");
        var duplicate = Items(xml, "list").Single();
        xml["list"] = new[]
        {
            duplicate,
            duplicate
        };
        video = CatalogFilms(typed[1], xml);
        AttachFeedDetails(video, xml);
        if (video.Any(x => x.NativeRow != null))
            throw new Exception("重复编号误用分集");
        Log("PASS 嵌套线路参数、上级限制、本地导入、JSON 和 XML 内存分集复用及重复编号隔离");
        var bundled = Json(@"{'name':'组合','type':3,'api':'csp_FyGuard','changeable':0,'ext':{'sites':[
    {'type':0,'name':'甲','api':'https://example.org/legacy'},
    {'type':1,'name':'乙','api':'https://example.org/data','searchable':0},
    {'type':4,'name':'丙','api':'https://example.org/service?site=A','ua':'Player/1','changeable':1},
    {'type':4,'api':'https://example.org/service?site=A'},
    {'type':4,'api':'https://example.org/engine.js'},
    {'type':4,'api':'https://127.0.0.1/feed'},
    {'type':4,'api':'https://example.org/'},
    {'type':4,'api':'./t4'}]}}");
        var bundle = new List<D>
        {
            bundled
        };
        var feeds = Scan(url, bundle).Feeds;
        var extras = ParseSupplements(SupplementJson(bundle));
        if (feeds.Count != 4 || String.Join("", feeds.Select(x => x.Format)) != "0144" || feeds.Any(x => x.Changeable || x.LineGroup != "组合") || feeds[1].Searchable || feeds[2].Agent != "Player/1" || feeds[3].Api != "https://example.org/tv/t4" || extras.Count != 3 || Read(extras[2], "type") != "4" || Read(extras[2], "changeable") != "0" || FeedFormat(first + "at/json/from/a/") != "1" || FeedFormat(first + "from/a/at/xml/") != "0" || FeedFormat(first + "at/xml/?at=json") != null || FeedFormat(first + "?at=xml&at=json") != null)
            throw new Exception("内嵌接口类型、相对地址、参数或分组错误");
        Log("PASS XML、JSON、T4 混合声明，配置分组与权限，过滤脚本和本地地址");
        var routeMap = Json(@"{'name':'原站','type':3,'api':'csp_Demo','changeable':false,
   'ext':{'ua':'Parent/1','lines':{'甲':'https://example.org/inc/api.php',
    '乙':{'name':'自定义','api':'https://example.org/typed','type':4,'changeable':true,'searchable':false,'ua':'Child/2'},
    'token':'https://example.org/inc/apijson.php','脚本':{'type':1,'api':'https://example.org/source.js'},
    '本机':'http://127.0.0.1/inc/api.php','重复':'https://example.org/inc/api.php'},
    'siteUrls':{'丙':'./inc/apijson.php'},'unrelated':{'外部':'https://example.org/inc/api.php?a=2'}}}");
        var namedRows = new List<D>
        {
            routeMap
        };
        var namedFeeds = Scan(url, namedRows).Feeds;
        if (namedFeeds.Count != 3 || namedFeeds.Any(x => x.LineGroup != "原站" || x.Changeable) || namedFeeds[0].Name != "原站 · 甲" || namedFeeds[0].Agent != "Parent/1" || namedFeeds[0].Format != "0" || namedFeeds[1].Name != "原站 · 自定义" || namedFeeds[1].Searchable || namedFeeds[1].Agent != "Child/2" || namedFeeds[1].Format != "4" || namedFeeds[2].Name != "原站 · 丙" || namedFeeds[2].Api != "https://example.org/tv/inc/apijson.php")
            throw new Exception("命名线路映射、地址过滤或权限继承异常");
        var namedExt = Field(routeMap, "ext");
        namedExt["sites"] = serializer.Serialize(namedExt["lines"]);
        namedExt.Remove("lines");
        var namedImport = ParseSupplements(SupplementJson(namedRows));
        if (namedImport.Count != 2 || Read(namedImport[0], "lineGroup") != "原站" || Read(namedImport[1], "name") != "原站 · 自定义" || Read(namedImport[1], "searchable") != "0" || Read(namedImport[1], "changeable") != "0")
            throw new Exception("命名线路补充导入异常");
        Log("PASS 按名称分组的多线对象、显式名称、子线路权限、请求头、序列化、去重及地址过滤");
        var plan = Scan(url, sample);
        if (plan.Feeds.Count != 5 || plan.Unsupported != 3 || plan.FeedRows != 4 || plan.Feeds[2].Api != "https://example.org/inc/api.php?token=sample" || plan.Feeds[2].Searchable || plan.Feeds[3].Changeable || plan.Feeds[4].Format != "0")
            throw new Exception("扩展字段识别错误");
        Log("PASS 多接口、去重、相对路径、Base64、XML、搜索权限、拒绝脚本及无效地址");
        if (mixed)
        {
            var endpoints = new[]
            {
                new D
                {
                    {
                        "url",
                        first + "at/json/"
                    },
                    {
                        "changeable",
                        true
                    }
                },
                new D
                {
                    {
                        "url",
                        next + "?at=xml"
                    },
                    {
                        "searchable",
                        true
                    }
                }
            };
            var ext = Convert.ToBase64String(Encoding.UTF8.GetBytes(serializer.Serialize(endpoints).Insert(1, "\n  ")));
            if (named)
                ext = serializer.Serialize(new D { { "urls", new D { { "首选", endpoints[0] }, { "备用", endpoints[1] } } } });
            plan = Scan(url, new List<D> { new D { { "type", 3 }, { "name", "双接口" }, { "api", "csp_Example" }, { "ext", ext } } });
            if (plan.Feeds.Count != 2 || plan.Feeds[0].Format != "1" || plan.Feeds[1].Format != "0")
                throw new Exception("MacCMS 格式错误");
            if (named && (plan.Feeds[0].Name != "双接口 · 首选" || plan.Feeds[1].Name != "双接口 · 备用"))
                throw new Exception("命名线路未保留");
        }

        var original = sources;
        var savedCloud = cloudSites;
        var savedManual = manualSites;
        var savedList = list;
        try
        {
            sources = new List<Source>();
            AddCatalogs(plan);
            sources = sources.Where(s => s.Site != null && plan.Feeds.Take(2).Contains(s.Site)).ToList();
            if (VodNavigation().Count != 1 || sources.Any(x => x.Site.LineGroup != "双接口"))
                throw new Exception("多线路侧栏重复");
            var providers = Providers("心诉", false).ToArray();
            if (providers.Length != 2 || providers[0].Name == providers[1].Name)
                throw new Exception("扩展接口未进入换源");
            var hits = await Task.WhenAll(providers.Select(x => FeedPage(x, 1)));
            if (mixed && hits.Any(rows => !rows.Any(x => x.Title == "心诉" && x.NativeRow != null)))
                throw new Exception("混合接口缺少分集");
            var film = GroupFilms(hits.SelectMany(x => x).Where(x => x.Title == "心诉").ToList(), "心诉").Single();
            if (film.Versions == null || film.Versions.Length != 2)
                throw new Exception("同片未聚合");
            var eps = await ReadFilm(film);
            var start = eps.First(e => EpisodeKey(e.Title) == "集1");
            list = new List<Entry>
            {
                start
            };
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != providers[1].Name)
                    throw new Exception("扩展接口未切换");
                Log("PASS type 3 扩展接口聚合 心诉 第1集 模拟首源中断 -> " + deck.Actual + " 主窗播放");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = original;
            cloudSites = savedCloud;
            manualSites = savedManual;
            list = savedList;
        }
    }
}
