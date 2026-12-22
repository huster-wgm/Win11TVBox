using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 sealed class ChannelSearch {
  internal CancellationTokenSource Stop;
  internal List<Entry> Hits=new List<Entry>();
  internal HashSet<string> Seen=new HashSet<string>();
  internal Source Scope;
  internal string Term,Previous,Heading;
  internal int Done,Failed,Total;
  internal bool Pending,Expanded;
  internal List<Entry> Visible(){
   var matches=Hits.Where(x=>Scope==null||x.PlaylistSource==Scope).ToList();
   var stations=new Dictionary<string,List<Entry>>();
   var visible=new List<Entry>();
   foreach(var item in matches){
    item.ChannelInfo=null;
    string id=Expanded||item.Room!=null?"":StationId(item.Title);
    if(id==""){visible.Add(item);continue;}
    List<Entry> group;
    if(!stations.TryGetValue(id,out group)){
     stations[id]=group=new List<Entry>();visible.Add(item);
    }
    group.Add(item);
   }
   foreach(var group in stations.Values.Where(g=>g.Count>1))
    group[0].ChannelInfo=group.Select(x=>x.PlaylistSource).Distinct().Count()+" 份列表 · "+group.Count+" 条线路";
   for(int i=0;i<visible.Count;i++)visible[i].Number=(i+1).ToString("D2");
   return visible;
  }
  internal void Add(IEnumerable<Entry> items){
   var station=StationId(Term);
   foreach(var e in items){
    bool match=station.StartsWith("CCTV",StringComparison.Ordinal)
     ?station==StationId(e.Title)
     :(e.Title+" "+e.ChannelGroup+" "+e.Id).IndexOf(Term,StringComparison.OrdinalIgnoreCase)>=0||
       (station!=""&&station==StationId(e.Title));
    if(!match||!Seen.Add(e.Url+"\n"+e.UA+"\n"+e.Referer))continue;
    var hit=e.CopyWebRow();
    // Keep search local even when channel logos are hosted elsewhere.
    hit.Image=null;
    hit.ChannelSource=e.PlaylistSource.Caption;
    hit.Detail=hit.ChannelSource+"   ·   "+hit.Detail;
    hit.Number=(Hits.Count+1).ToString("D2");
    Hits.Add(hit);
   }
  }
 }
 ChannelSearch channelSearch;
 void ClearChannelSearch(){
  var old=channelSearch;if(old==null)return;
  channelSearch=null;
  if(old.Stop!=null)old.Stop.Cancel();
  status.Text=old.Previous;Find<TextBlock>("heading").Text=old.Heading;
 }
 void ChannelButtons(StackPanel strip){
  var state=channelSearch;
  var back=new Button{Content="返回频道",ToolTip="清空搜索并恢复原分组 (Esc)"};
  back.Click+=(s,e)=>query.Clear();strip.Children.Add(back);
  var select=new Button{Content=(state.Scope==null?"全部列表":state.Scope.Caption)+"  ▾",Background=selected,MaxWidth=210};
  select.Click+=(s,e)=>{
   var menu=new ContextMenu{PlacementTarget=select,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
   foreach(var source in new Source[]{null}.Concat(state.Hits.Select(x=>x.PlaylistSource).Distinct())){
    var item=new MenuItem{Header=source==null?"全部列表":source.Caption,IsChecked=source==state.Scope};
    item.Click+=(sender,ev)=>{if(channelSearch!=state)return;state.Scope=source;livePage=0;Filter();};
    menu.Items.Add(item);
   }
   menu.IsOpen=true;
  };
  strip.Children.Add(select);
  var toggle=new Button{Content=state.Expanded?"合并频道":"展开线路",ToolTip="仅合并同编号央视和同名卫视频道"};
  toggle.Click+=(s,e)=>{state.Expanded=!state.Expanded;livePage=0;Filter();};
  strip.Children.Add(toggle);
  strip.Children.Add(new TextBlock{Text="  "+state.Done+" / "+state.Total+" 份列表"+(state.Failed==0?"":"，"+state.Failed+" 份未加载"),VerticalAlignment=VerticalAlignment.Center});
 }
 IEnumerable<Source> ChannelFeeds(Source current){
  return sources.Where(x=>x.Category==null&&x.Room==null&&(x.InlineChannels||Media(x.Url)))
   .OrderByDescending(x=>x==current).GroupBy(x=>new{x.Url,x.UA,x.Referer,Inline=x.InlineChannels?x:null}).Select(g=>g.First());
 }
 static async Task<List<Entry>> ReadChannels(Source src,SemaphoreSlim gate,CancellationToken stop,bool refresh=false){
  stop.ThrowIfCancellationRequested();
  if(src.InlineChannels||(!refresh&&src.Channels!=null&&DateTime.UtcNow<src.ChannelsUntil))return src.Channels;
  if(gate!=null)await gate.WaitAsync(stop);
  try{
   var data=await Get(src.Url,src.UA??"Mozilla/5.0",stop,src.Referer);
   var entries=await Task.Run(()=>Playlist(Encoding.UTF8.GetString(data),src),stop);
   stop.ThrowIfCancellationRequested();
   if(entries.Count>0&&entries.Count<=10000){
    src.Channels=entries;src.ChannelsUntil=DateTime.UtcNow.AddMinutes(2);
   }
   return entries;
  }finally{if(gate!=null)gate.Release();}
 }
 async Task SearchChannels(string term){
  if(!IsLive||InRooms||loading)return;
  ClearChannelSearch();
  var current=nav.SelectedItem as Source;
  var feeds=ChannelFeeds(current).ToList();
  using(var stop=new CancellationTokenSource(12000))
  using(var gate=new SemaphoreSlim(5)){
   var heading=Find<TextBlock>("heading");
   var state=channelSearch=new ChannelSearch{Stop=stop,Term=term,Total=feeds.Count,Pending=true,Previous=status.Text,Heading=heading.Text};
   heading.Text="直播  ·  全部列表";
   livePage=0;
   if(list.Count>0&&feeds.Remove(current)){state.Add(list);state.Done++;}
   var jobs=feeds.Select(x=>ReadChannels(x,gate,stop.Token)).ToList();
   status.Text="正在搜索全部直播列表…";Filter();
   while(jobs.Count>0){
    var job=await Task.WhenAny(jobs);jobs.Remove(job);
    try{
     var items=await job;
     if(items.Count==0)state.Failed++;
     else if(channelSearch==state)state.Add(items);
    }catch(Exception){state.Failed++;}
    state.Done++;
    if(channelSearch==state&&jobs.Count>0)Filter(true);
   }
   state.Stop=null;state.Pending=false;
   if(channelSearch!=state)return;
   if(activeDeck==null)status.Text="直播搜索   ·   "+state.Hits.Count+" 条线路   ·   Esc 返回原列表";
   Filter(true);
  }
 }
 async Task CheckChannelSearch(){
  var fixture=new ChannelSearch{Term="CCTV-5"};
  var sample=Playlist("CCTV5,https://example.org/a\nCCTV-5,https://example.org/b\nCCTV5+,https://example.org/c",new Source{Name="测试"});
  fixture.Add(sample);fixture.Add(sample);
  if(fixture.Hits.Count!=2||fixture.Visible().Count!=1||sample.Any(x=>x.ChannelInfo!=null))throw new Exception("频道编号匹配或副本隔离失败");
  ChangeTab(false);
  for(int i=0;i<250&&loading;i++)await Task.Delay(100);
  if(loading||list.Count==0)throw new Exception("原直播列表未加载");
  var before=list;var group=channelGroup=list[0].ChannelGroup;
  query.Text="卫视";
  var old=SearchChannels(query.Text);
  var timer=System.Diagnostics.Stopwatch.StartNew();
  query.Text="河南卫视";
  Find<Button>("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  var state=channelSearch;
  if(state==null)throw new Exception("未启动跨列表搜索");
  await old;
  for(int i=0;i<160&&state.Pending;i++)await Task.Delay(100);
  Log("直播检索 "+timer.ElapsedMilliseconds+"ms "+state.Done+"/"+state.Total+"，未加载 "+state.Failed+"，"+String.Join("、",state.Hits.GroupBy(x=>x.ChannelSource).Select(g=>g.Key+" "+g.Count())));
  if(state.Hits.Count<=liveQueue.Count||liveQueue.Count(x=>x.Title=="河南卫视")!=1)throw new Exception("未合并卫视频道");
  await Task.Delay(100);Capture(w,"channel-groups.png");
  var toggle=Find<StackPanel>("shortcuts").Children.OfType<Button>().Single(b=>Equals(b.Content,"展开线路"));
  toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  if(state.Pending||state!=channelSearch||state.Total!=5||state.Done!=state.Total||state.Hits.Select(x=>x.PlaylistSource).Distinct().Count()<2||
    liveQueue.Any(x=>!x.Title.Contains("河南卫视")||x.ChannelSource==null)||liveQueue.Count!=state.Hits.Count)throw new Exception("直播跨源或取消校验失败");
  var hit=liveQueue.First(x=>x.PlaylistSource!=nav.SelectedItem&&x.Room==null);
  state.Scope=hit.PlaylistSource;Filter();
  if(!liveQueue.Contains(hit)||liveQueue.Any(x=>x.PlaylistSource!=state.Scope))throw new Exception("来源筛选错误");
  state.Scope=null;Filter();rows.SelectedItem=hit;
  await Task.Delay(200);Capture(w,"channel-search.png");
  var deck=new Deck(this,hit,true);
  try{
   await deck.Start(true,true);
   Log("直播搜索选中 "+hit.ChannelSource+"，实际播放 "+deck.Actual);
  }finally{deck.Close();}
  if(rows.SelectedItem!=hit||channelSearch!=state)throw new Exception("未保留直播搜索选择");
  query.Clear();
  if(channelSearch!=null||list!=before||channelGroup!=group||liveQueue.Any(x=>x.ChannelGroup!=group))throw new Exception("未恢复原频道组");
  timer.Restart();
  query.Text="河南卫视";await SearchChannels(query.Text);
  if(channelSearch.Hits.Count!=state.Hits.Count||liveQueue.Count(x=>x.Title=="河南卫视")!=1)throw new Exception("再次搜索结果不一致");
  Log("重复直播检索 "+timer.ElapsedMilliseconds+"ms");
  query.Clear();
  Log("PASS 直播全列表检索、取消旧查询、筛选来源、跨列表主窗口播放和恢复分组");
 }
}
