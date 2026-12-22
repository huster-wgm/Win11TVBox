using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.IO;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;

partial class TV
{
    const string ListenRoot = "https://tingyoufm.com", ListenKey = "tingyou";
    static readonly string[] ListenCategories =
    {
        "热门",
        "推荐",
        "连载",
        "评书"
    };
    static bool Listening(Catalog site)
    {
        return site != null && site.Key == ListenKey;
    }

    static async Task<D> ListenWait(SiteParser view, string expression, Func<bool> cancelled, string provider = "听友 FM")
    {
        for (int tick = 0; tick < 75; tick++)
        {
            if (view.closed || cancelled())
                throw new OperationCanceledException();
            var result = await view.web.ExecuteScriptAsync("(()=>{" + expression + "})()");
            if (result != "null")
            {
                var value = Json(result);
                if (value.ContainsKey("error"))
                    throw new IOException(Read(value, "error"));
                return value;
            }

            await Task.Delay(240);
        }

        throw new IOException(provider + " 响应超时，请重试。");
    }

    static async Task<D> ListenList(SiteParser view, string category, int page, string title, string credit, Func<bool> cancelled)
    {
        await view.Start(ListenRoot);
        view.web.CoreWebView2.Navigate(ListenRoot + "/listening");
        var options = new JavaScriptSerializer().Serialize(new { category, page, title, credit });
        return await ListenWait(view, "const opt=" + options + @";
   if(location.origin!=='https://tingyoufm.com')return;
   if(/^\/listening\/album\/\d+$/.test(location.pathname))return {opened:true};
   const tabs=[...document.querySelectorAll('button[aria-pressed]')];
   const tab=tabs.find(x=>x.innerText.trim()===opt.category);
   if(!tab)return;
   const rows=[...document.querySelectorAll('button.listening-album-row')];
   const fields=b=>[...b.querySelector('.listening-album-row__body').children].map(e=>e.innerText.trim());
   const first=rows.length?fields(rows[0])[0]:'';
   if(tab.getAttribute('aria-pressed')!=='true'){
    if(!rows.length||tab.dataset.requested)return;
    tab.dataset.requested='1';tab.dataset.old=first;tab.click();return;
   }
   if(!rows.length||tab.dataset.old===first)return;
   const more=document.querySelector('button.listening-home__load-more');
   if(opt.title){
    const match=rows.filter(b=>{const f=fields(b);return f[0]===opt.title&&f[1]===opt.credit});
    if(match.length>1)return {error:'同名专辑无法区分，请刷新片单'};
    if(match.length){
     if(!match[0].dataset.opened){match[0].dataset.opened='1';match[0].click()}
     return;
    }
   }
   if(rows.length<opt.page*30&&more){
    if(!more.disabled&&more.dataset.count!==String(rows.length)){
     more.dataset.count=String(rows.length);more.click()
    }
    return;
   }
   if(opt.title)return {error:'专辑列表已变更，请刷新后重试'};
   return {more:!!more,items:rows.slice((opt.page-1)*30,opt.page*30).map(b=>{
    const [name,credit,info]=fields(b);return {name,credit,info}
   })};", cancelled);
    }

    async Task<List<Entry>> ListenPage(Source src, int p)
    {
        int request = version;
        string category = src.Category == "catalog" ? "最新" : src.Url;
        var view = new SiteParser(this);
        try
        {
            var data = await ListenList(view, category, p, null, null, () => version != request);
            var result = new List<Entry>();
            if (src.Category == "catalog")
                foreach (var tab in ListenCategories)
                    result.Add(new Entry { TypeId = tab, Title = tab, Site = src.Site, Label = "分类", Detail = "听友 FM" });
            foreach (var item in Items(data, "items"))
            {
                string name = Read(item, "name"), credit = Read(item, "credit");
                if (name == "")
                    continue;
                result.Add(new Entry { Site = src.Site, FilmId = category, Title = name, Label = src.Site.Name, Detail = credit + "   ·   " + Read(item, "info"), ListenCredit = credit, ListenPageNumber = p });
            }

            src.ListenMore = Read(data, "more") == "True";
            return result;
        }
        finally
        {
            view.Close();
        }
    }

    async Task<List<Entry>> ListenEpisodes(Entry film)
    {
        int request = version, selection = playing;
        Func<bool> cancelled = () => version != request || playing != selection;
        var view = new SiteParser(this);
        try
        {
            await ListenList(view, film.FilmId, film.ListenPageNumber, film.Title, film.ListenCredit, cancelled);
            var data = await ListenWait(view, @"const title=document.querySelector('h1')?.innerText.trim();
    const id=location.pathname.match(/^\/listening\/album\/(\d+)$/)?.[1];
    const chapters=[...document.querySelectorAll('.listening-album__chapter-main')];
    const count=document.body.innerText.match(/集数[：:]\s*(\d+)/)?.[1];
    if(!id||!title||!chapters.length||!count)return;
    return {title,id,count};", cancelled);
            int count;
            if (Read(data, "title") != film.Title || !Int32.TryParse(Read(data, "count"), out count) || count < 1 || count > 50000)
                throw new IOException("听友 FM 未能确认专辑和集数");
            return Enumerable.Range(1, count).Select(n =>
            {
                int start = (n - 1) / 50 * 50 + 1;
                return new Entry
                {
                    Site = film.Site,
                    Series = film.Title,
                    Title = "第 " + n + " 集",
                    Detail = film.Title,
                    Label = start + "–" + Math.Min(count, start + 49),
                    PlayId = Read(data, "id"),
                    ListenNumber = n,
                    ListenCredit = film.ListenCredit
                };
            }).ToList();
        }
        finally
        {
            view.Close();
        }
    }

    static async Task StartListening(SiteParser view, Entry ep, Func<bool> cancelled)
    {
        if (!Regex.IsMatch(ep.PlayId, @"\A\d{1,20}\z") || ep.ListenNumber < 1)
            throw new IOException("无效章节");
        await view.Start(ListenRoot);
        var core = view.web.CoreWebView2;
        // The site's audio element may live outside the document. Keep it in the
        // same web view so repeat listens and cached chapters also work.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(@"(()=>{
    if(window!==window.top||location.origin!=='https://tingyoufm.com')return;
    const start=HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play=function(...args){
     if(this instanceof HTMLAudioElement){
      window.tvAudio=this;
      if(!this.dataset.tvObserved){
       this.dataset.tvObserved='1';
       this.addEventListener('ended',()=>{if(window.tvAudio===this)window.tvEnded=true});
      }
     }
     return start.apply(this,args);
    }
   })()");
        core.Navigate(ListenRoot + "/listening/album/" + ep.PlayId);
        await SelectListening(view, ep, cancelled);
    }

