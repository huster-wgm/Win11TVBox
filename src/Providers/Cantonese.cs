using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

partial class TV
{
    const string MddRoot = "https://www.mddcloud.com.cn";
    const string MddHint = "埋堆堆官网试看   ·   搜索覆盖精选、电视剧和综艺在列的片目，播放范围由原站决定";
    static bool IsMdd(Catalog site)
    {
        return site != null && site.Key == "mdd-preview";
    }

    static readonly Dictionary<string, string> mddTabs = new Dictionary<string, string>
    {
        {
            "/",
            "精选"
        },
        {
            "/tab/820fb1eaf0f411e78c9a246e967656d2",
            "电视剧"
        },
        {
            "/tab/ff8080816775403b01677d06c9e00d36",
            "综艺"
        }
    };
    static async Task<List<Entry>> MddListing(Catalog site, string path, CancellationToken stop = default(CancellationToken))
    {
        if (!mddTabs.ContainsKey(path))
            throw new IOException("未知的粤迷分类");
        Tuple<DateTime, List<Entry>> cached;
        if (site.WebCache.TryGetValue(path, out cached) && cached.Item1 > DateTime.UtcNow)
            return cached.Item2;
        var html = Encoding.UTF8.GetString(await Get(MddRoot + path, desktop, stop));
        var films = new List<Entry>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a title=""([^""]{1,180})""[^>]*href=""/video/([a-f0-9]{32})\.html[^""]*""[^>]*>(.*?)</a>", RegexOptions.Singleline))
        {
            string id = m.Groups[2].Value, inner = m.Groups[3].Value;
            if (!inner.Contains("data-src=") || !seen.Add(id))
                continue;
            var title = RoomText(m.Groups[1].Value);
            var score = Regex.Match(title, @"\s+([0-9]\.[0-9])$");
            if (score.Success)
                title = title.Substring(0, score.Index);
            var cover = WebAttr(inner, "data-src");
            if (!Regex.IsMatch(cover, @"^https?://(?:qiniufile\.mddcloud\.com\.cn/prod/image|(?:live|test)-1254361794\.file\.myqcloud\.com/images)/[\w%./-]+\.(?:png|jpe?g)$", RegexOptions.IgnoreCase))
                cover = null;
            else
                cover = "https://" + new Uri(cover).Host + new Uri(cover).AbsolutePath;
            var status = RoomText(Regex.Match(inner, @"<span[^>]*>([^<]{1,30})</span>").Groups[1].Value);
            films.Add(new Entry { Site = site, FilmId = id, Title = title, Label = site.Name, Image = cover, Detail = "官网试看   " + status + (score.Success ? "   " + score.Groups[1].Value + " 分" : "") });
        }

        if (films.Count == 0)
            throw new IOException("埋堆堆未返回片目");
        site.WebCache[path] = Tuple.Create(DateTime.UtcNow.AddMinutes(10), films);
        return films;
    }

    static async Task<List<Entry>> MddPage(Source src, int p, CancellationToken stop = default(CancellationToken))
    {
        if (p != 1 && src.Category == "catalogSearch")
            return new List<Entry>();
        if (src.Category == "catalogSearch")
        {
            var pages = await Task.WhenAll(mddTabs.Keys.Select(async path =>
            {
                try
                {
                    return await MddListing(src.Site, path, stop);
                }
                catch (Exception)
                {
                    stop.ThrowIfCancellationRequested();
                    return null;
                }
            }));
            if (pages.All(x => x == null))
                throw new IOException("粤迷片目暂不可用");
            var term = Canon(src.Url);
            return pages.Where(x => x != null).SelectMany(x => x).Where(x => Canon(x.Title).Contains(term)).GroupBy(x => x.FilmId).Select(g => g.First().CopyWebRow()).ToList();
        }

        bool home = src.Category == "catalog";
        var all = await MddListing(src.Site, home ? "/" : src.Url, stop);
        src.MoreMdd = p * PosterCount < all.Count;
        var result = all.Skip((p - 1) * PosterCount).Take(PosterCount).ToList();
        if (home)
            foreach (var tab in mddTabs.Where(x => x.Key != "/"))
                result.Add(new Entry { Site = src.Site, TypeId = tab.Key, Title = tab.Value, Label = "分类", Detail = "官网试看" });
        return result;
    }

