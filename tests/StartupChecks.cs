using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

partial class TV
{
    bool measureStartup;

    async Task CheckStartupOrder()
    {
        var original = startup;
        try
        {
            startup = new StartupHistory();
            var pair = Providers("仙逆", false).Where(p => p.Site != null).Take(2).ToArray();
            string a = StartupKey(pair[0]), b = StartupKey(pair[1]);
            startup.Record(a, 9000);
            startup.Record(b, 1200);
            if (StartupCost(pair[0]) <= StartupCost(pair[1])) throw new Exception("快源未提升");
            foreach (bool search in new[] { true, false })
                if (StartupKey(Providers("仙逆", search).First()) != b) throw new Exception("调度顺序异常");
            startup.Record(b, -1);
            var reload = new StartupHistory();
            reload.Restore(startup.Json());
            if (reload.Cost(b) <= reload.Cost(a)) throw new Exception("失败未降权");
            for (int n = 0; n < 16; n++) reload.Record(b, 1100);
            if (reload.Cost(b) >= reload.Cost(a) || !reload.Summary(b).Contains("16/16"))
                throw new Exception("历史未滚动");
            var slow = new Entry { Site = pair[0].Site };
            var fast = new Entry { Site = pair[1].Site };
            startup = reload;
            Entry selected = null;
            await ProbeRoutes(new Func<System.Threading.CancellationToken, Task<Entry>>[] {
                async t => { await Task.Delay(45, t); return fast; },
                async t => { await Task.Delay(5, t); return slow; }
            }, e => { selected = e; return Task.FromResult(true); }, () => false, StartupCost);
            if (selected != fast) throw new Exception("慢源抢占");
            Log("PASS 搜索与备线优先级、历史恢复、失败降权、滚动恢复及并发选择");
        }
        finally { startup = original; }
    }

    async Task AuditStartupOrder()
    {
        var prior = startup;
        var savedList = list;
        var savedSub = sub;
        var savedParent = parent;
        var savedVersions = versions;
        bool enabled = autoSwitch;
        try
        {
            var folder = AppDomain.CurrentDomain.BaseDirectory;
            startup = new StartupHistory();
            var providers = Providers("仙逆", true).ToList();
            foreach (var line in File.ReadAllLines(Path.Combine(folder, "startup.tsv")))
            {
                var parts = line.Split('\t');
                var p = providers.SingleOrDefault(x => x.Name == parts[0]);
                if (p == null) { Log("未纳入 " + parts[0]); continue; }
                startup.Record(StartupKey(p), Int32.Parse(parts[1]));
            }
            measureStartup = true;
            Log("搜索调度 " + String.Join("、", Providers("仙逆", true).Select(p => p.Name)));
            parent = null;
            sub = new Source { Category = "all", Url = "仙逆", Name = "仙逆" };
            page = 1;
            loading = true;
            await SearchAll(sub, 1, ++version);
            var card = list.Where(e => e.Title == "仙逆" && e.Year == "2023" && e.Versions != null)
                .OrderByDescending(e => e.Versions.Length).First();
            var options = card.Versions;
            Log("同版排序 " + String.Join("、", options.Select(Origin)));
            if (StartupCost(options[0]) > options.Select(e => StartupCost(e)).Min()) throw new Exception("同片顺序不符");
            var baseline = options.OrderBy(e => Origin(e) == "热播" ? 0 : 1 + providers.FindIndex(p => p.Name == Origin(e))).First();
            auditPlayback = true;
            bool firstFailed = false;
            foreach (var film in new[] { baseline, options[0] })
            {
                try
                {
                    list = await ReadFilm(film);
                    var first = list.First(e => EpisodeKey(e.Title) == EpisodeKey("1"));
                    Log("对照首选 " + Origin(first));
                    autoSwitch = false;
                    await Watch(first, true);
                }
                catch (Exception ex)
                {
                    Log("首选失败 " + ex.Message);
                    if (film == options[0]) firstFailed = true;
                }
            }
            autoSwitch = true;
            parent = new List<Entry> { card };
            versions = options;
            var start = list.First(e => EpisodeKey(e.Title) == EpisodeKey("1"));
            if (Origin(start) != Origin(options[0])) throw new Exception("首源未返回目标分集");
            // Simulate the whole provider going down, including its other lines.
            list = list.Where(e => e.Label == start.Label).ToList();
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual == Origin(start)) throw new Exception("未切换");
                Log((firstFailed ? "PASS 首源失败后换源 " : "PASS 模拟首源中断，真实换源 ") + Origin(start) + " -> " + deck.Actual);
            }
            finally { deck.Close(); }
            Log("复测后 " + Origin(start) + " " + startup.Summary(StartupKey(start)));
            Log("下次调度 " + String.Join("、", Providers("仙逆", false).Take(6).Select(x => x.Name)));
            File.WriteAllText(Path.Combine(folder, "startup-" + FileKey(configUrl)), startup.Json());
        }
        finally
        {
            measureStartup = false;
            autoSwitch = enabled;
            auditPlayback = false;
            startup = prior;
            sub = savedSub;
            parent = savedParent;
            versions = savedVersions;
            list = savedList;
        }
    }
}