    static async Task SelectListening(SiteParser view, Entry ep, Func<bool> cancelled, bool reuse = false)
    {
        var opts = new JavaScriptSerializer().Serialize(new { title = ep.Series, n = ep.ListenNumber });
        await ListenWait(view, "const opt=" + opts + @";
    if(location.pathname!=='/listening/album/" + ep.PlayId + @"'||!document.querySelector('.listening-album__chapter-main'))return;
    if(document.querySelector('h1')?.innerText.trim()!==opt.title)return {error:'专辑名不匹配'};
    const find=()=>[...document.querySelectorAll('.listening-album__chapter-main')].find(b=>Number(b.innerText.match(/(?:^|\n)第\s*(\d+)\s*集/)?.[1])===opt.n);
    if(find())return {ready:true};
    const groups=[...document.querySelectorAll('button')].filter(x=>/^\d+-\d+$/.test(x.innerText));
    if(!groups.length){
      const picker=document.querySelector('button[aria-label=""选择章节范围""]');
      if(picker&&!picker.dataset.tvUsed){picker.dataset.tvUsed='1';picker.click()}
      return;
    }
    const range=groups.find(x=>{const [a,b]=x.innerText.split('-').map(Number);return a<=opt.n&&opt.n<=b});
    if(!range)return {error:'当前章节不在专辑内'};
    if(!range.dataset.tvUsed){range.dataset.tvUsed='1';range.click()}", cancelled);
        var ok = await view.web.ExecuteScriptAsync("(()=>{const n=" + ep.ListenNumber + @";
     const button=[...document.querySelectorAll('.listening-album__chapter-main')].find(b=>Number(b.innerText.match(/(?:^|\n)第\s*(\d+)\s*集/)?.[1])===n);
     if(!button||button.disabled)return false;
     document.querySelectorAll('button[data-tv-used]').forEach(x=>delete x.dataset.tvUsed);
     window.tvEnded=false;button.click();return true})()");
        if (ok != "true")
            throw new IOException("当前章节不能播放");
        if (reuse)
        {
            for (int i = 0; i < 25; i++)
            {
                if (cancelled() || view.closed)
                    throw new OperationCanceledException();
                if (await view.web.ExecuteScriptAsync(@"(()=>{const a=window.tvAudio;
       if(!a||!a.currentSrc||a.currentSrc===window.tvPrevious||a.paused||a.readyState<2)return false;
       delete window.tvPrevious;window.tvEnded=false;return true})()") == "true")
                    return;
                await Task.Delay(120);
            }

            throw new IOException("未确认新章节，重新打开专辑");
        }
    }

