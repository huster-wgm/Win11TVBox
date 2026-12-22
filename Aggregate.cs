using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 bool autoSwitch=true;
 Entry[] versions;
 static List<Entry> GroupFilms(List<Entry> all,string term){
  var grouped=new List<Entry>();
  var dated=new Dictionary<Entry,string>();
  ILookup<string,Entry> byTitle=null;
  foreach(var film in all.Where(f=>f.FilmId!=null&&!f.ShortForm&&!IsMdd(f.Site)&&!ShortDrama(f.Site)&&
    !String.IsNullOrEmpty(f.Title)&&!String.IsNullOrEmpty(f.Year)&&(f.Title.EndsWith(")")||f.Title.EndsWith("）")))){
   string title=Canon(WithoutReleaseYear(film.Title,film.Year));
   if(title==Canon(film.Title))continue;
   if(byTitle==null)byTitle=all.Where(f=>!f.ShortForm&&!IsMdd(f.Site)&&!ShortDrama(f.Site)&&(f.FilmId!=null||f.LibPath!=null)).ToLookup(f=>Canon(f.Title));
   if(byTitle[title].Any(f=>f.Year==film.Year&&CompatibleType(f.WorkType,film.WorkType)))
    dated[film]=title;
  }
  foreach(var g in all.GroupBy(f=>f.Season!=null?"season:"+f.Season:f.RabbitVideo?"rabbit:"+f.Id:ShortDrama(f.Site)?"short:"+f.Site.Key+":"+f.FilmId:f.ShortForm?"series:"+Canon(f.Title):IsMdd(f.Site)?"preview:"+f.FilmId:f.BV!=null?"bv:"+f.BV:dated.ContainsKey(f)?dated[f]:Canon(f.Title))){
   bool ambiguous=g.Any(dated.ContainsKey)||g.Select(f=>f.Year).Where(y=>!String.IsNullOrEmpty(y)).Distinct().Skip(1).Any();
   foreach(var edition in g.GroupBy(f=>ambiguous?f.Year??"":"")){
    bool mixed=edition.Where(x=>x.WorkType!=null).Select(x=>x.WorkType).Distinct().Skip(1).Any();
    foreach(var kind in edition.GroupBy(x=>mixed?x.WorkType:null)){
     var rows=kind.ToArray();
     if(rows.Length<2||g.Key==""||mixed&&kind.Key==null||ambiguous&&edition.Key==""||rows.Select(Origin).Distinct().Count()!=rows.Length){
      grouped.AddRange(rows);continue;
     }
     var first=rows[0];
     string workType=rows.Select(x=>x.WorkType).FirstOrDefault(x=>x!=null);
     grouped.Add(new Entry{WorkType=workType,ShortForm=first.ShortForm,Title=first.Title,FilmId=first.FilmId,NativeRow=first.NativeRow,OtherFeed=first.OtherFeed,AmbiguousFeedTitle=first.AmbiguousFeedTitle,LibPath=first.LibPath,Site=first.Site,
      Label=first.Label,Year=first.Year,Image=rows.Select(f=>f.Image).FirstOrDefault(pic=>pic!=null),
      Detail=(ambiguous?edition.Key+"   ·   ":"")+(mixed?kind.Key+"   ·   ":"")+rows.Length+" 个来源  ·  "+String.Join("、",rows.Select(Origin)),Versions=rows});
    }
   }
  }
  JoinGimySeason(grouped);
  string queryTitle=Canon(term);
  return grouped.OrderByDescending(f=>Canon(f.Title)==queryTitle||f.Versions!=null&&f.Versions.Any(v=>Canon(v.Title)==queryTitle))
   .ThenByDescending(f=>f.Versions!=null).ToList();
 }
 async void SelectVersion(Entry film){
  int v=version,id=++playing;
  status.Text="正在读取 "+Origin(film)+" 的分集…";
  try{
   var eps=await ReadFilm(film);
   if(v!=version||id!=playing)return;
   list=eps;line=null;query.Clear();Filter();
   status.Text=Origin(film)+"   ·   选择分集播放";
  }catch(Exception ex){if(v==version&&id==playing)status.Text=ex.Message;}
 }
 static string YearOf(string s){return Regex.Match(s??"", @"\b(?:19|20)\d{2}\b").Value;}
 static string Canon(string s){return Regex.Replace((s??"").Normalize().Trim(),@"\s+","").ToUpperInvariant();}
 static string Origin(Entry ep){return ep.ReplayProvider??(ep.Room!=null?ep.Room:ep.Site!=null?ep.Site.Name:ep.LibPath!=null?"立播":ep.Label=="LIVE"?new Uri(ep.Url).Host:ep.BV!=null||ep.EP!=null?"B 站":ep.Label);}
 static bool SameYear(string a,string b){return String.IsNullOrEmpty(a)||String.IsNullOrEmpty(b)||a==b;}
 // Some catalogues append the release year to distinguish two adaptations.
 static string WithoutReleaseYear(string name,string year){
  string title=(name??"").Trim();
  if(!Regex.IsMatch(year??"",@"^(19|20)\d{2}$"))return title;
  if(title.EndsWith("("+year+")",StringComparison.Ordinal)||title.EndsWith("（"+year+"）",StringComparison.Ordinal)){
   string bare=title.Substring(0,title.Length-6).TrimEnd();
   return bare.Length>=2?bare:title;
  }
  if(!title.EndsWith(year,StringComparison.Ordinal))return title;
  string stem=title.Substring(0,title.Length-4).TrimEnd();
  return stem.Length>=2&&(!Char.IsDigit(stem[stem.Length-1])||stem.Length<title.Length-4)?stem:title;
 }
 static bool SameWork(string left,string a,string right,string b){
  if(!SameYear(a,b))return false;
  if(Canon(left)==Canon(right))return true;
  return a==b&&!String.IsNullOrEmpty(a)&&Canon(WithoutReleaseYear(left,a))==Canon(WithoutReleaseYear(right,b));
 }
 static string EpisodeKey(string name){
  string s=Canon(name);
  s=Regex.Replace(s,@"(?<=\d[集话期])[.。]$","");
  var m=Regex.Match(s,@"^(?:第|EP)?0*(\d+)(集|话|期)?$");
  if(!m.Success)return s;
  return (m.Groups[2].Value=="期"?"期":"集")+m.Groups[1].Value;
 }
 static bool MatchEpisode(Entry a,Entry b){
  if(a.FeedSound!=b.FeedSound||!CompatibleType(a.WorkType,b.WorkType))return false;
  // A one-item playlist labelled "01" can be a movie or an unfinished series.
  if(a.Single!=b.Single&&(a.WorkType!="剧集"||b.WorkType!="剧集"))return false;
  if(Canon(a.Series)=="")return false;
  if(!SameWork(a.Series,a.Year,b.Series,b.Year))
   return GimyAlias(a,b.Site,b.Series,b.Year)&&!b.Single&&!b.ShortForm&&b.WorkType!="电影"&&EpisodeKey(a.Title)==EpisodeKey(b.Title);
  var x=EpisodeKey(a.Title);var y=EpisodeKey(b.Title);
  if(x!=""&&x==y)return true;
  const string movie="^(正片|(?:HD|BD)(?:中字版?|国语版?|高清)?|高清|全集|集1|1080P|蓝光)$";
  return a.WorkType!="剧集"&&b.WorkType!="剧集"&&a.Single&&b.Single&&(x==Canon(a.Series)||Regex.IsMatch(x,movie))&&(y==Canon(b.Series)||Regex.IsMatch(y,movie));
 }
 IEnumerable<Source> Providers(string term,bool bili){
  return AvailableProviders(term,bili).Where(x=>ScopeLevel(ScopeKey(x),ScopeLimit(x))>=(bili?1:2));
 }
 IEnumerable<Source> AvailableProviders(string term,bool bili){
  foreach(var s in sources.Where(x=>x.Site!=null&&!x.Site.Cloud&&x.Site.Searchable&&(bili||x.Site.Changeable)).OrderBy(x=>x.Site.Key=="热播"?0:1).ToArray())
   yield return new Source{Category="catalogSearch",Site=s.Site,Url=term,Name=s.Site.Name};
  if(sources.Any(x=>x.Category=="lib"))yield return new Source{Category="libquery",Name="立播",Url=term};
  if(bili&&suggestedScope.ContainsKey(RabbitKey))yield return new Source{Category=RabbitKey,Name="兔小贝",Url=term};
  if(bili)yield return new Source{Category="search",Name="B 站",Url=term};
  if(bili&&sources.Any(s=>s.Category=="pg")){
   yield return new Source{Category="biliAnime",Name="B 站番剧",Url=term};
   yield return new Source{Category="biliMedia",Name="B 站影视",Url=term};
  }
 }
 class SearchPage{
  public DateTime Expires;
  public List<Entry> Films;
  public Dictionary<string,int> Counts;
  public string Summary;
  public SeedPages Seed;
  public Dictionary<string,List<Entry>> Partial;
  public HashSet<string> Exhausted;
  public bool More=true;
 }
 readonly Dictionary<string,SearchPage> recent=new Dictionary<string,SearchPage>();
 void RememberSearch(string key,SearchPage result){
  if(recent.Count>=20&&!recent.ContainsKey(key))recent.Remove(recent.OrderBy(x=>x.Value.Expires).First().Key);
  recent[key]=result;
 }
 System.Threading.CancellationTokenSource subscriptionSearch;
 Entry SearchRow(){
  var current=rows.SelectedItem as Entry;
  return current!=null&&current.Versions!=null?current.Versions[0]:current;
 }
 void RestoreSearchPick(Entry picked){
  var card=FindCard(list,picked);
  if(card!=null&&rows.Items.Contains(card)&&rows.SelectedItem!=card)rows.SelectedItem=card;
 }
 bool OnResults{get{return sub!=null&&sub.Category=="all"&&(sub.Section==null||sub.Section=="cloud");}}
 // GroupFilms creates new cards on every reply. Anchor selection to the actual provider row.
 static Entry FindCard(List<Entry> cards,Entry pick){
  if(pick==null)return null;
  return cards.FirstOrDefault(x=>x==pick||x.Versions!=null&&x.Versions.Contains(pick));
 }
 Entry PickSearchResult(Entry film){
  if(InIndex&&sub.IndexVideos!=null){
   sub.SearchPick=film.Versions==null?film:film.Versions[0];
   return FindCard(sub.IndexVideos,sub.SearchPick)??film;
  }
  if(!OnResults)return film;
  sub.SearchPick=film.Versions==null?film:film.Versions[0];
  return FindCard(list,sub.SearchPick)??film;
 }
 Task<List<Entry>> SearchProvider(Source provider,int page,CancellationToken stop){
  stop.ThrowIfCancellationRequested();
  if(provider.Category==RabbitKey)return RabbitSearch(provider.Url,page,stop);
  if(provider.Category=="search")return BiliSearch(provider,page,stop);
  if(provider.Category=="biliAnime"||provider.Category=="biliMedia")return OfficialSearch(provider,page,stop);
  if(provider.Category=="libquery")return LibPage(LibAddress(provider,page),null,stop);
  if(provider.Site!=null&&provider.Site.PanRoot!=null)return PanPage(provider,page,stop);
  return NativePage(provider,page,stop);
 }
 async Task SearchAll(Source src,int p,int id,Func<Source,int,CancellationToken,Task<List<Entry>>> fetch=null,
  Func<Source,Action<List<Entry>>,Task<List<Entry>>> stream=null){
  src.SearchPick=null;src.Searching=false;src.SearchSummary=null;
  bool incremental=fetch==null;
  if(fetch==null)fetch=SearchProvider;
  bool cloud=src.Section=="cloud";
  bool includeSeed=cloud&&IncludeSeed;
  string prefix=includeSeed?"cloud+seed|":cloud?"cloud|":"";
  string key=prefix+p+"|"+src.Url;
  SearchPage cached;
  if(recent.TryGetValue(key,out cached)&&cached.Expires<=DateTime.UtcNow){recent.Remove(key);cached=null;}
  if(includeSeed&&cached!=null&&cached.Seed!=null&&(src.SeedCache==null||src.SeedCache.Rows.Count<cached.Seed.Rows.Count))
   src.SeedCache=cached.Seed;
  if(cached!=null&&cached.Partial==null){
   if(!cloud){
    scopeTiming.Clear();
    if(cached.Counts!=null)foreach(var pair in cached.Counts)scopeTiming[pair.Key]="缓存 · "+pair.Value+" 项";
   }
   src.SearchSummary=cached.Summary+"    ·    本地缓存";
   if(src.Section==CzSection){src.IndexVideos=cached.Films;return;}
   list=cached.Films;loading=false;status.Text=src.SearchSummary;
   Find<Button>("next").IsEnabled=cached.More;Filter();return;
  }
  var providers=cloud?cloudSites.Select(site=>new Source{Site=site,Category="catalogSearch",Url=src.Url,Name=site.Name}).ToList():Providers(src.Url,true).ToList();
  if(includeSeed)providers.Add(new Source{Site=seedCatalog,Category=SeedPosts,Url=src.Url,Name=SeedPostsLabel});
  // Carry forward only explicit end-of-list signals. A timeout or filtered page may be retried.
  var exhausted=new HashSet<string>();
  SearchPage previousPage;
  if(p>1&&recent.TryGetValue(prefix+(p-1)+"|"+src.Url,out previousPage)&&
     previousPage.Expires>DateTime.UtcNow&&previousPage.Exhausted!=null){
   exhausted.UnionWith(previousPage.Exhausted);
   providers.RemoveAll(provider=>exhausted.Contains(provider.Name));
  }
  var results=new Dictionary<string,List<Entry>>();
  // Save only completed provider pages. A preview can still gain episodes or disappear.
  var checkpoint=new SearchPage{Expires=cached==null?DateTime.UtcNow.AddMinutes(3):cached.Expires,
   Partial=cached==null?new Dictionary<string,List<Entry>>():new Dictionary<string,List<Entry>>(cached.Partial)};
  var completed=new HashSet<string>();
  var elapsed=System.Diagnostics.Stopwatch.StartNew();
  if(!cloud){scopeTiming.Clear();foreach(var provider in providers)scopeTiming[ScopeKey(provider)]="正在检索…";}
  var found=new List<Entry>();
  src.Searching=true;
  bool ended=false;
  Func<bool> stale=()=>ended||id!=version;
  status.Text=src.SearchSummary="正在检索 "+providers.Count+" 个来源…";
  string searchNotice=null;
  var busy=new Dictionary<string,string>();
  var previewing=new Dictionary<string,long>();
  Action<Source,List<Entry>,bool> render=(provider,films,partial)=>{
   if(stale()||completed.Contains(provider.Name))return;
   long first;
   bool hadPreview=previewing.TryGetValue(provider.Name,out first);
   if(partial){
    if(films==null||films.Count==0)return;
    if(!hadPreview)previewing[provider.Name]=first=elapsed.ElapsedMilliseconds;
   }else completed.Add(provider.Name);
   src.SearchSummary=(cloud? "资源搜索  ": "全源搜索  ")+"已结束 "+completed.Count+" / "+providers.Count+"    ·    已返回的节目可直接打开";
   if(parent==null&&src.Section!=CzSection)status.Text=src.SearchSummary;
   if(films==null){
    if(!cloud&&!hadPreview)scopeTiming[ScopeKey(provider)]="未响应";
    return;
   }
   var seen=new HashSet<string>();
   var rows=films.Where(f=>seen.Add(f.RabbitVideo?f.Id:f.FilmId??f.LibPath??f.BV??f.Season??f.Title)).ToList();
   if(cloud)PrepareShareTitles(rows,src.Url);
   if(cached==null||!cached.Partial.ContainsKey(provider.Name)){
    List<Entry> prior;
    results.TryGetValue(provider.Name,out prior);
    foreach(var f in rows)if(prior==null||!prior.Contains(f))f.Detail=provider.Name+"  ·  "+f.Detail.Trim();
   }
   results[provider.Name]=rows;
   if(!cloud){
    string time=cached!=null&&cached.Partial.ContainsKey(provider.Name)?"缓存":elapsed.ElapsedMilliseconds+" 毫秒";
    if(partial||hadPreview)time="首批 "+first+" 毫秒 · "+(partial?"部分结果":"完成 "+time);
    scopeTiming[ScopeKey(provider)]=time+" · "+rows.Count+" 项";
   }
   if(!partial){
    previewing.Remove(provider.Name);
    if(!cloud&&!checkpoint.Partial.ContainsKey(provider.Name)){
     checkpoint.Partial[provider.Name]=rows;
     if(rows.Count>0)RememberSearch(key,checkpoint);
    }
   }
   if(rows.Count==0&&!hadPreview)return;
   if(!partial&&rows.Count>0&&!HasNextPage(rows,p))exhausted.Add(provider.Name);
   // Keep provider preference independent of network completion order.
   var allRows=providers.Where(x=>results.ContainsKey(x.Name)).SelectMany(x=>results[x.Name]).ToList();
   found=cloud?allRows:GroupFilms(allRows,src.Url);
   if(src.Section==CzSection){RefreshIndexMatches(src,found);return;}
   if(parent!=null){
    // Refresh only the hidden results and source selector. Do not replace an active queue.
    parent=found;
    var picked=FindCard(found,src.SearchPick);
    if(picked!=null&&versions!=picked.Versions){versions=picked.Versions;Shortcuts();}
   }else{
    var previous=SearchRow();
    list=found;Filter(true);
    RestoreSearchPick(previous);
   }
  };
  Action<Source,List<Entry>> publish=(provider,films)=>render(provider,films,false);
  using(var batch=new System.Threading.CancellationTokenSource()){
   subscriptionSearch=batch;
   Func<Source,Task> other=async provider=>{
    try{
     List<Entry> prior;
     if(cached!=null&&cached.Partial.TryGetValue(provider.Name,out prior)){
      publish(provider,prior);return;
     }
     if(stream!=null)publish(provider,await stream(provider,rows=>render(provider,rows,true)));
     else if(provider.Site==seedCatalog){
      // Rendering adds the source name. Keep the standalone channel rows untouched.
      var posts=await SeedPage(src,p,batch.Token);
      publish(provider,posts.Select(x=>x.CopyWebRow()).ToList());
     }
     else if(incremental&&IsWebVod(provider.Site)&&provider.Site.Key=="dm84")
      publish(provider,await DmSearch(provider,p,batch.Token,rows=>render(provider,rows,true)));
     else if(incremental&&Pd(provider.Site))
      publish(provider,await PdPage(provider,p,batch.Token,rows=>render(provider,rows,true)));
     else if(incremental&&provider.Site!=null&&provider.Site.Key=="糯米"&&provider.Site.Api==null)
      publish(provider,await NuomiPage(provider,p,batch.Token,rows=>render(provider,rows,true)));
     else if(incremental&&provider.Site!=null&&provider.Site.Key=="热播"&&provider.Site.Api==null)
      publish(provider,await ReboSearch(provider,p,batch.Token,rows=>render(provider,rows,true)));
     else publish(provider,await fetch(provider,p,batch.Token));
    }catch(FeedBusy ex){
     if(stale())return;
     busy[provider.Name]=ex.Message;
     if(ex.Local.Count>0)render(provider,ex.Local,true);
     publish(provider,null);
     scopeTiming[ScopeKey(provider)]=ex.Message+(ex.Local.Count>0?" · 本地 "+ex.Local.Count+" 项":"");
    }catch(SixWait ex){searchNotice=ex.Message;publish(provider,null);}
    catch(Exception){publish(provider,null);}
   };
   var all=Task.WhenAll(providers.Select(other));
   await Task.WhenAny(all,Task.Delay(12000,batch.Token));
   if(subscriptionSearch==batch)subscriptionSearch=null;
   batch.Cancel();
  }
  if(stale())return;
  ended=true;src.Searching=false;
  if(!cloud)foreach(var item in providers.Where(x=>!completed.Contains(x.Name)&&!results.ContainsKey(x.Name)))scopeTiming[ScopeKey(item)]="超时";
  checkpoint.Exhausted=exhausted;
  if(includeSeed&&src.SeedCache!=null&&p>=src.SeedCache.Rows.Count&&src.SeedCache.Before==null)exhausted.Add(SeedPostsLabel);
  bool more=found.Count>0&&providers.Any(provider=>!busy.ContainsKey(provider.Name)&&!exhausted.Contains(provider.Name)&&
   (!results.ContainsKey(provider.Name)||results[provider.Name].Count>0));
  if(src.Section!=CzSection)Find<Button>("next").IsEnabled=more;
  var failed=providers.Where(x=>!results.ContainsKey(x.Name)&&!busy.ContainsKey(x.Name)).Select(x=>x.Name).ToList();
  int responses=results.Keys.Count(x=>!busy.ContainsKey(x));
  src.SearchSummary=(found.Count==0?"未找到匹配的节目":"共 "+found.Count+" 条结果")+"    ·    已响应 "+responses+" / "+providers.Count+(failed.Count>0?"    ·    暂不可用  "+String.Join("、",failed):"");
  if(searchNotice!=null)src.SearchSummary=searchNotice+"    ·    已响应 "+results.Count+" / "+providers.Count+
   "    ·    "+(found.Count==0?"其他来源暂无结果":found.Count+" 条其他结果");
  else if(cloud&&found.Count>0)src.SearchSummary+="   ·   可复制链接或预览网盘，资源不参与换源";
  foreach(var item in busy)src.SearchSummary+="    ·    "+item.Key+item.Value+(results.ContainsKey(item.Key)?"（本地片单）":"");
  var partialNames=previewing.Keys.Where(x=>!busy.ContainsKey(x)).ToList();
  if(partialNames.Count>0)src.SearchSummary+="    ·    部分结果  "+String.Join("、",partialNames);
  if(busy.Count==0&&previewing.Count==0&&found.Count>0&&completed.Count>=Math.Max(1,providers.Count-2)){
   RememberSearch(key,new SearchPage{Expires=checkpoint.Expires,
    Counts=cloud?null:providers.Where(x=>results.ContainsKey(x.Name)).GroupBy(ScopeKey).ToDictionary(g=>g.Key,g=>results[g.First().Name].Count),
    Seed=includeSeed?src.SeedCache:null,Films=found,Exhausted=exhausted,More=more,Summary=src.SearchSummary,Partial=failed.Count==0?null:results});
  }
  if(parent==null&&src.Section!=CzSection){list=found;loading=false;status.Text=src.SearchSummary;Filter(true);}
 }
 async Task<List<Entry>> ReadFilm(Entry film,CancellationToken stop=default(CancellationToken)){
  var data=film.Site!=null?await NativeEpisodes(film,stop):await LibPage(film.LibPath,film,stop);
  if(data.Count==0)throw new Exception("没有可用分集");
  foreach(var g in data.GroupBy(e=>e.Label)){
   int n=g.Count();
   string kind=film.WorkType;
   if(kind==null&&n>1&&g.All(e=>Regex.IsMatch(EpisodeKey(e.Title),@"^集\d+$")))kind="剧集";
   foreach(var e in g){e.WorkType=e.WorkType??kind;e.Single=n==1;if(e.Series=="")e.Series=film.Title;}
  }
  IdentifySparseEpisodes(data);
  MarkSeriesLines(data);
  return data;
 }
 // Only combine numbered tracks returned together by the same detail request.
 static void MarkSeriesLines(List<Entry> data){
  object set=new object();
  bool multi=data.Select(x=>x.Label).Distinct().Skip(1).Any();
  foreach(var e in data)e.EpisodeSet=multi&&e.WorkType=="剧集"&&!e.ShortForm&&!e.FeedSound&&
   !String.IsNullOrWhiteSpace(e.Series)&&(e.PlayId!=null||e.LibPath!=null)?set:null;
 }
 static int SeriesNumber(Entry e){
  string key=EpisodeKey(e.Title);
  return Regex.IsMatch(key,@"\A集[1-9][0-9]{0,4}\z")?Int32.Parse(key.Substring(1)):0;
 }
 static Entry[] CompleteSeriesQueue(Entry active,Entry[] line,Entry[] pool,bool enabled){
  if(!enabled||active.EpisodeSet==null||line.Length==0||!line.Contains(active))return line;
  Func<Entry,bool> same=e=>e.EpisodeSet==active.EpisodeSet&&e.Site==active.Site&&
   e.Series==active.Series&&e.Year==active.Year&&e.WorkType=="剧集";
  var ordered=new SortedDictionary<int,Entry>();
  int last=0;
  foreach(var e in line){
   if(!same(e))return line;
   int n=SeriesNumber(e);
   if(n<=last)return line; // Keep specials, duplicates and custom order unchanged.
   ordered.Add(n,e);last=n;
  }
  foreach(var group in pool.Where(e=>same(e)&&e.Label!=active.Label).GroupBy(e=>e.Label)){
   var numbers=group.GroupBy(SeriesNumber).Where(g=>g.Key>0).ToArray();
   if(numbers.Any(g=>g.Count()!=1))continue;
   foreach(var g in numbers)if(!ordered.ContainsKey(g.Key))ordered.Add(g.Key,g.First());
  }
  if(ordered.Count==line.Length)return line;
  int low=SeriesNumber(line[0]),high=last;
  while(ordered.ContainsKey(low-1))low--;
  while(ordered.ContainsKey(high+1))high++;
  return ordered.Where(x=>x.Key>=low&&x.Key<=high).Select(x=>x.Value).ToArray();
 }
 // A second line on the same detail page can contain just one replacement episode.
 // Require corroboration from a numbered series on that page, never a search result.
 static void IdentifySparseEpisodes(List<Entry> rows){
  if(!rows.Any(x=>x.Single&&x.WorkType==null&&x.Site!=null))return;
  var series=rows.Where(x=>!x.Single&&x.WorkType=="剧集"&&!x.ShortForm&&!x.FeedSound&&x.Site!=null)
   .ToLookup(x=>EpisodeKey(x.Title));
  foreach(var item in rows.Where(x=>x.Single&&x.WorkType==null&&!x.ShortForm&&!x.FeedSound&&x.Site!=null)){
   string key=EpisodeKey(item.Title);
   if(!Regex.IsMatch(key,@"\A集[1-9][0-9]{0,4}\z")||String.IsNullOrEmpty(item.Series))continue;
   if(series[key].Any(x=>x.Site==item.Site&&x.Label!=item.Label&&x.Series==item.Series&&x.Year==item.Year))
    item.WorkType="剧集";
  }
 }
 async Task<List<Entry>> Equivalent(Source src,string title,string year,Func<bool> cancel,Entry known=null,CancellationToken stop=default(CancellationToken),string workType=null,Entry episode=null){
  List<Entry> results;
  try{results=known!=null?new List<Entry>{known}:await SearchProvider(src,1,stop);}
  catch(FeedBusy ex){results=ex.Local;}
  var hits=results.Where(f=>!f.ShortForm&&CompatibleType(workType,f.WorkType)&&SameWork(f.Title,f.Year,title,year)).ToArray();
  if(hits.Length==0&&episode!=null){
   var aliases=results.Where(f=>!f.ShortForm&&f.WorkType!="电影"&&GimyAlias(episode,f.Site,f.Title,f.Year)).Take(2).ToArray();
   if(aliases.Length!=1||cancel())return null;
   var episodes=await ReadFilm(aliases[0],stop);
   return episodes.Any(x=>MatchEpisode(episode,x))?episodes:null;
  }
  if((Gz(src.Site)||Pd(src.Site))&&year!="")hits=hits.Where(f=>f.Year==year).ToArray();
  if(hits.Length>3||hits.Length>1&&year=="")return null;
  var matches=new List<List<Entry>>();
  foreach(var f in hits.Take(3)){
   if(cancel())throw new OperationCanceledException();
   List<Entry> a;
   try{a=await ReadFilm(f,stop);}catch(LibDiskOnlyException){continue;}
   if(!a[0].ShortForm&&CompatibleType(workType,a[0].WorkType)&&SameWork(a[0].Series,a[0].Year,title,year))matches.Add(a);
  }
  return matches.Count==1?matches[0]:null;
 }
 // Probe metadata concurrently on the UI context. Only one candidate may own the player.
 static async Task<bool> ProbeRoutes<T>(IEnumerable<Func<CancellationToken,Task<T>>> requests,Func<T,Task<bool>> accept,Func<bool> cancel) where T:class{
  using(var batch=new CancellationTokenSource()){
   var token=batch.Token;
   var pending=new List<Task<T>>();
   var jobs=new Queue<Func<CancellationToken,Task<T>>>(requests);
   Func<Func<CancellationToken,Task<T>>,Task<T>> probe=async job=>{
    try{return await job(token);}catch(Exception){return null;}
   };
   try{
    while(jobs.Count>0||pending.Count>0){
     if(cancel())throw new OperationCanceledException();
     while(jobs.Count>0&&pending.Count<4&&!pending.Any(t=>t.IsCompleted))pending.Add(probe(jobs.Dequeue()));
     var ready=Task.WhenAny(pending);
     while(!ready.IsCompleted){
      await Task.WhenAny(ready,Task.Delay(150));
      if(cancel())throw new OperationCanceledException();
     }
     var done=await ready;
     pending.Remove(done);
     var rows=await done;
     if(rows!=null&&await accept(rows))return true;
    }
    return false;
   }finally{batch.Cancel();}
  }
 }
 IEnumerable<Func<CancellationToken,Task<List<Entry>>>> AlternativeJobs(Entry original,string title,Entry[] grouped,Func<bool> cancel){
  // A Guazi short drama with a placeholder year can share its title with a series.
  if(original.ShortForm||ShortDrama(original.Site)||Gz(original.Site)&&String.IsNullOrEmpty(original.Year))yield break;
  var search=WithoutReleaseYear(title,original.Year);
  if(original.PlayId!=null)search=GimyBase(original.Site,search);
  var plans=Providers(search,false).Where(s=>s.Name!=Origin(original)).Select(s=>new{
   Provider=s,Known=(grouped??new Entry[0]).FirstOrDefault(f=>f.Site==s.Site&&Origin(f)==s.Name&&CompatibleType(original.WorkType,f.WorkType)&&
    (SameWork(f.Title,f.Year,title,original.Year)||original.PlayId!=null&&GimyAlias(original,f.Site,f.Title,f.Year)))
  }).OrderByDescending(x=>x.Known!=null).ThenByDescending(x=>x.Known!=null&&KnownNativeFilm(x.Known)).ToArray();
  foreach(var x in plans)yield return stop=>Equivalent(x.Provider,title,original.Year,()=>stop.IsCancellationRequested||cancel(),x.Known,stop,original.WorkType,original.PlayId==null?null:original);
 }
 async Task<List<Entry>> OpenFilm(Entry film,Func<bool> cancel){
  try{return await ReadFilm(film);}
  catch(Exception){
   if(!autoSwitch||cancel()||IsMdd(film.Site)||Listening(film.Site)||Music(film.Site))throw;
  }
  status.Text="原来源暂无分集，正在并行查找其他来源…";
  List<Entry> found=null;
  if(await ProbeRoutes(AlternativeJobs(film,film.Title,film.Versions,cancel),rows=>{found=rows;return Task.FromResult(true);},cancel))return found;
  throw new Exception("没有找到匹配的分集，请手动选择其他影片。");
 }
 static readonly Dictionary<string,string> StationNames=new Dictionary<string,string>{
  {"1","综合"},{"2","财经"},{"3","综艺"},{"4","中文国际"},{"5","体育"},{"5+","体育赛事"},
  {"6","电影"},{"7","国防军事"},{"8","电视剧"},{"9","纪录"},{"10","科教"},{"11","戏曲"},
  {"12","社会与法"},{"13","新闻"},{"14","少儿"},{"15","音乐"},{"16","奥林匹克"},{"17","农业农村"}
 };
 static string StationId(string title){
  string s=Canon(title).Replace('＋','+');
  var cctv=Regex.Match(s,@"^CCTV-?([0-9]+\+?)(.*)$");
  if(cctv.Success){
   string number=cctv.Groups[1].Value,suffix=cctv.Groups[2].Value,name;
   if(StationNames.TryGetValue(number,out name)&&(suffix==""||suffix==name||suffix=="-"+name))return "CCTV"+number;
   return "";
  }
  return Regex.IsMatch(s,@"^[\u4e00-\u9fff]{2,8}卫视$")?s:"";
 }
 static bool SameStation(Entry first,Entry candidate){
  if(candidate.Label!="LIVE"||candidate.Room!=null||first.Room!=null)return false;
  var station=StationId(first.Title);
  if(station!="")return station==StationId(candidate.Title);
  return first.PlaylistSource==candidate.PlaylistSource&&first.ChannelGroup==candidate.ChannelGroup&&
   Canon(first.Title)!=""&&Canon(first.Title)==Canon(candidate.Title);
 }
 static Entry CachedStation(Entry first){
  var src=first.PlaylistSource;
  if(src==null||src.InlineChannels||src.Channels==null||src.ChannelsUntil<=DateTime.UtcNow||
   first.Room!=null||!Media(first.Url)||String.IsNullOrEmpty(new Uri(first.Url).Query))return null;
  string path=new Uri(first.Url).GetLeftPart(UriPartial.Path);
  var matches=src.Channels.Where(e=>e.PlaylistSource==src&&first.ChannelGroup==e.ChannelGroup&&
   first.UA==e.UA&&first.Referer==e.Referer&&SameStation(first,e)&&new Uri(e.Url).GetLeftPart(UriPartial.Path)==path)
   .Take(2).ToArray();
  return matches.Length==1&&matches[0].Url!=first.Url?matches[0]:null;
 }
 static List<Entry> UpdatedStation(Entry first,List<Entry> entries){
  var path=new Uri(first.Url).GetLeftPart(UriPartial.Path);
  return entries.Where(e=>e.PlaylistSource==first.PlaylistSource&&e.ChannelGroup==first.ChannelGroup&&
   SameStation(first,e)&&PlaybackKey(e)!=PlaybackKey(first))
   .OrderByDescending(e=>new Uri(e.Url).GetLeftPart(UriPartial.Path)==path).ToList();
 }
 static async Task<List<Entry>> RefreshStation(Entry first,CancellationToken stop){
  var source=first.PlaylistSource;
  var now=DateTime.UtcNow;
  if(source.Channels!=null&&source.ChannelsUntil>now){
   var cached=UpdatedStation(first,source.Channels);
   if(source.NextStationRefresh>now||cached.Count>0&&!source.Channels.Any(e=>e.Url==first.Url&&e.UA==first.UA&&e.Referer==first.Referer))return cached;
  }
  if(source.NextStationRefresh>now)return new List<Entry>();
  source.NextStationRefresh=now.AddSeconds(30);
  using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop)){
   deadline.CancelAfter(6500);
   try{
    var fresh=await ReadChannels(source,null,deadline.Token,true);
    return UpdatedStation(first,fresh);
   }catch(OperationCanceledException){
    if(stop.IsCancellationRequested)source.NextStationRefresh=DateTime.MinValue;
    throw;
   }
  }
 }
 async Task<Entry> AlternateStation(Entry first,Func<Entry[],Task<Entry>> choose,Func<bool> cancel){
  var source=first.PlaylistSource;
  if(source==null||first.Room!=null||String.IsNullOrWhiteSpace(first.Title))return null;
  var jobs=new List<Func<CancellationToken,Task<List<Entry>>>>();
  if(!source.InlineChannels&&Media(source.Url)&&Media(first.Url))
   jobs.Add(stop=>RefreshStation(first,stop));
  if(StationId(first.Title)!=""){
   foreach(var other in ChannelFeeds(source).Where(s=>s!=source))
    jobs.Add(async stop=>(await ReadChannels(other,null,stop)).Where(e=>SameStation(first,e)).ToList());
  }
  if(jobs.Count==0)return null;
  status.Text="正在刷新直播列表，查找 "+first.Title;
  Entry selected=null;
  await ProbeRoutes(jobs,async channels=>{
   selected=await choose(channels.ToArray());
   return selected!=null;
  },cancel);
  return selected;
 }
 sealed class WarmRoute {
  public Entry Selected;
  public Entry[] Pool;
  // Owned by one playback attempt. Never store signed playlists on catalogue rows.
  readonly Dictionary<string,Tuple<DateTime,VodTrack>> playlists=new Dictionary<string,Tuple<DateTime,VodTrack>>();
  public bool Trace;
  public async Task<byte[]> Probe(Entry ep,CancellationToken stop){
   if(!Trace)return await ReadManifest(ep,stop,this);
   var timer=System.Diagnostics.Stopwatch.StartNew();
   string result="失败";
   try{
    var data=await ReadManifest(ep,stop,this);
    result=HlsManifest(data)?"有效":"无效";
    return data;
   }catch(Exception ex){result=ex.GetType().Name+" "+System.Text.RegularExpressions.Regex.Match(ex.Message,@"\b[45]\d\d\b").Value;throw;}
   finally{Log("预检 "+Origin(ep)+" "+ep.Label+" "+result+" "+timer.ElapsedMilliseconds+"ms");}
  }
  public async Task<byte[]> Verify(string key,string url,Uri response,byte[] bytes,Func<string,Task<byte[]>> fetchChild,CancellationToken stop){
   if(response==null||response.AbsoluteUri!=new Uri(url).AbsoluteUri||!ExtraEndpoint(url))return bytes;
   var child=SingleHlsVariant(url,bytes);
   if(child==null)return bytes;
   if(child!=url){
    if(!ExtraEndpoint(child))return bytes;
    if(Trace)Log("预检同站子清单 "+new Uri(child).IdnHost);
    stop.ThrowIfCancellationRequested();
    bytes=await fetchChild(child);
    stop.ThrowIfCancellationRequested();
    if(bytes==null||!HlsManifest(bytes))return new byte[0];
   }
   bool complete=CompleteVodPlaylist(bytes);
   if(!complete&&child==url)return bytes;
   lock(playlists){
    if(playlists.Count>=4)playlists.Remove(playlists.OrderBy(p=>p.Value.Item1).First().Key);
    playlists[key]=Tuple.Create(DateTime.UtcNow.AddSeconds(12),new VodTrack{Url=child,Playlist=complete?bytes:null});
   }
   return bytes;
  }
  public VodTrack Take(string url,string agent,string referer){
   string key=HlsKey(url,agent,referer);
   lock(playlists){
    Tuple<DateTime,VodTrack> item;
    if(!playlists.TryGetValue(key,out item))return null;
    playlists.Remove(key);
    return item.Item1>DateTime.UtcNow?item.Item2:null;
   }
  }
 }
 static bool NativeHls(Entry ep){
  return ep.Site!=null&&ep.Site.Api==null&&!ep.ShortForm&&ep.Label!="LIVE"&&
   (ep.Site.Key=="光影"||ep.Site.Key=="热播"||ep.Site.Key=="奶酪"||ep.Site.Key=="韩迷"||ep.Site.Key=="糯米"||Jianpian(ep.Site))&&Hls(ep.PlayId);
 }
 static bool StandardFeed(Catalog site){
  return site!=null&&site.Api!=null&&(site.Format=="0"||site.Format=="1");
 }
 static string FeedHls(Entry ep,PlaybackHeaders headers){
  if(!StandardFeed(ep.Site)||ep.PlayId==null||!FeedMedia(ep.PlayId))return null;
  headers.Agent=ep.UA;headers.Referer=ep.Referer;
  string url=FeedStream(ep,headers);
  return Hls(url)?url:null;
 }
 static bool ProbeHls(Entry ep){
  if(NativeHls(ep))return true;
  if(ep.ShortForm||ep.Label=="LIVE"||ShortDrama(ep.Site)||!StandardFeed(ep.Site))return false;
  var url=FeedHls(ep,new PlaybackHeaders());
  return url!=null&&ExtraEndpoint(url);
 }
 // A feed may specify its own HTTP headers. Never send those on to a redirect.
 static readonly System.Net.Http.HttpClient feedProbe=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{
  AllowAutoRedirect=false,UseProxy=false,UseCookies=false,AutomaticDecompression=System.Net.DecompressionMethods.GZip|System.Net.DecompressionMethods.Deflate
 }){MaxResponseContentBufferSize=1024*1024};
 static async Task<byte[]> ReadManifest(Entry ep,CancellationToken stop,WarmRoute batch){
  bool native=NativeHls(ep);
  if(native&&(ep.UA!=null||ep.Referer!=null))return await Get(ep.PlayId,ep.UA??mobile,stop,ep.Referer);
  var headers=new PlaybackHeaders();
  var path=native?ep.PlayId:FeedHls(ep,headers);
  if(path==null||!native&&!ExtraEndpoint(path))return new byte[0];
  string key=HlsKey(path,headers.Agent,headers.Referer);
  using(var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,path)){
   if(!req.Headers.UserAgent.TryParseAdd(headers.Agent??mobile))return new byte[0];
   if(headers.Referer!=null)req.Headers.Referrer=new Uri(headers.Referer);
   using(var response=await (native?http:feedProbe).SendAsync(req,stop)){
    if(batch.Trace)Log("预检主清单 "+new Uri(path).IdnHost+" HTTP "+(int)response.StatusCode);
    if(!response.IsSuccessStatusCode)return new byte[0];
    var bytes=await response.Content.ReadAsByteArrayAsync();
    if(!stop.IsCancellationRequested&&(int)response.StatusCode==200)
     return await batch.Verify(key,path,response.RequestMessage.RequestUri,bytes,
      child=>ReadVodPlaylist(child,headers.Referer,stop,headers.Agent??mobile),stop);
    return bytes;
   }
  }
 }
 // Different catalogues can publish the very same stream. Keep query and request headers distinct.
 static string HlsKey(string url,string agent,string referer){
  return "hls\n"+new Uri(url).AbsoluteUri+"\n"+agent+"\n"+referer;
 }
 static string PlaybackKey(Entry ep){
  if(NativeHls(ep))return HlsKey(ep.PlayId,ep.UA,ep.Referer);
  var headers=new PlaybackHeaders();
  var path=FeedHls(ep,headers);
  if(path!=null)return HlsKey(path,headers.Agent,headers.Referer);
  return Origin(ep)+"|"+ep.Label+"|"+(ep.PlayId??ep.LibPath??ep.Url)+(ep.Label=="LIVE"?"\n"+ep.UA+"\n"+ep.Referer:"");
 }
 // One budget across all catalogues, including multi-line results for a single title.
 static readonly SemaphoreSlim manifestSlots=new SemaphoreSlim(4,4);
 static async Task<Entry> FindManifest(Entry first,Entry[] pool,HashSet<string> seen,
    Func<Entry,CancellationToken,Task<byte[]>> fetch,CancellationToken stop,Func<bool> cancel,bool background=false){
  var candidates=pool.Where(x=>MatchEpisode(first,x)&&ProbeHls(x)).GroupBy(PlaybackKey)
   .Select(g=>g.First()).Take(16).ToArray();
  Entry selected=null;
  using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop)){
   // The parent token bounds startup to 4s and stalled playback to 7.5s.
   // Keep the shorter foreground budget and rotate large batches promptly.
   limit.CancelAfter(background?7500:2400);
   var jobs=candidates.Select(ep=>new Func<CancellationToken,Task<Entry>>(async batch=>{
    using(var request=CancellationTokenSource.CreateLinkedTokenSource(batch,limit.Token)){
     await manifestSlots.WaitAsync(request.Token);
     try{
      lock(seen)if(!seen.Add(PlaybackKey(ep)))return null;
      if(candidates.Length>4)request.CancelAfter(background?1600:1100);
      var data=await fetch(ep,request.Token);
      return !request.IsCancellationRequested&&HlsManifest(data)?ep:null;
     }finally{manifestSlots.Release();}
    }
   }));
   try{
    await ProbeRoutes(jobs,ep=>{selected=ep;return Task.FromResult(true);},
     ()=>limit.IsCancellationRequested||cancel());
   }catch(OperationCanceledException){if(stop.IsCancellationRequested||cancel())throw;}
  }
  stop.ThrowIfCancellationRequested();
  return selected;
 }
 static bool KnownNativeFilm(Entry film){
  if(StandardFeed(film.Site))return !ShortDrama(film.Site)&&!String.IsNullOrWhiteSpace(film.FilmId)&&ExtraEndpoint(film.Site.Api);
  if(film.Site==null||film.Site.Api!=null)return false;
  return Jianpian(film.Site)||film.Site.Key=="糯米"?
   Regex.IsMatch(film.FilmId??"",@"\A[1-9][0-9]{0,11}\z"):
   Regex.IsMatch(film.FilmId??"",@"\A(gy|nl|hj|ff|lz):[0-9]+\z");
 }
 // Race metadata and manifests, but serialize decoder access. Keep unverified routes for a final retry.
 static async Task<WarmRoute> ProbeEpisodes(Entry first,IEnumerable<Func<CancellationToken,Task<List<Entry>>>> jobs,
    Func<Entry,CancellationToken,Task<byte[]>> fetch,Func<Entry,Task<bool>> attempt,Func<bool> cancel,HashSet<string> attempted=null){
  var deferred=new List<WarmRoute>();
  var checkedUrls=attempted==null?new HashSet<string>():new HashSet<string>(attempted);
  WarmRoute winner=null;
  var plans=jobs.ToArray();
  var elapsed=System.Diagnostics.Stopwatch.StartNew();
  var checks=plans.Select(job=>new Func<CancellationToken,Task<WarmRoute>>(async stop=>{
   var rows=await job(stop);
   if(rows==null)return null;
   stop.ThrowIfCancellationRequested();
   var pool=rows.ToArray();
   var candidate=rows.FirstOrDefault(x=>MatchEpisode(first,x));
   if(candidate==null)return null;
   bool hls=ProbeHls(candidate);
   // A cached web episode can arrive synchronously. Give direct manifests a short head start.
   if(!hls&&plans.Length>1&&(Pd(candidate.Site)||Gz(candidate.Site)||Wencai(candidate.Site)||IsWebVod(candidate.Site)||candidate.LibPath!=null)){
    var delay=500-(int)elapsed.ElapsedMilliseconds;
    if(delay>0)await Task.Delay(delay,stop);
   }
   var pick=hls?await FindManifest(first,pool,checkedUrls,fetch,stop,cancel):candidate;
   return new WarmRoute{Selected=pick,Pool=pool};
  }));
  await ProbeRoutes(checks,async route=>{
   if(cancel())throw new OperationCanceledException();
   if(route.Selected!=null&&await attempt(route.Selected)){winner=route;return true;}
   foreach(var ep in route.Pool.Where(x=>MatchEpisode(first,x)).Take(3))
    if(ep!=route.Selected)deferred.Add(new WarmRoute{Selected=ep,Pool=route.Pool});
   return false;
  },cancel);
  if(winner!=null)return winner;
  foreach(var route in deferred){
   if(cancel())throw new OperationCanceledException();
   if(await attempt(route.Selected))return route;
  }
  return null;
 }
 // Only preflight known, same-episode alternatives. The foreground decoder keeps ownership.
 async Task PrimeRoute(Entry first,Entry[] local,WarmRoute ready,CancellationToken stop,
    Func<Entry,CancellationToken,Task<byte[]>> fetch){
  if(stop.IsCancellationRequested)return;
  var jobs=new List<Func<CancellationToken,Task<WarmRoute>>>();
  var seen=new HashSet<string>(StringComparer.Ordinal);
  if(ProbeHls(first))seen.Add(PlaybackKey(first));
  Func<Entry[],CancellationToken,Task<WarmRoute>> check=async (pool,token)=>{
   var pick=await FindManifest(first,pool,seen,fetch,token,()=>false,true);
   return pick==null?null:new WarmRoute{Selected=pick,Pool=pool};
  };
  if(local.Any(x=>x!=first&&MatchEpisode(first,x)&&ProbeHls(x)))
   jobs.Add(token=>check(local,token));
  if(parent!=null&&versions!=null&&!String.IsNullOrEmpty(first.Year)){
   foreach(var src in Providers(first.Series,false).Where(x=>x.Site!=null&&x.Site!=first.Site)){
    var known=versions.FirstOrDefault(x=>x.Site==src.Site&&!x.ShortForm&&x.Year==first.Year&&
     SameWork(first.Series,first.Year,x.Title,x.Year)&&KnownNativeFilm(x));
    if(known==null)continue;
    jobs.Add(async token=>{
     var rows=await Equivalent(src,first.Series,first.Year,()=>token.IsCancellationRequested,known,token,first.WorkType);
     return rows==null?null:await check(rows.ToArray(),token);
    });
    // Keep four requests active, filling freed slots until the shared deadline.
    if(jobs.Count==16)break;
   }
  }
  await ProbeRoutes(jobs,rows=>{
   if(stop.IsCancellationRequested)return Task.FromResult(false);
   ready.Selected=rows.Selected;ready.Pool=rows.Pool;
   return Task.FromResult(true);
  },()=>stop.IsCancellationRequested);
 }
 static async Task<Task> WaitForDecoder(Task playback,Task reading,int timeout,Task warm){
  using(var stop=new CancellationTokenSource()){
   var deadline=Task.Delay(timeout,stop.Token);
   var finished=await Task.WhenAny(playback,reading,deadline,warm??deadline);
   stop.Cancel();
   return finished;
  }
 }
 async Task<Task> WaitForMedia(Entry ep,Entry[] pool,WarmRoute standby,Task playback,Task reading,int timeout){
  using(var stop=new CancellationTokenSource()){
   var warm=standby==null?null:WarmDeadline(ep,pool,standby,stop.Token);
   try{return await WaitForDecoder(playback,reading,timeout,warm);}
   finally{stop.Cancel();}
  }
 }
 async Task WarmDeadline(Entry ep,Entry[] pool,WarmRoute ready,CancellationToken stop){
  try{
   await Task.Delay(3500,stop);
   var minimum=Task.Delay(4500,stop);
   using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop)){
    limit.CancelAfter(4000);
    await PrimeRoute(ep,pool,ready,limit.Token,ready.Probe);
   }
   if(ready.Selected!=null){await minimum;return;}
  }catch(Exception){}
  // No validated manifest: leave the ordinary player deadline unchanged.
  if(!stop.IsCancellationRequested)await Task.Delay(Timeout.Infinite,stop);
 }
 async Task<Entry> TryRoutes(Entry first,Entry[] local,Func<Entry,Task> open,Func<bool> cancel,bool allow,Action<Entry[]> changeQueue,WarmRoute ready=null,Func<Entry[],Task<Entry>> race=null){
  Exception last=null;
  var tried=new HashSet<string>();int count=0;
  Func<Entry,string> key=PlaybackKey;
  Func<Entry,Task<bool>> attempt=async candidate=>{
   if(cancel())throw new OperationCanceledException();
   if(!tried.Add(key(candidate)))return false;
   count++;
   status.Text=(count==1?"正在打开 ":"播放失败，正在切换到 ")+Origin(candidate)+"   "+candidate.Title;
   try{await open(candidate);return true;}
   catch(OperationCanceledException){if(cancel())throw;last=new Exception("请求超时");}
   catch(Exception ex){last=ex;}
   return false;
  };
  var preferred=allow&&first.Label=="LIVE"&&!first.DirectInput?CachedStation(first):null;
  if(preferred!=null&&await attempt(preferred))return preferred;
  if(await attempt(first))return first;
  if(cancel())throw new OperationCanceledException();
  if(!allow||first.Room!=null)throw last;
  if(Replay(first.Site)){
   Entry backup=null;
   try{backup=await ReplayBackup(first,cancel);}
   catch(OperationCanceledException){if(cancel())throw;}
   if(backup!=null&&await attempt(backup))return backup;
   throw last;
  }
  // Pushed URLs must never enter the subscription or station search paths.
  if(first.DirectInput){
   if(first.DirectRoutes==null)throw last;
   foreach(var ep in first.DirectRoutes)
    if(ep!=first&&await attempt(ep)){changeQueue(ep.DirectParts);return ep;}
   throw new Exception("片单内 "+count+" 条同集线路均无法播放。"+last.Message);
  }
  if(first.Series==""&&first.Label!="LIVE")throw last;
  if(first.FeedSound){
   // Audio may retry the same track on this album, never a same-named movie.
   var lines=local.Where(e=>e.FeedSound&&e.Site==first.Site&&e.Series==first.Series&&
    e.Year==first.Year&&e.Title==first.Title).ToLookup(e=>e.Label);
   if(lines[first.Label].Count()!=1||String.IsNullOrWhiteSpace(first.Title)||first.Title=="正片")throw last;
   foreach(var track in lines.Where(g=>g.Key!=first.Label&&g.Count()==1).Select(g=>g.Single()).Take(3))
    if(await attempt(track)){changeQueue(local);return track;}
   throw last;
  }
  if(first.ShortForm||ShortDrama(first.Site)){
   var alternateShort=await SwitchShort(first,local,attempt,cancel,changeQueue);
   if(alternateShort!=null)return alternateShort;
   throw new Exception("没有可用的同年、同集数短剧备线。"+last.Message);
  }
  if(ready!=null&&ready.Selected!=null&&await attempt(ready.Selected)){
   changeQueue(ready.Pool);return ready.Selected;
  }
  if(first.Label=="LIVE"){
   Func<Entry[],Task<Entry>> choose=async rows=>{
    var candidates=rows.Where(e=>!tried.Contains(key(e))).GroupBy(key).Select(g=>g.First()).Take(4).ToList();
    while(candidates.Count>0){
     if(cancel())throw new OperationCanceledException();
     var a=candidates[0];candidates.RemoveAt(0);
     if(race!=null&&Media(a.Url)){
      var batch=new[]{a}.Concat(candidates.Where(e=>Media(e.Url)&&a.UA==e.UA&&a.Referer==e.Referer))
       .GroupBy(e=>new Uri(e.Url)).Select(g=>g.First()).ToArray();
      if(batch.Length>1){
       status.Text="正在检查 "+first.Title+" 的直播备线…";
       try{
        var winner=await race(batch);
        if(cancel())throw new OperationCanceledException();
        if(batch.Contains(winner))return winner;
        // A completed batch tested every address. Do not repeat its timeouts.
        foreach(var row in batch){tried.Add(key(row));candidates.Remove(row);}
        count+=batch.Length;last=new Exception("直播备线未能出画");continue;
       }catch(Exception){if(cancel())throw new OperationCanceledException();}
       // An initialization error is not evidence against the streams themselves.
      }
     }
     if(await attempt(a))return a;
    }
    return null;
   };
   var nearby=await choose(local.Where(e=>e!=first&&SameStation(first,e)).ToArray());
   if(nearby!=null){changeQueue(local);return nearby;}
   var alternate=await AlternateStation(first,choose,cancel);
   if(alternate!=null)return alternate;
  }else{
   var batch=ready??new WarmRoute();
   var nearby=local.Where(e=>e!=first&&MatchEpisode(first,e)).ToArray();
   if(nearby.Length>4&&nearby.All(ProbeHls)){
    var pick=await FindManifest(first,nearby,new HashSet<string>(tried),batch.Probe,CancellationToken.None,cancel);
    if(pick!=null&&await attempt(pick)){changeQueue(local);return pick;}
   }
   foreach(var alt in nearby.Take(4)){
    if(await attempt(alt)){changeQueue(local);return alt;}
   }
   status.Text="正在并行查找同名分集…";
   var jobs=AlternativeJobs(first,first.Series,parent!=null?versions:null,cancel);
   var winner=await ProbeEpisodes(first,jobs,batch.Probe,attempt,cancel,tried);
   if(winner!=null){changeQueue(winner.Pool);return winner.Selected;}
  }
  throw new Exception("已尝试 "+count+" 条匹配线路。"+last.Message);
 }
 async Task CheckStationRefresh(){
  var src=sources.Single(s=>s.Name=="直播   Supprise");
  var saved=list;var prior=liveQueue;bool enabled=autoSwitch;
  try{
   var actual=await Load(src,1);
   var original=actual.First(x=>x.Title=="新闻频道"&&x.ChannelGroup.Contains("河南"));
   var stale=original.CopyWebRow();stale.Url="https://example.invalid/expired.m3u8";
   var other=original.CopyWebRow();other.ChannelGroup="其他地区";
   var room=original.CopyWebRow();room.Room=Huya;
   if(UpdatedStation(stale,new List<Entry>{stale,room,other,original}).Single()!=original)
    throw new Exception("刷新混入同名其他分组或直播间");
   src.Channels=new List<Entry>{stale};src.ChannelsUntil=DateTime.UtcNow.AddMinutes(2);
   src.NextStationRefresh=DateTime.MinValue;
   list=liveQueue=new List<Entry>{actual.First(x=>x.Title=="河南卫视"),stale,other};
   autoSwitch=false;
   var off=new Deck(this,stale,true);
   try{
    bool failed=false;
    try{await off.Start(true,true,true);}catch(Exception){failed=true;}
    if(!failed||src.NextStationRefresh!=DateTime.MinValue)throw new Exception("关闭换源时仍刷新");
   }finally{off.Close();}
   autoSwitch=true;
   var deck=new Deck(this,stale,true);
   try{
    await deck.Start(true,true,true);
    var fresh=src.Channels.First(x=>SameStation(stale,x));
    if(fresh.Url==stale.Url||deck.Actual!=Origin(fresh))throw new Exception("未从原列表取回新地址");
    deck.VerifyRefreshedStation(stale);
    var updated=src.Channels;
    var next=await RefreshStation(stale,CancellationToken.None);
    if(updated!=src.Channels||!next.Contains(fresh))throw new Exception("没有复用最新列表");
    var reopened=fresh.CopyWebRow();
    reopened.Url=new Uri(fresh.Url).GetLeftPart(UriPartial.Path)+"?expired=1";
    foreach(bool allow in new[]{true,false}){
     var pick=await TryRoutes(reopened,list.ToArray(),e=>Task.FromResult(true),()=>false,allow,_=>{});
     if(pick!=(allow?fresh:reopened))throw new Exception("重开频道时未遵循地址缓存或换源开关");
    }
    reopened.ChannelGroup="其他地区";
    if(CachedStation(reopened)!=null)throw new Exception("缓存跨区域匹配");
    Log("PASS 重开同频道优先使用唯一同路径新地址，关闭换源时保留原选择");
    Log("PASS 河南新闻频道模拟地址失效，重读原列表、复用缓存、隔离同名地方台及关闭换源保护");
   }finally{deck.Close();}
  }finally{list=saved;liveQueue=prior;autoSwitch=enabled;}
 }
 async Task CheckStations(bool native=false){
  var from=sources.Single(s=>s.Name=="直播   Kimentanm");
  var to=sources.Single(s=>s.Name=="直播   Supprise");
  var a=new Entry{Title="新闻频道",ChannelGroup="甲",Label="LIVE",PlaylistSource=from};
  var b=new Entry{Title="新闻频道",ChannelGroup="乙",Label="LIVE",PlaylistSource=from};
  if(SameStation(a,b)||StationId("CCTV-5")==StationId("CCTV5+")||StationId("CCTV-13")!=StationId("CCTV13"))
   throw new Exception("频道识别错误");
  b.ChannelGroup=a.ChannelGroup;b.PlaylistSource=to;
  if(SameStation(a,b))throw new Exception("同名地方台跨列表误配");
  foreach(var pair in StationNames){
   a.Title="CCTV-"+pair.Key;b.Title="CCTV"+pair.Key+pair.Value;
   if(!SameStation(a,b))throw new Exception("频道别名未匹配 "+b.Title);
  }
  foreach(var title in new[]{"CCTV4美洲","CCTV4欧洲","CCTV4K","CCTV8K","CCTV16(4K)","CCTV5体育赛事","CCTV5+体育","CCTV13综合"})
   if(StationId(title)!="")throw new Exception("频道版本误配 "+title);
  var exact=new ChannelSearch{Term="CCTV1"};
  exact.Add(new[]{"CCTV1综合","CCTV-1","CCTV10","CCTV13新闻","CCTV17"}.Select(t=>new Entry{Title=t,Url=t,PlaylistSource=from}));
  if(exact.Hits.Count!=2||exact.Visible().Count!=1)throw new Exception("央视编号检索错误");
  Log("PASS 央视 18 组别名、频道版本隔离和编号精确检索");
  var original=sources;var saved=list;var savedQueue=liveQueue;
  try{
   sources=new List<Source>{from,to};
   list=await Load(from,1);liveQueue=null;
   var first=list.First(e=>e.Title=="河南卫视");
   var deck=new Deck(this,first,true);
   try{
    await deck.Start(true,true,true);
    if(native)deck.AssertFrames();
    if(deck.Actual==Origin(first)||String.IsNullOrEmpty(deck.Actual))throw new Exception("未跨直播列表");
    Log("PASS 河南卫视 Kimentanm 模拟中断 -> Supprise 主窗口实播 "+deck.Actual);
    if(native){
     bool savedAuto=autoSwitch;
     try{autoSwitch=false;await deck.VerifyManualStation();}
     finally{autoSwitch=savedAuto;}
    }
   }finally{deck.Close();}
  }finally{sources=original;list=saved;liveQueue=savedQueue;}
 }
 async Task CheckSearchPages(){
  const string term="神";
  var saved=sources;var oldSub=sub;var oldList=list;var oldParent=parent;var oldVersions=versions;
  int oldPage=page;bool oldAuto=autoSwitch;
  var dm=sources.Single(s=>s.Site!=null&&s.Site.Key=="dm84");
  var libSource=sources.First(s=>s.Category=="lib");
  try{
   autoSwitch=false;parent=null;versions=null;
   sources=new List<Source>{dm,libSource};
   sub=new Source{Name=term,Url=term,Category="all"};
   var seen=new HashSet<string>();
   for(int p=1;p<=2;p++){
    recent.Remove(p+"|"+term);page=p;loading=true;list=new List<Entry>();
    await SearchAll(sub,p,++version,(src,n,stop)=>src.Category=="search"?Task.FromResult(new List<Entry>()):SearchProvider(src,n,stop));
    var cards=list.SelectMany(x=>x.Versions??new[]{x}).ToArray();
    foreach(string provider in new[]{dm.Name,"立播"}){
     var matches=cards.Where(x=>Origin(x)==provider).ToList();
     if(matches.Count==0||matches.First().LastPage<2||matches.All(x=>seen.Contains(x.FilmId??x.LibPath)))
      throw new Exception(provider+" 未返回唯一分页或总页数 "+matches.Count+" / "+(matches.Count>0?matches[0].LastPage:0));
     foreach(var film in matches)seen.Add(film.FilmId??film.LibPath);
     Log(provider+" 第 "+p+" / "+matches[0].LastPage+" 页 "+matches.Count+" 项");
    }
    if(!Find<Button>("next").IsEnabled)throw new Exception("第二页不可用");
   }
   var selected=list.First(x=>x.Site==dm.Site&&x.Versions==null);
   var second=list;Play(selected);
   for(int n=0;n<300&&parent==null;n++)await Task.Delay(50);
   if(parent==null||list.Count==0||list[0].Series!=selected.Title)throw new Exception("第二页选集失败");
   Back();
   if(list!=second||page!=2||rows.SelectedItem!=selected)throw new Exception("第二页返回位置错误");
   Log("PASS 立播和巴士动漫统一检索翻页、第二页选集与返回");
   for(int p=1;p<=2;p++){
    recent.Remove(p+"|"+term);int called=0;
    await SearchAll(sub,p,++version,(src,n,stop)=>{
     called++;
     return Task.FromResult(new List<Entry>{new Entry{Title=src.Name,Detail="",FilmId=src.Name,LastPage=src.Site==dm.Site?2:1}});
    });
    if(called!=(p==1?3:1)||Find<Button>("next").IsEnabled!=(p==1))throw new Exception("已结束的来源仍在请求");
   }
   await SearchAll(sub,2,++version);
   if(Find<Button>("next").IsEnabled||list.Count!=1)throw new Exception("缓存未保留尾页状态");
   Log("PASS 末页停用翻页，其他来源继续，缓存命中不重复请求");
  }finally{
   recent.Remove("1|"+term);recent.Remove("2|"+term);
   sources=saved;sub=oldSub;list=oldList;parent=oldParent;versions=oldVersions;page=oldPage;autoSwitch=oldAuto;loading=false;Filter();Adjust();
  }
 }
 async Task CheckLateResults(){
  var original=sources;var previous=sub;var saved=list;var previousParent=parent;var originalVersions=versions;
  var a=new Catalog{Name="先到",Key="test-a"};
  var b=new Catalog{Name="后到",Key="test-b"};
  const string term="分批返回测试",key="1|"+term;
  Func<Catalog,Entry> item=site=>new Entry{Site=site,Title=term,Year="2025",Detail="测试",FilmId="gy:1",
   NativeRow=new Dictionary<string,object>{{"vod_name",term},{"vod_year","2025"},
    {"vod_play_url","01$https://example.org/1.m3u8#02$https://example.org/2.m3u8"}}};
  try{
   sources=new List<Source>{new Source{Site=a,Category="catalog"},new Source{Site=b,Category="catalog"}};
   for(int pass=0;pass<5;pass++){
    recent.Remove(key);parent=null;versions=null;query.Clear();
    var first=item(a);var later=item(b);
    var gate=new TaskCompletionSource<List<Entry>>();
    CancellationToken token=CancellationToken.None;
    sub=new Source{Url=term,Name=term,Category="all"};list=new List<Entry>();loading=true;
    var pending=SearchAll(sub,1,++version,(s,p,t)=>{
     if(s.Site==b){token=t;return gate.Task;}
     return Task.FromResult(s.Site==a?new List<Entry>{first}:new List<Entry>());
    });
    if(list.Single()!=first||pending.IsCompleted)throw new Exception("首个来源被慢源阻塞");
    if(pass>=3){
     page=1;ResetIndex();indexedTerm=term;indexExpires=DateTime.UtcNow.AddMinutes(1);
     indexRequest=Task.FromResult(CzTitles("1|"+term+"|||"));
     try{
      var batch=subscriptionSearch;
      await SwitchIndexTab(CzSection);
      await SwitchIndexTab(null);
      if(list.Single()!=first||subscriptionSearch!=batch||token.IsCancellationRequested)throw new Exception("切换片目打断原检索");
      await SwitchIndexTab(CzSection);
      var title=list.Single();rows.SelectedItem=title;
      if(title.IndexMatch!=first)throw new Exception("缺少首批同名匹配");
      if(pass==4){
       Play(title);
       for(int n=0;n<50&&parent==null;n++)await Task.Delay(20);
       if(parent==null||list.Count!=2)throw new Exception("未进入片目选集");
      }
      var prior=list;
      gate.SetResult(new List<Entry>{later});await pending;
      if(list!=prior||title.IndexMatch.Versions==null||!title.IndexMatch.Versions.Contains(later)||
        pass==4&&(versions==null||!versions.Contains(later)))throw new Exception("片目后到线路覆盖选集或未合并");
      if(pass==4)Back();
      if(!InIndex||rows.SelectedItem!=title||Find<Button>("next").IsEnabled)throw new Exception("片目选择或翻页状态丢失");
      await SwitchIndexTab(null);
      if(list.Count!=1||list[0]!=title.IndexMatch||loading)throw new Exception("未复用后台影视结果");
      Log("PASS 厂长标签往返复用同一批次，"+(pass==3?"片目补齐后到源":"选集时补齐后到源并保留返回焦点"));
     }finally{ResetIndex();gate.TrySetResult(new List<Entry>());}
     continue;
    }
    if(pass==2){
     ++version;subscriptionSearch.Cancel();
     var replacement=list=new List<Entry>{new Entry{Title="新查询"}};
     gate.SetResult(new List<Entry>{later});await pending;
     if(!token.IsCancellationRequested||list!=replacement||recent[key].Partial.ContainsKey(b.Name)||
        recent[key].Partial[a.Name].Single()!=first)throw new Exception("取消前结果未保留或迟到结果写入缓存");
     int retried=0;
     var retryGate=new TaskCompletionSource<List<Entry>>();
     var again=SearchAll(sub,1,++version,(s,p,t)=>{
      retried++;return retryGate.Task;
     });
     bool immediate=list.Count==1&&list[0]==first&&!again.IsCompleted;
     retryGate.SetResult(new List<Entry>{later});await again;
     if(!immediate||retried!=1||recent[key].Partial!=null||list.Single().Versions.Length!=2)
      throw new Exception("提前离开后重复查询或未补齐");
     Log("PASS 新查询取消旧批次，迟到结果隔离，返回立即显示已完成来源，仅补查未完成来源");
     continue;
    }
    Play(first);
    for(int i=0;i<50&&parent==null;i++)await Task.Delay(20);
    if(parent==null||list.Count!=2||!EpisodeGrid)throw new Exception("未打开先到源分集");
    var episodes=list;var message=status.Text;
    if(pass==1)Back();
    gate.SetResult(new List<Entry>{later});await pending;
    if(pass==0){
     if(list!=episodes||status.Text!=message||versions==null||!versions.Contains(later)||
       !Find<StackPanel>("shortcuts").Children.OfType<Button>().Any(x=>Equals(x.ToolTip,"选择同名来源")))
      throw new Exception("后到源未加入选集页或分集被覆盖");
     Back();
    }
    var card=list.Single();
    if(rows.SelectedItem!=card||card.Versions==null||card.Versions.Length!=2||loading||recent[key].Films!=list)
     throw new Exception("返回时结果或焦点丢失");
    int calls=0;
    await SearchAll(sub,1,++version,(s,p,t)=>{calls++;throw new Exception();});
    if(calls!=0||list.Single()!=card)throw new Exception("缓存未复用");
    if(pass==1){
     var titles=list=CzTitles("1|"+term+"|||");
     sub.Section=CzSection;
     await SearchAll(sub,1,++version,(s,p,t)=>{calls++;throw new Exception();});
     if(calls!=0||list!=titles||sub.IndexVideos.Single()!=card||MatchTitles(titles,sub.IndexVideos).Single().IndexMatch!=card)
      throw new Exception("厂长重搜缓存误覆盖片目或重复请求");
     Log("PASS 厂长页内缓存命中只更新候选，零重复检索");
    }
    Log(pass==0?"PASS 选集时补齐同名来源并保留分集，返回复用结果":"PASS 提前返回继续接收结果，重新分组保留选中项");
   }
   recent.Remove(key);parent=null;versions=null;
   sub=new Source{Url=term,Name=term,Category="all"};
   await SearchAll(sub,1,++version,null,(s,preview)=>{
    if(s.Site!=b)return Task.FromResult(s.Site==a?new List<Entry>{item(a)}:new List<Entry>());
    preview(new List<Entry>{item(b)});
    throw new TimeoutException();
   });
   if(list.Single().Versions.Length!=2||!sub.SearchSummary.Contains("部分结果  "+b.Name)||
      !scopeTiming[ScopeKey(sources[1])].Contains("部分结果")||recent[key].Partial.ContainsKey(b.Name))
    throw new Exception("部分结果被误报为失败或写入完整缓存");
   int previewRetries=0;
   await SearchAll(sub,1,++version,null,(s,preview)=>{
    previewRetries++;preview(new List<Entry>{item(b)});
    return Task.FromResult(new List<Entry>());
   });
   if(previewRetries!=1||list.Single().Site!=a||list.Single().Versions!=null||sub.SearchSummary.Contains("部分结果"))
    throw new Exception("重试未撤回空结果的预览");
   Log("PASS 部分结果保留、状态提示、仅重试未完成来源和撤回空预览");
   recent.Remove(key);
   sources.Add(new Source{Category="catalog",Site=new Catalog{Name="丙",Key="test-c"}});
   sources.Add(new Source{Category="catalog",Site=new Catalog{Name="丁",Key="test-d"}});
   sub=new Source{Url=term,Name=term,Category="all"};
   var ok=item(a);
   await SearchAll(sub,1,++version,(s,p,t)=>{
    if(s.Site!=a)throw new TimeoutException();
    return Task.FromResult(new List<Entry>{ok});
   });
   var expiry=recent[key].Expires;
   int retries=0;
   await SearchAll(sub,1,++version,(s,p,t)=>{retries++;throw new TimeoutException();});
   if(list.Single()!=ok||retries<3||retries!=Providers(term,true).Count()-1||recent[key].Expires!=expiry)
    throw new Exception("多个源未响应后未复用有效结果，或延长了有效期");
   recent[key].Expires=DateTime.UtcNow.AddSeconds(-1);
   int fresh=0;
   await SearchAll(sub,1,++version,(s,p,t)=>{fresh++;return Task.FromResult(new List<Entry>());});
   if(fresh!=retries+1||list.Count!=0||recent.ContainsKey(key))throw new Exception("过期片目未更新");
   Log("PASS 多源超时只重试缺失来源，缓存到期重新查询全部来源");
  }finally{
   recent.Remove(key);sources=original;sub=previous;parent=previousParent;list=saved;versions=originalVersions;
   loading=false;Filter();Adjust();
  }
 }
 async Task CheckStationRaces(){
  Func<int,Entry> channel=n=>new Entry{Label="LIVE",Title="CCTV-5",Url="https://example.org/live/"+n,UA="Player"};
  var first=channel(0);var bad=channel(1);bad.Title="CCTV5+";
  var a=channel(2);var b=channel(3);var c=channel(4);var other=channel(2);other.UA="Other";
  var pool=new[]{first,bad,a,channel(2),other,b,c};
  int calls=0,batches=0;
  Func<Entry,Task> open=e=>{
   calls++;
   if(e==other)return Task.FromResult(true);
   throw new Exception("模拟中断");
  };
  Entry[] actual=null;
  Func<Entry[],Task<Entry>> choose=rows=>{
   batches++;actual=rows;return Task.FromResult(b);
  };
  bool stopped=false;
  try{await TryRoutes(first,pool,open,()=>false,false,_=>{},null,choose);}
  catch(Exception ex){stopped=ex.Message=="模拟中断";}
  if(!stopped||calls!=1||batches!=0)throw new Exception("关闭自动换源时试播了备线");
  var selected=await TryRoutes(first,pool,open,()=>false,true,_=>{},null,choose);
  if(selected!=b||batches!=1||calls!=2||!actual.SequenceEqual(new[]{a,b,c}))throw new Exception("并行直播频道、地址、请求参数隔离异常");
  selected=await TryRoutes(first,pool,open,()=>false,true,_=>{},null,rows=>Task.FromResult<Entry>(null));
  if(selected!=other||calls!=4)throw new Exception("未保留独立参数或重复尝试失败地址");
  bool cancel=false;
  try{
   await TryRoutes(first,pool,open,()=>cancel,true,_=>{},null,rows=>{cancel=true;return Task.FromResult(a);});
   throw new Exception("已取消的直播试播仍被选中");
  }catch(OperationCanceledException){}
  Log("PASS 直播备线去重、同台和请求头隔离、关闭自动换源、失败补位和取消");
 }
 async Task CheckProbes(){
  await CheckLongLineup();
  await CheckStationRaces();
  int started=0,accepted=0;
  var fifth=new TaskCompletionSource<bool>();
  var gates=Enumerable.Range(0,6).Select(_=>new TaskCompletionSource<List<Entry>>()).ToArray();
  var jobs=gates.Select(g=>new Func<CancellationToken,Task<List<Entry>>>(token=>{
   token.Register(()=>g.TrySetCanceled());if(++started==5)fifth.SetResult(true);return g.Task;
  })).ToArray();
  var run=ProbeRoutes(jobs,rows=>Task.FromResult(++accepted==2),()=>false);
  if(started!=4)throw new Exception("未限制并发");
  gates[2].SetResult(new List<Entry>());
  await Task.WhenAny(fifth.Task,Task.Delay(2000));
  if(started!=5||accepted!=1)throw new Exception("未补充备用来源");
  gates[4].SetResult(new List<Entry>());
  if(await Task.WhenAny(run,Task.Delay(1000))!=run||!await run||!gates[0].Task.IsCanceled||started!=5)
   throw new Exception("慢源阻塞换源或成功后未停止");
  bool cancel=false;
  var pending=ProbeRoutes(jobs.Skip(5),rows=>{accepted++;return Task.FromResult(true);},()=>cancel);
  cancel=true;
  try{await pending;throw new Exception("取消未生效");}catch(OperationCanceledException){}
  if(accepted!=2||!gates[5].Task.IsCanceled)throw new Exception("取消后仍在换源");
  Log("PASS 4 路并发、慢源未返回时完成切换、失败补位、成功及返回后取消");
  var original=sources;var oldParent=parent;var oldVersions=versions;bool saved=autoSwitch;
  try{
   autoSwitch=true;
   var site=new Catalog{Name="本地样例",Key="test"};
   sources=new List<Source>{new Source{Name=site.Name,Site=site,Category="catalog"}};
   var backup=new Entry{Site=site,Title="换源样例",Year="2025",FilmId="gy:1",NativeRow=new Dictionary<string,object>{
    {"vod_name","换源样例"},{"vod_year","2025"},{"vod_play_url","01$https://example.org/1.m3u8#02$https://example.org/2.m3u8"}}};
   var failed=new Entry{Site=new Catalog{Name="失败样例",Key="test"},Title=backup.Title,Year=backup.Year,FilmId="invalid",Versions=new[]{backup}};
   var eps=await OpenFilm(failed,()=>false);
   if(eps.Count!=2||eps[0].Site!=site)throw new Exception("分集未复用聚合条目");
   parent=new List<Entry>{failed};versions=failed.Versions;
   var first=new Entry{Site=failed.Site,Series=failed.Title,Year=failed.Year,Title="第2集"};
   Entry[] queue=null;
   var active=await TryRoutes(first,new[]{first},e=>{
    if(e==first)throw new Exception("forced");
    return Task.FromResult(true);
   },()=>false,true,q=>queue=q);
   if(active.Site!=site||active.Title!="02"||queue==null||queue.Length!=2)throw new Exception("备用集数或播放列表错误");
   site.Key="光影";failed.Site.Key="热播";
   first.PlayId="https://example.org/first.m3u8";
   var broken=new Entry{Site=first.Site,Title="02",Series=first.Series,Year=first.Year,PlayId="https://example.org/error.m3u8"};
   var wrong=new Entry{Site=first.Site,Title="02",Series=first.Series,Year="1999",PlayId="https://example.org/wrong.m3u8"};
   var local=new[]{first,wrong,broken};
   var ready=new WarmRoute();int checks=0;
   await PrimeRoute(first,local,ready,CancellationToken.None,(ep,token)=>{
    checks++;return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep==broken?"<html>error</html>":"#EXTM3U\n#EXTINF:5,\n1.ts"));
   });
   if(checks!=2||ready.Selected==null||ready.Selected.Site!=site||ready.Selected.Title!="02"||ready.Pool.Length!=2)
    throw new Exception("同集清单筛选失败");
   int opens=0;
   active=await TryRoutes(first,local,e=>{
    opens++;if(e==first)throw new Exception("forced");
    return Task.FromResult(true);
   },()=>false,true,q=>queue=q,ready);
   if(opens!=2||active!=ready.Selected||queue!=ready.Pool)throw new Exception("未优先使用预检的分集队列");
   var slow=new TaskCompletionSource<byte[]>();
   var groups=new[]{new[]{first},new[]{wrong,broken},eps.ToArray()}.Select(group=>
    new Func<CancellationToken,Task<List<Entry>>>(t=>Task.FromResult(group.ToList()))).ToArray();
   checks=opens=0;
   var winner=await ProbeEpisodes(first,groups,(ep,t)=>{
    checks++;
    if(ep==first){t.Register(()=>slow.TrySetCanceled());return slow.Task;}
    return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep==broken?"<html>error</html>":"#EXTM3U\n#EXTINF:5,\n1.ts"));
   },e=>{opens++;return Task.FromResult(true);},()=>false);
   if(winner==null||winner.Selected!=eps[1]||winner.Pool.Length!=2||checks!=3||opens!=1||!slow.Task.IsCanceled)
    throw new Exception("慢清单阻塞换源或重复打开");
   winner=await ProbeEpisodes(first,groups.Skip(1),(ep,t)=>Task.FromResult(new byte[0]),
    e=>Task.FromResult(e==eps[1]),()=>false);
   if(winner==null||winner.Selected!=eps[1])throw new Exception("清单预检失败后未保留原线路");
   Log("PASS 跨源清单并行检查、取消慢请求、单次打开与预检失败回退");
   var duplicate=new Entry{Site=new Catalog{Key="糯米",Name="糯米"},Series=first.Series,Title=first.Title,
    Year=first.Year,Label="线路2",PlayId=first.PlayId};
   var different=new Entry{Site=duplicate.Site,Series=first.Series,Title=first.Title,Year=first.Year,
    Label="线路2",PlayId=first.PlayId,Referer="https://example.org/"};
   var repeated=new[]{first,duplicate,different};
   var declared=new Entry{Site=new Catalog{Key="external",Api="https://example.org/api",Format="1"},PlayId=first.PlayId};
   if(PlaybackKey(declared)!=PlaybackKey(first))throw new Exception("标准片库未识别共享线路");
   declared.PlayId+="?v=2";
   if(PlaybackKey(declared)==PlaybackKey(first))throw new Exception("忽略了清单查询参数");
   declared.PlayId=first.PlayId+"|User-Agent=Second";
   if(PlaybackKey(declared)==PlaybackKey(first))throw new Exception("忽略了清单请求头");
   opens=0;
   active=await TryRoutes(first,repeated,e=>{
    opens++;if(e!=different)throw new Exception("HTTP 404");
    return Task.FromResult(true);
   },()=>false,true,q=>queue=q);
   if(active!=different||opens!=2||queue!=repeated)throw new Exception("同地址去重或请求头区分错误");
   checks=opens=0;
   var batch=new[]{new Func<CancellationToken,Task<List<Entry>>>(t=>Task.FromResult(repeated.ToList()))};
   winner=await ProbeEpisodes(first,batch,(ep,t)=>{
    checks++;return Task.FromResult(System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:5,\n1.ts"));
   },e=>{opens++;return Task.FromResult(true);},()=>false,new HashSet<string>{PlaybackKey(first)});
   if(winner==null||winner.Selected!=different||checks!=1||opens!=1)throw new Exception("同地址重复检查");
   Log("PASS 不同片库共享 HLS 地址只检查和打开一次，独立请求头仍可重试");
   declared.Title=first.Title;declared.Year=first.Year;declared.Series=first.Series;
   declared.Site.Referer="https://example.org/";
   var header=new PlaybackHeaders();
   if(!ProbeHls(declared)||FeedHls(declared,header)!=first.PlayId||header.Agent!="Second"||
      header.Referer!=declared.Site.Referer)throw new Exception("订阅清单请求参数不一致");
   declared.Site.Format="4";
   if(ProbeHls(declared))throw new Exception("T4 不可直接检查");
   declared.Site.Format="0";
   var insecure=declared.CopyWebRow();insecure.PlayId="http://example.org/live.m3u8";
   if(ProbeHls(insecure)||!ProbeHls(declared))throw new Exception("订阅清单范围错误");
   var page=first.CopyWebRow();page.Site=new Catalog{Key=PdKey};
   var routes=new[]{page,declared}.Select(x=>new Func<CancellationToken,Task<List<Entry>>>(t=>Task.FromResult(new List<Entry>{x})));
   opens=checks=0;
   winner=await ProbeEpisodes(first,routes,async (ep,t)=>{
    checks++;await Task.Delay(40,t);
    return System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\n2.ts");
   },e=>{opens++;return Task.FromResult(true);},()=>false);
   if(winner==null||winner.Selected!=declared||opens!=1||checks!=1)throw new Exception("网页抢占了已就绪的订阅线路");
   winner=await ProbeEpisodes(first,routes,(ep,t)=>Task.FromResult(new byte[0]),e=>Task.FromResult(true),()=>false);
   if(winner==null||winner.Selected!=page)throw new Exception("订阅清单无效时未保留网页线路");
   Log("PASS XML、JSON 订阅清单范围和请求头，直链优先，失败后保留官网");
   var backups=Enumerable.Range(1,6).Select(n=>{
    var feed=new Catalog{Key="fixture"+n,Name="样例"+n,Format="1",Api="https://example.org/api/"+n,Changeable=n!=5};
    return new Entry{FilmId="1",Site=feed,Title=first.Series,Year=first.Year,NativeRow=new Dictionary<string,object>{
     {"vod_id","1"},{"vod_name",first.Series},{"vod_year",first.Year},
     {"vod_play_url","01$https://example.org/1.m3u8#02$https://example.org/"+n+"/2.m3u8"}}};
   }).ToArray();
   versions=backups;sources=backups.Select(x=>new Source{Site=x.Site,Name=x.Site.Name}).ToList();
   ready=new WarmRoute();checks=0;
   await PrimeRoute(first,new[]{first},ready,CancellationToken.None,(ep,t)=>{
    checks++;
    return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(ep.Site==backups[5].Site?"#EXTM3U\n#EXTINF:3,\n2.ts":"invalid"));
   });
   if(checks!=5||ready.Selected==null||ready.Selected.Site!=backups[5].Site||ready.Pool.Length!=2)
    throw new Exception("标准片库预检补位或换源权限错误");
   Log("PASS 前四源清单无效，跳过禁用换源的第 5 个来源，第 6 个来源补位");
   Log("PASS 同集预检跳过错年、错集和网页，优先切到其他来源完整队列");
   Log("PASS 离线复用聚合条目，分集和播放失败均切到同名片，第 2 集及完整队列一致");
  }finally{sources=original;parent=oldParent;versions=oldVersions;autoSwitch=saved;}
 }
 async Task CheckWarmPlayback(){
  const string path="https://media.example.org/main.m3u8?id=1",referrer="https://example.org/";
  var direct=new Uri(path);
  var fixture=new WarmRoute();
  var bytes=System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXTINF:4,\npart.ts\n#EXT-X-ENDLIST\n");
  var key=HlsKey(path,desktop,referrer);
  Func<string,Task<byte[]>> unexpected=child=>{throw new Exception("意外请求子清单");};
  await fixture.Verify(key,path,direct,bytes,unexpected,CancellationToken.None);
  if(fixture.Take(path,mobile,referrer)!=null||fixture.Take(path,desktop,null)!=null||
     fixture.Take(path+"2",desktop,referrer)!=null||fixture.Take(path,desktop,referrer).Playlist!=bytes||
     fixture.Take(path,desktop,referrer)!=null)throw new Exception("预检清单未按请求隔离或重复复用");
  var master=System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=123\nv.m3u8\n");
  await fixture.Verify(key,path,new Uri(direct,"redirect.m3u8"),master,unexpected,CancellationToken.None);
  await fixture.Verify(key,path,direct,System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\npart.ts\n"),unexpected,CancellationToken.None);
  await fixture.Verify(key,path,direct,System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=123\nhttps://other.example.org/v.m3u8\n"),unexpected,CancellationToken.None);
  if(fixture.Take(path,desktop,referrer)!=null)throw new Exception("误用跳转、滚动或跨站预检清单");
  var bad=await fixture.Verify(key,path,direct,master,child=>Task.FromResult(System.Text.Encoding.UTF8.GetBytes("<html>404</html>")),CancellationToken.None);
  if(HlsManifest(bad)||fixture.Take(path,desktop,referrer)!=null)throw new Exception("子清单错误页被选中");
  using(var cancel=new CancellationTokenSource()){
   try{
    await fixture.Verify(key,path,direct,master,child=>{cancel.Cancel();return Task.FromResult(bytes);},cancel.Token);
    throw new Exception("取消后仍复用子清单");
   }catch(OperationCanceledException){if(fixture.Take(path,desktop,referrer)!=null)throw new Exception("取消后仍缓存");}
  }
  var verified=await fixture.Verify(key,path,direct,master,child=>Task.FromResult(bytes),CancellationToken.None);
  var accepted=fixture.Take(path,desktop,referrer);
  if(verified!=bytes||accepted==null||accepted.Url!="https://media.example.org/v.m3u8"||accepted.Playlist!=bytes)
   throw new Exception("预检子清单定位或复用错误");
  Log("PASS 同站单画质子清单内容检查、错误页过滤、取消及完整清单复用");
  Log("PASS 预检清单一次性复用、查询参数和请求头隔离、滚动清单、跳转及跨站限制");
  var saved=list;var oldParent=parent;var oldVersions=versions;
  try{
   var from=Providers("仙逆",false).First(s=>s.Name=="热播");
   var rows=await Equivalent(from,from.Url,"2023",()=>false);
   if(rows==null)throw new Exception("热播未找到仙逆");
   var reference=rows.First(e=>EpisodeKey(e.Title)==EpisodeKey("01"));
   var first=new Entry{Site=reference.Site,Series=reference.Series,Title=reference.Title,Year=reference.Year,
    Label="模拟慢线路",PlayId="https://example.org/slow.m3u8"};
   parent=null;versions=null;
   var pool=new[]{first}.Concat(rows).ToArray();
   var standby=new WarmRoute{Trace=true};
   var timer=System.Diagnostics.Stopwatch.StartNew();
   bool failedCheck=false;
   {
    var active=await TryRoutes(first,pool,async e=>{
     if(e==first){
      var pending=new TaskCompletionSource<bool>();
      if(HasMpv)await WaitForMedia(e,pool,standby,pending.Task,pending.Task,16000);
      else using(var stop=new CancellationTokenSource()){
       var warm=WarmDeadline(e,pool,standby,stop.Token);
       try{
        var initial=await WaitForDecoder(pending.Task,pending.Task,5500,warm);
        if(initial==warm)throw new Exception("原生播放器过早换源");
        var fallback=await WaitForDecoder(pending.Task,pending.Task,9500,warm);
        if(fallback!=warm)throw new Exception("内嵌回退丢失备用线路");
       }finally{stop.Cancel();}
      }
      failedCheck=timer.ElapsedMilliseconds<7950||timer.ElapsedMilliseconds>=11000||standby.Selected==null;
      Log("模拟首选无响应，首选等待结束 "+timer.ElapsedMilliseconds+"ms");
      throw new TimeoutException();
     }
     if(e!=standby.Selected||!MatchEpisode(first,e)||!standby.Pool.Contains(e))throw new Exception("未选择已预检的同集");
     list=standby.Pool.ToList();
     var deck=new Deck(this,e,true);
     try{await deck.Start(true,prepared:standby);if(!HasMpv)deck.AssertFrames();}finally{deck.Close();}
    },()=>failedCheck,true,q=>pool=q,standby);
    if(active!=standby.Selected||pool!=standby.Pool||timer.ElapsedMilliseconds<7950)throw new Exception("预检队列发生变化");
    Log("PASS 模拟首选超时，热播真实同集主窗口实播 "+active.Label);
   }
  }finally{list=saved;parent=oldParent;versions=oldVersions;}
 }
 async Task CheckStall(){
  var saved=list;bool enabled=autoSwitch;
  try{
   autoSwitch=true;
   var from=Providers("吞噬星空",false).First(s=>s.Name=="热播");
   var rows=await Equivalent(from,from.Url,"",()=>false);
   if(rows==null)throw new Exception("热播未找到测试节目");
   var first=rows.First(e=>EpisodeKey(e.Title)==EpisodeKey("01"));
   list=new List<Entry>{first};
   var deck=new Deck(this,first,true);
   try{await deck.Start(true);await deck.VerifyStall();}
   finally{deck.Close();}
  }finally{autoSwitch=enabled;list=saved;}
 }
 async Task CheckPair(bool plugins=false){
  string title=plugins?"仙逆":"爱情来了2026";
  var pair=plugins?new[]{"比特","巴士动漫"}:new[]{"奶酪","韩迷"};
  var original=sources;
  try{
   foreach(var target in pair){
    sources=original.Where(s=>s.Site!=null&&pair.Contains(s.Name)).ToList();
    var from=Providers(title,false).Single(s=>s.Name!=target);
    var entries=await Equivalent(from,title,plugins?"":"2026",()=>false);
    if(entries==null)throw new Exception(from.Name+" 无匹配节目");
    list=entries;
    var start=list.First(e=>EpisodeKey(e.Title)==EpisodeKey("01"));
    if(plugins){
     // Simulate a failed first line without sending an invalid request to a provider.
     start.Site=new Catalog{Name=from.Name,Key="test"};
     list=new List<Entry>{start};
    }
    start.PlayId="forced-failure";
    var deck=new Deck(this,start,true);
    try{
     await deck.Start(true,true);
     if(deck.Actual!=target)throw new Exception("实际来源 "+deck.Actual);
     Log("PASS "+title+" 第1集 "+from.Name+" -> "+target);
    }finally{deck.Close();}
   }
  }finally{sources=original;}
 }
 async Task CheckMovieSwitch(){
  const string title="唐人街探案2";
  var saved=sources;var before=list;bool enabled=autoSwitch;
  try{
   autoSwitch=true;
   sources=saved.Where(x=>x.Site!=null&&(x.Name=="光影"||x.Name=="奶酪")).ToList();
   var from=Providers(title,false).Single(x=>x.Name=="光影");
   var entries=await Equivalent(from,title,"2018",()=>false,null,CancellationToken.None,"电影");
   if(entries==null||entries.Count!=1||entries[0].WorkType!="电影")throw new Exception("未核实光影电影版");
   var first=entries[0].CopyWebRow();first.PlayId="forced-failure";
   list=new List<Entry>{first};
   var deck=new Deck(this,first,true);
   try{
    await deck.Start(true,true);
    if(deck.Actual!="奶酪")throw new Exception("未换到奶酪电影版");
    Log("PASS 电影版 "+title+" 2018 光影 "+first.Title+" 中断，奶酪主窗口实播");
   }finally{deck.Close();}
  }finally{sources=saved;list=before;autoSwitch=enabled;}
 }
 async Task CheckWorkTypes(){
  var data=Json(@"{'list':[
   {'vod_name':'同名','vod_year':'2024','type_name':'动作片','vod_id':'1','vod_play_url':'01$https://example.org/film.m3u8'},
   {'vod_name':'同名','vod_year':'2024','type_name':'国产剧','vod_id':'2','vod_play_url':'01$https://example.org/a.m3u8#02$https://example.org/b.m3u8'}]}");
  var a=new Catalog{Name="甲",Key="光影"};
  var b=new Catalog{Name="乙",Key="奶酪"};
  var left=NativeCards(a,data,"gy");var right=NativeCards(b,data,"nl");
  var groups=GroupFilms(left.Concat(right).ToList(),"同名");
  if(groups.Count!=2||groups.Any(g=>g.WorkType==null||!g.PosterDetail.Contains(g.WorkType)||g.Versions==null||g.Versions.Length!=2||
     g.Versions.Any(f=>f.WorkType!=g.WorkType))||JoinRebo(left.Take(1).ToList(),right.Skip(1).ToList(),1).Count!=2)
   throw new Exception("电影和剧集混入同一版本");
  var film=(await ReadFilm(left[0])).Single();
  var show=(await ReadFilm(left[1])).First();
  var alternate=(await ReadFilm(right[1])).First();
  alternate.PlayId="https://example.org/alternate.m3u8";
  if(await Equivalent(new Source{Site=b},"同名","2024",()=>false,right[0],CancellationToken.None,"剧集")!=null)
   throw new Exception("详情换源误选电影");
  if(film.WorkType!="电影"||show.WorkType!="剧集"||MatchEpisode(film,show)||!MatchEpisode(show,alternate)||
     ParseEpisodes(left[0],Items(data,"list").Last()).Any())throw new Exception("详情或分集类型不符");
  var unknown=film.CopyWebRow();unknown.WorkType=null;
  if(MatchEpisode(show,unknown))throw new Exception("单条 01 误判为连续剧");
  var updating=show.CopyWebRow();updating.Single=true;
  if(!MatchEpisode(updating,alternate))throw new Exception("同剧更新进度不同导致误拒绝");
  var called=new List<Entry>();
  var winner=await TryRoutes(show,new[]{show,film,alternate},e=>{
   called.Add(e);
   if(e==show)throw new Exception("模拟中断");
   return Task.CompletedTask;
  },()=>false,true,pool=>{});
  if(winner!=alternate||!called.SequenceEqual(new[]{show,alternate}))throw new Exception("换源尝试了错误类型");
  Log("PASS 同名同年片剧分组、01 分集、详情冲突、更新进度和中断换源隔离");
 }
 async Task CheckSearchTiming(){
  ChangeTab(true);
  foreach(var term in new[]{"仙逆","吞噬星空"}){
   var providers=Providers(term,true).ToList();
   var src=new Source{Category="all",Name=term,Url=term};
   parent=null;sub=src;page=1;loading=true;list=new List<Entry>();
   var clock=System.Diagnostics.Stopwatch.StartNew();
   var pending=SearchAll(src,1,++version);
   while(!pending.IsCompleted&&list.Count==0)await Task.WhenAny(pending,Task.Delay(25));
   var first=clock.ElapsedMilliseconds;
   await pending;
   var matches=list.SelectMany(x=>x.Versions??new[]{x}).Where(x=>x.Title==term).ToList();
   Log("全源耗时 "+term+" 首批 "+first+"ms 总计 "+clock.ElapsedMilliseconds+"ms "+src.SearchSummary);
   foreach(var provider in providers){
    string timing;
    if(!scopeTiming.TryGetValue(ScopeKey(provider),out timing))throw new Exception("缺少来源耗时");
    Log("检索计时 "+provider.Name+" "+timing);
   }
   if(matches.Count==0)throw new Exception("未命中目标片名");
   foreach(var card in list.Where(x=>x.Title==term&&x.Versions!=null))
    Log("全源分组 "+card.Title+" "+card.Year+" "+String.Join("、",card.Versions.Select(v=>Origin(v)+(v.Title==term?"":"（"+v.Title+"）"))));
   Log("PASS 全源同名 "+term+" "+String.Join("、",matches.Select(Origin).Distinct()));
  }
 }
 async Task CheckRoutes(){
  if(EpisodeKey("01")!=EpisodeKey("第1集")||EpisodeKey("02")==EpisodeKey("1")||MatchEpisode(new Entry{Series="信号",Year="2016",Title="1"},new Entry{Series="信号",Year="2026",Title="1"}))throw new Exception("分集匹配错误");
  nav.ItemsSource=VodNavigation();
  Find<TextBlock>("info").Text="饭太硬    /    点播源   "+nav.Items.Count;
  Find<Button>("vod").Background=selected;
  var src=new Source{Category="all",Name="吞噬星空",Url="吞噬星空"};
  sub=src;loading=true;Find<TextBlock>("heading").Text=src.Name;
  Adjust();Find<TextBlock>("page").Text="第 1 页";
  await SearchAll(src,1,++version);await Task.Delay(1000);Capture(w,"search.png");
  var results =list.SelectMany(f=>f.Versions??new[]{f}).ToList();
  Log("聚合 "+results.Count+" -> "+list.Count+" "+String.Join("、",results.Select(Origin).Distinct()));
  var candidates=results.Where(e=>e.Site!=null&&e.Site.Changeable&&e.Title==src.Url)
   .OrderBy(e=>Origin(e)=="光影"?0:Origin(e)=="热播"?2:1).ToArray();
  if(candidates.Select(Origin).Distinct().Count()<2)throw new Exception("同名换源测试需要至少两个响应源");
  Entry start=null;
  foreach(var film in candidates){
   try{
    var rows=await ReadFilm(film);
    start=rows.FirstOrDefault(x=>EpisodeKey(x.Title)==EpisodeKey("01"));
    if(start!=null)break;
   }catch(Exception err){Log(Origin(film)+" "+err.Message);}
  }
  if(start==null)throw new Exception("未找到第一集");
  list=new List<Entry>{start};
  int calls=0;
  try{
   await TryRoutes(start,list.ToArray(),e=>{calls++;throw new Exception("forced");},()=>false,false,_=>{});
  }catch(Exception ex){if(ex.Message!="forced")throw;}
  if(calls!=1)throw new Exception("禁用换源无效");
  Log("PASS 已禁止错集、年份冲突和关闭自动换源时的重试");
  start.Site=new Catalog{Name=Origin(start),Key="test"};
  start.PlayId="forced-failure"; // Exercise fallback before opening mpv.
  var deck=new Deck(this,start,true);
  try{await deck.Start(true,true);Log("实际来源 "+deck.Actual);if(deck.Actual==Origin(start))throw new Exception("原来源可用，未触发换源");Log("PASS 同名同集自动换源");}
  finally{deck.Close();}
 }
}
