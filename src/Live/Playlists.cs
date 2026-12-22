using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    static string[] priority =
    {
        "bp-resource-dfl.bestv.cn",
        "live.gstv.com.cn",
        "livessws.hnntv.cn",
        "live.vtibet.cn",
        "srs.iyb983.cn"
    };
    static int Rank(Entry e)
    {
        if (e.Url.StartsWith("https://cdn.jsdelivr.net/gh/feiyang666999/testvideo/", StringComparison.Ordinal))
            return 20;
        var u = new Uri(e.Url);
        int n = Array.IndexOf(priority, u.Host);
        return n >= 0 && u.Scheme == "https" ? n : 10;
    }

    static IEnumerable<Source> LiveSources(string address, D config)
    {
        foreach (var live in Items(config, "lives"))
        {
            var headers = new PlaybackHeaders();
            headers.Fields(live);
            var src = new Source
            {
                Name = "直播   " + Read(live, "name", "频道"),
                UA = headers.Agent,
                Referer = headers.Referer
            };
            int seconds;
            if (int.TryParse(Read(live, "timeout"), out seconds) && seconds > 0 && seconds <= 60)
                src.RelayTimeoutMs = seconds * 1000;
            int n = 0;
            var seen = new HashSet<string>();
            var entries = new List<Entry>();
            foreach (var channel in Items(live, "channels").Take(10000))
            {
                string title = Read(channel, "name").Trim(), group = Read(channel, "group", Read(live, "group", src.Caption));
                if (title.Length == 0 || title.Length > 150 || Regex.IsMatch(title + group, @"[\x00-\x1f]"))
                    continue;
                var options = headers.Copy();
                options.Fields(channel);
                object value;
                var urls = channel.TryGetValue("urls", out value) && !(value is string) ? value as System.Collections.IEnumerable : null;
                var paths = urls == null ? new[]
                {
                    Read(channel, "url", value as string ?? "")
                }

                : urls.OfType<string>().Take(64);
                var logo = Read(channel, "logo");
                foreach (var raw in paths)
                {
                    if (entries.Count >= 10000 || ++n > 20000)
                        break;
                    AddChannel(src, entries, seen, title, group, Media(logo) ? logo : null, options, raw);
                }

                if (entries.Count >= 10000 || n > 20000)
                    break;
            }

            if (entries.Count > 0)
            {
                src.InlineChannels = true;
                src.Channels = NumberChannels(entries);
                yield return src;
            }
            else
            {
                src.Url = Direct(AbsoluteUrl(address, Read(live, "url")));
                if (Media(src.Url))
                    yield return src;
            }
        }
    }

    static void AddChannel(Source src, List<Entry> result, HashSet<string> seen, string title, string group, string logo, PlaybackHeaders headers, string raw)
    {
        var route = headers.Copy();
        string url = route.MediaPath(raw.Split('$')[0]);
        if (group == "列表更新时间" || !Media(url) || !seen.Add(url + "\n" + route.Agent + "\n" + route.Referer))
            return;
        var item = new Entry
        {
            Title = title,
            Label = "LIVE",
            PlaylistSource = src,
            Image = logo,
            ChannelGroup = group == "" ? "其他" : group,
            Detail = group + "   ·   " + new Uri(url).Host,
            Url = url,
            UA = route.Agent,
            Referer = route.Referer
        };
        IdentifyRelay(item);
        result.Add(item);
    }

    static List<Entry> Playlist(string text, Source src)
    {
        var result = new List<Entry>();
        string group = "", title = "", logo = null;
        var defaults = new PlaybackHeaders
        {
            Agent = src.UA,
            Referer = src.Referer
        };
        var headers = defaults.Copy();
        var seen = new HashSet<string>();
        foreach (var line in text.Split('\n'))
        {
            string s = line.Trim().TrimStart('\uFEFF');
            if (s.StartsWith("#EXTINF"))
            {
                var pic = Regex.Match(s, "tvg-logo=\\\"(https://[^\\\"]+)").Groups[1].Value;
                logo = Media(pic) ? pic : null;
                int split = -1;
                bool quoted = false;
                for (int i = 8; i < s.Length; i++)
                {
                    if (s[i] == '"')
                        quoted = !quoted;
                    if (!quoted && s[i] == ',')
                    {
                        split = i;
                        break;
                    }
                }

                title = split < 0 ? "" : s.Substring(split + 1).Trim();
                group = Regex.Match(s, "group-title=\"([^\"]+)").Groups[1].Value;
                headers = defaults.Copy();
                headers.Attributes(split < 0 ? s : s.Substring(0, split));
                continue;
            }

            if (s.StartsWith("#EXTVLCOPT:", StringComparison.OrdinalIgnoreCase))
            {
                headers.Pair(s.Substring(11));
                continue;
            }

            if (s.StartsWith("#") || s == "")
                continue;
            int comma = s.IndexOf(',');
            if (comma > 0 && !s.StartsWith("http"))
            {
                title = s.Substring(0, comma);
                s = s.Substring(comma + 1).Trim();
                logo = null;
                if (s == "#genre#")
                {
                    group = title;
                    continue;
                }
            }

            foreach (var raw in s.Split('#'))
                AddChannel(src, result, seen, title, group, logo, headers, raw);
            headers = defaults.Copy();
        }

        return NumberChannels(result);
    }

    static List<Entry> NumberChannels(List<Entry> result)
    {
        var sorted = result.OrderBy(Rank).ToList();
        for (int i = 0; i < sorted.Count; i++)
            sorted[i].Number = (i + 1).ToString("D3");
        return sorted;
    }
}