    partial class Deck
    {
        SiteParser bookPlayer;
        string playingAlbum;
        int playingChapter;
        public async Task CheckChapterSwitch()
        {
            var page = bookPlayer;
            foreach (int n in new[]
            {
                52,
                50,
                51
            }

            )
            {
                await Switch(Array.FindIndex(queue, e => e.ListenNumber == n));
                if (page == null || page.closed || bookPlayer != page || playingChapter != n || queue[current].ListenNumber != n || episodes.SelectedItem != queue[current] || paused || pos <= 0 || !opened.Task.IsCompleted || opened.Task.IsFaulted)
                    throw new IOException("未在原专辑页切换到第 " + n + " 集");
                AssertEmbedded();
                Log("PASS 原专辑页切到第 " + n + " 集 " + Stamp(length));
            }

            Send("seek", length - 3, "absolute");
            await WaitFor(() => !changing && playingChapter == 52 && pos > 0 && length > 0 && !paused, 22000, "听书片尾自动连播");
            if (bookPlayer != page || page.closed || queue[current].ListenNumber != 52 || episodes.SelectedItem != queue[current] || await page.web.ExecuteScriptAsync("(" + activeChapter + ")==52") != "true")
                throw new IOException("听书自动连播页面或队列错误");
            AssertEmbedded();
            Log("PASS 听书第 51 集片尾自动连播至第 52 集，复用同一专辑页");
        }

