using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

// Dispatcher-owned, scoped to one subscription. Store neither titles nor stream URLs.
partial class TV
{
    StartupHistory startup = new StartupHistory();

    sealed class StartupHistory
    {
        public sealed class Sample
        {
            public long At;
            public int Ms; // -1 is a failed attempt, not an instantaneous start.
        }

        readonly Dictionary<string, List<Sample>> rows = new Dictionary<string, List<Sample>>();
        readonly string file;
        const int Window = 16;
        public const int Neutral = 6000;

        public StartupHistory(string address = null)
        {
            if (address == null) return;
            file = "startup-" + FileKey(address);
            Restore(CachedText(file, 14 * 1440));
        }

        public void Restore(string json)
        {
            if (String.IsNullOrEmpty(json) || json.Length > 1048576) return;
            try
            {
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, List<Sample>>>(json);
                if (data == null) return;
                foreach (var pair in data.Take(512))
                    if (pair.Value != null && pair.Value.Count <= Window)
                        rows[pair.Key] = pair.Value.Where(Recent).ToList();
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }

        static bool Recent(Sample s)
        {
            long now = DateTime.UtcNow.Ticks;
            return s != null && s.Ms >= -1 && s.Ms <= 60000 && s.At <= now && s.At > now - TimeSpan.FromDays(14).Ticks;
        }

        public string Json() { return new JavaScriptSerializer().Serialize(rows); }

        public void Record(string key, long ms)
        {
            if (String.IsNullOrEmpty(key)) return;
            List<Sample> events;
            if (!rows.TryGetValue(key, out events))
            {
                if (rows.Count >= 512)
                    rows.Remove(rows.OrderBy(x => x.Value.Count == 0 ? 0 : x.Value[0].At).First().Key);
                rows[key] = events = new List<Sample>();
            }
            events.Insert(0, new Sample { At = DateTime.UtcNow.Ticks, Ms = (int)Math.Max(-1L, Math.Min(60000L, ms)) });
            if (events.Count > Window) events.RemoveAt(Window);
            if (file != null) SaveText(file, Json());
        }

        // Estimate time to a usable start. Failure includes a retry budget.
        // Two neutral samples keep a single lucky start from dominating.
        public double Cost(string key)
        {
            List<Sample> events;
            if (key == null || !rows.TryGetValue(key, out events)) return Neutral;
            double weight = 1, total = 2 * Neutral, count = 2;
            foreach (var e in events.Where(Recent))
            {
                total += weight * (e.Ms < 0 ? 20000 : e.Ms);
                count += weight;
                weight *= 0.85;
            }
            return total / count;
        }

        public string Summary(string key)
        {
            List<Sample> events;
            if (key == null || !rows.TryGetValue(key, out events)) return "";
            var samples = events.Where(Recent).ToArray();
            var ok = samples.Where(e => e.Ms >= 0).ToArray();
            if (samples.Length == 0) return "";
            return "起播 " + ok.Length + "/" + samples.Length +
                (ok.Length == 0 ? "" : " · 均值 " + (ok.Average(e => e.Ms) / 1000).ToString("0.0") + " 秒");
        }
    }

    static string LiveKey(Source feed)
    {
        return feed == null ? null : "live-" + FileKey(feed.Url ?? feed.Name ?? "");
    }

    static string StartupKey(Entry ep)
    {
        if (ep == null || ep.LocalFile != null || ep.DirectInput) return null;
        if (ep.PlaylistSource != null) return LiveKey(ep.PlaylistSource);
        if (ep.Room != null) return "room-" + ep.Room;
        if (ep.RabbitVideo) return RabbitKey;
        if (ep.Site != null) return ep.Site.Cloud ? null : "site-" + ep.Site.Key;
        if (ep.LibPath != null) return "libquery";
        if (ep.EP != null || ep.Season != null) return "bili-series";
        if (ep.BV != null) return "search";
        return null;
    }

    static string StartupKey(Source provider)
    {
        return provider.Category == "biliAnime" || provider.Category == "biliMedia" ? "bili-series" : ScopeKey(provider);
    }

    double StartupCost(Source provider) { return startup.Cost(StartupKey(provider)); }
    double StartupCost(Entry entry) { return startup.Cost(StartupKey(entry)); }
}
