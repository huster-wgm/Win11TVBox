using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Input;
using System.Reflection;
using D=System.Collections.Generic.Dictionary<string,object>;

public class Entry : System.ComponentModel.INotifyPropertyChanged {
 public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
 internal Entry CopyWebRow(){var row=(Entry)MemberwiseClone();row.PropertyChanged=null;return row;}
 internal void AddPoster(Entry full){
  if(Image==null)Image=full.Image;
  if(String.IsNullOrEmpty(Year))Year=full.Year;
  if(NativeRow==null)NativeRow=full.NativeRow;
  if(!String.IsNullOrWhiteSpace(full.Detail))Detail=full.Detail;
  var notify=PropertyChanged;
  if(notify!=null)foreach(string field in new[]{"Image","Detail","PosterDetail"})
   notify(this,new System.ComponentModel.PropertyChangedEventArgs(field));
 }
 public string Title{get;set;} public string Detail{get;set;} public string Label{get;set;} public string Image{get;set;}
 internal object EpisodeSet;
 public string QueueText{get{return EpisodeSet==null?Title:Title+"   ·   "+Label;}}
 internal Source PlaylistSource;
 internal string ChannelSource,ChannelInfo,CategoryParent;
 public string LineDetail{get{return ChannelInfo??Detail;}}
 internal D[] FeedFilters;
 internal Entry IndexMatch;
 internal Entry[] IndexOptions;
 internal int IndexCount;
 public string ShelfAction{get{return IndexMatch==null&&IndexOptions==null&&IndexCount==0?"\uE721":"\uE8FD";}}
 internal string RelayUrl,SharePath,Referer;
 internal int LastPage; // Zero means this provider did not report a page count.
 public bool RabbitVideo{get;internal set;}
 public string VideoProvider{get{return RabbitVideo?"兔小贝":"B 站";}}
 public string ChannelCaption{get{return ChannelInfo!=null?ChannelInfo:ChannelSource!=null?ChannelSource+" · "+ChannelGroup:RelayUrl==null?ChannelGroup:ChannelGroup+" · "+Room+" "+Id;}}
 internal D[] BiliFilters;
 internal DateTime MatchStart;
 internal bool Upcoming,GzTeams;
 internal DateTime SignalChecked;
 string signalNote;
 internal void ReportSignal(string text){
  signalNote=text;SignalChecked=DateTime.UtcNow;
  var notify=PropertyChanged;
  if(notify!=null){
   notify(this,new System.ComponentModel.PropertyChangedEventArgs("MatchState"));
   notify(this,new System.ComponentModel.PropertyChangedEventArgs("MatchColor"));
  }
 }
 public string MatchColor{get{return signalNote==null?"#9ACDEB":signalNote.EndsWith("清单正常")?"#76DEB1":"#E9BB83";}}
 public string MatchState{get{return Upcoming?"待开赛":signalNote??(Room=="吃瓜"?"已开赛":"直播中");}}
 public string MatchSeparator{get{return Room=="吃瓜"&&!GzTeams?"北京时间":"VS";}}
 public string HomeTeam{get;set;} public string AwayTeam{get;set;}
 public string ChannelGroup{get;set;} public string Number{get;set;}
 public string Mark{get{
  var name=Title.Trim();
  var cctv=Regex.Match(name,@"(?i)^CCTV[- ]?(\d+\+?)");
  if(cctv.Success)return "CCTV "+cctv.Groups[1].Value;
  return new System.Globalization.StringInfo(name).LengthInTextElements>2?new System.Globalization.StringInfo(name).SubstringByTextElements(0,2):name;
 }}
 public string Tint{get{
  var colors=new[]{"#86C7FF","#93E3CA","#ECB578","#BFAAFF","#FF98A6","#7EDDE6"};
  return colors[Mark.Sum(c=>(int)c)%colors.Length];
 }}
 internal bool ShortForm;
 public System.Collections.Generic.Dictionary<string,object> NativeRow;
 internal bool AmbiguousFeedTitle,FeedSound;
 public Task<System.Collections.Generic.Dictionary<string,object>> OtherFeed;
 public Entry[] Versions,PanShares;
 internal Task<List<Entry>> ShareRequest;
 public string ListenCredit;
 public int OfficialSeconds;
 public int ListenPageNumber,ListenNumber;
 public string Year="",Series="";
 public string Room;
 public bool DirectInput,LiveInput;
 internal Entry[] DirectParts,DirectRoutes,DirectTitles;
 internal string ReplayDate,ReplayProvider,ReplayAlternate;
 internal int DirectTitleIndex;
 public string ShareLink,IndexId;
 internal string LibDiskPage;
 public string LibWebsitePath{
  get{
   if(LibDiskPage!=null)return LibDiskPage;
   if(LibPath!=null&&LibPath.StartsWith("/detail/"))return LibPath;
   var item=Versions==null?null:Versions.FirstOrDefault(e=>e.LibPath!=null&&e.LibPath.StartsWith("/detail/"));
   return item==null?null:item.LibPath;
  }
 }
 public Visibility LibWebsiteVisibility{get{return TV.IncludeCloudSources&&LibDiskPage==null&&LibWebsitePath!=null?Visibility.Visible:Visibility.Collapsed;}}
 internal string DriveHome;
 public bool IsIndexCard{get{return IndexId!=null;}}
 internal sealed class IndexPicture{
  public string Url;
  public readonly System.Windows.Media.ImageBrush Brush=new System.Windows.Media.ImageBrush{Stretch=System.Windows.Media.Stretch.UniformToFill};
 }
 internal IndexPicture Picture;
 public System.Windows.Media.ImageBrush IndexArt{get{return Picture==null?null:Picture.Brush;}}
 public bool IsBiliCollection{get;set;}
 internal string SeedQuery;
 internal bool WoggWeb;
 public Visibility PreviewVisibility{get{return TV.CanPreviewShare(ShareLink)?Visibility.Visible:Visibility.Collapsed;}}
 internal string SeedTitle;
 internal string ShareTitle;
 public Visibility SeedFindVisibility{get{return SeedTitle==null?Visibility.Collapsed:Visibility.Visible;}}
 public string SeedFindTip{get{return "使用「"+SeedTitle+"」检索点播源，不打开网盘";}}
 internal string LocalFile,FolderPath;
 public bool Single;
 internal string WorkType;
 public string PosterDetail{get{
  return WorkType==null||FilmId==null||(Detail??"").Contains(WorkType)?Detail:WorkType+"  ·  "+Detail;
 }}
 public Catalog Site; public string FilmId,TypeId,PlayId,LibPath,Url,Id,UA,Keyword,Season,BV,EP,Cid,Part; public string ActionText{get{return Site!=null&&Site.Key=="1ting"?(FilmId!=null?"查看曲目  ›":"▶  试听"):Site!=null&&Site.Key=="mdd-preview"?(FilmId!=null?"试看选集  ›":"▶  试看"):FolderPath!=null?"打开  ›":Site!=null&&Site.Key==TV.DiscoveryKey?"全源搜索  ›":ShareLink!=null?"复制链接":Site!=null&&Site.Cloud&&FilmId!=null?"查看资源":FilmId!=null?"选集  ›":TypeId!=null||Keyword!=null?"浏览  ›":(LibPath!=null&&LibPath.StartsWith("/detail/"))||Season!=null||(BV!=null&&Cid==null)?"选集  ›":"▶  播放";}}
}
public class Catalog {
 internal string LineGroup,ShortType;
 internal DateTime FeedRetry;
 internal bool FeedTimedOut;
 internal Queue<Tuple<DateTime,List<Entry>>> FeedHistory;
 internal readonly Dictionary<string,Tuple<DateTime,List<Entry>>> WebCache=new Dictionary<string,Tuple<DateTime,List<Entry>>>();
 public string Key, Name, Api, Format;
 internal string PlaybackUrl;
 public bool Searchable=true, Changeable=true, Cloud;
 public string PanRoot,PanTerm,DiskType;
 internal bool Wogg,ClassicSearch;
 internal TV.MacPaging SharePaging;
 internal Catalog[] WoggMirrors;
 internal Catalog WoggActive;
 internal DateTime NuomiRetry,NuomiMapUntil;
 internal List<Entry> NuomiMap,NuomiPages;
 internal string Agent,Referer;
 internal TV.SixCache SixSearch;
 public DateTime PanUntil;
 public List<Entry> PanHits;
}
class Source {
 internal TV.SeedPages SeedCache;
 internal Catalog PanAlternative;
 internal string CategoryParent;
 internal D[] FeedFilters;
 internal readonly Dictionary<string,string> FilterChoice=new Dictionary<string,string>();
 internal bool InlineChannels;
 internal int RelayTimeoutMs;
 internal DateTime ChannelsUntil,NextStationRefresh;
 internal List<Entry> Channels;
 internal D TopicData;
 internal bool RefreshTopic;
 internal D[] BiliFilters;
 internal Entry SearchPick;
 internal string SearchSummary;
 internal bool Searching;
 internal List<Entry> IndexVideos;
 internal Entry IndexSelected;
 internal double IndexOffset;
 internal bool MoreBili,DriveSearch;
 internal readonly Dictionary<string,string> BiliChoice=new Dictionary<string,string>();
 public bool ListenMore,MoreLessons,MoreMdd,MoreShares,MoreWasu;
 public string Room,RoomQuery;public int RoomGroup;public bool MoreRooms,RoomSearch;
 public bool RefreshSchedule;
 internal Task<string> BallScheduleRead;
 internal DateTime BallScheduleUntil;
 public string ScheduleNote;
 public Catalog Site; public string Name,Url,UA,Category,Section,Referer;
 internal string ReplayTerm;
 public string Caption{get{return ReplayTerm!=null?Section+"  ·  "+ReplayTerm:Site!=null?(Site.ShortType!=null?Name:Site.LineGroup??Site.Name):Name.Replace("直播   ","").Replace("   ·   ","  ·  ");}}
 public override string ToString(){return Name;}
}
partial class TV {
 static string root=AppDomain.CurrentDomain.BaseDirectory;
 const string mobile="Mozilla/5.0 (iPhone; CPU iPhone OS 16_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1";
 const string home="https://www.tuxiaobei.com";
 static HttpClient http=new HttpClient(new HttpClientHandler{UseProxy=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate}){Timeout=TimeSpan.FromSeconds(16),MaxResponseContentBufferSize=8000000};
 static async Task<byte[]> Get(string url,string ua=mobile,System.Threading.CancellationToken stop=default(System.Threading.CancellationToken),string referer=null){
  using(var req=new HttpRequestMessage(HttpMethod.Get,url)){
   if(!req.Headers.UserAgent.TryParseAdd(ua))req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
   if(url.StartsWith(LiveApi))req.Headers.Referrer=new Uri("https://live.bilibili.com/");
   else if(referer!=null)req.Headers.Referrer=new Uri(referer);
   using(var res=await http.SendAsync(req,stop)){res.EnsureSuccessStatusCode();return await res.Content.ReadAsByteArrayAsync();}
  }
 }
 static D Json(string s){return new JavaScriptSerializer{MaxJsonLength=8000000}.Deserialize<D>(s);}
 static string Read(D d,string k,string def=""){return d.ContainsKey(k)?Convert.ToString(d[k]):def;}
 static string Direct(string s){return Regex.Replace(s,@"^https?://(?:gh-proxy\.org|ghproxy\.net)/(?:https://)?raw\.githubusercontent\.com/","https://raw.githubusercontent.com/");}
 static bool RestrictedIpV4(byte[] b){
  return b[0]==0||b[0]==127||b[0]==169&&b[1]==254||b[0]>=224;
 }
 static bool PrivateIpV4(byte[] b){
  return b[0]==10||b[0]==172&&b[1]>=16&&b[1]<=31||b[0]==192&&b[1]==168||b[0]==100&&b[1]>=64&&b[1]<=127;
 }
 static byte[] MappedIpV4(IPAddress ip){
  if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)return ip.GetAddressBytes();
  if(ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetworkV6)return null;
  var b=ip.GetAddressBytes();
  for(int i=0;i<10;i++)if(b[i]!=0)return null;
  if(b[10]!=255||b[11]!=255)return null;
  return new[]{b[12],b[13],b[14],b[15]};
 }
 static bool NonLocalUri(Uri u){
  if(u.IsLoopback)return false;
  IPAddress ip;
  if(!IPAddress.TryParse(u.DnsSafeHost,out ip))return true;
  var v4=MappedIpV4(ip);
  if(v4!=null)return !RestrictedIpV4(v4);
  return !ip.Equals(IPAddress.IPv6Any)&&!ip.Equals(IPAddress.IPv6None)&&!ip.IsIPv6LinkLocal&&!ip.IsIPv6Multicast&&!ip.IsIPv6SiteLocal;
 }
 static bool PrivateHost(Uri u){
  string host=u.IdnHost.TrimEnd('.');
  if(Regex.IsMatch(host,@"(?:^|\.)(?:local|localhost|internal|lan|invalid)$",RegexOptions.IgnoreCase))return true;
  IPAddress ip;
  if(!IPAddress.TryParse(u.DnsSafeHost,out ip))return !host.Contains(".");
  var v4=MappedIpV4(ip);
  if(v4!=null)return RestrictedIpV4(v4)||PrivateIpV4(v4);
  var b=ip.GetAddressBytes();
  return !NonLocalUri(u)||(b[0]&0xfe)==0xfc;
 }
 static bool ValidFeedUrl(string address,string link){
  if(String.IsNullOrEmpty(link)||!Media(link))return false;
  var uri=new Uri(link);
  if(uri.Fragment!=""||Regex.IsMatch(uri.AbsolutePath,@"\.(js|jar|exe|dll|apk)$",RegexOptions.IgnoreCase))return false;
  Uri origin;
  bool allowLan=Uri.TryCreate(address,UriKind.Absolute,out origin)&&PrivateHost(origin);
  return allowLan||!PrivateHost(uri);
 }
 static bool Media(string s){
  Uri u;return Uri.TryCreate(s,UriKind.Absolute,out u)&&(u.Scheme=="http"||u.Scheme=="https")&&NonLocalUri(u)&&u.UserInfo==""&&!Regex.IsMatch(s,@"[\s""\\\x00-\x1f]");
 }
 List<Source> sources=new List<Source>();
 async Task Config(bool force=false){
  string key=FileKey(configUrl);
  string json=LastConfig(configUrl);
  var obj=await LoadConfig(json,force,()=>FetchConfig(configUrl));
  if(!force&&json!=null&&CachedText(key,30)==null)RenewConfig(configUrl);
  var sites=Items(obj,"sites").Select(PluginSite).ToList();
  sources.Clear();
  sources.AddRange(LiveSources(configUrl,obj));
  foreach(var item in sites.Where(x=>RoomRule(x)!=null).GroupBy(RoomRule).Select(g=>g.First())){
   string name=RoomRule(item);
   sources.Add(new Source{Name="直播   "+name,Room=name,RoomSearch=name!=BallLabel&&name!=AllLive&&AllowsSearch(item)});
  }
  if(ConfigName(configUrl)=="饭太硬"&&sites.Any(GzSite)&&PluginPackage.Available)
   sources.Add(new Source{Name="直播   "+LiveGzLabel,Room=LiveGzLabel});
  if(ConfigName(configUrl)=="饭太硬"&&sites.Any(BallAlternative)&&!sources.Any(x=>x.Room==BallLabel))
   sources.Add(new Source{Name="直播   "+BallLabel+" · 替代",Room=BallLabel});
  var rabbit=sites.FirstOrDefault(IsRabbit);
  if(rabbit!=null){
   // Interpret only the category fields in this provider's rule. Never run remote scripts.
   string names="儿歌&故事&国学&启蒙",ids="2&3&4&25";
   try{
    string ruleKey="rabbit-"+key+".txt";
    var rule=force?null:CachedText(ruleKey,1440);
    if(rule==null){
     var ruleUrl=AbsoluteUrl(configUrl,Read(rabbit,"ext"));if(ruleUrl!="")FetchCategories(Direct(ruleUrl),ruleKey);rule="";
    }
    var n=Regex.Match(rule,@"class_name:\s*'([^']+)'");var i=Regex.Match(rule,@"class_url:\s*'([\d&]+)'");
    if(n.Success&&i.Success&&n.Groups[1].Value.Split('&').Length==i.Groups[1].Value.Split('&').Length){names=n.Groups[1].Value;ids=i.Groups[1].Value;}
   }catch(HttpRequestException){}catch(TaskCanceledException){}
   int k=0;foreach(string id in ids.Split('&'))sources.Add(new Source{Name="兔小贝",Section=names.Split('&')[k++],Category=id});
  }
  var plan=Scan(configUrl,sites,null,IncludeCloudSources);
  AddSupplements(plan,SavedSupplements(configUrl));
  indexAvailable=plan.Indexes>0;hasSeed=plan.Seed;hasWoggWeb=plan.WoggWeb;ReadScope(plan);
  if(rabbit!=null)suggestedScope[RabbitKey]=!AllowsSearch(rabbit)?0:1;
  AddVod(sites,force);AddLib(sites);AddCatalogs(plan);Find<Button>("scope").IsEnabled=true;if(sources.Count==0)throw new Exception("没有找到已适配的来源");
 }
 static string[] priority={"bp-resource-dfl.bestv.cn","live.gstv.com.cn","livessws.hnntv.cn","live.vtibet.cn","srs.iyb983.cn"};
 static int Rank(Entry e){
  if(e.Url.StartsWith("https://cdn.jsdelivr.net/gh/feiyang666999/testvideo/",StringComparison.Ordinal))return 20;
  var u=new Uri(e.Url);int n=Array.IndexOf(priority,u.Host);return n>=0&&u.Scheme=="https"?n:10;}
 static IEnumerable<Source> LiveSources(string address,D config){
  foreach(var live in Items(config,"lives")){
   var headers=new PlaybackHeaders();headers.Fields(live);
   var src=new Source{Name="直播   "+Read(live,"name","频道"),UA=headers.Agent,Referer=headers.Referer};
   int seconds;
   if(int.TryParse(Read(live,"timeout"),out seconds)&&seconds>0&&seconds<=60)src.RelayTimeoutMs=seconds*1000;
   int n=0;
   var seen=new HashSet<string>();
   var entries=new List<Entry>();
   foreach(var channel in Items(live,"channels").Take(10000)){
    string title=Read(channel,"name").Trim(),group=Read(channel,"group",Read(live,"group",src.Caption));
    if(title.Length==0||title.Length>150||Regex.IsMatch(title+group,@"[\x00-\x1f]"))continue;
    var options=headers.Copy();options.Fields(channel);
    object value;
    var urls=channel.TryGetValue("urls",out value)&&!(value is string)?value as System.Collections.IEnumerable:null;
    var paths=urls==null?new[]{Read(channel,"url",value as string??"")}:urls.OfType<string>().Take(64);
    var logo=Read(channel,"logo");
    foreach(var raw in paths){
     if(entries.Count>=10000||++n>20000)break;
     AddChannel(src,entries,seen,title,group,Media(logo)?logo:null,options,raw);
    }
    if(entries.Count>=10000||n>20000)break;
   }
   if(entries.Count>0){
    src.InlineChannels=true;src.Channels=NumberChannels(entries);
    yield return src;
   }else{
    src.Url=Direct(AbsoluteUrl(address,Read(live,"url")));
    if(Media(src.Url))yield return src;
   }
  }
 }
 static void AddChannel(Source src,List<Entry> result,HashSet<string> seen,string title,string group,string logo,PlaybackHeaders headers,string raw){
  var route=headers.Copy();
  string url=route.MediaPath(raw.Split('$')[0]);
  if(group=="列表更新时间"||!Media(url)||!seen.Add(url+"\n"+route.Agent+"\n"+route.Referer))return;
  var item=new Entry{Title=title,Label="LIVE",PlaylistSource=src,Image=logo,ChannelGroup=group==""?"其他":group,Detail=group+"   ·   "+new Uri(url).Host,Url=url,UA=route.Agent,Referer=route.Referer};
  IdentifyRelay(item);
  result.Add(item);
 }
 static List<Entry> Playlist(string text,Source src){
  var result=new List<Entry>();string group="",title="",logo=null;
  var defaults=new PlaybackHeaders{Agent=src.UA,Referer=src.Referer};
  var headers=defaults.Copy();
  var seen=new HashSet<string>();
  foreach(var line in text.Split('\n')){
   string s=line.Trim().TrimStart('\uFEFF');
   if(s.StartsWith("#EXTINF")){
    var pic=Regex.Match(s,"tvg-logo=\\\"(https://[^\\\"]+)").Groups[1].Value;
    logo=Media(pic)?pic:null;
    int split=-1;bool quoted=false;
    for(int i=8;i<s.Length;i++){
     if(s[i]=='"')quoted=!quoted;
     if(!quoted&&s[i]==','){split=i;break;}
    }
    title=split<0?"":s.Substring(split+1).Trim();group=Regex.Match(s,"group-title=\"([^\"]+)").Groups[1].Value;
    headers=defaults.Copy();headers.Attributes(split<0?s:s.Substring(0,split));continue;
   }
   if(s.StartsWith("#EXTVLCOPT:",StringComparison.OrdinalIgnoreCase)){
    headers.Pair(s.Substring(11));continue;
   }
   if(s.StartsWith("#")||s=="")continue;
   int comma=s.IndexOf(',');
   if(comma>0&&!s.StartsWith("http")){title=s.Substring(0,comma);s=s.Substring(comma+1).Trim();logo=null;if(s=="#genre#"){group=title;continue;}}
   foreach(var raw in s.Split('#'))AddChannel(src,result,seen,title,group,logo,headers,raw);
   headers=defaults.Copy();
  }
  return NumberChannels(result);
 }
 static List<Entry> NumberChannels(List<Entry> result){
  var sorted=result.OrderBy(Rank).ToList();
  for(int i=0;i<sorted.Count;i++)sorted[i].Number=(i+1).ToString("D3");
  return sorted;
 }
 async Task<List<Entry>> Load(Source src,int p){
  if(src.Category=="catalogReplay"||src.Category==MusicQuery){
   using(var batch=new System.Threading.CancellationTokenSource(12000)){
    subscriptionSearch=batch;
    try{return src.Category==MusicQuery?await SongPage(src,p,batch.Token):await ReplayPage(src,p,batch.Token);}
    finally{if(subscriptionSearch==batch)subscriptionSearch=null;}
   }
  }
  if(src.Category=="clips")return await ClipPage(src,p);
  if(src.Category=="lesson")return await LessonPage(src,p);
  if(src.Category=="discover")return await DiscoverPage(src,p);
  if(src.Room!=null)return await RoomPage(src,p);
  if(src.Category=="catalogCategory"&&src.Site!=null&&src.Site.Key=="糯米"){
   var films=await NativePage(src,p);
   if(films.Count>0)await RememberNmPage(src.Site,films);
   return films;
  }
  if(src.Category!=null&&src.Category.StartsWith("catalog"))return await NativePage(src,p);
  if(src.Category=="lib"&&src.Url=="0"&&p>1)return new List<Entry>();
  if(src.Category=="lib"||src.Category=="libquery")return await LibPage(LibAddress(src,p));
  if(src.Category=="pg"||src.Category=="bv"||src.Category=="search")return await Catalog(src,p);
  if(src.Category==null){
   using(var batch=new System.Threading.CancellationTokenSource(12000)){
    subscriptionSearch=batch;
    try{return await ReadChannels(src,null,batch.Token);}
    catch(OperationCanceledException){throw new System.IO.IOException("直播列表读取超时，请重新加载。");}
    finally{if(subscriptionSearch==batch)subscriptionSearch=null;}
   }
  }
  return await RabbitPage(src,p);
 }
 static async Task<string> Resolve(Entry e){
  if(e.Id==null)return e.Url;
  var html=Encoding.UTF8.GetString(await Get(home+"/play/"+Uri.EscapeDataString(e.Id)));
  var url=WebUtility.HtmlDecode(Regex.Match(html,"video-src=\"([^\"]+)").Groups[1].Value);
  if(!Media(url))throw new Exception("该节目没有可用的视频地址");
  return url;
 }
 Window w;ListBox nav,rows; TextBox query; TextBlock status; int page=1,version,playing;List<Entry> list=new List<Entry>();
 T Find<T>(string n)where T:class{return (T)w.FindName(n);}
 bool bypassHome;

 async Task Refresh(bool force=false){
  CancelSignals();
  ClearGzSearch();ClearGzDetail();
  w.Title=ConfigName(configUrl)+"  ·  WinTVBox";Find<Button>("settings").IsEnabled=false;Find<Button>("scope").IsEnabled=false;
  ClearChannelSearch();ResetIndex();recent.Clear();bypassHome=force;
  ++version;if(subscriptionSearch!=null)subscriptionSearch.Cancel();
  loading=true;sub=null;parent=null;nav.ItemsSource=null;list=new List<Entry>();Filter();Find<Button>("reload").IsEnabled=false;status.Text="正在读取片源配置…";
  try{await Config(force);if(force)ResetLibPages();ChangeTab(true);}
  catch(Exception ex){loading=false;status.Text="配置加载失败，请重试。"+ex.Message;Filter();}
  finally{Find<Button>("reload").IsEnabled=true;Find<Button>("settings").IsEnabled=true;}
 }
 async void ShowList(int p,bool refreshCategory=false,bool ballLanding=false){
  CancelSignals();
  if(gzNames!=null)gzNames.Cancel();
  CloseTopicPanel();
  ClearChannelSearch();
  int id=++version;
  if(subscriptionSearch!=null)subscriptionSearch.Cancel();
  var src=sub??section;if(src==null)return;
  if(sub==null)sectionPage=p;
  channelGroup=null;livePage=0;loading=true;page=p;list=new List<Entry>();query.Clear();Filter();
  Find<TextBlock>("heading").Text=IsLive?"直播  ·  "+src.Caption:InMusicQuery?"歌曲  ·  "+src.Url:src.Caption;
  Adjust();
  Find<TextBlock>("page").Text="第 "+p+" 页";Find<Button>("prev").IsEnabled=p>1;Find<Button>("next").IsEnabled=false;
  if(InIndex){
   if(hasCz&&src.IndexVideos==null){
    // A fresh query inside the index has no film page to inherit from the other tab.
    src.IndexVideos=new List<Entry>();
    await Task.WhenAll(SearchAll(src,1,id),SearchIndex(src,id));
   }else await SearchIndex(src,id);
   return;
  }
  if(hasCz&&src.Category=="all"&&src.Section==null)StartIndex(src.Url);
  else if(indexCancel!=null)ResetIndex();
  if(InDrive){await ShowDrive(id);return;}
  if(InDriveSearch){await SearchDrive(src,id);return;}
  if(src.Category==MacBrowse){await LoadMacShelf(src,p,id);return;}
  if(InSeedShelf||src.Category=="all"&&src.Section==SeedPosts){await SearchSeed(src,p,id);return;}
  if(src.Category=="all"&&ManualMode(src.Section)){await SearchManual(src,p,id);return;}
  if(src.Category=="all"){await SearchAll(src,p,id);return;}
  if(src.Category=="search"){await ShowBiliVideos(src,p,id);return;}
  bool homePage=src.Category=="catalog";
  var categoryKey=CategoryKey(src,p);
  if(categoryKey!=null&&!bypassHome){
   bool fresh;
   var snapshot=CachedHome(src.Site,categoryKey,out fresh);
   if(snapshot!=null){
    loading=false;list=snapshot;Find<Button>("next").IsEnabled=HasNextPage(list,p);
    bool refresh=refreshCategory||!fresh;
    status.Text=refresh?"本地分类片单   ·   正在后台更新":"本地分类片单   ·   点击当前分类刷新";
    Filter();
    if(refresh)await UpdateHome(src,id,p,categoryKey);
    return;
   }
  }
  if(homePage&&p==1&&!bypassHome&&!Pd(src.Site)&&!Music(src.Site)&&!Listening(src.Site)&&!IsMdd(src.Site)&&!Wasu(src.Site)){
   bool fresh;
   var snapshot=CachedHome(src.Site,null,out fresh);
   if(snapshot!=null){
    loading=false;list=snapshot;ReadSections(src);
    Find<Button>("next").IsEnabled=HasNextPage(list,p);
    if(fresh){status.Text="本地片单   ·   点击「刷新片源」可立即更新";Filter();return;}
    status.Text="本地片单   ·   正在后台更新";Filter();
    await UpdateHome(src,id);return;
   }
  }
  bypassHome=false;
  status.Text=Music(src.Site)?"正在读取一听音乐网…":IsDiscovery(src.Site)?"正在读取豆瓣片单…":Listening(src.Site)?"正在读取听友 FM 专辑…":OnCatalog?"正在读取"+src.Site.Name+"，可直接搜索片名…":"正在获取列表…";
  try{
   var data=MacHome(src)?await LoadFeedHome(src,p,id):await Load(src,p);
   if(version!=id||data==null)return;
   if(ballLanding&&src.Room==BallLabel&&src.RoomGroup==0&&data.Count==0&&src.BallScheduleRead!=null&&src.BallScheduleRead.Status==TaskStatus.RanToCompletion)
    data=UpcomingOnEntry(src,src.BallScheduleRead.Result,DateTime.UtcNow.AddHours(8));
   loading=false;list=data;
   if(categoryKey!=null)RememberHome(src.Site,data,categoryKey);
   if(homePage&&p==1){ReadSections(src);if(!Pd(src.Site)&&!Music(src.Site)&&!Listening(src.Site)&&!IsMdd(src.Site)&&!Wasu(src.Site))RememberHome(src.Site,data);}Find<Button>("next").IsEnabled=Wasu(src.Site)?src.MoreWasu:IsMdd(src.Site)?src.MoreMdd:Lessons(src.Site)?src.MoreLessons:Listening(src.Site)?src.ListenMore:IsDiscovery(src.Site)?data.Count>=PosterCount:HasNextPage(data,p);
   status.Text=InMusicQuery?(data.Count==0?"一听音乐网没有找到匹配的歌曲":"一听音乐网   ·   单击歌曲试听，输入关键词筛选本页，回车重新搜索"):src.Site!=null&&src.Site.LineGroup!=null?src.Site.Name+"   ·   "+(src.Site.LineGroup==FyLabel?"风云替代线路，按片名和年份匹配换源":"多线片库"):Clips(src.Site)?"B 站热门短视频   ·   爱刷替代   ·   三分钟以内，点击直接播放":Replay(src.Site)?ReplayHint(src,data.Count):Lessons(src.Site)?(src.Url==GuideRoot?GuideHint:LessonHint):IsDiscovery(src.Site)?(data.Count==0?"此分类没有更多影片":ShelfHint):src.Room==LiveGzLabel?GzHint(src,data.Count):src.Room==BallLabel?BallHint(src.RoomGroup,data.Count):InRooms?(data.Count==0?"未找到直播间，试试其他分类或关键词。":src.RoomSearch?"单击进入直播间   ·   右上角搜索主播   ·   Esc 返回":"单击进入直播间   ·   右上角筛选本页主播或标题"):OnCatalog?(data.Count==0?sub!=null?"当前没有更多结果，请更换关键词或返回。":src.Site.Name+" 暂无推荐，可在右上角搜索片名。":CatalogHint(src.Site)):OnLib?(data.Count==0?"立播没有找到更多内容。":"立播   ·   点击片名选择在线分集。"):InRabbit?"兔小贝   ·   单击播放，按当前列表连播。可在搜索范围中设置是否参与全源搜索。":src.Category=="pg"?"哔哩哔哩官方片库   ·   点击选集，部分节目需要会员或有地区限制。":src.Category=="bv"?"B 站分类   ·   点击查看对应的 B 站视频。":data.Count==0?"暂无内容，请换一个来源或返回上一页。":"单击播放   ·   空格暂停   ·   F 全屏   ·   Esc 返回";Filter();
  }catch(Exception ex){if(version==id){loading=false;status.Text="列表加载失败。"+ex.Message;Filter();}}
 }
 async void Play(Entry e){
  if(e==null)return;int id=++playing,v=version;
  CancelSignals();
  if(e.Room==LiveGzLabel&&e.Upcoming){
   if(e.MatchStart>DateTime.UtcNow){status.Text=e.Title+"   ·   预计 "+e.Number+" 开赛（北京时间）";return;}
   e.Upcoming=false;Filter();
   if(!liveQueue.Contains(e))return;
  }
  if(e.Upcoming){
   try{
    status.Text="正在检查本场比赛是否开播…";
    var matches=await BallPage(0);
    if(id!=playing||v!=version||activeDeck!=null||!rows.Items.Contains(e))return;
    var current=LiveMatch(e,matches);
    if(current==null){status.Text=e.Title+"   ·   暂无直播信号，预计 "+e.Number+" 开赛（北京时间）";return;}
    await Watch(current,false);
   }catch(Exception ex){if(id==playing&&v==version)status.Text=ex.Message;}
   return;
  }
  if(InDrive&&e.FolderPath!=null){driveFolder=e.FolderPath;ShowList(1);return;}
  if(InIndex&&e.IndexCount>0){await CheckIndexEditions(e,v,id);return;}
  if(InIndex&&e.IndexOptions!=null){ShowIndexMenu(e);return;}
  if(InIndex&&e.IndexMatch!=null){RememberIndexSelection(e);e=e.IndexMatch;}
  if(e.IndexId!=null||IsDiscovery(e.Site)){FindPoster(e);return;}
  if(e.Site!=null&&e.Site.Cloud){await OpenShare(e,id,v);return;}
  if(e.TypeId!=null){SelectSection(sections.First(x=>x.Url==e.TypeId));return;}
  if(e.Keyword!=null){sub=new Source{Name=e.Title,Url=e.Keyword,Category="search",BiliFilters=e.BiliFilters};ShowList(1);return;}
  if(e.PlayId!=null||(e.LibPath!=null&&e.LibPath.StartsWith("/w/"))){try{await Watch(e,false);}catch(Exception ex){status.Text=ex.Message;}return;}
  if(e.FilmId!=null||e.LibPath!=null||e.Season!=null||(e.BV!=null&&e.Cid==null)){
   status.Text=InMusic?"正在读取专辑…":"正在读取分集…";try{var eps=e.FilmId!=null||e.LibPath!=null?await OpenFilm(e,()=>v!=version||id!=playing):await Episodes(e,true);if(v!=version||id!=playing)return;if(eps.Count==0)throw new Exception("暂无分集");loading=false;versions=PickSearchResult(e).Versions;parent=list;oldFilter=query.Text;list=eps;query.Clear();Filter();Adjust();Find<TextBlock>("heading").Text=e.Title;status.Text=InMusic?"选择歌曲试听   ·   输入歌名筛选当前专辑":Wasu(eps[0].Site)?WasuHint:IsMdd(e.Site)?MddHint:eps[0].Site!=null?eps[0].Site.Name+"   ·   选择分集播放":eps[0].LibPath!=null?"立播   ·   选择线路和分集，在主窗口内播放。":"选择分集播放   ·   如有会员或地区限制，请使用官网。";}catch(Exception ex){if(v==version&&id==playing){status.Text=ex.Message;}}return;
  }
  try{await Watch(e,false);}
  catch(Exception ex){if(id==playing&&v==version){status.Text=ex.Message;}}
 }
 // Episode numbers may differ in padding. Keep channel names, specials and seasons literal.
 static string DirectKey(Entry ep){
  return !ep.LiveInput&&Regex.IsMatch(ep.Title,@"^(?:第|[Ee][Pp])?[0-9]+(?:集|话|期)?$")?
   "n:"+EpisodeKey(ep.Title):"t:"+ep.Title;
 }
 static Entry DirectPlaylist(string text,bool live,string from=""){
  var lines=text.Split(new[]{"$$$"},StringSplitOptions.None);
  var labels=from.Split(new[]{"$$$"},StringSplitOptions.None).Select(s=>s.Trim()).ToArray();
  bool named=labels.Length==lines.Length&&labels.All(T4Label);
  if(lines.Length==1){
   var only=DirectLine(text,live);
   if(only!=null&&named)foreach(var ep in only.DirectParts)ep.Label="线路 1 · "+labels[0];
   return only;
  }
  if(lines.Length>5)return null;
  var groups=new Dictionary<string,List<Entry>>();
  Entry[] primary=null;
  int total=0;
  for(int i=0;i<lines.Length;i++){
   var start=DirectLine(lines[i].Trim(),live);
   if(start==null||(total+=start.DirectParts.Length)>100)return null;
   if(i==0)primary=start.DirectParts;
   var seen=new HashSet<string>();
   foreach(var ep in start.DirectParts){
    string key=DirectKey(ep);
    if(!seen.Add(key))return null;
    if(i==0)groups[key]=new List<Entry>();
    if(!groups.ContainsKey(key))return null;
    ep.Label=named?"线路 "+(i+1)+" · "+labels[i]:"片单线路 "+(i+1);
    if(!groups[key].Any(x=>x.Url==ep.Url))groups[key].Add(ep);
   }
  }
  // Follow the selected line in primary order. Missing episodes retain the original address.
  foreach(var group in groups.Values){
   var routes=group.ToArray();
   foreach(var ep in group)ep.DirectRoutes=routes;
  }
  foreach(var line in groups.Values.SelectMany(x=>x).GroupBy(x=>x.Label)){
   var queue=primary.Select(ep=>ep.DirectRoutes.FirstOrDefault(x=>x.Label==line.Key)??ep).ToArray();
   foreach(var ep in line)ep.DirectParts=queue;
  }
  return primary[0];
 }
 static bool AudioUrl(string url){
  return Media(url)&&Regex.IsMatch(new Uri(url).AbsolutePath,@"(?i)\.(mp3|m4a|flac|wav|aac|ogg|opus)$");
 }
 static Entry DirectLine(string text,bool live){
  var items=new List<Entry>();
  foreach(var line in Regex.Split(text,@"#|\r?\n")){
   string row=line.Trim();
   if(row==""||items.Count>=100)return null;
   int sep=row.IndexOf('$');
   if(sep<1||sep>80)return null;
   string name=row.Substring(0,sep).Trim(),url=row.Substring(sep+1).Trim();
   if(name.Length==0||name.Contains("://")||name.Any(Char.IsControl)||Regex.IsMatch(name,@"[\u202a-\u202e\u2066-\u2069]")||
      url.Length>4096||url.Contains("|")||url.Contains("$$$")||!(FeedMedia(url)||!live&&AudioUrl(url)||live&&LiveGzId(url)!=null))return null;
   var uri=new Uri(url);
   if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.HostNameType!=UriHostNameType.Dns||!uri.Host.Contains(".")||
      Regex.IsMatch(uri.Host.TrimEnd('.'),@"\.(?:local|localhost|internal|lan)$",RegexOptions.IgnoreCase))return null;
   var item=new Entry{Title=name,Detail=uri.IdnHost,Url=uri.AbsoluteUri,Label="推送片单",DirectInput=true,LiveInput=live};
   string match=live?LiveGzId(item.Url):null;
   if(match!=null)MarkLiveGz(item,match);
   items.Add(item);
  }
  var queue=items.ToArray();
  foreach(var ep in queue)ep.DirectParts=queue;
  return queue[0];
 }
 static IEnumerable<Entry> DirectItems(Entry entry){
  return (entry.DirectTitles??new[]{entry}).SelectMany(title=>title.DirectParts);
 }
 static string DirectSummary(Entry entry){
  var parts=DirectItems(entry).ToArray();
  var all=parts.SelectMany(x=>x.DirectRoutes??new[]{x}).ToArray();
  var hosts=all.Select(x=>new Uri(x.Url).IdnHost).Distinct().ToList();
  int lines=all.Select(x=>x.Label).Distinct().Count();
  string summary=entry.DirectTitles==null?"片单 "+parts.Length+" 项"+(lines>1?"，"+lines+" 条线路":"")+"，按 L 选集":
   "片单 "+entry.DirectTitles.Length+" 部，共 "+parts.Length+" 项，按 L 选片和分集";
  return summary+"。请核对所有地址。来源 "+String.Join("、",hosts.Take(3))+
   (hosts.Count>3?" 等 "+hosts.Count+" 个站点":"");
 }
 static Entry DirectDetails(System.Collections.IList rows,bool live){
  if(rows==null||rows.Count<1||rows.Count>20)return null;
  var titles=new Entry[rows.Count];
  int total=0;
  for(int i=0;i<rows.Count;i++){
   var row=rows[i] as D;
   object value;
   if(row==null||!T4Direct(row)||row.ContainsKey("url")||row.ContainsKey("list")||
      !row.TryGetValue("vod_play_url",out value)||!(value is string))return null;
   var first=DirectPlaylist(((string)value).Trim(),live,Read(row,"vod_play_from"));
   if(first==null)return null;
   titles[i]=first;
   string name=Read(row,"vod_name").Trim();
   if(name.Length>80||name.Contains("://")||name.Any(Char.IsControl)||Regex.IsMatch(name,@"[\u202a-\u202e\u2066-\u2069]"))name="";
   if(name==""&&rows.Count>1)name="节目 "+(i+1);
   foreach(var ep in first.DirectParts.SelectMany(x=>x.DirectRoutes??new[]{x})){
    if(++total>100)return null;
    ep.Series=name;
    if(rows.Count>1){ep.DirectTitles=titles;ep.DirectTitleIndex=i;}
   }
  }
  return titles[0];
 }
 // Never execute a parser or forward JSON headers.
 static Entry DirectJson(string text,bool live){
  try{
   var row=new JavaScriptSerializer{MaxJsonLength=16384,RecursionLimit=12}.Deserialize<D>(text);
   if(row==null||!T4Direct(row))return null;
   object value;
   if(row.TryGetValue("list",out value)){
    var rows=value as System.Collections.IList;
    if(rows==null||rows.Count==0||row.ContainsKey("url")||row.ContainsKey("vod_play_url"))return null;
    if(rows.Count>1)return DirectDetails(rows,live);
    row=rows[0] as D;
    if(row==null||!T4Direct(row))return null;
   }
   if(row.ContainsKey("vod_play_url"))return DirectDetails(new[]{row},live);
   if(!row.TryGetValue("url",out value))return null;
   if(value is System.Collections.IList)return DirectT4(row,live);
   string url=value as string;
   if(!Media(url)||url.Contains("#")||url.Contains("$$$"))return null;
   return DirectLine("直接播放$"+url,live);
  }catch(IOException){return null;}
   catch(ArgumentException){return null;}
   catch(InvalidOperationException){return null;}
   catch(FormatException){return null;}
   catch(OverflowException){return null;}
 }
 static Entry AddressEntry(string input,bool live){
  string text=(input??"").Trim();
  if(text.Length==0||text.Length>16384)return null;
  if(text.StartsWith("{"))return DirectJson(text,live);
  if(Regex.IsMatch(text,@"\A(?!https?://)[^$#\r\n]{1,80}\$\s*https?://",RegexOptions.IgnoreCase))return DirectPlaylist(text,live);
  // Only recognized provider URLs may be extracted from mixed clipboard text.
  string url=text;
  bool mixed=!Media(url);
  if(mixed){
   var links=Regex.Matches(text,@"https?://[^\s<>""'，。；、【】《》]+",RegexOptions.IgnoreCase);
   if(links.Count!=1)return null;
   url=links[0].Value.TrimEnd('）',')','。',',',';');
   if(!Media(url))return null;
  }
  var uri=new Uri(url);
  if(String.IsNullOrWhiteSpace(uri.Host))return null;
  if(CanPreviewShare(url)){
   if(mixed&&uri.Host=="pan.baidu.com"&&uri.Query==""){
    var code=Regex.Match(text,@"(?:提取码|访问码)\s*[:：]?\s*([0-9a-zA-Z]{4})(?![0-9a-zA-Z])");
    if(code.Success)url+="?pwd="+code.Groups[1].Value;
   }
   return new Entry{ShareLink=url,Title=uri.Host,DirectInput=true,Label="网盘预览"};
  }
  if(Regex.IsMatch(uri.Host,@"^(?:pan\.(?:quark\.cn|baidu\.com|xunlei\.com)|(?:drive|fast)\.uc\.cn|(?:www\.)?(?:alipan|aliyundrive)\.com)$")&&uri.AbsolutePath.StartsWith("/s/"))return null;
  if(uri.Host=="www.bilibili.com"||uri.Host=="m.bilibili.com"||uri.Host=="bilibili.com"){
   var video=Regex.Match(uri.AbsolutePath,@"^/video/(BV[0-9a-zA-Z]{10})/?$");
   if(!uri.IsDefaultPort||!video.Success)return null;
   string part=System.Web.HttpUtility.ParseQueryString(uri.Query)["p"]??"1";
   if(!Regex.IsMatch(part,@"\A[1-9]\d{0,4}\z"))return null;
   string bv=video.Groups[1].Value;
   return new Entry{Title=bv,Label="B 站",BV=bv,Part=part,DirectInput=true,Url="https://www.bilibili.com/video/"+bv+"/?p="+part};
  }
  if(mixed)return null;
  var direct=new Entry{Url=uri.AbsoluteUri,Title=uri.Host,Detail=live?"网络直播":"网络媒体",
   Label="打开链接",DirectInput=true,LiveInput=live};
  string sport=live?LiveGzId(direct.Url):null;
  if(sport!=null)MarkLiveGz(direct,sport);
  return direct;
 }
 static async Task<Entry> DirectVideo(Entry input){
  var parts=(await Episodes(input)).ToArray();
  var first=parts.FirstOrDefault(e=>e.Part==input.Part);
  if(first==null)throw new IOException("未找到指定的 B 站分集。");
  foreach(var ep in parts){ep.DirectInput=true;ep.DirectParts=parts;ep.Url=input.Url;}
  return first;
 }
 async Task OpenInput(Entry entry){
  int id=++playing,v=version;
  if(entry.ShareLink!=null){await OpenSharePreview(entry);return;}
  try{
   if(entry.BV!=null){
    status.Text="正在读取 B 站分集…";
    entry=await DirectVideo(entry);
   }
   if(id==playing&&v==version&&activeDeck==null&&sharePage==null)await Watch(entry,false);
  }catch(Exception ex){if(id==playing&&v==version)status.Text=ex.Message;}
 }
 async Task CheckAddressDialog(){
  await Task.Delay(300);
  var dialog=w.OwnedWindows.Cast<Window>().First();
  try{
   var children=((StackPanel)dialog.Content).Children;
   var input=children.OfType<TextBox>().Single();
   if(!children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Button>()).Any(b=>Equals(b.Content,"本地视频")&&b.IsVisible))
    throw new IOException("打开媒体缺少本地视频入口");
   var phone=children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Button>()).Single(b=>(string)b.Content=="手机推送");
   phone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if((string)phone.Content!="收起推送")throw new Exception("手机推送面板未展开");
   phone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   var ok=children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Button>()).Single(b=>b.IsDefault);
   var check=children.OfType<CheckBox>().Single();
   input.Text="链接：https://pan.baidu.com/s/share_demo\r\n提取码：Ab12";
   var copied=AddressEntry(input.Text,false);
   if(!input.AcceptsReturn||copied==null||copied.ShareLink!="https://pan.baidu.com/s/share_demo?pwd=Ab12")throw new IOException("未保留多行分享提取码");
   input.Text="https://pan.quark.cn/s/share_demo";
   if(!Equals(ok.Content,"官网预览")||check.IsEnabled)throw new IOException("未识别网盘地址");
   input.Text="https://www.bilibili.com/video/BV1234567890/?p=3";
   if(!Equals(ok.Content,"播放")||check.IsEnabled||!children.OfType<TextBlock>().Last().Text.Contains("P3"))throw new IOException("未识别 B 站分集");
   input.Text="第一集$https://example.org/1.mp4#第二集$https://example.org/2.mp4";
   if(!check.IsEnabled||!children.OfType<TextBlock>().Last().Text.Contains("片单 2 项"))throw new IOException("未显示片单数量");
   input.Text="https://example.org/test.m3u8";
   if(!check.IsEnabled||!Equals(ok.Content,"播放"))throw new IOException("未恢复直链模式");
   input.Text="file:///c:/windows";
   ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(!dialog.IsVisible||!children.OfType<TextBlock>().Last().Text.StartsWith("地址无效"))throw new Exception("没有拒绝本地路径");
   Log("PASS 打开媒体窗口、本地视频入口及网络地址校验");
  }finally{dialog.Close();}
 }
 async void OpenAddress(string initial){
  var dialog=new Window{Title="打开媒体",Owner=w,Resources=w.Resources,Width=580,SizeToContent=SizeToContent.Height,
   WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
   Background=w.Background,Foreground=w.Foreground,FontFamily=w.FontFamily,FontSize=14,ShowInTaskbar=false};
  DarkTitle(dialog);
  var content=new StackPanel{Margin=new Thickness(24)};
  dialog.Content=content;
  content.Children.Add(new TextBlock{Text="粘贴媒体直链、TVBox 播放结果、网盘分享或 B 站地址",FontSize=18});
  var input=new TextBox{Text=initial,MaxLength=16384,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLines=4,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10),Margin=new Thickness(0,16,0,12),
   Foreground=w.Foreground,Background=selected,CaretBrush=w.Foreground,BorderThickness=new Thickness(0)};
  content.Children.Add(input);
  var live=new CheckBox{Content="直播流（无进度条）",Foreground=w.Foreground};
  content.Children.Add(live);
  var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,16)};
  content.Children.Add(hint);
  var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
  SetupPhone(dialog,content,actions,input,hint);
  var ok=new Button{Content="播放",Width=100,Background=selected,IsDefault=true};
  var cancel=new Button{Content="取消",Width=100,IsCancel=true,Margin=new Thickness(8,0,0,0)};
  actions.Children.Add(ok);actions.Children.Add(cancel);content.Children.Add(actions);
  Action describe=()=>{
   var value=AddressEntry(input.Text,false);
   if(value==null&&live.IsChecked==true)value=AddressEntry(input.Text,true);
   bool preview=value!=null&&value.ShareLink!=null;
   bool bili=value!=null&&value.BV!=null;
   bool audioList=value!=null&&value.DirectParts!=null&&DirectItems(value).Any(x=>(x.DirectRoutes??new[]{x}).Any(e=>AudioUrl(e.Url)));
   if(audioList)live.IsChecked=false;
   live.IsEnabled=!preview&&!bili&&!audioList;
   ok.Content=preview?"官网预览":"播放";
   hint.Text=preview?"将在原窗口打开 "+value.Title+" 分享页，预览权限由网盘决定。":
    bili?"B 站  ·  "+value.BV+"  ·  从 P"+value.Part+" 开始播放。":
    value!=null&&value.DirectParts!=null?DirectSummary(value):
    value!=null&&LiveGzId(value.Url)!=null?"吃瓜赛事直链。勾选直播流并开启自动换源后，原线路失败时会核对 88 看球同场公开信号。":
    "支持 TVBox 详情或直链 JSON、标题$HTTPS地址。用 # 分集、$$$ 分线。吃瓜赛事请勾选直播流。";
  };
  input.TextChanged+=(s,e)=>describe();
  live.Checked+=(s,e)=>describe();live.Unchecked+=(s,e)=>describe();describe();
  input.PreviewKeyDown+=(s,e)=>{
   if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){
    e.Handled=true;ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   }
  };
  Entry entry=null;
  var local=new Button{Content="本地视频",ToolTip="从 Windows 选择一个或多个视频，在当前窗口播放",Margin=new Thickness(0,0,12,0)};
  actions.Children.Insert(0,local);
  local.Click+=(s,e)=>{
   try{
    var choice=PickVideoFiles(dialog);
    if(choice!=null&&dialog.IsVisible){entry=choice;dialog.DialogResult=true;}
   }catch(Exception){hint.Text="无法选择视频，请检查文件路径和扩展名。";}
  };
  ok.Click+=(s,e)=>{
   entry=AddressEntry(input.Text,live.IsChecked==true);
   if(entry==null){hint.Text="地址无效，请检查媒体直链、网盘分享、B 站链接或片单中的每一项。";input.Focus();return;}
   dialog.DialogResult=true;
  };
  dialog.Loaded+=(s,e)=>{input.Focus();input.SelectAll();};
  if(dialog.ShowDialog()==true)await OpenInput(entry);
 }
 void ChangeTab(bool vod){
  if(sources.Count==0)return;
  if(!vod&&!sources.Any(x=>x.Category==null)){status.Text="当前配置没有可用直播列表，请在设置中更换配置地址。";return;}
  nav.SelectedIndex=-1;
  nav.ItemsSource=vod?VodNavigation():sources.Where(x=>x.Category==null).ToList();nav.SelectedIndex=0;
  Find<TextBlock>("info").Text=ConfigName(configUrl)+"    /    "+(vod?"点播源":"直播源")+"   "+nav.Items.Count;
  Find<Button>("vod").Background=vod?selected:clear;Find<Button>("live").Background=vod?clear:selected;
 }
 void Init(){
  w=(Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"));
  nav=Find<ListBox>("nav");rows=Find<ListBox>("rows");query=Find<TextBox>("query");status=Find<TextBlock>("status");
  rows.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>QueueIndexImages()));
  SetupLibrary();SetupSharePreview();SetupTopicPanel();
  w.Closed+=(s,e)=>{if(signalScan!=null)signalScan.Cancel();ClearGzSearch();ClearGzDetail();if(subscriptionSearch!=null)subscriptionSearch.Cancel();if(activeDeck!=null)activeDeck.Close(true);};
  Find<Button>("openUrl").Click+=(s,e)=>OpenAddress("");
  w.PreviewKeyDown+=(s,e)=>{if(sharePage==null&&activeDeck==null&&e.Key==Key.O&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;OpenAddress("");}};
  Find<Button>("settings").Click+=(s,e)=>Settings();
  Find<Button>("scope").Click+=(s,e)=>EditScope();


  Find<Button>("auto").Click+=(s,e)=>{
   autoSwitch=!autoSwitch;Find<Button>("auto").Content=autoSwitch?"自动换源  开":"自动换源  关";
   if(!autoSwitch&&gzNames!=null){gzNames.Cancel();status.Text="已取消队名核对";}
   if(InRooms&&section.Room==LiveGzLabel)Shortcuts();
  };
  Find<Button>("vod").ToolTip="点播片库";
  Find<Button>("search").Click+=async(s,e)=>{if(!Find<Button>("search").IsEnabled)return;string term=query.Text.Trim();if(InDrive||InDriveSearch){StartDriveSearch(term);return;}if(term.Contains("://")){query.Clear();OpenAddress(term);return;}if(term==""||term.Length>100){status.Text=InMusic?"请输入 1 到 100 字的歌名或歌手名":IsLive?"请输入 1 到 100 字的直播关键词":"请在右上角输入 1 到 100 字的片名";return;}if(InMusic){SearchSongs(term);return;}if(CanSearchReplay){StartReplaySearch(sub??section,term);return;}if(IsLive&&!InRooms){await SearchChannels(term);return;}if(InRooms){section.RoomQuery=term;ShowList(1);return;}if(loading&&sub!=null&&sub.Category=="all"&&sub.Url==term){query.Clear();return;}parent=null;sub=new Source{Name=term,Url=term,Category="all",Section=InSeedShelf?SeedPosts:CloudResults?(sub!=null&&(ManualMode(sub.Section)||sub.Section==SeedPosts)?sub.Section:"cloud"):InIndex?CzSection:null};ShowList(1);};
  query.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
  Find<Button>("categories").Click+=(s,e)=>{
   var menu=new ContextMenu();menu.PlacementTarget=(Button)s;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
   FillCategories(menu);
   menu.IsOpen=true;
  };
  Find<Button>("back").Click+=(s,e)=>Back();nav.SelectionChanged+=(s,e)=>SelectProvider(nav.SelectedItem as Source);query.TextChanged+=(s,e)=>{CancelSignals();ClearChannelSearch();livePage=0;Filter();};
  Find<Button>("vod").Click+=(s,e)=>ChangeTab(true);Find<Button>("live").Click+=(s,e)=>ChangeTab(false);Find<Button>("reload").Click+=async(s,e)=>await Refresh(true);
  Find<Button>("prev").Click+=(s,e)=>TurnPage(-1);Find<Button>("next").Click+=(s,e)=>TurnPage(1);
  rows.PreviewMouseLeftButtonUp+=(s,e)=>{if(Mouse.Captured is Button)return;var item=ItemsControl.ContainerFromElement(rows,e.OriginalSource as DependencyObject) as ListBoxItem;if(item!=null&&e.ClickCount==1)Play(item.Content as Entry);};
  rows.KeyDown+=(s,e)=>{if(e.Key==Key.Enter&&!(e.OriginalSource is Button))Play(rows.SelectedItem as Entry);};
 }
 static void EnableTls(){
  try{ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12|(SecurityProtocolType)12288;}
  catch(NotSupportedException){ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;}
 }
 static void Log(string s){
  string line=s+Environment.NewLine;
  try{File.AppendAllText(Path.Combine(root,"check.log"),line);}
  catch(UnauthorizedAccessException){
   try{
    string fallback=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinTVBox");
    Directory.CreateDirectory(fallback);
    File.AppendAllText(Path.Combine(fallback,"check.log"),line);
   }catch(Exception){}
  }catch(IOException){}
 }
 [STAThread]static void Main(string[] args){
  if(!HasMpv){
   const string error="缺少 libmpv-2.dll，请将 WinTVBox.zip 完整解压到同一目录后再启动。";
   Environment.ExitCode=2;
   if(args.Contains("--test"))Log(error);
   else if(!args.Any(x=>x.StartsWith("--probe-")))MessageBox.Show(error,"WinTVBox");
   return;
  }
  if(args.Contains("--test"))Environment.ExitCode=1;
  if(args.Length==2&&args[0]=="--probe-media"){Environment.ExitCode=ProbeMedia(args[1]=="audio");return;}
  bool probeRoom=args.Length==2&&args[0]=="--probe-room";
  bool probeVod=args.Length==2&&args[0]=="--probe-webvod";
  bool probeMusic=args.Length==1&&args[0]=="--probe-music";
  bool probeAudio=probeMusic||args.Length==1&&args[0]=="--probe-listen";
  bool probeLessons=args.Length==1&&args[0]=="--probe-lessons";
  bool probeWasu=args.Length==1&&args[0]=="--probe-wasu";
  bool probeMdd=args.Length==1&&args[0]=="--probe-mdd";
  bool probeDrive=args.Length==1&&args[0]=="--probe-drive";
  bool probeIndex=args.Length==1&&args[0]=="--probe-cz";
  bool probeZPan=args.Length==1&&args[0]=="--probe-zpan-format";
  bool probeReplay=args.Length==1&&args[0]=="--probe-replays";
  bool probeGz=args.Length==1&&args[0]=="--probe-guazi";
  bool probeGimy=args.Length==1&&args[0]=="--probe-gimy";
  bool probeWc=args.Length==1&&args[0]=="--probe-wencai";
  bool probeShort=args.Length==1&&args[0]=="--probe-short";
  bool probePd=args.Length==1&&args[0]=="--probe-piandi";
  bool probeShelf=probePd||probeShort||probeWc||probeGimy||probeGz||probeReplay||probeZPan||probeWasu||probeMdd||probeDrive||probeIndex||probeLessons||args.Length==1&&args[0]=="--probe-shelf";
  if(probeShelf||probeRoom||probeVod||probeAudio)Environment.ExitCode=1;
  try{EnableTls();ServicePointManager.DefaultConnectionLimit=12;
   if(args.Length==2&&args[0]=="--probe-pan"){
    Environment.ExitCode=1;
    try{Environment.ExitCode=ProbePan(args[1]).GetAwaiter().GetResult();}catch(Exception){}
    return;
   }
   if(args.Length==1&&args[0]=="--probe-phone"){
    try{CheckPhone().GetAwaiter().GetResult();}catch(Exception){Environment.ExitCode=1;}
    return;
   }
   if(args.Length==1&&args[0]=="--probe-six"){Environment.ExitCode=ProbeSix().GetAwaiter().GetResult();return;}
   var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};var tv=new TV();tv.Init();
   tv.w.Loaded+=async(s,e)=>{
    if(probeShelf||probeRoom||probeVod||probeAudio){
     try{
      await tv.Config();
      if(probePd)await tv.CheckPianDi();else if(probeShort)await tv.CheckShortDrama();else if(probeWc)await tv.CheckWencai();else if(probeGimy)await tv.CheckGimy();else if(probeGz)await tv.CheckGz();else if(probeReplay)await tv.CheckReplays();else if(probeZPan)await tv.CheckZPan(false);else if(probeWasu)await tv.CheckWasu();else if(probeMdd)await tv.CheckMdd();else if(probeDrive)await tv.CheckDrive();else if(probeIndex)await tv.CheckCz();else if(probeLessons)await tv.CheckLessons();else if(probeShelf)await tv.CheckDiscovery();else if(probeRoom)await tv.CheckRooms(args[1]);else if(probeMusic)await tv.CheckMusic();else if(probeAudio)await tv.CheckListen();else await tv.ProbeWebVod(args[1]);
      Environment.ExitCode=0;
     }
     catch(Exception ex){Log(ex.Message);}
     app.Shutdown();return;
    }
    if(args.Contains("--preview")){if(args.Contains("live"))await tv.PreviewLive();else await tv.Preview();app.Shutdown();}
    else if(args.Contains("--test")){
     bool passed=false;
     try{passed=await tv.VerifySources(args.Skip(1).ToArray());}catch(Exception ex){Log(ex.ToString());}
     Log("done");Environment.ExitCode=passed?0:1;app.Shutdown();
    }else await tv.Refresh();};
   if (probeShelf||probeRoom||probeVod||probeAudio||args.Contains("--test")||args.Contains("--preview")){tv.w.ShowInTaskbar=false;tv.w.ShowActivated=false;tv.w.Opacity=0;}
   app.MainWindow=tv.w;try{app.Run(tv.w);}finally{CloseGzWorker();PluginPackage.Release();}
  }catch(Exception ex){Log(ex.ToString());}
 }
}
