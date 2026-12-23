using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

partial class TV
{
    async Task<bool> VerifySources(string[] names)
    {
        await Config();
        if (names.Length == 0)
            names = sources.Where(x => x.Site != null).Select(x => x.Site.Name).Distinct().ToArray();
        bool passed = names.Length > 0;
        foreach (var request in names)
        {
            var fields = request.Split(new[] { '=' }, 2);
            string name = fields[0];
            try
            {
                if (name == "动态排序") { await CheckStartupOrder(); continue; }
                if (name == "排序实播") { await AuditStartupOrder(); continue; }
                if (name == "实测" && fields.Length == 2)
                {
                    await AuditSource(fields[1]);
                    continue;
                }

                if (name == "本地视频")
                {
                    await CheckLocalWebm();
                    continue;
                }

                if (name == "原生解码")
                {
                    await CheckNativeFrames();
                    continue;
                }

                if (name == "在线片源")
                {
                    CheckOnlineSources();
                    continue;
                }

                if (name == "单击定位")
                {
                    await CheckNativeFrames(true);
                    continue;
                }

                if (name == "连续定位")
                {
                    await CheckNativeFrames(false, true);
                    continue;
                }

                if (name == "我的云盘")
                {
                    await CheckDrive();
                    continue;
                }

                if (name == "云盘官网")
                {
                    await CheckDriveWeb();
                    continue;
                }

                if (name == "荐片换源")
                {
                    await CheckJp();
                    continue;
                }

                if (name == "荐片原生")
                {
                    await CheckJpNative();
                    continue;
                }

                if (name == "华数换源")
                {
                    await CheckWasuRoute();
                    continue;
                }

                if (name == "音乐")
                {
                    await CheckMusic();
                    continue;
                }

                if (name == "歌曲搜索")
                {
                    await CheckSongSearch();
                    continue;
                }

                if (name == "华数")
                {
                    await CheckWasu();
                    continue;
                }

                if (name == "粤迷")
                {
                    await CheckMdd();
                    continue;
                }

                if (name == "厂长保护")
                {
                    await CheckCzWeb(true);
                    continue;
                }

                if (name == "厂长回退")
                {
                    await CheckCzUnified(true);
                    continue;
                }

                if (name == "厂长官网")
                {
                    await CheckCzWeb();
                    continue;
                }

                if (name == "厂长版本")
                {
                    await CheckCzEditions();
                    continue;
                }

                if (name == "厂长聚合")
                {
                    await CheckCzUnified();
                    continue;
                }

                if (name == "厂长再搜")
                {
                    await CheckCzUnified(false, true);
                    continue;
                }

                if (name == "厂长片目")
                {
                    await CheckCz();
                    continue;
                }

                if (name == "厂长海报")
                {
                    await CheckCzImages();
                    continue;
                }

                if (name == "急救教学")
                {
                    await CheckLessons();
                    continue;
                }

                if (name == "MP4推送")
                {
                    await CheckMp4Inputs();
                    continue;
                }

                if (name == "音频推送")
                {
                    await CheckAudioPush();
                    continue;
                }

                if (name == "订阅音频")
                {
                    await CheckFeedAudio();
                    continue;
                }

                if (name == "豆瓣片单")
                {
                    await CheckDiscovery();
                    continue;
                }

                if (name == "听书检查")
                {
                    await CheckListen();
                    continue;
                }

                if (name == "听书切集")
                {
                    await CheckListen(true);
                    continue;
                }

                if (name == "网页片库")
                {
                    await CheckWebVod();
                    continue;
                }

                if (name == "巴士多线")
                {
                    await CheckDmLines();
                    continue;
                }

                if (name == "扩展接口")
                {
                    await CheckDeclared();
                    continue;
                }

                if (name == "混合接口")
                {
                    await CheckDeclared(true);
                    continue;
                }

                if (name == "命名线路")
                {
                    await CheckDeclared(true, true);
                    continue;
                }

                if (name == "插件别名")
                {
                    await CheckPluginNames();
                    continue;
                }

                if (name == "批量" || name == "接口换源")
                {
                    await CheckImport(name == "接口换源");
                    continue;
                }

                if (name == "分享直搜")
                {
                    await CheckSeedPosts(true);
                    continue;
                }

                if (name == "聚剧联搜")
                {
                    await CheckSeedCombined();
                    continue;
                }

                if (name == "聚剧频道换源")
                {
                    await CheckSeedCombined(true);
                    continue;
                }

                if (name == "聚剧片名")
                {
                    await CheckSeedTitle();
                    continue;
                }

                if (name == "资源片名")
                {
                    await CheckResourceTitle();
                    continue;
                }

                if (name == "网盘原站")
                {
                    await CheckManualSites();
                    continue;
                }

                if (name == "聚剧浏览")
                {
                    await CheckSeedShelf();
                    continue;
                }

                if (name == "网盘找片" || name == "聚剧频道")
                {
                    await CheckSeedPosts();
                    continue;
                }

                if (name == "玩偶换源" || name == "聚剧换源" || name == "玩偶在线换源" || name == "聚剧在线换源")
                {
                    await CheckSeedFailure(name.StartsWith("玩偶"), name.Contains("在线"));
                    continue;
                }

                if (name == "玩偶找片" || name == "聚剧找片")
                {
                    await CheckSeed(false, name == "玩偶找片", true);
                    continue;
                }

                if (name == "玩偶网页" || name == "玩偶实测")
                {
                    await CheckSeed(name == "玩偶实测", true);
                    continue;
                }

                if (name == "聚剧" || name == "聚剧实测")
                {
                    await CheckSeed(name == "聚剧实测");
                    continue;
                }

                if (name == "回放检索")
                {
                    await CheckReplaySearch();
                    continue;
                }

                if (name == "回放换源")
                {
                    await CheckReplaySwitch();
                    continue;
                }

                if (name == "回放备线")
                {
                    await CheckReplayLines();
                    continue;
                }

                if (name == "赛事回放" || name == "赛事回放 · 暴风")
                {
                    await CheckReplays();
                    continue;
                }

                if (name == "橘猫换源" || name == "剧迷续播")
                {
                    await CheckGimyRoute(name == "剧迷续播");
                    continue;
                }

                if (name == "短剧分集")
                {
                    await CheckShortSeries();
                    continue;
                }

                if (name == "短剧换源")
                {
                    await CheckShortSwitch();
                    continue;
                }

                if (name == "短剧续播")
                {
                    await CheckShortSwitch(true);
                    continue;
                }

                if (name == "短剧片库")
                {
                    await CheckShortDrama();
                    continue;
                }

                if (name == "多线片库" || name == "风云首播")
                {
                    await CheckFyLines(name == "风云首播");
                    continue;
                }

                if (name == "热门短视频")
                {
                    await CheckClips();
                    continue;
                }

                if (name == "短视频跨页")
                {
                    await CheckClipPage();
                    continue;
                }

                if (name == "哔哩直播换线")
                {
                    await CheckNativeRoom(BiliLive, true);
                    continue;
                }

                if (name == "虎牙原生")
                {
                    await CheckNativeRoom(Huya);
                    continue;
                }

                if (name == "哔哩直播直连")
                {
                    await CheckNativeRoom(BiliLive, true, true);
                    continue;
                }

                if (name == "哔哩直播原生" || name == "赛事原生" || name == "斗鱼原生")
                {
                    await CheckNativeRoom(name == "赛事原生" ? BallLabel : name == "斗鱼原生" ? Douyu : BiliLive);
                    continue;
                }

                if (name == "赛事开播")
                {
                    await CheckBall(false, true);
                    continue;
                }

                if (name == "组件异常")
                {
                    await CheckRejectedPackage();
                    continue;
                }

                if (name == "兼容组件")
                {
                    await CheckPackage();
                    continue;
                }

                if (name == "吃瓜换场")
                {
                    await CheckGzSwitch();
                    continue;
                }

                if (name == "吃瓜队名")
                {
                    await CheckGzNames();
                    continue;
                }

                if (name == "吃瓜播放")
                {
                    await CheckGzPage(true);
                    continue;
                }

                if (name == "吃瓜赛程")
                {
                    await CheckGzPage();
                    continue;
                }

                if (name == "赛事信号" || name == "吃瓜信号")
                {
                    await CheckSignals(name == "吃瓜信号");
                    continue;
                }

                if (name == "吃瓜缓存")
                {
                    await CheckGzCache();
                    continue;
                }

                if (name == "吃瓜复用")
                {
                    await CheckGzReuse();
                    continue;
                }

                if (name == "吃瓜同场")
                {
                    await CheckLiveGz();
                    continue;
                }

                if (name == "赛事日程")
                {
                    await CheckSchedule();
                    continue;
                }

                if (name == "体育直播" || name == "赛事换线")
                {
                    await CheckBall(name == "赛事换线");
                    continue;
                }

                if (name == "片帝公开接口")
                {
                    var site = sources.Single(x => Pd(x.Site)).Site;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var match = await PdPublicTitle(site, "仙逆", "", System.Threading.CancellationToken.None);
                    if (match == null || match.Title != "仙逆" || !PdPath(match.FilmId))
                        throw new Exception("片帝公开周表未匹配仙逆");
                    if (await PdPublicTitle(site, "仙逆", "1901", System.Threading.CancellationToken.None) != null)
                        throw new Exception("片帝公开周表年份检查失败");
                    Log("PASS 片帝 C# 公开周表及年份核对 " + timer.ElapsedMilliseconds + "ms");
                    continue;
                }

                if (name == "片帝冷启")
                {
                    await CheckPdCold();
                    continue;
                }

                if (name == "片帝原生")
                {
                    await CheckPdNative();
                    continue;
                }

                if (name == "片帝换源")
                {
                    await CheckPdRoute();
                    continue;
                }

                if (name == "片帝日历" || name == "片帝探测" || name == "片帝跨组" || name == "片帝分组")
                {
                    await CheckPianDi();
                    continue;
                }

                if (name == "文采换源")
                {
                    await CheckWcRoute();
                    continue;
                }

                if (name == "文采网页")
                {
                    await CheckWencai();
                    continue;
                }

                if (name == "剧迷首季")
                {
                    await CheckGimySeason();
                    continue;
                }

                if (name == "剧迷合并")
                {
                    await CheckGimyCards();
                    continue;
                }

                if (name == "橘猫多线")
                {
                    await CheckGimy();
                    continue;
                }

                if (name == "瓜子换源")
                {
                    await CheckGzRoute();
                    continue;
                }

                if (name == "热播双线")
                {
                    await CheckRebo();
                    continue;
                }

                if (name == "搜索测速")
                {
                    ChangeTab(true);
                    recent.Clear();
                    parent = null;
                    page = 1;
                    loading = true;
                    list = new List<Entry>();
                    sub = new Source
                    {
                        Category = "all",
                        Name = "吞噬星空",
                        Url = "吞噬星空"
                    };
                    var watch = Stopwatch.StartNew();
                    var pending = SearchAll(sub, 1, ++version);
                    while (!pending.IsCompleted && list.Count == 0)
                        await Task.WhenAny(pending, Task.Delay(20));
                    Log("全源首批 " + watch.ElapsedMilliseconds + "ms " + list.Count + " 项");
                    await pending;
                    Log("全源结束 " + watch.ElapsedMilliseconds + "ms " + list.Count + " 项 " + sub.SearchSummary);
                    if (list.Count == 0)
                        throw new System.IO.IOException("未返回搜索结果");
                    continue;
                }

                if (name == "瓜子连搜")
                {
                    await CheckGzSearches();
                    continue;
                }

                if (name == "瓜子网页")
                {
                    await CheckGz();
                    continue;
                }

                if (name == "搜索范围")
                {
                    await CheckScope();
                    continue;
                }

                if (name == "片库分类")
                {
                    await CheckFeedCategories();
                    continue;
                }

                if (name == "片库海报")
                {
                    await CheckFeedHome();
                    continue;
                }

                if (name == "片库繁忙")
                {
                    await CheckBusyFeed();
                    continue;
                }

                if (name == "直播搜索")
                {
                    await CheckChannelSearch();
                    continue;
                }

                if (name == "直播刷新")
                {
                    await CheckStationRefresh();
                    continue;
                }

                if (name == "频道合并")
                {
                    await CheckStationShelf();
                    continue;
                }

                if (name == "主播搜索")
                {
                    await CheckRoomSearch();
                    continue;
                }

                if (name == "直播列表" || name == "YY轮播")
                {
                    await CheckPlaylists(name == "YY轮播");
                    continue;
                }

                if (name == "虎牙轮播直连" || name == "斗鱼轮播直连" || name == "YY轮播直连")
                {
                    await CheckRelayFlv(name == "YY轮播直连" ? "YY轮播" : name.Substring(0, 2) + "一起看");
                    continue;
                }

                if (name == "直播换源" && fields.Length == 1)
                {
                    await CheckStations();
                    continue;
                }

                if (name == "原生直播")
                {
                    await CheckStations(true);
                    continue;
                }

                if (name == "糯米目录")
                {
                    await CheckNmMap();
                    continue;
                }

                if (name == "糯米筛选")
                {
                    await CheckNmFilters();
                    continue;
                }

                if (name == "糯米重载")
                {
                    await CheckNmStored();
                    continue;
                }

                if (name == "网盘预览" || name == "夸克预览")
                {
                    await CheckSharePreview(name == "夸克预览");
                    continue;
                }

                if (name == "糯米片单")
                {
                    await CheckNuomiIndex();
                    continue;
                }

                if (name == "检索翻页")
                {
                    await CheckSearchPages();
                    continue;
                }

                if (name == "T4多线")
                {
                    await CheckT4();
                    continue;
                }

                if (name == "点播入口")
                {
                    await CheckFeedGateway();
                    continue;
                }

                if (name == "多线推送")
                {
                    await CheckT4Push();
                    continue;
                }

                if (name == "片库请求头")
                {
                    await CheckFeedHeaders();
                    continue;
                }

                if (name == "播放请求")
                {
                    await CheckPlaybackHeaders();
                    continue;
                }

                if (name == "媒体错误")
                {
                    await CheckMediaErrors();
                    continue;
                }

                if (name == "补充片库")
                {
                    await CheckSupplements();
                    continue;
                }

                if (name == "配置备用")
                {
                    await CheckMirrors();
                    continue;
                }

                if (name == "配置缓存")
                {
                    await CheckCachedConfig();
                    continue;
                }

                if (name == "配置")
                {
                    await CheckSettings();
                    continue;
                }

                if (name == "导航")
                {
                    await CheckNavigation();
                    continue;
                }

                if (name == "糯米换源")
                {
                    await CheckNuomi();
                    continue;
                }

                if (name == "糯米原生")
                {
                    await CheckNuomiNative();
                    continue;
                }

                if (name == "网页换源" || name == "插件换源")
                {
                    await CheckPair(true);
                    continue;
                }

                if (name == "双向换源")
                {
                    await CheckPair();
                    continue;
                }

                if (name == "韩迷检索" || name == "韩迷电影")
                {
                    await CheckHjSearch(name == "韩迷电影");
                    continue;
                }

                if (name == "弹幕导入")
                {
                    await CheckImportedComments();
                    continue;
                }

                if (name == "哔哩原生")
                {
                    await CheckComments(true);
                    continue;
                }

                if (name == "弹幕")
                {
                    await CheckComments();
                    continue;
                }

                if (name == "专题筛选")
                {
                    await CheckBiliOptions();
                    continue;
                }

                if (name == "兔小贝")
                {
                    await CheckRabbit();
                    continue;
                }

                if (name == "哔哩专题")
                {
                    await CheckBiliTopics();
                    continue;
                }

                if (name == "官方片库")
                {
                    await CheckOfficialSearch();
                    continue;
                }

                if (name == "专题缓存")
                {
                    await CheckTopicCache();
                    continue;
                }

                if (name == "哔哩合集")
                {
                    await CheckBiliCollection();
                    continue;
                }

                if (name == "哔哩备线")
                {
                    await CheckBiliBackup();
                    continue;
                }

                if (name == "停滞换源")
                {
                    await CheckStall();
                    continue;
                }

                if (name == "分批检索")
                {
                    await CheckLateResults();
                    continue;
                }

                if (name == "同集预检")
                {
                    await CheckWarmPlayback();
                    continue;
                }

                if (name == "并行换源")
                {
                    await CheckProbes();
                    continue;
                }

                if (name == "电影换源")
                {
                    await CheckMovieSwitch();
                    continue;
                }

                if (name == "片剧隔离")
                {
                    await CheckWorkTypes();
                    continue;
                }

                if (name == "聚合")
                {
                    await CheckRoutes();
                    continue;
                }

                if (name == "全源耗时")
                {
                    await CheckSearchTiming();
                    continue;
                }

                if (name == "立播")
                {
                    await CheckLibPlayer();
                    continue;
                }

                if (name == "立播补集MPV")
                {
                    if (!HasMpv)
                        throw new Exception("需要 libmpv");
                    await CheckLibPlayer(false, true);
                    continue;
                }

                if (name == "立播原生")
                {
                    await CheckLibPlayer(true);
                    continue;
                }

                if (name == "立播换源" || name == "立播补集")
                {
                    await CheckLibSwitch(name == "立播补集");
                    continue;
                }

                if (name == "立播缓存")
                {
                    await CheckLibCache();
                    continue;
                }

                if (name == "立播网盘")
                {
                    await CheckLibShares();
                    continue;
                }

                if (name == "资源翻页")
                {
                    await CheckSixPages();
                    continue;
                }

                if (name == "新6V")
                {
                    await CheckSix();
                    continue;
                }

                if (name == "盘搜协议" || name == "ZPan")
                {
                    await CheckZPan(name == "ZPan");
                    continue;
                }

                if (name == "盘搜换源" || name == "盘搜在线换源")
                {
                    await CheckPanSwitch(name == "盘搜在线换源");
                    continue;
                }

                if (name == "优汐")
                {
                    await CheckManualShare();
                    continue;
                }

                if (name == "玩偶原生")
                {
                    await CheckPublicWogg();
                    continue;
                }

                if (name == "玩偶")
                {
                    await CheckWogg();
                    continue;
                }

                if (name == "网盘分类")
                {
                    await CheckMacShelf();
                    continue;
                }

                if (name == "网盘分类播放")
                {
                    await CheckMacShelf(true);
                    continue;
                }

                if (name == "抠搜")
                {
                    await CheckMacShares();
                    continue;
                }

                if (name == "网盘")
                {
                    await CheckCloud();
                    continue;
                }

                if (name == "原窗返回")
                {
                    await VerifyEmbeddedReturn();
                    continue;
                }

                if (name == "插件片单")
                {
                    await CheckPlaylistPush(true, true);
                    continue;
                }

                if (name == "片单换线")
                {
                    await CheckPlaylistPush(true);
                    continue;
                }

                if (name == "多片推送")
                {
                    await CheckPlaylistPush(true, true, true);
                    continue;
                }

                if (name == "片单推送")
                {
                    await CheckPlaylistPush();
                    continue;
                }

                if (name == "分集推送")
                {
                    await CheckBiliInput();
                    continue;
                }

                if (name == "推送")
                {
                    await CheckPhone();
                    continue;
                }

                if (name == "直链")
                {
                    if (AddressEntry("file:///c:/windows", false) != null || AddressEntry("http://localhost/a", false) != null || AddressEntry("https://example.org/a?token=abc", false).Title != "example.org")
                        throw new Exception("直链校验失败");
                    var dialogTest = CheckAddressDialog();
                    Find<System.Windows.Controls.Button>("openUrl").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    await dialogTest;
                    list = await Load(sources.First(x => x.Category == null), 1);
                    await Watch(AddressEntry(list.First().Url, true), true);
                    Log("PASS 打开直播链接");
                    continue;
                }

                if (name == "直播间导航")
                {
                    await CheckRoomNavigation();
                    continue;
                }

                if (name == AllLive || name == Huya || name == Douyu)
                {
                    await CheckRooms(name);
                    continue;
                }

                if (name == "直播" || name == "直播换源")
                {
                    if (fields.Length == 2)
                    {
                        var channel = fields[1].Split(new[] { '/' }, 2);
                        if (channel.Length != 2)
                            throw new Exception("请指定列表名/频道名");
                        var feed = sources.First(x => x.Category == null && x.Room == null && x.Caption == channel[0]);
                        list = await Load(feed, 1);
                        var station = list.First(x => x.Title == channel[1]);
                        Log(feed.Caption + " " + station.Title + " 声明 Referer " + (station.Referer != null ? "是" : "否"));
                        var deck = new Deck(this, station, true);
                        try
                        {
                            await deck.Start(true, name == "直播换源");
                        }
                        finally
                        {
                            deck.Close();
                        }
                    }
                    else
                    {
                        list = await Load(sources.First(x => x.Category == null), 1);
                        await Watch(list.First(), true);
                    }

                    continue;
                }

                var src = sources.First(x => x.Site != null && x.Site.Name == name);
                Log(name + " Windows C#");
                if (fields.Length == 2)
                {
                    var timer = Stopwatch.StartNew();
                    var hits = await NativePage(new Source { Site = src.Site, Category = "catalogSearch", Url = fields[1] }, 1);
                    Log(name + " 搜索 " + timer.ElapsedMilliseconds + "ms");
                    timer.Restart();
                    var selected = hits.FirstOrDefault(x => Canon(x.Title) == Canon(fields[1])) ?? hits.FirstOrDefault();
                    if (selected == null)
                        throw new Exception("未检索到影片");
                    list = await ReadFilm(selected);
                    Log("分集 " + timer.ElapsedMilliseconds + "ms");
                    Log(name + " 搜索 " + hits.Count + " 项   " + selected.Title + "  分集 " + list.Count);
                    bool ok = false;
                    foreach (var item in list.GroupBy(x => x.Label).Select(x => x.First()).Take(4))
                    {
                        try
                        {
                            await Watch(item, true);
                            ok = true;
                            Log("PASS " + name + " " + selected.Title + " " + item.Title + " " + item.Label);
                        }
                        catch (Exception err)
                        {
                            Log(name + " " + item.Label + " " + err.Message);
                        }
                    }

                    if (!ok)
                        throw new Exception("没有通过实播的线路");
                    continue;
                }

                var home = await NativePage(src, 1);
                var films = home.Where(x => x.FilmId != null).ToList();
                Log(name + " categories=" + home.Count(x => x.TypeId != null) + " recommendations=" + films.Count);
                if (films.Count == 0 && home.Count > 0)
                    films = await NativePage(new Source { Site = src.Site, Category = "catalogCategory", Url = home[0].TypeId }, 1);
                if (films.Count == 0)
                    films = await NativePage(new Source { Site = src.Site, Category = "catalogSearch", Url = "信号" }, 1);
                var film = films.First();
                list = await NativeEpisodes(film);
                Log(name + " " + film.Title + " items=" + list.Count);
                var ep = list.First();
                await Watch(ep, true);
                Log("PASS " + name + " " + film.Title + " " + ep.Title);
            }
            catch (Exception ex)
            {
                passed = false;
                Log("FAIL " + name + " " + ex.Message);
            }
        }

        return passed;
    }
}