    static async Task<List<Entry>> MddEpisodes(Entry film)
    {
        if (!Regex.IsMatch(film.FilmId, @"\A[a-f0-9]{32}\z"))
            throw new IOException("片目编号无效");
        var path = "/video/" + film.FilmId + ".html";
        var html = Encoding.UTF8.GetString(await Get(MddRoot + path, desktop));
        var title = RoomText(Regex.Match(html, @"<title>([^<]+?)第\d*集-埋堆堆").Groups[1].Value);
        var numbers = Regex.Matches(html, Regex.Escape(path) + @"\?num=(\d{1,5})</li>").Cast<Match>().Select(m => Int32.Parse(m.Groups[1].Value)).Where(n => n > 0).Distinct().OrderBy(n => n);
        var result = numbers.Select(n => new Entry { Site = film.Site, Series = title == "" ? film.Title : title, Title = "第" + n + "集", Label = "官网试看", PlayId = path + "?num=" + n, Detail = "埋堆堆 · 试看范围以官网为准" }).ToList();
        if (result.Count == 0)
            throw new IOException("官网暂未列出可选分集");
        return result;
    }

    const string SystemOrigin = "about:blank";
    partial class Deck
    {
        SiteParser preview;
        readonly List<object[]> previewCommands = new List<object[]>();
        async Task StartPreview(Entry ep, int run, bool allowReuse = true)
        {
            bool wasu = Wasu(ep.Site), gz = Gz(ep.Site), wc = Wencai(ep.Site), pd = Pd(ep.Site);
            if (pd)
            {
                if (ep.PlayId == null || ep.PlayId.Split('#').Length != 2 || !PdPath(ep.PlayId.Split('#')[0]) || !Regex.IsMatch(ep.PlayId, @"#[0-9]{1,4}\z"))
                    throw new IOException("无效片帝分集");
            }
            else if (wc)
            {
                if (!Regex.IsMatch(ep.PlayId, @"\A/vod/play/[0-9]{1,11}/sid/[0-9]{1,12}\z"))
                    throw new IOException("无效文采分集地址");
            }
            else if (gz)
            {
                if (!Regex.IsMatch(ep.PlayId, @"\A/videoDetail/[0-9]{1,12}(?:\?episode=[1-9][0-9]{0,4})?\z"))
                    throw new IOException("无效瓜子地址");
            }
            else if (wasu)
            {
                if (ep.OfficialSeconds <= 0 || !Regex.IsMatch(ep.PlayId, @"\A/(?:teleplay-detail/96[23]/\d+/\d+|movie-detail/961/\d+)\z"))
                    throw new IOException("无效华数地址");
            }
            else if (!Regex.IsMatch(ep.PlayId, @"\A/video/[a-f0-9]{32}\.html\?num=[0-9]{1,5}\z"))
                throw new IOException("无效试看地址");
            var host = Get<Grid>("mediaHost");
            Get<System.Windows.Forms.Integration.WindowsFormsHost>("surface").Visibility = Visibility.Collapsed;
            var reused = gz && allowReuse ? await tv.TakeGzDetail(ep, host, () => closed || generation != run) : null;
            if (closed || generation != run)
            {
                if (reused != null)
                    reused.Close();
                return;
            }

            var player = preview = reused ?? new SiteParser(tv, host);
            var origin = pd ? PdRoot : wc ? WcRoot : gz ? GzRoot : wasu ? WasuRoot : MddRoot;
            if (reused == null)
                await player.Start(origin);
            else if (testingDeck)
                Log("瓜子复用详情页 " + ep.Title);
            if (closed || generation != run)
                return;
            Get<TextBlock>("sourceName").Text = pd ? "片帝  ·  官网播放" : wc ? "文采  ·  官网播放" : gz ? "瓜子  ·  官网播放" : wasu ? "花生  ·  华数 TV 官网" : "粤迷  ·  官网试看";
            opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (reused == null)
                player.web.CoreWebView2.Navigate(origin + (pd ? "/" : ep.PlayId));
            var ready = opened.Task;
            var monitor = ReadPreview(player, run, ep);
            await Task.WhenAny(ready, monitor, Task.Delay(reused == null ? 18000 : 8000));
            if (closed || generation != run)
                return;
            if (reused != null && ready.Status != TaskStatus.RanToCompletion)
            {
                Stop();
                await StartPreview(ep, ++generation, false);
                return;
            }

            if (!ready.IsCompleted && pd && testingDeck)
            {
                var diag = player.web.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('.art-video-player video');return [location.pathname.startsWith('/player/'),document.querySelector('[data-directory-episode].movie-button-primary')?.title,document.querySelector('[data-directory-episode]')?.title,v?.readyState,v?.currentTime,v?.paused,v?.error?.code]})()");
                if (await Task.WhenAny(diag, Task.Delay(1000)) == diag)
                    Log("片帝加载状态 " + await diag);
            }

