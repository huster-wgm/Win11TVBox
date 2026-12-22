using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    static bool GatewayHost(Uri uri)
    {
        return uri.HostNameType == UriHostNameType.Dns && uri.IsDefaultPort && uri.Host.Contains(".") && uri.Fragment == "" && !System.Text.RegularExpressions.Regex.IsMatch(uri.IdnHost.TrimEnd('.'), @"\.(local|invalid|localhost|internal|lan)$");
    }

    static string GatewayLocation(Uri from, int code, Uri location)
    {
        Uri target;
        if ((code != 301 && code != 302 && code != 303 && code != 307 && code != 308) || location == null || !Uri.TryCreate(from, location, out target) || !Hls(target.AbsoluteUri) || !GatewayHost(target) || from.Scheme == "https" && target.Scheme != "https")
            return null;
        return target.AbsoluteUri;
    }

    // Standard feeds declare a line type, not a guarantee that the URL is a playlist.
    // Never hand a landing page to the player or forward entry-specific headers on a redirect.
    static async Task<Tuple<string, byte[]>> VodGateway(System.Net.Http.HttpClient client, string url, string agent, string referer)
    {
        using (var limit = new CancellationTokenSource(4000))
        using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url))
        {
            if (!req.Headers.UserAgent.TryParseAdd(agent ?? desktop))
                throw new IOException("点播入口请求头无效");
            if (referer != null)
                req.Headers.Referrer = new Uri(referer);
            using (var res = await client.SendAsync(req, limit.Token).ConfigureAwait(false))
            {
                if (!res.IsSuccessStatusCode)
                {
                    var target = GatewayLocation(req.RequestUri, (int)res.StatusCode, res.Headers.Location);
                    if (target != null && ExtraEndpoint(target))
                        return Tuple.Create(target, (byte[])null);
                    throw new IOException("点播入口没有返回清单，HTTP " + (int)res.StatusCode);
                }

                var bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (!HlsManifest(bytes))
                    throw new IOException("点播入口未返回有效的 HLS 清单");
                return Tuple.Create(url, CompleteVodPlaylist(bytes) ? bytes : null);
            }
        }
    }

    static bool HeaderFeed(Entry ep, T4Option option, string url, string agent, string referer)
    {
        return AdaptiveHeaders(url, agent, referer) && FeedRequest(ep, option, url, agent, referer);
    }

    static bool FeedRequest(Entry ep, T4Option option, string url, string agent, string referer)
    {
        if (ep.Site == null || ep.Site.Api == null || ep.PlayId == null || ep.Room != null || ep.Label == "LIVE")
            return false;
        if (ep.Site.Format == "4")
            return option != null && option.Url == url && option.Headers.Agent == agent && option.Headers.Referer == referer;
        var expected = new PlaybackHeaders
        {
            Agent = ep.UA,
            Referer = ep.Referer
        };
        return option == null && StandardFeed(ep.Site) && (FeedMedia(ep.PlayId) || FeedAudio(ep)) && FeedStream(ep, expected) == url && expected.Agent == agent && expected.Referer == referer;
    }

    static bool AdaptiveHeaders(string url, string agent, string referer)
    {
        return (agent != null || referer != null) && Hls(url) && CanShareHlsHeaders(url, agent, referer);
    }

    static bool CanShareHlsHeaders(string url, string agent, string referer)
    {
        var uri = new Uri(url);
        if (!uri.IsDefaultPort || uri.Fragment != "" || uri.Scheme != "https" && referer != null)
            return false;
        var headers = new PlaybackHeaders();
        headers.Set("ua", agent);
        headers.Set("referer", referer);
        if (headers.Agent != agent || headers.Referer != referer)
            return false;
        if (referer == null)
            return true;
        var origin = new Uri(referer);
        return origin.Scheme == "https" && origin.IsDefaultPort && origin.PathAndQuery == "/";
    }
}
