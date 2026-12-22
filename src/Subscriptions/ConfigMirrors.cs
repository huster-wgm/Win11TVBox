using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string, object>;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    const string RegionAddress = "https://cdn09022024.gitlink.org.cn/api/v1/repos/xxooo/in/raw/in.bmp";
    const string PortalNet = "https://www.xn--sss604efuw.net/";
    const string PortalCc = "https://www.xn--sss604efuw.cc/";
    static string FtyInput(string address)
    {
        if (!Media(address))
            return address;
        var uri = new Uri(address);
        if (!uri.IsDefaultPort || uri.Query != "" || uri.Fragment != "" || uri.AbsolutePath != "/tv" && uri.AbsolutePath != "/tv/")
            return address;
        if (uri.IdnHost == new Uri(DefaultAddress).Host)
            return DefaultAddress;
        if (uri.IdnHost == new Uri(MirrorAddress).Host)
            return MirrorAddress;
        return address;
    }

    static int PresetIndex(string url)
    {
        int exact = Array.IndexOf(presetUrls, url);
        if (exact >= 0 || !Media(url))
            return exact;
        try
        {
            var u = new Uri(url);
            if (!u.IsDefaultPort || u.Query != "" || u.Fragment != "")
                return -1;
            if (u.Scheme == "https" && u.AbsolutePath == "/tv/")
            {
                string normalized = FtyInput(url);
                if (normalized != url)
                    return Array.IndexOf(presetUrls, normalized);
            }

            return Array.FindIndex(presetUrls, x =>
            {
                var p = new Uri(x);
                return p.Scheme == u.Scheme && p.IdnHost == u.IdnHost && p.AbsolutePath == u.AbsolutePath;
            });
        }
        catch (UriFormatException)
        {
            return -1;
        }
    }

    static bool IsFtyHttps(string url)
    {
        int i = PresetIndex(url);
        return i >= 0 && (presetUrls[i] == DefaultAddress || presetUrls[i] == MirrorAddress || presetUrls[i] == RegionAddress);
    }

    static bool IsFtyPortal(string url)
    {
        int i = PresetIndex(url);
        return i >= 0 && (presetUrls[i] == PortalNet || presetUrls[i] == PortalCc);
    }

    // The two navigation pages are directories only. A click never fetches their child lines.
    static ConfigData PortalLines(string url, string html)
    {
        if (!IsFtyPortal(url) || html.Length > 512000)
            throw new IOException("无效的饭太硬导航页");
        var rows = new List<D>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        html = Regex.Replace(html, @"(?is)<!--.*?-->|<(script|style)\b[^>]*>.*?</\1\s*>", "", RegexOptions.None, TimeSpan.FromSeconds(1));
        const string pattern = @"<div\b[^>]{0,512}\bdata-clipboard-text=""([^""]{1,2048})""[^>]{0,256}>\s*<span>([^<>]{1,48})</span>";
        foreach (Match m in Regex.Matches(html, pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
        {
            var name = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            string target = FtyInput(WebUtility.HtmlDecode(m.Groups[1].Value).Trim());
            if (name == "" || name.Any(Char.IsControl) || !Media(target) || target.Contains("\\") || IsFtyPortal(target))
                continue;
            var uri = new Uri(target);
            if (uri.HostNameType != UriHostNameType.Dns || !uri.IsDefaultPort || uri.Fragment != "" || !uri.Host.Contains(".") || Regex.IsMatch(uri.IdnHost.TrimEnd('.'), @"\.(local|localhost|internal|lan)$", RegexOptions.IgnoreCase) || !seen.Add(target))
                continue;
            rows.Add(new D { { "name", name + (uri.Scheme == "http" ? "（明文 HTTP）" : "") }, { "url", target } });
            if (rows.Count >= 30)
                break;
        }

        if (rows.Count == 0)
            throw new IOException("导航页未提供可识别的配置地址。");
        return new ConfigData
        {
            Url = url,
            Lines = rows,
            JsonText = "{}",
            Usable = false
        };
    }

    static readonly HttpClient configHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 8000000
    };
    static async Task<ConfigData> SecureConfig(string url, CancellationToken stop)
    {
        int i = PresetIndex(url);
        if (!IsFtyHttps(url) && !IsFtyPortal(url))
            throw new IOException("无效的饭太硬地址");
        using (var req = new HttpRequestMessage(HttpMethod.Get, presetUrls[i]))
        {
            req.Headers.UserAgent.ParseAdd("curl/8.12.1");
            using (var res = await configHttp.SendAsync(req, stop))
            {
                res.EnsureSuccessStatusCode();
                var bytes = await res.Content.ReadAsByteArrayAsync();
                return IsFtyPortal(url) ? PortalLines(url, Encoding.UTF8.GetString(bytes)) : ParseConfig(url, bytes);
            }
        }
    }

    static async Task<ConfigData> MirroredConfig(string url, Func<string, CancellationToken, Task<ConfigData>> read, int delay)
    {
        if (!IsFtyHttps(url))
            throw new IOException("无效的饭太硬地址");
        var preferred = presetUrls[PresetIndex(url)];
        var endpoints = new[]
        {
            url
        }.Concat(new[] { DefaultAddress, MirrorAddress, RegionAddress }.Where(x => x != preferred));
        using (var stop = new CancellationTokenSource())
        {
            Func<string, Task<ConfigData>> attempt = async address =>
            {
                try
                {
                    var data = await read(address, stop.Token);
                    UsableConfig(data);
                    if (address != url && !Items(Json(data.JsonText), "sites").Any(s => Read(s, "api").StartsWith("csp_")))
                        return null;
                    return data;
                }
                catch (Exception)
                {
                    return null;
                }
            };
            try
            {
                var pending = new List<Task<ConfigData>>();
                var remaining = new Queue<string>(endpoints);
                while (remaining.Count > 0 || pending.Count > 0)
                {
                    if (pending.Count == 0)
                        pending.Add(attempt(remaining.Dequeue()));
                    var ready = Task.WhenAny(pending);
                    if (remaining.Count > 0 && await Task.WhenAny(ready, Task.Delay(delay, stop.Token)) != ready)
                    {
                        pending.Add(attempt(remaining.Dequeue()));
                        continue;
                    }

                    var done = await ready;
                    pending.Remove(done);
                    var result = await done;
                    if (result != null)
                        return result;
                }

                throw new IOException("三条 HTTPS 配置线路均不可用");
            }
            finally
            {
                stop.Cancel();
            }
        }
    }

    static async Task CheckMirrors()
    {
        if (ConfigName("https://www.饭太硬.cc/tv") != "饭太硬" || ConfigName("http://www.xn--sss604efuw.com/tv/") != "饭太硬" || IsFtyHttps("https://www.饭太硬.net/tv?custom=1") || IsFtyHttps("https://www.饭太硬.net.example.org/tv") || IsFtyHttps("http://www.饭太硬.net/tv") || IsFtyHttps("https://www.饭太硬.cc:8080/tv"))
            throw new IOException("域名匹配越界");
        const string line = @"<div data-clipboard-text=""http://www.饭太硬.cc/tv""><span>主线</span></div>";
        var portal = PortalLines(PortalNet, line + line + "<script>" + line.Replace("饭太硬.cc", "example.org") + "</script>" + line.Replace("www.饭太硬.cc", "127.0.0.1") + line.Replace("www.饭太硬.cc", "home.local") + line.Replace("http://www.饭太硬.cc/tv", PortalNet));
        if (portal.Usable || portal.Lines.Count != 1 || Read(portal.Lines[0], "url") != DefaultAddress || FtyInput("http://www.饭太硬.cc/tv?other=1") == DefaultAddress || IsFtyPortal("https://www.饭太硬.cc.evil.example/"))
            throw new IOException("导航目录隔离或去重失败");
        Log("PASS 导航页仅识别公开地址、忽略脚本和重复行，目录不可直接应用");
        var mixed = ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes(@"{""urls"":[{""url"":""./child""}],""sites"":[{""type"":1,""api"":""https://example.org/api.php/provide/vod"",""name"":""test""}]}"));
        if (mixed.Lines.Count != 1 || UsableConfig(mixed) != mixed.JsonText)
            throw new IOException("混合目录未保留当前线路");
        int calls = 0;
        await MirroredConfig(DefaultAddress, (url, stop) =>
        {
            calls++;
            return Task.FromResult(mixed);
        }, 100);
        if (calls != 1)
            throw new IOException("主线成功时仍请求备用");
        var canceled = new TaskCompletionSource<bool>();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var backup = await MirroredConfig(DefaultAddress, async (url, stop) =>
        {
            if (url == DefaultAddress)
            {
                try
                {
                    await Task.Delay(15000, stop);
                }
                finally
                {
                    canceled.TrySetResult(stop.IsCancellationRequested);
                }

                return null;
            }

            return await SecureConfig(url, stop);
        }, 1500);
        if (backup.Url != MirrorAddress || await Task.WhenAny(canceled.Task, Task.Delay(1000)) != canceled.Task || !canceled.Task.Result)
            throw new IOException("未切换或未取消挂起的请求");
        Log("PASS 主线模拟无响应，备用 HTTPS 实测 " + timer.ElapsedMilliseconds + "ms " + backup.Summary);
        var main = await MirroredConfig(MirrorAddress, (url, stop) => url == MirrorAddress ? Task.FromResult(new ConfigData()) : SecureConfig(url, stop), 1500);
        if (main.Url != DefaultAddress)
            throw new IOException("未回退到默认 HTTPS");
        Log("PASS 备用模拟空配置，默认 HTTPS 实测 " + main.Summary);
        var requests = new List<string>();
        var third = await MirroredConfig("https://www.饭太硬.cc/tv/", (url, stop) =>
        {
            requests.Add(url);
            return url == RegionAddress ? SecureConfig(url, stop) : Task.FromResult(new ConfigData());
        }, 1500);
        if (third.Url != RegionAddress || requests.Count != 3 || requests[1] != MirrorAddress || requests.Distinct().Count() != 3 || ConfigName(RegionAddress) != "饭太硬" || IsFtyHttps(RegionAddress + "?other=1") || IsFtyPortal("https://www.饭太硬.net/other"))
            throw new IOException("第三线路切换或地址范围错误");
        var regional = Items(Json(third.JsonText), "sites").Select(PluginSite).ToList();
        var regionalPlan = Scan(RegionAddress, regional);
        var reference = Scan(DefaultAddress, regional);
        if (regionalPlan.Mapped == 0 || !reference.Details.SequenceEqual(regionalPlan.Details))
            throw new IOException("第三线路的插件规则不一致");
        Log("PASS 两条主线模拟失效，江苏福建实际配置与默认规则一致 " + third.Summary);
        var retained = await LoadConfig(main.JsonText, true, async () => UsableConfig(await MirroredConfig(DefaultAddress, (url, stop) => Task.FromResult(new ConfigData()), 1)));
        if (!Items(retained, "sites").Any())
            throw new IOException("丢失原片库");
        Log("PASS 三线失效保留片库、混合目录、域名和自定义地址隔离");
    }
}
