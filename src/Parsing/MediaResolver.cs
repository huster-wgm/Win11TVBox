using System;
using System.Diagnostics;
using System.Threading.Tasks;

partial class TV
{
    sealed class MediaResult
    {
        public string Url, Referer, Agent;
    }

    partial class Deck
    {
        // A source may try several URLs or qualities. Count one end-to-end attempt.
        async Task OpenSource(Entry e, Entry initial, WarmRoute standby, bool recovering,
            Func<bool> restored, bool test, StartupHistory history)
        {
            bool t4 = e.PlayId != null && e.Site != null && e.Site.Format == "4" && e.Site.Api != null;
            var previousGimy = recovering && e == initial && Gimy(e.Site) ? lastGimy : null;
            bool bili = e.Cid != null || e.EP != null;
            if (recovering && e == initial && e.Room == null && !t4 && previousGimy == null && !bili)
                throw new Exception("当前线路已中断");
            var timing = Stopwatch.StartNew();
            if (test)
                Log("尝试 " + Origin(e) + " " + e.Title + " " + e.Label);
            try
            {
                if (bili)
                    await PlayBili(e, restored);
                else if (Gimy(e.Site))
                    await PlayGimy(e, () => closed || restored != null && restored(), test, async (url, playlist) =>
                    {
                        try
                        {
                            await LoadTrack(e, url);
                            lastGimy = GimyPath(url);
                        }
                        catch
                        {
                            generation++;
                            Stop();
                            throw;
                        }
                    }, previousGimy);
                else if (t4)
                    await PlayT4(e, recovering && e == initial, restored, e == initial && !recovering ? (bool? )null : initial.FeedSound);
                else if (e.Room == null)
                    await LoadTrack(e, null, null, e == initial ? standby : null);
                else
                    await PlayRoom(e, recovering);
                if (!closed && history != null && opened != null && opened.Task.Status == TaskStatus.RanToCompletion)
                    history.Record(StartupKey(e), timing.ElapsedMilliseconds);
            }
            catch (Exception err)
            {
                if (restored != null && restored())
                    throw new OperationCanceledException();
                if (!closed && history != null && (!(err is OperationCanceledException) || err is TaskCanceledException))
                    history.Record(StartupKey(e), -1);
                if (test)
                    Log("线路失败 " + Origin(e) + " " + err.Message);
                generation++;
                Stop();
                clock.Text = "正在换源…";
                throw;
            }
        }

        // Only this boundary translates provider-specific data into libmpv input.
        async Task<MediaResult> ResolveMedia(Entry ep, string supplied, T4Option option, int run, Action<string> trace)
        {
            Func<bool> cancelled = () => closed || generation != run;
            var headers = option == null ? new PlaybackHeaders { Agent = ep.UA, Referer = ep.Referer } : option.Headers;
            string url = ep.LocalFile ?? supplied;
            if (url == null)
            {
                if (Lessons(ep.Site))
                    url = await LessonVideo(ep);
                else if (ParseInBackground(ep.Site))
                    return await tv.ParseVideo(ep, cancelled, testingDeck);
                else if (OfficialMedia(ep.Site))
                    return await tv.ParseOfficial(ep, cancelled, testingDeck);
                else if (ep.PlayId != null && IsWebVod(ep.Site))
                    url = await tv.WebVideo(ep, cancelled, testingDeck);
                else if (ep.PlayId != null)
                    url = ep.Site.Api == null ? DirectStream(ep) : FeedStream(ep, headers);
                else if (ep.LibPath != null)
                    url = await tv.StreamFor(ep, cancelled, testingDeck, trace);
                else
                    url = await Resolve(ep);
            }
            if (cancelled()) throw new OperationCanceledException();
            if (trace != null) trace("播放地址就绪");
            string agent = headers.Agent, referer = headers.Referer;
            if (ep.Room != null && ep.Room != LiveGzLabel) referer = ep.Url;
            else if (ep.LibPath != null) referer = "https://www.libvio.pw/";
            else if (ep.EP != null || ep.Cid != null) referer = "https://www.bilibili.com/";
            if (ep.RelayUrl != null)
            {
                if (supplied == ep.RelayUrl) referer = null;
                else
                {
                    referer = (ep.Room == Huya ? "https://www.huya.com/" : ep.Room == YY ? YyOrigin + "/" : DyOrigin + "/") + ep.Id;
                    agent = ep.Room == Douyu ? dyMobile : desktop;
                }
            }
            if (FeedGateway(ep) || option != null && (option.HlsHint || HlsHint(ep.Label)) && HlsGatewayPath(url))
            {
                var gateway = await VodGateway(testingDeck && gatewayFixture != null ? gatewayFixture : feedProbe, url, agent, referer);
                if (url != gateway.Item1)
                {
                    url = gateway.Item1;
                    agent = referer = null;
                }
                if (testingDeck) Log("点播入口定位 HLS " + new Uri(url).IdnHost);
            }
            return new MediaResult { Url = url, Referer = referer, Agent = agent ?? (ep.PlaylistSource == null ? null : "Mozilla/5.0") };
        }
    }
}
