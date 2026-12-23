using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    bool autoSwitch = true;
    Entry[] versions;
    static List<Entry> GroupFilms(List<Entry> all, string term)
    {
        var grouped = new List<Entry>();
        var dated = new Dictionary<Entry, string>();
        ILookup<string, Entry> byTitle = null;
        foreach (var film in all.Where(f => f.FilmId != null && !f.ShortForm && !IsMdd(f.Site) && !ShortDrama(f.Site) && !String.IsNullOrEmpty(f.Title) && !String.IsNullOrEmpty(f.Year) && (f.Title.EndsWith(")") || f.Title.EndsWith("）"))))
        {
            string title = Canon(WithoutReleaseYear(film.Title, film.Year));
            if (title == Canon(film.Title))
                continue;
            if (byTitle == null)
                byTitle = all.Where(f => !f.ShortForm && !IsMdd(f.Site) && !ShortDrama(f.Site) && (f.FilmId != null || f.LibPath != null)).ToLookup(f => Canon(f.Title));
            if (byTitle[title].Any(f => f.Year == film.Year && CompatibleType(f.WorkType, film.WorkType)))
                dated[film] = title;
        }

        foreach (var g in all.GroupBy(f => f.Season != null ? "season:" + f.Season : f.RabbitVideo ? "rabbit:" + f.Id : ShortDrama(f.Site) ? "short:" + f.Site.Key + ":" + f.FilmId : f.ShortForm ? "series:" + Canon(f.Title) : IsMdd(f.Site) ? "preview:" + f.FilmId : f.BV != null ? "bv:" + f.BV : dated.ContainsKey(f) ? dated[f] : Canon(f.Title)))
        {
            bool ambiguous = g.Any(dated.ContainsKey) || g.Select(f => f.Year).Where(y => !String.IsNullOrEmpty(y)).Distinct().Skip(1).Any();
            foreach (var edition in g.GroupBy(f => ambiguous ? f.Year ?? "" : ""))
            {
                bool mixed = edition.Where(x => x.WorkType != null).Select(x => x.WorkType).Distinct().Skip(1).Any();
                foreach (var kind in edition.GroupBy(x => mixed ? x.WorkType : null))
                {
                    var rows = kind.ToArray();
                    if (rows.Length < 2 || g.Key == "" || mixed && kind.Key == null || ambiguous && edition.Key == "" || rows.Select(Origin).Distinct().Count() != rows.Length)
                    {
                        grouped.AddRange(rows);
                        continue;
                    }

                    var first = rows[0];
                    string workType = rows.Select(x => x.WorkType).FirstOrDefault(x => x != null);
                    grouped.Add(new Entry { WorkType = workType, ShortForm = first.ShortForm, Title = first.Title, FilmId = first.FilmId, NativeRow = first.NativeRow, OtherFeed = first.OtherFeed, AmbiguousFeedTitle = first.AmbiguousFeedTitle, LibPath = first.LibPath, Site = first.Site, Label = first.Label, Year = first.Year, Image = rows.Select(f => f.Image).FirstOrDefault(pic => pic != null), Detail = (ambiguous ? edition.Key + "   ·   " : "") + (mixed ? kind.Key + "   ·   " : "") + rows.Length + " 个来源  ·  " + String.Join("、", rows.Select(Origin)), Versions = rows });
                }
            }
        }

        JoinGimySeason(grouped);
        string queryTitle = Canon(term);
        return grouped.OrderByDescending(f => Canon(f.Title) == queryTitle || f.Versions != null && f.Versions.Any(v => Canon(v.Title) == queryTitle)).ThenByDescending(f => f.Versions != null).ToList();
    }

    async void SelectVersion(Entry film)
    {
        int v = version, id = ++playing;
        status.Text = "正在读取 " + Origin(film) + " 的分集…";
        try
        {
            var eps = await ReadFilm(film);
            if (v != version || id != playing)
                return;
            list = eps;
            line = null;
            query.Clear();
            Filter();
            status.Text = Origin(film) + "   ·   选择分集播放";
        }
        catch (Exception ex)
        {
            if (v == version && id == playing)
                status.Text = ex.Message;
        }
    }

    static string YearOf(string s)
    {
        return Regex.Match(s ?? "", @"\b(?:19|20)\d{2}\b").Value;
    }

    static string Canon(string s)
    {
        return Regex.Replace((s ?? "").Normalize().Trim(), @"\s+", "").ToUpperInvariant();
    }

    static string Origin(Entry ep)
    {
        return ep.ReplayProvider ?? (ep.Room != null ? ep.Room : ep.Site != null ? ep.Site.Name : ep.LibPath != null ? "立播" : ep.Label == "LIVE" ? new Uri(ep.Url).Host : ep.BV != null || ep.EP != null ? "B 站" : ep.Label);
    }

    static bool SameYear(string a, string b)
    {
        return String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b) || a == b;
    }

    // Some catalogues append the release year to distinguish two adaptations.
    static string WithoutReleaseYear(string name, string year)
    {
        string title = (name ?? "").Trim();
        if (!Regex.IsMatch(year ?? "", @"^(19|20)\d{2}$"))
            return title;
        if (title.EndsWith("(" + year + ")", StringComparison.Ordinal) || title.EndsWith("（" + year + "）", StringComparison.Ordinal))
        {
            string bare = title.Substring(0, title.Length - 6).TrimEnd();
            return bare.Length >= 2 ? bare : title;
        }

        if (!title.EndsWith(year, StringComparison.Ordinal))
            return title;
        string stem = title.Substring(0, title.Length - 4).TrimEnd();
        return stem.Length >= 2 && (!Char.IsDigit(stem[stem.Length - 1]) || stem.Length < title.Length - 4) ? stem : title;
    }

    static bool SameWork(string left, string a, string right, string b)
    {
        if (!SameYear(a, b))
            return false;
        if (Canon(left) == Canon(right))
            return true;
        return a == b && !String.IsNullOrEmpty(a) && Canon(WithoutReleaseYear(left, a)) == Canon(WithoutReleaseYear(right, b));
    }

    static string EpisodeKey(string name)
    {
        string s = Canon(name);
        s = Regex.Replace(s, @"(?<=\d[集话期])[.。]$", "");
        var m = Regex.Match(s, @"^(?:第|EP)?0*(\d+)(集|话|期)?$");
        if (!m.Success)
            return s;
        return (m.Groups[2].Value == "期" ? "期" : "集") + m.Groups[1].Value;
    }

    static bool MatchEpisode(Entry a, Entry b)
    {
        if (a.FeedSound != b.FeedSound || !CompatibleType(a.WorkType, b.WorkType))
            return false;
        // A one-item playlist labelled "01" can be a movie or an unfinished series.
        if (a.Single != b.Single && (a.WorkType != "剧集" || b.WorkType != "剧集"))
            return false;
        if (Canon(a.Series) == "")
            return false;
        if (!SameWork(a.Series, a.Year, b.Series, b.Year))
            return GimyAlias(a, b.Site, b.Series, b.Year) && !b.Single && !b.ShortForm && b.WorkType != "电影" && EpisodeKey(a.Title) == EpisodeKey(b.Title);
        var x = EpisodeKey(a.Title);
        var y = EpisodeKey(b.Title);
        if (x != "" && x == y)
            return true;
        const string movie = "^(正片|(?:HD|BD)(?:中字版?|国语版?|高清)?|高清|全集|集1|1080P|蓝光)$";
        return a.WorkType != "剧集" && b.WorkType != "剧集" && a.Single && b.Single && (x == Canon(a.Series) || Regex.IsMatch(x, movie)) && (y == Canon(b.Series) || Regex.IsMatch(y, movie));
    }

    IEnumerable<Source> Providers(string term, bool bili)
    {
        return AvailableProviders(term, bili).Where(x => ScopeLevel(ScopeKey(x), ScopeLimit(x)) >= (bili ? 1 : 2)).OrderBy(StartupCost);
    }

    IEnumerable<Source> AvailableProviders(string term, bool bili)
    {
        foreach (var s in sources.Where(x => x.Site != null && !x.Site.Cloud && x.Site.Searchable && (bili || x.Site.Changeable)).ToArray())
            yield return new Source
            {
                Category = "catalogSearch",
                Site = s.Site,
                Url = term,
                Name = s.Site.Name
            };
        if (sources.Any(x => x.Category == "lib"))
            yield return new Source
            {
                Category = "libquery",
                Name = "立播",
                Url = term
            };
        if (bili && suggestedScope.ContainsKey(RabbitKey))
            yield return new Source
            {
                Category = RabbitKey,
                Name = "兔小贝",
                Url = term
            };
        if (bili)
            yield return new Source
            {
                Category = "search",
                Name = "B 站",
                Url = term
            };
        if (bili && sources.Any(s => s.Category == "pg"))
        {
            yield return new Source
            {
                Category = "biliAnime",
                Name = "B 站番剧",
                Url = term
            };
            yield return new Source
            {
                Category = "biliMedia",
                Name = "B 站影视",
                Url = term
            };
        }
    }

    class SearchPage
    {
        public DateTime Expires;
        public List<Entry> Films;
        public Dictionary<string, List<Entry>> ByProvider;
        public Dictionary<string, int> Counts;
        public string Summary;
        public SeedPages Seed;
        public Dictionary<string, List<Entry>> Partial;
        public HashSet<string> Exhausted;
        public bool More = true;
    }

    readonly Dictionary<string, SearchPage> recent = new Dictionary<string, SearchPage>();
    void RememberSearch(string key, SearchPage result)
    {
        if (recent.Count >= 20 && !recent.ContainsKey(key))
            recent.Remove(recent.OrderBy(x => x.Value.Expires).First().Key);
        recent[key] = result;
    }

    System.Threading.CancellationTokenSource subscriptionSearch;
    Entry SearchRow()
    {
        var current = rows.SelectedItem as Entry;
        return current != null && current.Versions != null ? current.Versions[0] : current;
    }

    void RestoreSearchPick(Entry picked)
    {
        var card = FindCard(list, picked);
        if (card != null && rows.Items.Contains(card) && rows.SelectedItem != card)
            rows.SelectedItem = card;
    }

    bool OnResults
    {
        get
        {
            return sub != null && sub.Category == "all" && (sub.Section == null || sub.Section == "cloud");
        }
    }

    // GroupFilms creates new cards on every reply. Anchor selection to the actual provider row.
    static Entry FindCard(List<Entry> cards, Entry pick)
    {
        if (pick == null)
            return null;
        return cards.FirstOrDefault(x => x == pick || x.Versions != null && x.Versions.Contains(pick));
    }

    Entry PickSearchResult(Entry film)
    {
        if (InIndex && sub.IndexVideos != null)
        {
            sub.SearchPick = film.Versions == null ? film : film.Versions[0];
            return FindCard(sub.IndexVideos, sub.SearchPick) ?? film;
        }

        if (!OnResults)
            return film;
        sub.SearchPick = film.Versions == null ? film : film.Versions[0];
        return FindCard(list, sub.SearchPick) ?? film;
    }

    Task<List<Entry>> SearchProvider(Source provider, int page, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (provider.Category == RabbitKey)
            return RabbitSearch(provider.Url, page, stop);
        if (provider.Category == "search")
            return BiliSearch(provider, page, stop);
        if (provider.Category == "biliAnime" || provider.Category == "biliMedia")
            return OfficialSearch(provider, page, stop);
        if (provider.Category == "libquery")
            return LibPage(LibAddress(provider, page), null, stop);
        if (provider.Site != null && provider.Site.PanRoot != null)
            return PanPage(provider, page, stop);
        return NativePage(provider, page, stop);
    }

    async Task SearchAll(Source src, int p, int id, Func<Source, int, CancellationToken, Task<List<Entry>>> fetch = null, Func<Source, Action<List<Entry>>, Task<List<Entry>>> stream = null)
    {
        src.SearchPick = null;
        src.Searching = false;
        src.SearchSummary = null;
        bool incremental = fetch == null;
        if (fetch == null)
            fetch = SearchProvider;
        bool cloud = src.Section == "cloud";
        bool includeSeed = cloud && IncludeSeed;
        string prefix = includeSeed ? "cloud+seed|" : cloud ? "cloud|" : "";
        string key = prefix + p + "|" + src.Url;
        SearchPage cached;
        if (recent.TryGetValue(key, out cached) && cached.Expires <= DateTime.UtcNow)
        {
            recent.Remove(key);
            cached = null;
        }

        if (includeSeed && cached != null && cached.Seed != null && (src.SeedCache == null || src.SeedCache.Rows.Count < cached.Seed.Rows.Count))
            src.SeedCache = cached.Seed;
        if (cached != null && cached.Partial == null)
        {
            if (!cloud)
            {
                scopeTiming.Clear();
                if (cached.Counts != null)
                    foreach (var pair in cached.Counts)
                        scopeTiming[pair.Key] = "缓存 · " + pair.Value + " 项";
            }

            if (!cloud && cached.ByProvider != null)
                cached.Films = GroupFilms(Providers(src.Url, true).Where(x => cached.ByProvider.ContainsKey(x.Name))
                    .SelectMany(x => cached.ByProvider[x.Name]).ToList(), src.Url);
            src.SearchSummary = cached.Summary + "    ·    本地缓存";
            if (src.Section == CzSection)
            {
                src.IndexVideos = cached.Films;
                return;
            }

            list = cached.Films;
            loading = false;
            status.Text = src.SearchSummary;
            Find<Button>("next").IsEnabled = cached.More;
            Filter();
            return;
        }

        var providers = cloud ? cloudSites.Select(site => new Source { Site = site, Category = "catalogSearch", Url = src.Url, Name = site.Name }).ToList() : Providers(src.Url, true).ToList();
        if (includeSeed)
            providers.Add(new Source { Site = seedCatalog, Category = SeedPosts, Url = src.Url, Name = SeedPostsLabel });
        // Carry forward only explicit end-of-list signals. A timeout or filtered page may be retried.
        var exhausted = new HashSet<string>();
        SearchPage previousPage;
        if (p > 1 && recent.TryGetValue(prefix + (p - 1) + "|" + src.Url, out previousPage) && previousPage.Expires > DateTime.UtcNow && previousPage.Exhausted != null)
        {
            exhausted.UnionWith(previousPage.Exhausted);
            providers.RemoveAll(provider => exhausted.Contains(provider.Name));
        }

        var results = new Dictionary<string, List<Entry>>();
        // Save only completed provider pages. A preview can still gain episodes or disappear.
        var checkpoint = new SearchPage
        {
            Expires = cached == null ? DateTime.UtcNow.AddMinutes(3) : cached.Expires,
            Partial = cached == null ? new Dictionary<string, List<Entry>>() : new Dictionary<string, List<Entry>>(cached.Partial)
        };
        var completed = new HashSet<string>();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        if (!cloud)
        {
            scopeTiming.Clear();
            foreach (var provider in providers)
                scopeTiming[ScopeKey(provider)] = "正在检索…";
        }

        var found = new List<Entry>();
        src.Searching = true;
        bool ended = false;
        Func<bool> stale = () => ended || id != version;
        status.Text = src.SearchSummary = "正在检索 " + providers.Count + " 个来源…";
        string searchNotice = null;
        var busy = new Dictionary<string, string>();
        var previewing = new Dictionary<string, long>();
        Action<Source, List<Entry>, bool> render = (provider, films, partial) =>
        {
            if (stale() || completed.Contains(provider.Name))
                return;
            long first;
            bool hadPreview = previewing.TryGetValue(provider.Name, out first);
            if (partial)
            {
                if (films == null || films.Count == 0)
                    return;
                if (!hadPreview)
                    previewing[provider.Name] = first = elapsed.ElapsedMilliseconds;
            }
            else
                completed.Add(provider.Name);
            src.SearchSummary = (cloud ? "资源搜索  " : "全源搜索  ") + "已结束 " + completed.Count + " / " + providers.Count + "    ·    已返回的节目可直接打开";
            if (parent == null && src.Section != CzSection)
                status.Text = src.SearchSummary;
            if (films == null)
            {
                if (!cloud && !hadPreview)
                    scopeTiming[ScopeKey(provider)] = "未响应";
                return;
            }

            var seen = new HashSet<string>();
            var rows = films.Where(f => seen.Add(f.RabbitVideo ? f.Id : f.FilmId ?? f.LibPath ?? f.BV ?? f.Season ?? f.Title)).ToList();
            if (cloud)
                PrepareShareTitles(rows, src.Url);
            if (cached == null || !cached.Partial.ContainsKey(provider.Name))
            {
                List<Entry> prior;
                results.TryGetValue(provider.Name, out prior);
                foreach (var f in rows)
                    if (prior == null || !prior.Contains(f))
                        f.Detail = provider.Name + "  ·  " + f.Detail.Trim();
            }

            results[provider.Name] = rows;
            if (!cloud)
            {
                string time = cached != null && cached.Partial.ContainsKey(provider.Name) ? "缓存" : elapsed.ElapsedMilliseconds + " 毫秒";
                if (partial || hadPreview)
                    time = "首批 " + first + " 毫秒 · " + (partial ? "部分结果" : "完成 " + time);
                scopeTiming[ScopeKey(provider)] = time + " · " + rows.Count + " 项";
            }

            if (!partial)
            {
                previewing.Remove(provider.Name);
                if (!cloud && !checkpoint.Partial.ContainsKey(provider.Name))
                {
                    checkpoint.Partial[provider.Name] = rows;
                    if (rows.Count > 0)
                        RememberSearch(key, checkpoint);
                }
            }

            if (rows.Count == 0 && !hadPreview)
                return;
            if (!partial && rows.Count > 0 && !HasNextPage(rows, p))
                exhausted.Add(provider.Name);
            // Keep provider preference independent of network completion order.
            var allRows = providers.Where(x => results.ContainsKey(x.Name)).SelectMany(x => results[x.Name]).ToList();
            found = cloud ? allRows : GroupFilms(allRows, src.Url);
            if (src.Section == CzSection)
            {
                RefreshIndexMatches(src, found);
                return;
            }

            if (parent != null)
            {
                // Refresh only the hidden results and source selector. Do not replace an active queue.
                parent = found;
                var picked = FindCard(found, src.SearchPick);
                if (picked != null && versions != picked.Versions)
                {
                    versions = picked.Versions;
                    Shortcuts();
                }
            }
            else
            {
                var previous = SearchRow();
                list = found;
                Filter(true);
                RestoreSearchPick(previous);
            }
        };
        Action<Source, List<Entry>> publish = (provider, films) => render(provider, films, false);
        using (var batch = new System.Threading.CancellationTokenSource())
        {
            subscriptionSearch = batch;
            Func<Source, Task> other = async provider =>
            {
                try
                {
                    List<Entry> prior;
                    if (cached != null && cached.Partial.TryGetValue(provider.Name, out prior))
                    {
                        publish(provider, prior);
                        return;
                    }

                    if (stream != null)
                        publish(provider, await stream(provider, rows => render(provider, rows, true)));
                    else if (provider.Site == seedCatalog)
                    {
                        // Rendering adds the source name. Keep the standalone channel rows untouched.
                        var posts = await SeedPage(src, p, batch.Token);
                        publish(provider, posts.Select(x => x.CopyWebRow()).ToList());
                    }
                    else if (incremental && IsWebVod(provider.Site) && provider.Site.Key == "dm84")
                        publish(provider, await DmSearch(provider, p, batch.Token, rows => render(provider, rows, true)));
                    else if (incremental && Pd(provider.Site))
                        publish(provider, await PdPage(provider, p, batch.Token, rows => render(provider, rows, true)));
                    else if (incremental && provider.Site != null && provider.Site.Key == "糯米" && provider.Site.Api == null)
                        publish(provider, await NuomiPage(provider, p, batch.Token, rows => render(provider, rows, true)));
                    else if (incremental && provider.Site != null && provider.Site.Key == "热播" && provider.Site.Api == null)
                        publish(provider, await ReboSearch(provider, p, batch.Token, rows => render(provider, rows, true)));
                    else
                        publish(provider, await fetch(provider, p, batch.Token));
                }
                catch (FeedBusy ex)
                {
                    if (stale())
                        return;
                    busy[provider.Name] = ex.Message;
                    if (ex.Local.Count > 0)
                        render(provider, ex.Local, true);
                    publish(provider, null);
                    scopeTiming[ScopeKey(provider)] = ex.Message + (ex.Local.Count > 0 ? " · 本地 " + ex.Local.Count + " 项" : "");
                }
                catch (SixWait ex)
                {
                    searchNotice = ex.Message;
                    publish(provider, null);
                }
                catch (Exception)
                {
                    publish(provider, null);
                }
            };
            var all = Task.WhenAll(providers.Select(other));
            await Task.WhenAny(all, Task.Delay(12000, batch.Token));
            if (subscriptionSearch == batch)
                subscriptionSearch = null;
            batch.Cancel();
        }

        if (stale())
            return;
        ended = true;
        src.Searching = false;
        if (!cloud)
            foreach (var item in providers.Where(x => !completed.Contains(x.Name) && !results.ContainsKey(x.Name)))
                scopeTiming[ScopeKey(item)] = "超时";
        checkpoint.Exhausted = exhausted;
        if (includeSeed && src.SeedCache != null && p >= src.SeedCache.Rows.Count && src.SeedCache.Before == null)
            exhausted.Add(SeedPostsLabel);
        bool more = found.Count > 0 && providers.Any(provider => !busy.ContainsKey(provider.Name) && !exhausted.Contains(provider.Name) && (!results.ContainsKey(provider.Name) || results[provider.Name].Count > 0));
        if (src.Section != CzSection)
            Find<Button>("next").IsEnabled = more;
        var failed = providers.Where(x => !results.ContainsKey(x.Name) && !busy.ContainsKey(x.Name)).Select(x => x.Name).ToList();
        int responses = results.Keys.Count(x => !busy.ContainsKey(x));
        src.SearchSummary = (found.Count == 0 ? "未找到匹配的节目" : "共 " + found.Count + " 条结果") + "    ·    已响应 " + responses + " / " + providers.Count + (failed.Count > 0 ? "    ·    暂不可用  " + String.Join("、", failed) : "");
        if (searchNotice != null)
            src.SearchSummary = searchNotice + "    ·    已响应 " + results.Count + " / " + providers.Count + "    ·    " + (found.Count == 0 ? "其他来源暂无结果" : found.Count + " 条其他结果");
        else if (cloud && found.Count > 0)
            src.SearchSummary += "   ·   可复制链接或预览网盘，资源不参与换源";
        foreach (var item in busy)
            src.SearchSummary += "    ·    " + item.Key + item.Value + (results.ContainsKey(item.Key) ? "（本地片单）" : "");
        var partialNames = previewing.Keys.Where(x => !busy.ContainsKey(x)).ToList();
        if (partialNames.Count > 0)
            src.SearchSummary += "    ·    部分结果  " + String.Join("、", partialNames);
        if (busy.Count == 0 && previewing.Count == 0 && found.Count > 0 && completed.Count >= Math.Max(1, providers.Count - 2))
        {
            RememberSearch(key, new SearchPage { Expires = checkpoint.Expires, Counts = cloud ? null : providers.Where(x => results.ContainsKey(x.Name)).GroupBy(ScopeKey).ToDictionary(g => g.Key, g => results[g.First().Name].Count), Seed = includeSeed ? src.SeedCache : null, Films = found, ByProvider = cloud ? null : results, Exhausted = exhausted, More = more, Summary = src.SearchSummary, Partial = failed.Count == 0 ? null : results });
        }

        if (parent == null && src.Section != CzSection)
        {
            list = found;
            loading = false;
            status.Text = src.SearchSummary;
            Filter(true);
        }
    }
}
