using System;
using System.Net.Http;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Controls;

partial class TV
{
    List<Source> sources = new List<Source>();
    async Task Config(bool force = false)
    {
        string key = FileKey(configUrl);
        string json = LastConfig(configUrl);
        var obj = await LoadConfig(json, force, () => FetchConfig(configUrl));
        if (!force && json != null && CachedText(key, 30) == null)
            RenewConfig(configUrl);
        var sites = Items(obj, "sites").Select(PluginSite).ToList();
        sources.Clear();
        sources.AddRange(LiveSources(configUrl, obj));
        foreach (var item in sites.Where(x => RoomRule(x) != null).GroupBy(RoomRule).Select(g => g.First()))
        {
            string name = RoomRule(item);
            sources.Add(new Source { Name = "直播   " + name, Room = name, RoomSearch = name != BallLabel && name != AllLive && AllowsSearch(item) });
        }

        if (ConfigName(configUrl) == "饭太硬" && sites.Any(GzSite) && PluginPackage.Available)
            sources.Add(new Source { Name = "直播   " + LiveGzLabel, Room = LiveGzLabel });
        if (ConfigName(configUrl) == "饭太硬" && sites.Any(BallAlternative) && !sources.Any(x => x.Room == BallLabel))
            sources.Add(new Source { Name = "直播   " + BallLabel + " · 替代", Room = BallLabel });
        var rabbit = sites.FirstOrDefault(IsRabbit);
        if (rabbit != null)
        {
            // Interpret only the category fields in this provider's rule. Never run remote scripts.
            string names = "儿歌&故事&国学&启蒙", ids = "2&3&4&25";
            try
            {
                string ruleKey = "rabbit-" + key + ".txt";
                var rule = force ? null : CachedText(ruleKey, 1440);
                if (rule == null)
                {
                    var ruleUrl = AbsoluteUrl(configUrl, Read(rabbit, "ext"));
                    if (ruleUrl != "")
                        FetchCategories(Direct(ruleUrl), ruleKey);
                    rule = "";
                }

                var n = Regex.Match(rule, @"class_name:\s*'([^']+)'");
                var i = Regex.Match(rule, @"class_url:\s*'([\d&]+)'");
                if (n.Success && i.Success && n.Groups[1].Value.Split('&').Length == i.Groups[1].Value.Split('&').Length)
                {
                    names = n.Groups[1].Value;
                    ids = i.Groups[1].Value;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            int k = 0;
            foreach (string id in ids.Split('&'))
                sources.Add(new Source { Name = "兔小贝", Section = names.Split('&')[k++], Category = id });
        }

        var plan = Scan(configUrl, sites, null, IncludeCloudSources);
        AddSupplements(plan, SavedSupplements(configUrl));
        indexAvailable = plan.Indexes > 0;
        hasSeed = plan.Seed;
        hasWoggWeb = plan.WoggWeb;
        ReadScope(plan);
        if (rabbit != null)
            suggestedScope[RabbitKey] = !AllowsSearch(rabbit) ? 0 : 1;
        AddVod(sites, force);
        AddLib(sites);
        AddCatalogs(plan);
        Find<Button>("scope").IsEnabled = true;
        if (sources.Count == 0)
            throw new Exception("没有找到已适配的来源");
    }
}