        const string activeChapter = @"Number(document.querySelector('.is-playing .listening-album__chapter-main')?.innerText.match(/(?:^|\n)第\s*(\d+)\s*集/)?.[1]||0)";
        async Task<bool> ReuseListening(Entry ep, int run)
        {
            var view = bookPlayer;
            if (view == null || view.closed)
                return false;
            try
            {
                view.web.CoreWebView2.IsMuted = true;
                // The site can advance just before the browser fires 'ended'. Clicking that
                // chapter again would toggle pause instead of adopting the new audio.
                if (await view.web.ExecuteScriptAsync(@"(()=>{const a=window.tvAudio;
      if(!a||a.paused||a.readyState<2||(" + activeChapter + ")!==" + ep.ListenNumber + @")return false;
      window.tvEnded=false;return true})()") == "true")
                    return true;
                if (await view.web.ExecuteScriptAsync(@"(()=>{const a=window.tvAudio;
      if(!a?.currentSrc)return false;
      window.tvPrevious=a.currentSrc;a.pause();return true})()") != "true")
                    return false;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                await SelectListening(view, ep, () => closed || run != generation || timer.ElapsedMilliseconds > 4500, true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        double bookSpeed, bookVolume;
        readonly List<object[]> audioCommands = new List<object[]>();
        async Task ReadAudio(SiteParser player, int run)
        {
            var serializer = new JavaScriptSerializer();
            bool initialized = false;
            double initial = -1;
            try
            {
                while (!closed && generation == run && !player.closed)
                {
                    var commands = serializer.Serialize(audioCommands);
                    audioCommands.Clear();
                    var result = await player.web.ExecuteScriptAsync("(()=>{const cmds=" + commands + @";
      const a=window.tvAudio||document.querySelector('audio');
      if(!a)return;
      for(const [op,k,v] of cmds){
       if(op==='seek')a.currentTime=Math.max(0,Math.min(a.duration||1e7,(v==='relative'?a.currentTime:0)+k));
       if(k==='volume')a.volume=Math.min(1,v/100);
       if(k==='mute')a.muted=op==='cycle'?!a.muted:v;
       if(k==='speed')a.playbackRate=v;
       if(k==='pause'){
        const pause=op==='cycle'?!a.paused:v;
        if(pause===a.paused)continue;
        const controls=[...document.querySelectorAll('button[aria-label]')];
        const button=controls.find(b=>b.getAttribute('aria-label')===(pause?'暂停':'播放'));
        if(button)button.click();else if(pause)a.pause();else a.play().catch(e=>window.audioFailure=e.name);
       }
      }
      return {chapter:" + activeChapter + @",rate:a.playbackRate,volume:a.volume,pos:a.currentTime,length:a.duration||0,paused:a.paused,muted:a.muted,end:!!window.tvEnded,error:!!a.error}
     })()");
                    if (closed || generation != run || player.closed)
                        return;
                    if (result != "null")
                    {
                        var state = Json(result);
                        bookSpeed = Convert.ToDouble(state["rate"]);
                        bookVolume = Convert.ToDouble(state["volume"]);
                        if ((bool)state["error"])
                            throw new IOException("音频未能加载");
                        bool advanced = initialized && !changing && playingAlbum != null && current + 1 < queue.Length && queue[current + 1].PlayId == playingAlbum && queue[current + 1].ListenNumber == Convert.ToInt32(state["chapter"]) && !(bool)state["paused"] && Convert.ToDouble(state["length"]) > 0;
                        if ((bool)state["end"] || advanced)
                        {
                            player.web.CoreWebView2.IsMuted = true;
                            if (!changing && current + 1 < queue.Length)
                            {
                                current++;
                                await Next();
                            }
                            else
                            {
                                clock.Text = "播放结束";
                                if (Music(queue[current].Site))
                                    player.Close();
                            }

                            return;
                        }

                        if (!initialized)
                        {
                            initialized = true;
                            Send("set", "volume", volume.Value);
                            Send("set", "speed", rates[rate]);
                            Send("set", "mute", muted);
                        }
                        else
                            player.web.CoreWebView2.IsMuted = testingDeck;
                        pos = Convert.ToDouble(state["pos"]);
                        length = Convert.ToDouble(state["length"]);
                        paused = (bool)state["paused"];
                        muted = (bool)state["muted"];
                        play.Content = paused ? "\uE768" : "\uE769";
                        mute.Content = muted ? "\uE74F" : "\uE767";
                        if (length > 0)
                        {
                            seek.Maximum = length;
                            if (!drag)
                                seek.Value = pos;
                            clock.Text = Stamp(pos) + "  /  " + Stamp(length);
                            if (initial < 0)
                                initial = pos;
                            if (!paused && pos > initial + 0.7)
                                opened.TrySetResult(true);
                        }
                    }

                    await Task.Delay(160);
                }
            }
            catch (Exception ex)
            {
                if (!closed && generation == run && !opened.TrySetException(ex))
                    clock.Text = "音频加载失败";
            }
        }
    }

    async Task WaitForBooks()
    {
        for (int n = 0; n < 300 && loading; n++)
            await Task.Delay(100);
        if (loading || rows.Items.Count == 0 || !Listening(section.Site))
            throw new Exception("听书加载失败 " + status.Text);
    }

    async Task CheckListen(bool switchChapters = false)
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Listening(x.Site));
        await WaitForBooks();
        var first = list;
        if (!Find<Button>("next").IsEnabled)
            throw new Exception("听书翻页不可用");
        TurnPage(1);
        await WaitForBooks();
        if (page != 2 || !list.Any(x => x.FilmId != null && !first.Any(y => x.Title == y.Title)))
            throw new Exception("专辑分页异常");
        Log("有声小说 最新 " + first.Count(x => x.FilmId != null) + " 第二页 " + rows.Items.Count);
        SelectSection(sections.Single(x => x.Url == "评书"));
        await WaitForBooks();
        var books = list;
        var book = books.FirstOrDefault(x => x.Title.Contains("乱世枭雄")) ?? books.First(x => Regex.IsMatch(x.Detail, @"\d{3,}集"));
        Play(book);
        for (int n = 0; n < 400 && parent != books; n++)
            await Task.Delay(100);
        if (parent != books || list.Count < 51 || !EpisodeGrid)
            throw new Exception("评书选集失败 " + status.Text);
        Log("评书 " + books.Count + " " + book.Title + " 共 " + list.Count + " 集");
        var target = list[50];
        line = target.Label;
        Filter();
        if (rows.Items[0] != target || target.ListenNumber != 51)
            throw new Exception("跨组章节错误");
        rows.SelectedItem = target;
        Capture(w, "chapters.png");
        if (switchChapters)
        {
            var deck = new Deck(this, target, true);
            try
            {
                await deck.Start(true);
                await deck.CheckChapterSwitch();
            }
            finally
            {
                deck.Close();
            }
        }
        else
            await Watch(target, true);
        if (parent != books || rows.SelectedItem != target || Find<Canvas>("siteHost").Children.Count != 0)
            throw new Exception("听书返回或资源释放失败");
        Back();
        if (list != books)
            throw new Exception("未返回专辑列表");
        Log("PASS 听书分类、翻页、第 51 集实播和返回");
    }
}
