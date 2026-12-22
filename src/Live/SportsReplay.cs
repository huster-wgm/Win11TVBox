using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string ReplayKey = "sports-replay";
    static bool Replay(Catalog site)
    {
        return site != null && site.Key == ReplayKey;
    }

    static readonly ReplaySport[] ReplaySports =
    {
        new ReplaySport
        {
            Id = 54,
            Backup = 37,
            Key = "football",
            Name = "足球"
        },
        new ReplaySport
        {
            Id = 55,
            Backup = 38,
            Key = "basketball",
            Name = "篮球"
        },
        new ReplaySport
        {
            Id = 56,
            Backup = 39,
            Key = "tennis",
            Name = "网球"
        },
        new ReplaySport
        {
            Id = 57,
            Key = "snooker",
            Name = "斯诺克"
        }
    };
    sealed class ReplaySport
    {
        public int Id, Backup;
        public string Key, Name;
    }

    const string ReplayLine = "热播 · 量子回放";
    static Match ReplayTeams(string title)
    {
        return Regex.Match(title, @"^(?<league>[^\s:：]+)[\s:：]+(?<teams>[^\s:：]+?\s*VS\s*[^\s:：]+)$", RegexOptions.IgnoreCase);
    }

    static bool SameReplay(Entry first, string title)
    {
        if (first.ReplayDate == null || !title.EndsWith(first.ReplayDate, StringComparison.Ordinal))
            return false;
        var a = ReplayTeams(first.Title);
        var b = ReplayTeams(title.Substring(0, title.Length - first.ReplayDate.Length).Trim());
        if (!a.Success || !b.Success)
            return false;
        string league = a.Groups["league"].Value, other = b.Groups["league"].Value;
        if (league != other && !(first.Label == "篮球回放" && league == "NBA常规赛" && other == "NBA"))
            return false;
        return String.Equals(Regex.Replace(a.Groups["teams"].Value, @"\s", ""), Regex.Replace(b.Groups["teams"].Value, @"\s", ""), StringComparison.OrdinalIgnoreCase);
    }

    static bool CanRetryReplay(Entry first)
    {
        return Replay(first.Site) && first.ReplayProvider == null && (first.Site.PlaybackUrl == null ? first.ReplayDate != null : first.Site.Changeable && first.ReplayAlternate != null);
    }

    async Task<Entry> ReplayBackup(Entry first, Func<bool> cancel)
    {
        if (first.Site.PlaybackUrl != null)
        {
            if (!CanRetryReplay(first) || cancel())
                return null;
            var alternate = first.CopyWebRow();
            alternate.PlayId = first.ReplayAlternate;
            alternate.ReplayAlternate = null;
            alternate.ReplayProvider = first.Site.Name + " · 备用";
            return alternate;
        }

        if (first.ReplayDate == null || first.ReplayProvider != null || !Providers(first.Title, false).Any(x => x.Site != null && x.Site.Key == "热播"))
            return null;
        var sport = ReplaySports.SingleOrDefault(x => x.Name + "回放" == first.Label);
        if (sport == null || sport.Backup == 0)
            return null;
        string teams = Regex.Replace(ReplayTeams(first.Title).Groups["teams"].Value, @"\s", "");
        if (teams.Length == 0 || teams.Length > 100)
            return null;
        using (var limit = new CancellationTokenSource(6000))
        {
            var doc = await OptionalFeed("lz", "ac=detail&t=" + sport.Backup + "&pg=1&wd=" + Uri.EscapeDataString(teams), limit.Token);
            if (cancel())
                throw new OperationCanceledException();
            if (doc == null)
                return null;
            var matches = Items(doc, "list").Where(x => Read(x, "type_id") == sport.Backup.ToString() && SameReplay(first, Read(x, "vod_name").Trim())).Take(2).ToArray();
            if (matches.Length != 1)
                return null;
            var parts = ParseEpisodes(first, matches[0]).Where(x => x.Label == "lzm3u8").ToArray();
            if (parts.Length != 1 || !Hls(parts[0].PlayId) || !ExtraEndpoint(parts[0].PlayId) || parts[0].PlayId == first.PlayId)
                return null;
            if (parts[0].Title != first.ReplayDate && !Regex.IsMatch(parts[0].Title, @"^(正片|HD|第0?1集|全场回放)$"))
                return null;
            var backup = first.CopyWebRow();
            backup.PlayId = parts[0].PlayId;
            backup.ReplayProvider = ReplayLine;
            backup.Detail = first.Detail.Replace("暴风回放", ReplayLine);
            return backup;
        }
    }

    bool CanSearchReplay
    {
        get
        {
            var current = sub ?? section;
            return current != null && Replay(current.Site) && current.Site.PlaybackUrl == null && parent == null;
        }
    }

    static string ReplayHint(Source src, int count)
    {
        if (src.Site.PlaybackUrl != null)
            return new Uri(src.Site.PlaybackUrl).Host + "   ·   单击播放，输入球队或赛事名筛选本页";
        if (count == 0)
            return src.ReplayTerm == null ? "此分类暂无回放" : "此分类未找到匹配的回放，可切换运动项目或更换关键词";
        return "暴风回放   ·   输入队名、选手或赛事筛选本页，回车搜索本类全部回放";
    }

    void StartReplaySearch(Source sport, string term)
    {
        if (!CanSearchReplay || sport.Site != section.Site || String.IsNullOrWhiteSpace(term) || term.Length > 100)
            return;
        sub = new Source
        {
            Site = sport.Site,
            Name = sport.Name,
            Category = "catalogReplay",
            Section = sport.Section,
            Url = sport.Url,
            ReplayTerm = term
        };
        ShowList(1);
    }

    void ReplayButtons(StackPanel strip)
    {
        var current = sub;
        foreach (var sport in sections.Where(x => x.Site == current.Site))
        {
            var button = new Button
            {
                Content = sport.Section,
                Background = current.Url == sport.Url ? selected : clear,
                FontSize = 13
            };
            button.Click += (s, e) =>
            {
                if (current == sub)
                    StartReplaySearch(sport, current.ReplayTerm);
            };
            strip.Children.Add(button);
        }
    }

    static string ReplayEndpoint(D site)
    {
        var ext = Field(site, "ext");
        var url = Read(ext, "playbackUrl").Trim();
        if (Read(ext, "login") != "" || !Media(url))
            return null;
        var uri = new Uri(url);
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.Fragment != "" || uri.Query != "" || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || uri.Host.EndsWith(".local") || uri.AbsolutePath == "/")
            return null;
        return uri.AbsoluteUri;
    }

    static string ReplayRequest(Source src, int page)
    {
        if (page < 1 || (src.Url != "football" && src.Url != "basketball"))
            throw new IOException("赛事分类错误");
        return src.Site.PlaybackUrl + "?page=" + page + "&pageSize=20&dataType=" + src.Url;
    }

    static string ReplayMedia(string root, string path)
    {
        path = path.Trim();
        if (path.Contains("\\") || path.StartsWith("//") || path.Contains("|"))
            return null;
        if (path.StartsWith("/"))
            path = AbsoluteUrl(root, path);
        if (String.IsNullOrEmpty(path) || !path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !FeedMedia(path))
            return null;
        return new Uri(path).AbsoluteUri;
    }

    static bool ReplayHls(Entry ep, string url, string agent, string referer)
    {
        return Replay(ep.Site) && ep.Site.PlaybackUrl != null && url == ep.PlayId && agent == desktop && referer == new Uri(ep.Site.PlaybackUrl).GetLeftPart(UriPartial.Authority) + "/" && ExtraEndpoint(url) && AdaptiveHeaders(url, agent, referer);
    }

    static List<Entry> ReplayItems(Source src, D doc, int page)
    {
        object value;
        if (!doc.TryGetValue("data", out value))
            value = doc;
        var data = value as D ?? new D
        {
            {
                "items",
                value
            }
        };
        if (!data.ContainsKey("items"))
            throw new IOException("未收到回放列表");
        var items = Items(data, "items").Take(60).ToList();
        var result = new List<Entry>();
        var seen = new HashSet<string>();
        string root = new Uri(src.Site.PlaybackUrl).GetLeftPart(UriPartial.Authority) + "/";
        foreach (var item in items)
        {
            var match = Field(item, "schedule");
            if (match.Count == 0)
                match = item;
            var pb = Field(item, "playback");
            if (pb.Count == 0)
                pb = item;
            string home = Read(match, "teamAName", Read(match, "homeTeamName", Read(Field(match, "homeTeam"), "name")));
            string away = Read(match, "teamBName", Read(match, "awayTeamName", Read(Field(match, "awayTeam"), "name")));
            string title = home != "" && away != "" ? home + " VS " + away : Read(match, "title", Read(match, "name"));
            if (String.IsNullOrWhiteSpace(title))
                continue;
            string league = Read(match, "leagueName", Read(match, "competitionName"));
            foreach (var line in Items(pb, "lines").Take(30))
            {
                var direct = ReplayMedia(root, Read(line, "url"));
                var path = ReplayMedia(root, Read(line, "proxyUrl")) ?? direct;
                if (path == null || !seen.Add(path))
                    continue;
                // Only the two URLs in this exact line are interchangeable. Other lines may be separate halves.
                var alternate = direct != null && direct != path && ExtraEndpoint(direct) ? direct : null;
                result.Add(new Entry { Site = src.Site, Label = src.Section, Title = title, Detail = league + "   ·   " + Read(line, "title", "全场回放"), PlayId = path, ReplayAlternate = alternate, UA = desktop, Referer = root, LastPage = items.Count >= 20 ? page + 1 : page });
            }
        }

        if (items.Count > 0 && result.Count == 0)
            throw new IOException("当前页没有兼容的 HTTPS 回放直链");
        return result;
    }

    static async Task<List<Entry>> ReplayPage(Source src, int page, CancellationToken stop)
    {
        if (src.Site.PlaybackUrl != null)
        {
            string url = ReplayRequest(src, page);
            var root = new Uri(url).GetLeftPart(UriPartial.Authority) + "/";
            var bytes = await Get(url, desktop, stop, root);
            return ReplayItems(src, Json(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')), page);
        }

        var sport = ReplaySports.SingleOrDefault(x => x.Key == src.Url);
        if (sport == null || page < 1)
            throw new IOException("回放分类或页码错误");
        string category = sport.Id.ToString();
        string keyword = src.ReplayTerm == null ? "" : "&wd=" + Uri.EscapeDataString(src.ReplayTerm);
        var doc = await Feed("gy", "ac=detail&t=" + category + "&pg=" + page + keyword, stop);
        var items = Items(doc, "list").ToArray();
        var result = new List<Entry>();
        int last;
        Int32.TryParse(Read(doc, "pagecount"), out last);
        var seen = new HashSet<string>();
        int matched = 0;
        foreach (var row in items)
        {
            if (Read(row, "type_id") != category)
                continue;
            var title = Read(row, "vod_name").Trim();
            if (title == "")
                continue;
            if (src.ReplayTerm != null && title.IndexOf(src.ReplayTerm, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            matched++;
            var film = new Entry
            {
                Title = title,
                Site = src.Site
            };
            var parts = ParseEpisodes(film, row).Where(ep => Hls(ep.PlayId) && seen.Add(ep.PlayId)).ToArray();
            var date = Regex.Match(title, @"(?<y>20\d\d)(?<m>\d\d)(?<d>\d\d)$");
            var stamp = date.Success ? date.Groups["y"].Value + "-" + date.Groups["m"].Value + "-" + date.Groups["d"].Value : Read(row, "vod_year");
            if (date.Success)
                title = title.Substring(0, date.Index).TrimEnd();
            if (!date.Success && !Regex.IsMatch(stamp, @"^(19|20)\d\d$"))
            {
                var updated = Regex.Match(Read(row, "vod_time"), @"^20\d\d-\d\d-\d\d");
                stamp = updated.Success ? "更新于 " + updated.Value : "";
            }

            foreach (var ep in parts)
            {
                var part = parts.Length > 1 ? "   ·   " + ep.Title : "";
                DateTime day;
                bool full = sport.Backup != 0 && parts.Length == 1 && Regex.IsMatch(ep.Title, @"^(正片|HD|全场回放)$") && DateTime.TryParseExact(date.Value, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day) && ReplayTeams(title).Success && Regex.Matches(title, "VS", RegexOptions.IgnoreCase).Count == 1 && !Regex.IsMatch(title, "集锦|半场|片段|精彩|节选");
                result.Add(new Entry { Site = src.Site, Label = src.Section, Title = title, Detail = (stamp == "" ? "" : stamp + "   ·   ") + "暴风回放" + part, LastPage = last, PlayId = ep.PlayId, ReplayDate = full ? date.Value : null });
            }
        }

        if (matched > 0 && result.Count == 0)
            throw new IOException("当前页没有可播放的赛事回放");
        return result;
    }

    async Task CheckReplaySwitch()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Replay(x.Site) && x.Site.PlaybackUrl == null);
        await WaitShelf();
        var sport = sections.Single(x => x.Url == "basketball");
        SelectSection(sport);
        await WaitShelf();
        StartReplaySearch(sport, "勇士VS步行者");
        await WaitShelf();
        var ep = list.Single(x => x.ReplayDate == "20240209");
        if (!SameReplay(ep, "NBA 勇士vs步行者20240209") || SameReplay(ep, "NBA 步行者vs勇士20240209") || SameReplay(ep, "NBA 勇士vs步行者20250209") || SameReplay(ep, "NBA杯 勇士vs步行者20240209") || SameReplay(ep, "NBA 勇士vs步行者集锦20240209"))
            throw new IOException("回放场次匹配错误");
        int tries = 0;
        try
        {
            await TryRoutes(ep, list.ToArray(), e =>
            {
                tries++;
                throw new IOException("模拟中断");
            }, () => false, false, _ =>
            {
            });
        }
        catch (IOException)
        {
        }

        if (tries != 1)
            throw new IOException("已关闭自动换源");
        var saved = scopeLevels;
        try
        {
            scopeLevels = new Dictionary<string, int>(saved);
            scopeLevels["site-热播"] = 1;
            if (await ReplayBackup(ep, () => false) != null)
                throw new IOException("热播仅搜索时不能换源");
        }
        finally
        {
            scopeLevels = saved;
        }

        Log("PASS 排除不同日期、对阵顺序、比赛和集锦，关闭换源只尝试一次，热播仅搜索时跳过");
        var previous = autoSwitch;
        autoSwitch = true;
        rows.SelectedItem = ep;
        var deck = new Deck(this, ep, true);
        try
        {
            await deck.Start(true, true, true);
            if (deck.Actual != ReplayLine)
                throw new IOException("回放备用线路不符");
        }
        finally
        {
            autoSwitch = previous;
            deck.Close();
        }

        if (rows.SelectedItem != ep || sub == null || sub.ReplayTerm != "勇士VS步行者")
            throw new IOException("回放换源后丢失选择");
        Log("PASS 模拟暴风中断，量子同场实播、队列和搜索返回 " + ep.Title + " " + ep.ReplayDate);
    }

    async Task CheckReplaySearch()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Replay(x.Site) && x.Site.PlaybackUrl == null);
        await WaitShelf();
        foreach (var test in new[]
        {
            new[]
            {
                "football",
                "曼城"
            },
            new[]
            {
                "basketball",
                "湖人"
            },
            new[]
            {
                "tennis",
                "网球"
            },
            new[]
            {
                "snooker",
                "斯诺克"
            }
        }

        )
        {
            var sport = sections.Single(x => x.Url == test[0]);
            SelectSection(sport);
            await WaitShelf();
            string term = test[1];
            query.Text = term;
            Find<Button>("search").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            await WaitShelf();
            if (sub == null || sub.ReplayTerm != term || list.Any(x => x.Label != sport.Section || !x.Title.Contains(term)) || !Find<Button>("next").IsEnabled)
                throw new IOException("回放搜索或分页不匹配 " + term);
            var first = list.First().PlayId;
            TurnPage(1);
            await WaitShelf();
            if (list.Any(x => !x.Title.Contains(term) || x.Detail.StartsWith("0   ·")) || list.First().PlayId == first || page != 2)
                throw new IOException("翻页丢失回放关键词");
            Log("PASS " + sport.Section + " " + term + " 跨页检索，第 2 页 " + list.Count + " 项");
            if (test[0] == "basketball")
            {
                Action<string> click = name => Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b => Equals(b.Content, name)).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                click("足球回放");
                if (sub.Url != "football" || sub.ReplayTerm != term || page != 1)
                    throw new IOException("切换回放类别丢失关键词");
                click("篮球回放");
                await WaitShelf();
                if (sub.Url != "basketball" || sub.ReplayTerm != term || list.Any(x => x.Label != "篮球回放" || !x.Title.Contains(term)))
                    throw new IOException("快速切换类别后出现过期结果");
                Log("PASS 回放检索切换项目保留关键词，快速返回篮球");
            }

            if (test[0] == "tennis" || test[0] == "snooker")
            {
                var pick = list.First();
                rows.SelectedItem = pick;
                await Task.Delay(220);
                Capture(w, "replay-" + test[0] + ".png");
                await Watch(pick, true);
                if (page != 2 || sub.ReplayTerm != term || rows.SelectedItem != pick)
                    throw new IOException("回放搜索返回错误");
                Log("PASS " + sport.Section + " 主窗口实播 " + pick.Title);
            }

            Back();
            await WaitShelf();
            if (sub != null || page != 1 || section != sport)
                throw new IOException("未恢复原回放分类");
        }
    }

    async Task CheckReplayLines()
    {
        var site = new Catalog
        {
            Key = ReplayKey,
            Name = "多多协议样例",
            PlaybackUrl = "https://bfzyapi.com/api.php/provide/vod/",
            Searchable = false
        };
        var src = new Source
        {
            Site = site,
            Url = "football",
            Section = "足球回放"
        };
        var doc = Json(@"{""items"":[{""title"":""样例赛事"",""lines"":[
   {""title"":""上半场"",""proxyUrl"":""/one.m3u8"",""url"":""/backup.m3u8""},
   {""title"":""下半场"",""proxyUrl"":""//wrong/test.m3u8"",""url"":""/two.m3u8""},
   {""proxyUrl"":""/three.m3u8"",""url"":""/three.m3u8""},
   {""proxyUrl"":""/four.m3u8"",""url"":""https://127.0.0.1/test.m3u8""}]}]}");
        var parsed = ReplayItems(src, doc, 1);
        if (parsed.Count != 4 || parsed.Skip(1).Any(CanRetryReplay) || !parsed[1].PlayId.EndsWith("/two.m3u8") || !ReplayHls(parsed[0], parsed[0].PlayId, desktop, "https://bfzyapi.com/") || ReplayHls(parsed[0], parsed[0].PlayId, desktop, "https://example.org/"))
            throw new IOException("多多回放地址选择错误");
        var first = parsed[0];
        site.Changeable = false;
        if (CanRetryReplay(first) || await ReplayBackup(first, () => false) != null)
            throw new IOException("未遵守禁止换源");
        site.Changeable = true;
        int calls = 0;
        Func<Entry, Task> fail = e =>
        {
            calls++;
            throw new IOException("模拟回放失败");
        };
        try
        {
            await TryRoutes(first, parsed.ToArray(), fail, () => false, false, _ =>
            {
            });
        }
        catch (IOException)
        {
        }

        if (calls != 1)
            throw new IOException("关闭换源后仍重试");
        var alternate = await TryRoutes(first, parsed.ToArray(), e => e == first ? fail(e) : Task.FromResult(true), () => false, true, _ =>
        {
        });
        if (alternate.PlayId != "https://bfzyapi.com/backup.m3u8" || alternate.Detail != first.Detail || CanRetryReplay(alternate))
            throw new IOException("换到不同回放分段或发生重试循环");
        Log("PASS 多多协议样例 · 同段备线、无效首选、重复地址、不同半场隔离和换源开关");
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Replay(x.Site) && x.Site.PlaybackUrl == null);
        await WaitShelf();
        var original = list;
        var enabled = autoSwitch;
        try
        {
            var real = original.First(x => Hls(x.PlayId) && ExtraEndpoint(x.PlayId));
            Items(Items(doc, "items").First(), "lines").First()["url"] = real.PlayId;
            list = ReplayItems(src, doc, 1);
            first = list.First();
            first.Title = real.Title;
            Filter();
            rows.SelectedItem = first;
            autoSwitch = true;
            var deck = new Deck(this, first, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != site.Name + " · 备用")
                    throw new IOException("未选择同段备用地址");
                deck.AssertFrames();
            }
            finally
            {
                deck.Close();
            }

            if (rows.SelectedItem != first || list.Count != 4)
                throw new IOException("回放列表或选择改变");
            Log("PASS 多多协议样例模拟首选中断，暴风真实回放 Windows 原生解码、主窗口和队列返回，未验证多多原站");
        }
        finally
        {
            list = original;
            autoSwitch = enabled;
            Filter();
        }
    }

    async Task CheckReplays()
    {
        var declared = new D
        {
            {
                "type",
                3
            },
            {
                "key",
                "回放测试"
            },
            {
                "api",
                "csp_Doubao"
            },
            {
                "ext",
                new D
                {
                    {
                        "playbackUrl",
                        "https://sports.example.org/api/replay"
                    }
                }
            }
        };
        var fixture = Scan("https://example.org/config", new List<D> { declared });
        var src = new Source
        {
            Site = fixture.Resources.Single(),
            Url = "football",
            Section = "足球回放"
        };
        if (fixture.Mapped != 1 || !Replay(src.Site) || ReplayRequest(src, 2) != "https://sports.example.org/api/replay?page=2&pageSize=20&dataType=football")
            throw new IOException("多多回放请求错误");
        var sample = Json(@"{""data"":{""items"":[{""schedule"":{""teamAName"":""甲"",""teamBName"":""乙""},
   ""playback"":{""lines"":[{""proxyUrl"":""/play/1.m3u8""},{""url"":""/play/1.m3u8""},{""url"":""file:///sample.mp4""},{""url"":""https://example.org/2.mp4""}]}}]}}");
        var parsed = ReplayItems(src, sample, 2);
        if (parsed.Count != 2 || parsed[0].Title != "甲 VS 乙" || DirectStream(parsed[0]) != "https://sports.example.org/play/1.m3u8" || HasNextPage(parsed, 2) || ReplayEndpoint(new D { { "ext", new D { { "playbackUrl", "http://localhost/test" } } } }) != null)
            throw new IOException("多多回放格式错误");
        Log("PASS 多多公开回放接口声明、分段、去重、地址校验及末页（本地样例）");
        ChangeTab(true);
        var menu = nav.Items.Cast<Source>().Single(x => Replay(x.Site) && x.Site.PlaybackUrl == null);
        nav.SelectedItem = menu;
        await WaitShelf();
        if (sections.Count != 4 || Providers("回放", true).Any(s => Replay(s.Site)) || !Find<Button>("search").IsEnabled)
            throw new IOException("赛事回放未隔离");
        var first = list.First().PlayId;
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || list.First().PlayId == first)
            throw new IOException("足球回放翻页失败");
        var football = list.First();
        rows.SelectedItem = football;
        await Watch(football, true);
        if (page != 2 || rows.SelectedItem != football)
            throw new IOException("足球回放未保留第二页");
        Log("PASS 暴风足球回放第 2 页 " + list.Count + " 项，主窗口实播 " + football.Title);
        SelectSection(sections.Single(s => s.Url == "basketball"));
        await WaitShelf();
        var before = list;
        var chosen = list.First();
        query.Text = chosen.Title.Split(':')[0];
        if (rows.Items.Count == 0 || !rows.Items.Contains(chosen) || page != 1)
            throw new IOException("回放筛选失败");
        rows.SelectedItem = chosen;
        await Task.Delay(200);
        Capture(w, "sports-replay.png");
        await Watch(chosen, true);
        if (before != list || rows.SelectedItem != chosen || section.Url != "basketball")
            throw new IOException("回放返回错误");
        Log("PASS 暴风篮球回放原窗实播、筛选队列和返回 " + chosen.Title + "，未验证多多原站");
        query.Clear();
    }
}
