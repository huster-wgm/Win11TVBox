using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string PdRoot = "https://dongpian17.com";
    const string PdKey = "dongpian-web", PdLabel = "片帝 · 推荐";
    static bool Pd(Catalog site)
    {
        return site != null && site.Key == PdKey;
    }

    static async Task<string> PdScript(SiteParser parser, string code, CancellationToken stop)
    {
        var read = parser.web.ExecuteScriptAsync(code);
        if (await Task.WhenAny(read, Task.Delay(9500, stop)) != read)
        {
            stop.ThrowIfCancellationRequested();
            throw new IOException("片帝网页响应超时");
        }

        return await read;
    }

    static bool PdPath(string path)
    {
        return Regex.IsMatch(path ?? "", @"\A/player/av_[a-zA-Z0-9_-]{12,256}\z");
    }

    // Use the visible "continue on this site" choice rather than following an assigned external domain.
    const string pdStay = @"const stay=[...document.querySelectorAll('button,a')].find(x=>x.innerText.trim().startsWith('继续访问当前网站'));
  if(stay){stay.click();return null;}";
    const string pdCards = @"(()=>{
  " + pdStay + @"
  const rows=[...document.querySelectorAll('a.home-feed-card-link')];
  if(!rows.length)return null;
  const films=rows.map(x=>({path:x.pathname,title:x.querySelector('h3')?.innerText.trim()||'',pic:x.querySelector('img')?.src||'',
   note:x.querySelector('.home-feed-card-status')?.innerText||'',meta:x.querySelector('.home-feed-card-meta')?.innerText||''}));
  const more=document.body.innerText.includes('点击加载更多');
  if(more)rows.at(-1).scrollIntoView();
  return {films,done:document.body.innerText.includes('已加载今日推荐')};
 })()";
    const string pdWeek = @"(()=>{
  " + pdStay + @"
  if(location.pathname==='/'&&document.querySelector('a.home-feed-card-link')){
   if(!window.pdPending){window.pdPending=true;setTimeout(()=>location.assign('/updates'),180);}
   return null;
  }
  if(location.pathname!='/updates')return null;
  const days=[...document.querySelectorAll('button.watch-calendar-page-day')];
  if(days.length!==7)return null;
  const n=window.pdDay||0;
  if(days[n].getAttribute('aria-selected')!=='true'){days[n].click();return null;}
  const rows=[...document.querySelectorAll('a.watch-calendar-page-item-link')];
  const total=days[n].innerText.match(/(\d+)\s*部/);
  if(!total)return null;
  if(rows.length<Number(total[1])){
   const more=[...document.querySelectorAll('button')].find(x=>x.innerText.startsWith('加载更多'));
   if(more&&!more.disabled)more.click();
   return null;
  }
  if(rows.length!==Number(total[1]))return null;
  const films=rows.map(x=>({path:x.pathname,title:x.querySelector('h3')?.textContent.trim()||'',
   pic:x.querySelector('img')?.src||'',note:x.querySelector('.calendar-card-update')?.textContent.trim()||'',
   meta:x.querySelector('.calendar-card-meta')?.innerText.replace(/\s+/g,' ')||''}));
  const done=n===6;
  if(!done){window.pdDay=n+1;days[n+1].click();}
  return {films,done};
 })()";
    static List<Entry> PdRows(Catalog site, IEnumerable<D> input)
    {
        var rows = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (var row in input)
        {
            string path = Read(row, "path"), title = Read(row, "title"), meta = Read(row, "meta"), pic = Read(row, "pic");
            if (!PdPath(path) || title == "" || title.Length > 200 || !seen.Add(path))
                continue;
            rows.Add(new Entry { Title = title, Site = site, Label = site.Name, FilmId = path, Year = YearOf(Read(row, "year", meta)), Image = Media(pic) && pic.StartsWith("https://") && pic.Length < 2048 ? pic : null, Detail = (Read(row, "note") + "  " + meta).Trim() });
        }

        return rows;
    }

    static string PdCache(bool week)
    {
        return week ? "piandi-week.json" : "piandi-today.json";
    }

    static List<Entry> PdSaved(Catalog site, bool week)
    {
        string text = CachedText(PdCache(week), 60);
        if (text != null)
            try
            {
                var doc = Json(text);
                if (Read(doc, "date") == DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd"))
                {
                    var rows = PdRows(site, Items(doc, "films"));
                    if (rows.Count > 0)
                        return rows;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

        return null;
    }

    async Task<List<Entry>> PdLoad(Catalog site, bool week, CancellationToken stop)
    {
        var saved = pdCold ? null : PdSaved(site, week);
        if (saved != null)
            return saved;
        var parser = new SiteParser(this);
        try
        {
            await parser.Start(PdRoot);
            stop.ThrowIfCancellationRequested();
            parser.web.CoreWebView2.Navigate(PdRoot + (week ? "/updates" : "/"));
            var films = new List<D>();
            int idle = 0, days = 0;
            bool complete = false;
            for (int n = 0; n < (week ? 270 : 48); n++)
            {
                await Task.Delay(week ? 55 : 210, stop);
                var json = await PdScript(parser, week ? pdWeek : pdCards, stop);
                if (json == "null")
                    continue;
                var current = Json(json);
                var batch = Items(current, "films").ToList();
                if (week)
                {
                    days++;
                    films.AddRange(batch);
                }
                else if (batch.Count > films.Count)
                {
                    films = batch;
                    idle = 0;
                }
                else if (++idle > 9)
                    break;
                if (Read(current, "done") == "True")
                {
                    complete = !week || days == 7;
                    break;
                }

                if (films.Count > 1500)
                    break;
            }

            var rows = PdRows(site, films);
            if (week && !complete)
                throw new IOException("片帝周表未加载完整，请稍后重试");
            if (rows.Count == 0)
                throw new IOException(week ? "片帝周表暂无响应" : "片帝推荐暂无响应");
            if (complete && rows.Count <= 1500)
            {
                var clean = rows.Select(x => new { path = x.FilmId, title = x.Title, pic = x.Image ?? "", note = x.Detail, year = x.Year });
                string text = new JavaScriptSerializer().Serialize(new { date = DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd"), films = clean });
                if (text.Length < 1500000)
                    SaveText(PdCache(week), text);
            }

            return rows;
        }
        finally
        {
            parser.Close();
        }
    }

    // A shared public calendar contains no search terms. One bounded refresh serves concurrent queries.
    Task<List<Entry>> pdRefresh;
    Catalog pdRefreshSite;
    async Task<List<Entry>> PdCalendar(Catalog site)
    {
        try
        {
            using (var limit = new CancellationTokenSource(22000))
                return await PdLoad(site, true, limit.Token);
        }
        catch (Exception)
        {
            return null;
        }
    }

    async Task<List<Entry>> PdWeekRows(Catalog site, CancellationToken stop)
    {
        if (pdRefreshSite != site || pdRefresh == null || pdRefresh.IsCompleted)
        {
            pdRefreshSite = site;
            pdRefresh = PdCalendar(site);
        }

        var work = pdRefresh;
        if (!work.IsCompleted && stop.CanBeCanceled)
        {
            var canceled = new TaskCompletionSource<bool>();
            using (stop.Register(() => canceled.TrySetResult(true)))
                await Task.WhenAny(work, canceled.Task);
        }

        stop.ThrowIfCancellationRequested();
        var rows = await work;
        if (rows == null)
            throw new IOException("追剧周表暂不可用，请稍后刷新");
        return rows.Select(x => x.CopyWebRow()).ToList();
    }

    async Task<List<Entry>> PdPage(Source src, int page, CancellationToken stop, Action<List<Entry>> preview = null)
    {
        stop.ThrowIfCancellationRequested();
        bool search = src.Category == "catalogSearch";
        List<Entry> all;
        if (search)
        {
            var today = PdLoad(src.Site, false, stop);
            var week = PdWeekRows(src.Site, stop);
            string term = Canon(src.Url);
            if (preview != null && page == 1 && await Task.WhenAny(today, week) == today && !week.IsCompleted && today.Status == TaskStatus.RanToCompletion)
            {
                var early = today.Result.Where(x => Canon(x.Title).Contains(term)).Take(30).ToList();
                if (early.Count > 0 && !stop.IsCancellationRequested)
                    preview(early);
            }

            try
            {
                await Task.WhenAll(today, week);
            }
            catch
            {
                stop.ThrowIfCancellationRequested();
                if (today.IsFaulted && week.IsFaulted)
                    throw;
            }

            all = new[]
            {
                today,
                week
            }.Where(t => t.Status == TaskStatus.RanToCompletion).SelectMany(t => t.Result).Where(x => Canon(x.Title).Contains(term)).GroupBy(x => x.FilmId).Select(g => g.First()).ToList();
        }
        else
            all = src.Category == "catalogCategory" ? await PdWeekRows(src.Site, stop) : await PdLoad(src.Site, false, stop);
        const int size = 30;
        var rows = all.Skip((page - 1) * size).Take(size).ToList();
        foreach (var item in rows)
            item.LastPage = (all.Count + size - 1) / size;
        return rows;
    }

    const string pdNavigate = pdStay + @"
  if(location.pathname==='/'&&document.querySelector('a.home-feed-card-link')){
   if(!window.pdPending){window.pdPending=true;setTimeout(()=>location.assign(path),180);}
   return null;
  }";
    const string pdDirectory = @"path=>{
  " + pdNavigate + @"
  if(location.pathname!==path)return null;
  const eps=[...document.querySelectorAll('button[data-directory-episode]')];
  const tabs=[...document.querySelectorAll('button.movie-episode-range-tab')];
  const v=document.querySelector('.art-video-player video');
  if(!v&&!eps.length)return null;
  return {titles:eps.map(x=>x.title||x.innerText.trim()),ranges:tabs.map(x=>x.innerText.trim()),single:!eps.length&&v?.videoWidth>0};
 }";
    async Task<List<Entry>> PdEpisodes(Entry film, CancellationToken stop)
    {
        if (!PdPath(film.FilmId))
            throw new IOException("片帝片目地址无效");
        var saved = RecallWeb(film.Site, film.FilmId);
        if (saved != null)
            return saved;
        var p = new SiteParser(this);
        try
        {
            await p.Start(PdRoot);
            stop.ThrowIfCancellationRequested();
            p.web.CoreWebView2.Navigate(PdRoot + "/");
            var result = new List<Entry>();
            var serializer = new JavaScriptSerializer();
            string[] ranges = null;
            int group = 0;
            string previousFirst = null;
            for (int i = 0; i < 90; i++)
            {
                await Task.Delay(180, stop);
                string json = await PdScript(p, "(" + pdDirectory + ")(" + serializer.Serialize(film.FilmId) + ")", stop);
                if (json == "null")
                    continue;
                var doc = Json(json);
                var titles = ((System.Collections.IEnumerable)doc["titles"]).Cast<string>().ToArray();
                if (titles.Length == 0)
                {
                    if (group != 0 || Read(doc, "single") != "True" || i < 30)
                        continue;
                    titles = new[]
                    {
                        "正片"
                    };
                    ranges = new string[0];
                }

                if (ranges == null)
                    ranges = ((System.Collections.IEnumerable)doc["ranges"]).Cast<string>().ToArray();
                if (ranges.Length > 0)
                {
                    var match = Regex.Match(ranges[group], @"\A([0-9]{1,4})-([0-9]{1,4})\z");
                    if (!match.Success || Int32.Parse(match.Groups[1].Value) != result.Count + 1)
                        throw new IOException("片帝分集范围不连续");
                    if (titles.Length != Int32.Parse(match.Groups[2].Value) - result.Count || titles[0] == previousFirst)
                        continue;
                }

                previousFirst = titles[0];
                foreach (var title in titles)
                {
                    if (title.Length < 1 || title.Length > 96 || result.Count >= 3000)
                        throw new IOException("片帝分集异常");
                    result.Add(new Entry { Site = film.Site, Series = film.Title, Year = film.Year, Title = title, PlayId = film.FilmId + "#" + result.Count, Label = "片帝官网", Detail = film.Title });
                }

                if (++group >= ranges.Length)
                    return SaveWeb(film.Site, film.FilmId, result);
                string tab = serializer.Serialize(ranges[group]);
                await PdScript(p, @"[...document.querySelectorAll('button.movie-episode-range-tab')].find(x=>x.innerText.trim()===" + tab + ")?.click()", stop);
            }

            throw new IOException("片帝未能加载完整选集");
        }
        finally
        {
            p.Close();
        }
    }

    static string PdSelect(Entry ep)
    {
        return @"if(path.startsWith('/player/')){
   " + pdNavigate + @"
   if(location.pathname!==path)return {moved:true};
   const label=" + new JavaScriptSerializer().Serialize(ep.Title) + @",n=" + Int32.Parse(ep.PlayId.Split('#')[1]) + @";
   const tabs=[...document.querySelectorAll('button.movie-episode-range-tab')];
   const eps=[...document.querySelectorAll('button[data-directory-episode]')];
   if(!eps.length){if(label!=='正片')return null;}
   else{
    const tab=tabs.find(x=>{const [a,b]=x.innerText.split('-').map(Number);return n+1>=a&&n+1<=b});
    const idx=tab?n+1-Number(tab.innerText.split('-')[0]):n;
    const target=eps[idx];
    if(!target||(target.title||target.innerText.trim())!==label){
     if(tab&&(!window.pdTabAt||Date.now()-window.pdTabAt>1100)){
      window.pdTabAt=Date.now();tab.click();
     }
     return null;
    }
    if(!target.classList.contains('movie-button-primary')){
     if(window.pdSelected)return {moved:true};
     if(!window.pdUntil||Date.now()-window.pdUntil>1200){
      window.pdUntil=Date.now()+900;target.click();
     }
     return null;
    }
    if(Date.now()<window.pdUntil)return null;
    const playing=document.querySelector('.art-video-player video');
    if(playing&&playing.videoWidth>0&&playing.currentTime>0&&!playing.paused)window.pdSelected=true;
   }
  }";
    }

    static bool PdMedia(string url)
    {
        if (String.IsNullOrEmpty(url) || url.Length > 4096 || !Media(url))
            return false;
        var u = new Uri(url);
        return u.Scheme == "https" && u.IsDefaultPort && u.Fragment == "" && Regex.IsMatch(u.IdnHost, @"\A(?:lf[0-9]{1,3}-csp-sign\.bytetos\.com|v6-hs\.ixigua\.com|p[0-9]{1,3}-heycan-sign\.byteimg\.com)\z");
    }

    partial class Deck
    {
        IPlayerEngine previewTrial;
        bool testPdFailure;
        void CancelPreviewTrial()
        {
            var prior = previewTrial;
            previewTrial = null;
            if (prior != null)
                prior.Dispose();
        }

        static async Task<string> PdCurrent(SiteParser page, Entry ep)
        {
            string url = null;
            // Read the selected player's current media only. Keep the existing page for unsupported streams.
            var serializer = new JavaScriptSerializer();
            var js = @"(()=>{
     const v=document.querySelector('.art-video-player video');
     const selected=document.querySelector('[data-directory-episode].movie-button-primary');
     const label=" + serializer.Serialize(ep.Title) + @";
     if(!v||!v.videoWidth||v.readyState<2||v.mediaKeys||v.srcObject||
        location.origin!==" + serializer.Serialize(PdRoot) + @"||location.pathname!==" + serializer.Serialize(ep.PlayId.Split('#')[0]) + @"||
        document.body.innerText.includes('试看中')||(label!=='正片'&&(selected?.title||selected?.innerText.trim())!==label))return '';
     return v.currentSrc;
    })()";
            try
            {
                var read = page.web.ExecuteScriptAsync(js);
                if (await Task.WhenAny(read, Task.Delay(1000)) == read)
                    url = serializer.Deserialize<string>(await read);
            }
            catch (Exception)
            {
                url = null;
            }

            return url;
        }

        async Task PlayPd(Entry ep)
        {
            await LoadTrack(ep);
            var page = preview;
            if (closed || page == null || page.closed)
                return;
            if (testingDeck && testPdFailure)
            {
                await VerifyPdFailure(page, ep);
                return;
            }

            var url = await PdCurrent(page, ep);
            if (closed || preview != page || page.closed)
                return;
            if (!PdMedia(url))
            {
                if (testingDeck)
                    Log("片帝沿用官网播放，未匹配直链 " + (url != null && Media(url) ? new Uri(url).IdnHost : "未确认媒体"));
                return;
            }

            if (testingDeck)
                Log("片帝尝试 " + new Uri(url).IdnHost);
            var result = await TryNativePreview(page, ep, url);
            if (testingDeck)
                Log("片帝原生 " + result);
        }

        async Task<string> TryNativePreview(SiteParser page, Entry ep, string url)
        {
            // Keep the browser playing until the muted decoder has a moving picture at the same position.
            var timer = Stopwatch.StartNew();
            int http = 0, w = 0, h = 0;
            double duration = 0, position = -1, first = -1;
            bool sought = false;
            string failure = null;
            long failedAt = 0;
            IPlayerEngine trial = null;
            try
            {
                trial = previewTrial = CreateEmbeddedPlayer(desktop, PdRoot + "/", true, false);
                if (rate != 0)
                    trial.Send("set", "speed", rates[rate]);
                trial.Send("loadfile", url, "replace");
                while (timer.ElapsedMilliseconds < 8500)
                {
                    await Task.Delay(40);
                    if (closed || preview != page || page.closed || trial != previewTrial || drag || paused)
                        return "取消";
                    for (int i = 0; i < 64; i++)
                    {
                        object value;
                        var name = trial.Poll(out value);
                        if (name == null)
                            break;
                        switch (name)
                        {
                            case "log":
                                int code = HttpFailure(value as string);
                                if (code != 0)
                                    http = code;
                                break;
                            case "error":
                            case "eof":
                                failure = value as string ?? "媒体已结束";
                                failedAt = timer.ElapsedMilliseconds;
                                break;
                            case "width":
                                w = Convert.ToInt32(value);
                                break;
                            case "height":
                                h = Convert.ToInt32(value);
                                break;
                            case "duration":
                                duration = Convert.ToDouble(value);
                                break;
                            case "time-pos":
                                position = Convert.ToDouble(value);
                                if (first < 0)
                                    first = position;
                                break;
                        }
                    }

                    // libmpv can enqueue the HTTP warning just after the end-of-file event.
                    if (failure != null)
                    {
                        if (http != 0)
                            return "HTTP " + http;
                        if (timer.ElapsedMilliseconds - failedAt >= 240)
                            return failure;
                        continue;
                    }

                    if (w < 1 || h < 1 || duration <= 0 || first < 0 || position - first < .25)
                        continue;
                    if (Math.Abs(duration - length) > 2)
                        return "时长不匹配";
                    if (Math.Abs(position - pos) > .65)
                    {
                        if (!sought && pos + 2 < duration)
                        {
                            trial.Send("seek", pos + .35, "absolute+exact");
                            first = -1;
                            sought = true;
                        }

                        continue;
                    }

                    if (await PdCurrent(page, ep) != url)
                        return "官网已切换视频";
                    if (closed || preview != page || page.closed || trial != previewTrial || drag || paused)
                        return "取消";
                    if (Math.Abs(position - pos) > .9)
                        continue;
                    double offset = Math.Abs(position - pos);
                    trial.Send("set", "volume", volume.Value);
                    page.web.CoreWebView2.IsMuted = true;
                    engine = trial;
                    previewTrial = null;
                    int run = ++generation;
                    preview = null;
                    previewCommands.Clear();
                    page.Close();
                    Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility = System.Windows.Visibility.Visible;
                    Get<System.Windows.Controls.TextBlock>("sourceName").Text = "片帝  ·  libmpv";
                    width = w;
                    height = h;
                    length = duration;
                    pos = position;
                    Send("set", "mute", testingDeck || muted);
                    var monitor = ReadEvents(engine, run);
                    EnableComments(ep);
                    return "已出画 " + w + "x" + h + " 进度差 " + offset.ToString("0.00") + " 秒";
                }

                return http == 0 ? "未在时限内同步" : "HTTP " + http;
            }
            catch (Exception ex)
            {
                if (engine != null && engine == trial)
                    throw;
                return ex.GetType().Name;
            }
            finally
            {
                if (previewTrial == trial)
                    CancelPreviewTrial();
            }
        }

        async Task VerifyPdFailure(SiteParser page, Entry ep)
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var before = pos;
            int run = generation;
            try
            {
                var url = "http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/test.mp4";
                var probe = TryNativePreview(page, ep, url);
                while (!probe.IsCompleted)
                {
                    if (!listener.Pending())
                    {
                        await Task.WhenAny(probe, Task.Delay(20));
                        continue;
                    }

                    using (var client = await listener.AcceptTcpClientAsync())
                    using (var stream = client.GetStream())
                    {
                        var bytes = new byte[4096];
                        if (await stream.ReadAsync(bytes, 0, bytes.Length) == 0)
                            continue;
                        var response = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(response, 0, response.Length);
                    }
                }

                string result = await probe;
                if (result != "HTTP 403" || previewTrial != null || engine != null || page != preview || page.closed || generation != run)
                    throw new IOException("官网保留失败 " + result);
                await WaitFor(() => pos > before + .6, 6000, "原网页继续播放");
                AssertEmbedded();
                Log("PASS 片帝原生模拟 403，同一网页继续播放且未重载");
            }
            finally
            {
                listener.Stop();
            }
        }
    }

    async Task CheckPdNative(bool failure = false)
    {
        if (!PdMedia("https://lf9-csp-sign.bytetos.com/media") || PdMedia("https://lf9999-csp-sign.bytetos.com/media") || !PdMedia("https://p9-heycan-sign.byteimg.com/media") || PdMedia("https://p9-heycan-sign.byteimg.com.example.org/media") || !PdMedia("https://lf26-csp-sign.bytetos.com/media") || PdMedia("http://lf26-csp-sign.bytetos.com/") || PdMedia("https://lf26-csp-sign.bytetos.com.example.org/v") || PdMedia("https://localhost/hls") || PdMedia("https://x@lf26-csp-sign.bytetos.com/a"))
            throw new IOException("片帝媒体域名检查失败");
        var saved = list;
        try
        {
            var src = Providers("仙逆", false).Single(x => Pd(x.Site));
            var episodes = await Equivalent(src, "仙逆", "2023", () => false);
            if (episodes == null)
                throw new IOException("未匹配片帝 2023 年版仙逆");
            list = episodes;
            var deck = new Deck(this, list.First(x => EpisodeKey(x.Title) == "集2"), true);
            try
            {
                deck.TestPd(failure);
                await deck.Start(true);
                if (!failure)
                    deck.AssertPdNative();
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = saved;
        }
    }

    partial class Deck
    {
        public void TestPd(bool failure)
        {
            if (testingDeck)
                testPdFailure = failure;
        }

        public void AssertPdNative()
        {
            if (engine == null || preview != null || width <= 0 || !Pd(queue[current].Site))
                throw new IOException("片帝未使用原生解码");
            AssertEmbedded();
        }
    }

    async Task CheckPdRoute()
    {
        var original = sources;
        var saved = list;
        var prior = sub;
        var oldParent = parent;
        var oldVersions = versions;
        try
        {
            var pd = sources.Single(x => Pd(x.Site));
            ChangeTab(true);
            nav.SelectedItem = pd;
            await WaitShelf();
            if (list.Count == 0 || !HasNextPage(list, 1))
                throw new IOException("片帝推荐未分页");
            var first = list.First().FilmId;
            await Task.Delay(2700);
            Capture(w, "piandi.png");
            var next = Find<System.Windows.Controls.Button>("next");
            if (!next.IsVisible || !next.IsEnabled)
                throw new IOException("片帝翻页按钮不可用");
            next.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await WaitShelf();
            if (page != 2 || list.Count == 0 || list.First().FilmId == first)
                throw new IOException("片帝翻页异常");
            Log("PASS 片帝推荐翻页 " + list.Count + " 项");
            const string term = "仙逆";
            sub = new Source
            {
                Category = "all",
                Name = term,
                Url = term
            };
            parent = null;
            loading = true;
            page = 1;
            await SearchAll(sub, 1, ++version);
            var hits = list.SelectMany(x => x.Versions ?? new[] { x }).Where(x => x.Title == term).ToList();
            Log("片帝换源检索 " + String.Join("、", hits.Select(x => Origin(x) + x.Year)) + " " + status.Text);
            var anime = hits.Single(x => x.Site == pd.Site && x.Year == "2023");
            var gy = hits.First(x => Origin(x) == "光影" && x.Year == anime.Year);
            var start = (await ReadFilm(gy)).First(x => EpisodeKey(x.Title) == EpisodeKey("2"));
            list = new List<Entry>
            {
                start
            };
            sources = new List<Source>
            {
                pd
            };
            versions = null;
            var deck = new Deck(this, start, true);
            try
            {
                await deck.Start(true, true, true);
                if (deck.Actual != PdLabel)
                    throw new IOException("未切换到片帝");
                Log("PASS 光影中断 -> 片帝，仙逆 2023 第 2 集主窗口实播");
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            sources = original;
            list = saved;
            sub = prior;
            parent = oldParent;
            versions = oldVersions;
        }
    }

    bool pdCold;
    async Task CheckPdCold()
    {
        var site = sources.Single(x => Pd(x.Site)).Site;
        var timer = Stopwatch.StartNew();
        pdCold = true;
        try
        {
            Entry early = null;
            var found = await PdPage(new Source { Site = site, Category = "catalogSearch", Url = "仙逆" }, 1, CancellationToken.None, rows =>
            {
                early = rows.FirstOrDefault(x => x.Title == "仙逆");
                Log("推荐先行返回 " + timer.ElapsedMilliseconds + "ms");
            });
            if (early == null || !found.Contains(early) || found.Select(x => x.FilmId).Distinct().Count() != found.Count || PdSaved(site, true) == null)
                throw new IOException("片帝分阶段检索或去重未通过");
            Log("PASS 片帝无缓存检索，完成 " + timer.ElapsedMilliseconds + "ms");
        }
        finally
        {
            pdCold = false;
        }
    }

    async Task CheckPianDi()
    {
        if (Environment.GetCommandLineArgs().Contains("片帝日历"))
        {
            var site = sources.Single(x => Pd(x.Site)).Site;
            var watch = Stopwatch.StartNew();
            var week = await PdLoad(site, true, CancellationToken.None);
            Log("周表 " + week.Count + " 部 " + watch.ElapsedMilliseconds + "ms 缓存 " + (PdSaved(site, true) != null));
            var today = await PdLoad(site, false, CancellationToken.None);
            var extra = week.Where(f => !today.Any(e => e.Title == f.Title)).ToList();
            Log("推荐 " + today.Count + " 周表新增 " + extra.Count + " " + String.Join("、", extra.Take(8).Select(x => x.Title)));
            if (PdSaved(site, true) == null || extra.Count == 0)
                throw new IOException("周表未完整缓存");
            ChangeTab(true);
            nav.SelectedItem = sources.Single(x => x.Site == site);
            await WaitShelf();
            SelectSection(sections.Single(x => x.Url == "week"));
            await WaitShelf();
            if (list.First().FilmId != week.First().FilmId || !HasNextPage(list, 1))
                throw new IOException("周表分类错误");
            await Task.Delay(1100);
            Capture(w, "pdweek.png");
            TurnPage(1);
            await WaitShelf();
            if (page != 2 || list.First().FilmId != week[30].FilmId)
                throw new IOException("周表翻页异常");
            Log("PASS 周表分类、翻页");
            var target = extra.First();
            watch.Restart();
            var found = await NativePage(new Source { Site = site, Category = "catalogSearch", Url = target.Title }, 1);
            var hit = found.Single(x => x.FilmId == target.FilmId);
            Log("检索 " + hit.Title + " " + watch.ElapsedMilliseconds + "ms");
            sub = new Source
            {
                Category = "all",
                Name = hit.Title,
                Url = hit.Title
            };
            parent = null;
            loading = true;
            page = 1;
            await SearchAll(sub, 1, ++version);
            if (!list.SelectMany(x => x.Versions ?? new[] { x }).Any(x => x.Site == site && x.FilmId == hit.FilmId))
                throw new IOException("周表未加入统一搜索");
            Log("PASS 周表统一搜索 " + status.Text);
            list = await ReadFilm(hit);
            Log("周表 " + hit.Title + " " + list.Count + " 集");
            await Watch(list.First(), true);
            Log("PASS 周表新增片目原窗实播");
            return;
        }

        var src = sources.Single(x => Pd(x.Site));
        if (PdPath("/player/av_../../bad") || PdPath("/player/av_hello?url=elsewhere"))
            throw new IOException("片帝地址校验失败");
        var timer = Stopwatch.StartNew();
        var data = await NativePage(new Source { Category = "catalogSearch", Site = src.Site, Url = "仙逆" }, 1);
        Log("片帝公开推荐检索 " + timer.ElapsedMilliseconds + "ms " + data.Count + " 项");
        var film = data.Single(x => x.Title == "仙逆" && x.Year == "2023");
        timer.Restart();
        list = await ReadFilm(film);
        Log("片帝 " + film.Title + " " + list.Count + " 集 " + timer.ElapsedMilliseconds + "ms");
        if (list.Count < 100 || EpisodeKey(list[1].Title) != EpisodeKey("2") || EpisodeKey(list[48].Title) != EpisodeKey("49"))
            throw new IOException("片帝分集不完整");
        if (Environment.GetCommandLineArgs().Contains("片帝分组"))
        {
            await Watch(list[48], true);
            Log("PASS 片帝跨组第 49 集原窗实播");
            return;
        }

        await Watch(list[1], true);
        Log("PASS 片帝公开片目、跨组选集、第 2 集原窗实播");
        if (Environment.GetCommandLineArgs().Contains("片帝跨组"))
        {
            await Watch(list[48], true);
            Log("PASS 片帝跨组第 49 集原窗实播");
        }
    }
}