            if (!ready.IsCompleted)
                throw new IOException(pd ? "片帝官网未能播放所选分集" : wc ? "文采官网未能播放所选分集" : gz ? "瓜子官网未能播放所选分集" : wasu ? "华数官网未能播放所选分集" : "埋堆堆未开放此集试看或加载超时");
            await ready;
            if (reused != null)
                tv.gzDetailPlays++;
            if (testingDeck)
            {
                if (!player.web.IsVisible || Window.GetWindow(player.web) != win || player.web.ActualWidth < 240)
                    throw new Exception("官网播放器未嵌入");
                if (pd && ep.Title != "正片")
                {
                    var active = await player.web.ExecuteScriptAsync(@"(()=>{const a=document.querySelector('[data-directory-episode].movie-button-primary');return a?.title||a?.innerText.trim()||'';})()");
                    var title = new JavaScriptSerializer().Deserialize<string>(active);
                    if (title != ep.Title)
                        throw new IOException("片帝当前选集不匹配");
                    Log("PASS 片帝播放器选集标记 " + title);
                }

                var bounds = await player.web.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('#mddMainVideo video, #videoPlay video, .art-video-player video, .xgplayer video'),r=v.getBoundingClientRect();return [innerWidth,innerHeight,r.x,r.y,r.width,r.height,v.videoWidth,v.videoHeight,document.body.innerText.includes('试看中'),v.currentSrc.startsWith('https:')?'https':v.currentSrc.startsWith('blob:')?'blob':'other',!!v.mediaKeys];})()");
                if ((wc || pd) && await player.web.ExecuteScriptAsync(@"(()=>{const r=document.querySelector('.art-video-player video,.xgplayer video').getBoundingClientRect();return Math.abs(r.x)<2&&Math.abs(r.y)<2&&Math.abs(r.width-innerWidth)<2&&Math.abs(r.height-innerHeight)<2})()") != "true")
                    throw new IOException("官网画面未铺满 " + bounds);
                Log((pd ? "片帝" : wc ? "文采" : gz ? "瓜子" : wasu ? "华数" : "粤迷") + "可视区域 " + bounds);
            }
        }

        bool simulatePreviewStall;
        TaskCompletionSource<string> blockedPreview;
        int missingSamples, blockedSamples;
        async Task ReadPreview(SiteParser player, int run, Entry ep)
        {
            watch.Reset();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Task pendingRecovery = null;
            bool wasu = Wasu(ep.Site), gz = Gz(ep.Site), wc = Wencai(ep.Site), pd = Pd(ep.Site);
            var serializer = new JavaScriptSerializer
            {
                MaxJsonLength = 5000000
            };
            string selectEpisode = pd ? PdSelect(ep) : "";
            bool started = false, waitingForVideo = false;
            double? firstPosition = null;
            try
            {
                while (!closed && generation == run && !player.closed)
                {
                    var cmds = serializer.Serialize(previewCommands);
                    previewCommands.Clear();
                    // Keep one script in flight. A stalled renderer must not stop the native playback clock.
                    var read = testingDeck && blockedPreview != null ? (missingSamples < 25 ? Task.FromResult("null") : blockedPreview.Task) : player.web.ExecuteScriptAsync(@"(()=>{
      const path=" + serializer.Serialize(pd ? ep.PlayId.Split('#')[0] : wasu || gz || wc ? ep.PlayId : "") + @";
      const pd=path.startsWith('/player/');
      " + selectEpisode + @"
      const gz=path.startsWith('/videoDetail/'),wc=path.startsWith('/vod/play/');
      if(path&&location.pathname!==path.split('?')[0])return location.href==='about:blank'?null:{moved:true};
      if(gz&&path.includes('?')){
       const selected=document.querySelector('.episode.select .episode-label');
       if(!selected)return null;
       if(Number(selected.textContent)!==Number(path.split('=')[1]))return {moved:true};
      }
      const v=document.querySelector(pd?'.art-video-player video':gz||wc?'.xgplayer video':path?'#videoPlay video':'#mddMainVideo video');
      if(!v)return;
      if(gz&&window.tvPrior&&v.currentSrc===window.tvPrior)return null;
      const panel=pd?v.closest('.art-video-player'):gz||wc?v.closest('.xgplayer'):path?v.parentElement.parentElement.parentElement:v.closest('.player-left');
      if(!panel)return;
      if(!panel.dataset.fitted){
       Object.assign(panel.style,{position:'fixed',inset:'0',width:'100vw',height:'100vh',zIndex:100});
       if(gz||wc||pd){
        panel.style.setProperty('height','100vh','important');
        panel.style.setProperty('width','100vw','important');
        panel.style.setProperty('position','fixed','important');
        panel.style.setProperty('padding','0','important');
       }
       if(wc||pd){
        // A transformed page wrapper otherwise anchors the fixed player below the site header.
        for(let a=panel.parentElement;a;a=a.parentElement){
         const s=a.style;
         for(const key of ['transform','translate','scale','rotate','filter','backdrop-filter','perspective','contain','clip-path'])
          s.setProperty(key,'none','important');
         s.setProperty('will-change','auto','important');
         s.setProperty('overflow','visible','important');
         s.setProperty('container-type','normal','important');
        }
        panel.style.setProperty('margin','0','important');
       }
       document.documentElement.style.overflow='hidden';
       panel.dataset.fitted='1';
      }
      if(wc&&!v.dataset.attached)v.dataset.attached=Date.now();
      if(wc&&v.paused&&!v.dataset.requested&&Date.now()-Number(v.dataset.attached)>1100){
       const start=panel.querySelector('xg-start,.xgplayer-start');
       if(start){v.dataset.requested='1';start.click();}
      }
      if(path&&v.readyState>=2&&!v.dataset.started){
       v.dataset.started='1';if(v.paused)v.play().catch(()=>{});
      }
      for(const [op,k,val] of " + cmds + @"){
       if(op==='seek'&&v.seekable.length)v.currentTime=Math.max(0,Math.min(v.duration,(val==='relative'?v.currentTime:0)+k));
       if(k==='pause'){
        if(op==='cycle'?!v.paused:val)v.pause();else v.play().catch(()=>{});
       }
       if(k==='speed')v.playbackRate=val;
       if(k==='volume')v.volume=Math.min(1,val/100);
       if(k==='mute')v.muted=op==='cycle'?!v.muted:val;
      }
      return {pos:v.currentTime,length:v.duration||0,paused:v.paused,muted:v.muted,width:v.videoWidth,height:v.videoHeight,end:v.ended,error:!!v.error,fit:panel.clientWidth>=innerWidth-2}
     })()");
                    while (!read.IsCompleted)
                    {
                        if (await Task.WhenAny(read, Task.Delay(400)) == read)
                            break;
                        if (closed || generation != run || player.closed)
                            return;
                        if (testingDeck && blockedPreview != null)
                            blockedSamples++;
                        pendingRecovery = CheckStallSample(pendingRecovery, run, timer.ElapsedMilliseconds, testingDeck && simulatePreviewStall);
                    }

                    var result = await read;
                    if (closed || generation != run || player.closed)
                        return;
                    if (result == "null")
                    {
                        if (testingDeck && blockedPreview != null)
                            missingSamples++;
                    }
                    else
                    {
                        var state = Json(result);
                        if (state.ContainsKey("moved"))
                        {
                            if (!started)
                            {
                                await Task.Delay(180);
                                continue;
                            }

                            player.web.CoreWebView2.IsMuted = true;
                            if (length <= 0 || length - pos > 3)
                                throw new IOException("官网已离开当前分集");
                            if (!changing && current + 1 < queue.Length)
                            {
                                current++;
                                await Next();
                            }
                            else
                            {
                                player.Close();
                                clock.Text = "播放结束";
                            }

                            return;
                        }

                        // Wencai briefly reports an empty media element before its player attaches the stream.
                        if ((wc || pd) && !started && Convert.ToInt32(state["width"]) == 0)
                        {
                            await Task.Delay(180);
                            continue;
                        }

                        if ((bool)state["error"])
                            throw new IOException("官网未能播放该集");
                        bool differentVideo = wasu && Math.Abs(Convert.ToDouble(state["length"]) - ep.OfficialSeconds) > 5;
                        if (differentVideo || started && !live && Convert.ToDouble(state["length"]) <= 0 && !(bool)state["end"])
                        {
                            // Keep the last usable position for same-episode recovery while the media element reloads.
                            if (differentVideo)
                            {
                                player.web.CoreWebView2.IsMuted = true;
                                waitingForVideo = true;
                            }

                            pendingRecovery = CheckStallSample(pendingRecovery, run, timer.ElapsedMilliseconds, testingDeck && simulatePreviewStall);
                            await Task.Delay(180);
                            continue;
                        }

                        if (!started || waitingForVideo)
                        {
                            started = true;
                            waitingForVideo = false;
                            Send("set", "volume", volume.Value);
                            Send("set", "mute", muted);
                            Send("set", "speed", rates[rate]);
                            player.web.CoreWebView2.IsMuted = testingDeck;
                        }

                        if (!testingDeck || !simulatePreviewStall)
                            pos = Convert.ToDouble(state["pos"]);
                        length = Convert.ToDouble(state["length"]);
                        width = Convert.ToInt32(state["width"]);
                        height = Convert.ToInt32(state["height"]);
                        paused = (bool)state["paused"];
                        muted = (bool)state["muted"];
                        play.Content = paused ? "\uE768" : "\uE769";
                        mute.Content = muted ? "\uE74F" : "\uE767";
                        if (live && (bool)state["end"])
                            throw new IOException("直播已结束");
                        if ((bool)state["end"])
                        {
                            player.web.CoreWebView2.IsMuted = true;
                            if ((gz || wasu || wc || pd) && !changing && current + 1 < queue.Length)
                            {
                                current++;
                                await Next();
                            }
                            else if (!changing && autoClipPage && nextClipPage > 0)
                                await AdvanceClipPage();
                            else
                            {
                                clock.Text = gz || wasu || wc || pd ? "播放结束" : "试看结束";
                                if (gz || wasu || wc || pd)
                                    player.Close();
                            }

                            return;
                        }

                        if (live)
                        {
                            resolution.Text = width + " × " + height;
                            if (pos > .5 && width > 0 && !paused && (bool)state["fit"])
                                opened.TrySetResult(true);
                        }
                        else if (length > 0)
                        {
                            seek.Maximum = length;
                            if (!drag)
                                seek.Value = pos;
                            clock.Text = Stamp(pos) + " / " + Stamp(length);
                            resolution.Text = width + " × " + height;
                            if ((audioOnly || width > 0) && !paused && !firstPosition.HasValue)
                                firstPosition = pos;
                            if (pos > firstPosition + .5 && (audioOnly || width > 0) && !paused && (bool)state["fit"])
                                opened.TrySetResult(true);
                        }
                    }

                    pendingRecovery = CheckStallSample(pendingRecovery, run, timer.ElapsedMilliseconds, testingDeck && simulatePreviewStall);
                    await Task.Delay(180);
                }
            }
            catch (Exception ex)
            {
                if (generation != run || closed)
                    return;
                if (opened.TrySetException(ex))
                    return;
                player.Close();
                clock.Text = "播放中断";
            }

            if ((gz || wasu || wc || pd) && !changing && !closed && generation == run)
                await Recover(testingDeck && simulatePreviewStall);
        }

        public async Task VerifyWebStall(bool missing, bool moved)
        {
            if (!testingDeck || preview == null || !CanRecover() || pos < 20 || paused)
                throw new IOException("官网停滞测试起点错误");
            var first = queue[current];
            double before = pos;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            if (missing)
                blockedPreview = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            simulatePreviewStall = true;
            try
            {
                if (moved)
                {
                    if (current + 1 >= queue.Length || !Gz(first.Site))
                        throw new IOException("未提供后续分集");
                    // A same-document path change exercises the real page monitor without loading another site.
                    await preview.web.ExecuteScriptAsync("history.replaceState(null,'','/')");
                }

                await WaitFor(() => changing || recoveries > 0, moved ? 5000 : 30000, "官网停滞检测");
                if (!moved && timer.ElapsedMilliseconds < 21500)
                    throw new IOException("官网过早换源");
                if (missing && (missingSamples < 25 || blockedSamples < 25))
                    throw new IOException("未覆盖视频元素丢失和网页无响应");
                Log("PASS 官网模拟" + (moved ? "中途离开分集" : missing ? "视频元素丢失及网页无响应" : "进度停滞") + " " + timer.ElapsedMilliseconds + "ms 后触发换源");
                await WaitFor(() => !changing && engine != null && preview == null && Math.Abs(pos - before) < 3, 40000, "官网换至原生播放并恢复进度");
                if (!MatchEpisode(first, queue[current]))
                    throw new IOException("切换到了其他分集");
                double resumed = pos;
                await WaitFor(() => pos > resumed + .8, 6500, "换源后继续播放");
                AssertEmbedded();
                Log("PASS " + Origin(first) + " -> " + Actual + " " + first.Title + " " + Stamp(before) + " -> " + Stamp(pos));
            }
            finally
            {
                simulatePreviewStall = false;
                if (blockedPreview != null)
                {
                    blockedPreview.TrySetResult("null");
                    blockedPreview = null;
                }
            }
        }
    }

    async Task CheckMdd()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(s => IsMdd(s.Site));
        await WaitShelf();
        if (sections.Count != 3 || !section.MoreMdd)
            throw new Exception("粤迷首页分类错误");
        var first = list.First();
        TurnPage(1);
        await WaitShelf();
        if (list.Contains(first) || page != 2)
            throw new Exception("粤迷翻页错误");
        SelectSection(sections.Single(s => s.Section == "电视剧"));
        await WaitShelf();
        await Task.Delay(1500);
        Capture(w, "mdd.png");
        if (Providers("粤有诗意", false).Any(s => IsMdd(s.Site)))
            throw new Exception("试看误入换源");
        query.Text = "粤有诗意";
        Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitShelf();
        var film = list.First(x => IsMdd(x.Site) && x.Title.Contains("粤有诗意"));
        if (film.Versions != null || !film.Detail.Contains("试看"))
            throw new Exception("试看未单独标明");
        var previous = list;
        Play(film);
        for (int i = 0; i < 220 && parent == null; i++)
            await Task.Delay(100);
        if (parent == null || !EpisodeGrid)
            throw new Exception("粤迷无法打开选集");
        Log("粤迷 " + list.First().Series + " " + list.Count + " 集");
        await Watch(list.First(), true);
        Back();
        if (activeDeck != null || list != previous || sub == null || sub.Url != "粤有诗意")
            throw new Exception("粤迷未返回搜索结果");
        Log("PASS 粤迷分类翻页、统一搜索、选集、主窗口官网试看及返回");
    }
}
