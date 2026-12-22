using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string mobile = "Mozilla/5.0 (iPhone; CPU iPhone OS 16_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1";
    const string home = "https://www.tuxiaobei.com";
    static HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
    {
        Timeout = TimeSpan.FromSeconds(16),
        MaxResponseContentBufferSize = 8000000
    };
    static async Task<byte[]> Get(string url, string ua = mobile, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken), string referer = null)
    {
        using (var req = new HttpRequestMessage(HttpMethod.Get, url))
        {
            if (!req.Headers.UserAgent.TryParseAdd(ua))
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
            if (url.StartsWith(LiveApi))
                req.Headers.Referrer = new Uri("https://live.bilibili.com/");
            else if (referer != null)
                req.Headers.Referrer = new Uri(referer);
            using (var res = await http.SendAsync(req, stop))
            {
                res.EnsureSuccessStatusCode();
                return await res.Content.ReadAsByteArrayAsync();
            }
        }
    }

    static D Json(string s)
    {
        return new JavaScriptSerializer
        {
            MaxJsonLength = 8000000
        }.Deserialize<D>(s);
    }

    static string Read(D d, string k, string def = "")
    {
        return d.ContainsKey(k) ? Convert.ToString(d[k]) : def;
    }

    static string Direct(string s)
    {
        return Regex.Replace(s, @"^https?://(?:gh-proxy\.org|ghproxy\.net)/(?:https://)?raw\.githubusercontent\.com/", "https://raw.githubusercontent.com/");
    }

    static bool RestrictedIpV4(byte[] b)
    {
        return b[0] == 0 || b[0] == 127 || b[0] == 169 && b[1] == 254 || b[0] >= 224;
    }

    static bool PrivateIpV4(byte[] b)
    {
        return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    static byte[] MappedIpV4(IPAddress ip)
    {
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return ip.GetAddressBytes();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            return null;
        var b = ip.GetAddressBytes();
        for (int i = 0; i < 10; i++)
            if (b[i] != 0)
                return null;
        if (b[10] != 255 || b[11] != 255)
            return null;
        return new[]
        {
            b[12],
            b[13],
            b[14],
            b[15]
        };
    }

    static bool NonLocalUri(Uri u)
    {
        if (u.IsLoopback)
            return false;
        IPAddress ip;
        if (!IPAddress.TryParse(u.DnsSafeHost, out ip))
            return true;
        var v4 = MappedIpV4(ip);
        if (v4 != null)
            return !RestrictedIpV4(v4);
        return !ip.Equals(IPAddress.IPv6Any) && !ip.Equals(IPAddress.IPv6None) && !ip.IsIPv6LinkLocal && !ip.IsIPv6Multicast && !ip.IsIPv6SiteLocal;
    }

    static bool PrivateHost(Uri u)
    {
        string host = u.IdnHost.TrimEnd('.');
        if (Regex.IsMatch(host, @"(?:^|\.)(?:local|localhost|internal|lan|invalid)$", RegexOptions.IgnoreCase))
            return true;
        IPAddress ip;
        if (!IPAddress.TryParse(u.DnsSafeHost, out ip))
            return !host.Contains(".");
        var v4 = MappedIpV4(ip);
        if (v4 != null)
            return RestrictedIpV4(v4) || PrivateIpV4(v4);
        var b = ip.GetAddressBytes();
        return !NonLocalUri(u) || (b[0] & 0xfe) == 0xfc;
    }

    static bool ValidFeedUrl(string address, string link)
    {
        if (String.IsNullOrEmpty(link) || !Media(link))
            return false;
        var uri = new Uri(link);
        if (uri.Fragment != "" || Regex.IsMatch(uri.AbsolutePath, @"\.(js|jar|exe|dll|apk)$", RegexOptions.IgnoreCase))
            return false;
        Uri origin;
        bool allowLan = Uri.TryCreate(address, UriKind.Absolute, out origin) && PrivateHost(origin);
        return allowLan || !PrivateHost(uri);
    }

    static bool Media(string s)
    {
        Uri u;
        return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && NonLocalUri(u) && u.UserInfo == "" && !Regex.IsMatch(s, @"[\s""\\\x00-\x1f]");
    }
}
