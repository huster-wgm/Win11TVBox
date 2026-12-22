using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    static bool BiliCdn(string url)
    {
        if (url == null || url.Length > 2048 || !Media(url))
            return false;
        var uri = new Uri(url);
        var host = uri.IdnHost;
        if (uri.Scheme != "https" || uri.Fragment != "")
            return false;
        if (host.EndsWith(".edge.mountaintoys.cn", StringComparison.OrdinalIgnoreCase))
            return uri.IsDefaultPort || uri.Port == 4483;
        if (!uri.IsDefaultPort)
            return false;
        return host.EndsWith(".bilivideo.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".bilivideo.cn", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".yirujs.com", StringComparison.OrdinalIgnoreCase);
    }

    // Bounded range fetcher for libmpv stream_cb without a loopback server or disk file.
    sealed class MediaRangeStream
    {
        public const int MaxBlock = 512 * 1024;
        static readonly HttpClient mpvClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = MaxBlock
        };
        readonly string url, agent, referer;
        long size;
        public long Length
        {
            get
            {
                return Volatile.Read(ref size);
            }
        }

        public MediaRangeStream(string address, string ua, string origin)
        {
            url = address;
            agent = ua;
            referer = origin;
        }

        public async Task<byte[]> ReadBlock(long start, CancellationToken cancel)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (referer != null)
                    req.Headers.Referrer = new Uri(referer);
                if (agent != null)
                    req.Headers.UserAgent.ParseAdd(agent);
                // After the first 206 we know the exact final byte, including a partial tail block.
                long known = Volatile.Read(ref size);
                long end = known > 0 ? Math.Min(known - 1, start + MaxBlock - 1) : start + MaxBlock - 1;
                req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, end);
                using (var response = await mpvClient.SendAsync(req, cancel).ConfigureAwait(false))
                {
                    var r = response.Content.Headers.ContentRange;
                    if ((int)response.StatusCode != 206 || r == null || r.Unit != "bytes" || r.From != start || !r.Length.HasValue || r.Length.Value <= start || (known != 0 && r.Length != known))
                        throw new InvalidDataException();
                    if (start == 0)
                    {
                        known = r.Length.Value;
                        Volatile.Write(ref size, known);
                    }

                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (bytes.Length != Math.Min(MaxBlock, known - start) || r.To != start + bytes.Length - 1 || start == 0 && (bytes.Length < 8 || System.Text.Encoding.ASCII.GetString(bytes, 4, 4) != "ftyp"))
                        throw new InvalidDataException();
                    return bytes;
                }
            }
        }
    }
}
