using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Forms.Integration;
using System.Windows.Markup;
using System.Reflection;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 static void BindTimeline(Slider slider,Action<bool> dragging,Action<double> commit){
  slider.PreviewMouseDown+=(s,e)=>{
   if(e.ChangedButton!=MouseButton.Left)return;
   var track=slider.Template.FindName("PART_Track",slider) as Track;
   var hit=e.OriginalSource as DependencyObject;
   if(track==null||track.Thumb==null||hit==track.Thumb||hit!=null&&track.Thumb.IsAncestorOf(hit))return;
   e.Handled=true;
   var test=e as TimelineClick;
   SetTimelinePoint(slider,track,test==null?e.GetPosition(track):test.Position,commit);
  };
  slider.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((s,e)=>dragging(true)),true);
  slider.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((s,e)=>{
   dragging(false);
   if(!e.Canceled&&slider.IsVisible)commit(slider.Value);
  }),true);
 }
 // Exercise the routed preview event without moving the desktop pointer.
 sealed class TimelineClick:MouseButtonEventArgs {
  public readonly Point Position;
  public TimelineClick(Point position):base(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
   Position=position;RoutedEvent=Mouse.PreviewMouseDownEvent;
  }
 }
 static void TestTimelineClick(Slider slider,Track track,Point point){
  var hit=slider.InputHitTest(track.TranslatePoint(point,slider)) as UIElement;
  if(hit==null)throw new Exception("进度条未命中");
  var click=new TimelineClick(point);
  hit.RaiseEvent(click);
  if(!click.Handled)throw new Exception("进度条未处理左键单击");
 }
 static void SetTimelinePoint(Slider slider,Track track,Point point,Action<double> commit){
  if(track.ActualWidth<=track.Thumb.ActualWidth)return;
  double target=track.ValueFromPoint(point);
  if(double.IsNaN(target)||double.IsInfinity(target))return;
  slider.Value=Math.Max(slider.Minimum,Math.Min(slider.Maximum,target));
  commit(slider.Value);
 }
 Deck activeDeck;
 partial class Deck {
  DockPanel view;
  Grid library;
  string previousTitle,previousStatus;
  IInputElement previousFocus;
  WindowStyle style;
  ResizeMode resize;
  bool testingDeck;
  Entry[] pool;public string Actual{get;private set;}
  Window win; TV tv; Entry[] queue; int current; bool closed,paused,drag,fullscreen,muted; int rate;
  double pos,length; int width,height; int generation,trackGeneration;
  static readonly double[] rates={1,1.25,1.5,2,.75};
  Button play,skip,previous,mute,speed,full;
  ListBox episodes; Border drawer;
  bool audioOnly;
  string streamError; bool live,changing; Slider seek,volume; StackPanel bar;
  TextBlock clock,resolution;
  IPlayerEngine engine;
  bool systemVideo;
  bool DecoderActive{get{return engine!=null||systemVideo&&preview!=null&&!preview.closed&&preview.web.IsVisible&&Window.GetWindow(preview.web)==win;}}
  System.Windows.Forms.Panel panel;
  DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
  DispatcherTimer hide=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
  TaskCompletionSource<bool> opened;
  WindowState state;
  T Get<T>(string id)where T:class{return (T)view.FindName(id);}
  public Deck(TV owner,Entry ep,bool test){
   testingDeck=test;tv=owner;queue=owner.list.Where(x=>x.Site==ep.Site&&(Listening(ep.Site)||x.Label==ep.Label)&&(x.PlayId!=null||(x.LibPath!=null&&x.LibPath.StartsWith("/w/")))).ToArray();
   if(ep.Cid!=null||ep.EP!=null)queue=owner.list.Where(x=>ep.EP!=null?x.EP!=null:
    ep.IsBiliCollection?x.IsBiliCollection&&x.Label==ep.Label:!x.IsBiliCollection&&x.Cid!=null&&x.BV==ep.BV).ToArray();
   live=ep.LiveInput||ep.Label=="LIVE";
   if(live)queue=(owner.liveQueue??owner.list).Where(x=>x.Label=="LIVE").ToArray();
   pool=live?(owner.channelSearch==null?owner.list:owner.channelSearch.Hits).ToArray():owner.list.Where(x=>x.PlayId!=null||x.LibPath!=null&&x.LibPath.StartsWith("/w/")).ToArray();
   if(Lessons(ep.Site)||Music(ep.Site)||Replay(ep.Site))queue=pool=owner.rows.Items.Cast<Entry>().Where(x=>x.Site==ep.Site&&x.PlayId!=null).ToArray();
   if(ep.RabbitVideo)queue=pool=owner.rows.Items.Cast<Entry>().Where(x=>x.RabbitVideo).ToArray();
   if(Clips(ep.Site)){
    queue=pool=owner.rows.Items.Cast<Entry>().Where(x=>x.Site==ep.Site&&x.Cid!=null).ToArray();
    if(owner.InClips&&owner.query.Text.Trim()==""&&queue.SequenceEqual(owner.list)&&HasNextPage(owner.list,owner.page))
     nextClipPage=owner.page+1;
   }
   if(ep.LocalFile!=null)queue=pool=ep.DirectParts??owner.rows.Items.Cast<Entry>().Where(x=>x.LocalFile!=null).ToArray();
   if(ep.DirectInput)queue=pool=ep.DirectParts??new[]{ep};
   queue=CompleteSeriesQueue(ep,queue,pool,owner.autoSwitch);
   if(!queue.Contains(ep))queue=new[]{ep};current=Array.IndexOf(queue,ep);
   win=owner.w;
   view=(DockPanel)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Player.xaml"));
   library=owner.Find<Grid>("libraryView");
   bar=Get<StackPanel>("bar");seek=Get<Slider>("position");volume=Get<Slider>("volume");
   clock=Get<TextBlock>("clock");resolution=Get<TextBlock>("resolution");
   play=Get<Button>("play");mute=Get<Button>("mute");skip=Get<Button>("skip");speed=Get<Button>("speed");full=Get<Button>("full");
   previous=Get<Button>("previous");
   episodes=Get<ListBox>("episodes");drawer=Get<Border>("drawer");
   episodes.ItemsSource=queue;Get<TextBlock>("queueTitle").Text=(live?"频道":"播放列表")+"  ·  "+queue.Length;
   Get<Button>("queueButton").Click+=(s,e)=>ShowQueue();
   Get<Button>("closeQueue").Click+=(s,e)=>ShowQueue();
   episodes.PreviewMouseLeftButtonUp+=async(s,e)=>{
    var item=ItemsControl.ContainerFromElement(episodes,e.OriginalSource as DependencyObject) as ListBoxItem;
    if(item!=null)await Switch(Array.IndexOf(queue,(Entry)item.Content));
   };
   episodes.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;await Switch(episodes.SelectedIndex);}};
   Get<Button>("rewind").Click+=(s,e)=>Send("seek",-10,"relative");
   Get<Button>("forward").Click+=(s,e)=>Send("seek",10,"relative");
   Get<Button>("forward").IsEnabled=Get<Button>("rewind").IsEnabled=seek.IsEnabled=!live;
   previous.Click+=async(s,e)=>await Switch(current-1);
   panel=new System.Windows.Forms.Panel{BackColor=System.Drawing.Color.Black,TabStop=false};
   Get<WindowsFormsHost>("surface").Child=panel;
   play.Click+=(s,e)=>Send("cycle","pause");mute.Click+=(s,e)=>Send("cycle","mute");
   volume.ValueChanged+=(s,e)=>{Send("set","volume",volume.Value);if(muted&&!test)Send("set","mute",false);};
   speed.Click+=(s,e)=>{rate=(rate+1)%rates.Length;Send("set","speed",rates[rate]);speed.Content=rates[rate]+" ×";};
   comments=Get<Button>("comments");comments.Click+=(s,e)=>ToggleComments();SetupCommentSources();
   full.Click+=(s,e)=>Toggle();
   skip.Click+=async(s,e)=>{
    if(current+1==queue.Length&&nextClipPage>0)await AdvanceClipPage();
    else await Switch(current+1);
   };
   BindTimeline(seek,value=>drag=value,SeekTo);
   var last=System.Windows.Forms.Cursor.Position;motion.Tick+=(s,e)=>{var point=System.Windows.Forms.Cursor.Position;if(point!=last){last=point;Wake();}};
   hide.Tick+=(s,e)=>{hide.Stop();if(fullscreen&&!drag&&!bar.IsMouseOver&&!drawer.IsVisible)bar.Visibility=Visibility.Collapsed;};
   view.PreviewMouseMove+=(s,e)=>Wake();panel.MouseMove+=(s,e)=>Wake();
   Get<Button>("returnToLibrary").Click+=(s,e)=>Close();
   if(owner.activeDeck!=null)owner.activeDeck.Close();
   previousTitle=win.Title;previousStatus=owner.status.Text;previousFocus=Keyboard.FocusedElement;
   style=win.WindowStyle;resize=win.ResizeMode;
   owner.activeDeck=this;
   library.Visibility=Visibility.Hidden;
   owner.Find<Grid>("shell").Children.Add(view);
   view.UpdateLayout();
   view.Focus();
  }
  public void HandleKey(KeyEventArgs e){
   if(e.Key==Key.System&&e.SystemKey==Key.Left&&Keyboard.Modifiers==ModifierKeys.Alt){e.Handled=true;Close();return;}
   switch(e.Key){
    case Key.MediaPlayPause:
    case Key.Space: Send("cycle","pause");break;
    case Key.Left:if(!live)Send("seek",-10,"relative");break;
    case Key.Right:if(!live)Send("seek",10,"relative");break;
    case Key.Up:if(drawer.IsVisible)return;volume.Value+=5;break;
    case Key.Down:if(drawer.IsVisible)return;volume.Value-=5;break;
    case Key.D:ToggleComments();break;
    case Key.M:Send("cycle","mute");break;
    case Key.L:ShowQueue();break;
    case Key.F:Toggle();break;
    case Key.Escape:if(drawer.IsVisible)ShowQueue();else if(fullscreen)Toggle();else Close();break;
    default:return;}e.Handled=true;Wake();
  }
  void ShowQueue(){
   drawer.Visibility=drawer.IsVisible?Visibility.Collapsed:Visibility.Visible;
   if(live&&drawer.IsVisible&&!changing)ShowDirectRoutes();
   episodes.SelectedIndex=current;episodes.ScrollIntoView(queue[current]);Wake();
  }
  Entry[] StationRoutes(Entry item){
   if(!live||item.Room!=null||item.PlaylistSource==null)return new Entry[0];
   var cached=tv.ChannelFeeds(item.PlaylistSource)
    .Where(s=>s.Channels!=null&&(s.InlineChannels||DateTime.UtcNow<s.ChannelsUntil))
    .SelectMany(s=>s.Channels);
   return pool.Concat(cached).Where(e=>e.PlaylistSource!=null&&SameStation(item,e)).Concat(new[]{item})
    .GroupBy(e=>new{e.Url,e.UA,e.Referer}).Select(g=>g.Contains(item)?item:g.First()).ToArray();
  }
  void ShowStationRoutes(WrapPanel strip,Entry item){
   var routes=StationRoutes(item);
   if(routes.Length<2)return;
   var menu=new ContextMenu();
   var button=new Button{Content="同台线路  ·  "+routes.Length+"  ▾",ContextMenu=menu,ToolTip="选择已加载的同频道线路"};
   menu.PlacementTarget=button;
   menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
   button.Click+=(s,e)=>menu.IsOpen=true;
   foreach(var group in routes.GroupBy(e=>e.PlaylistSource)){
    int n=0;
    foreach(var route in group){
     var choice=new MenuItem{Header=group.Key.Caption+"  ·  "+(++n)+"  ·  "+route.ChannelGroup,
      ToolTip=Origin(route),MaxWidth=450,Tag=route,IsChecked=route==item,IsEnabled=route!=item};
     choice.Click+=async(s,e)=>{
      if(closed||changing||queue[current]!=item)return;
      int index=Array.IndexOf(queue,route);
      if(index>=0){await Switch(index);return;}
      queue=(Entry[])queue.Clone();queue[current]=route;
      episodes.ItemsSource=queue;episodes.SelectedIndex=current;episodes.ScrollIntoView(route);
      await Next();
     };
     menu.Items.Add(choice);
    }
   }
   strip.Visibility=Visibility.Visible;strip.Children.Add(button);
  }
  void ShowDirectTitles(WrapPanel strip,Entry item){
   var menu=new ContextMenu{MaxHeight=420};
   var button=new Button{Content="切换节目  ·  "+(item.DirectTitleIndex+1)+" / "+item.DirectTitles.Length+"  ▾",
    ContextMenu=menu,ToolTip=item.Series,Margin=new Thickness(0,0,5,5)};
   menu.PlacementTarget=button;
   menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
   button.Click+=(s,e)=>menu.IsOpen=true;
   foreach(var title in item.DirectTitles){
    bool selected=title.DirectTitleIndex==item.DirectTitleIndex;
    var choice=new MenuItem{Header=(title.DirectTitleIndex+1)+"  "+title.Series+"  ·  "+title.DirectParts.Length+" 项",
     Tag=title,IsChecked=selected,IsEnabled=!selected,MaxWidth=460,ToolTip=title.Series};
    choice.Click+=async(s,e)=>{
     if(closed||changing||queue[current]!=item||selected)return;
     queue=pool=title.DirectParts;current=0;
     episodes.ItemsSource=queue;episodes.SelectedIndex=current;episodes.ScrollIntoView(title);
     Get<TextBlock>("queueTitle").Text=(live?"频道":"播放列表")+"  ·  "+queue.Length;
     await Next();
    };
    menu.Items.Add(choice);
   }
   strip.Visibility=Visibility.Visible;strip.Children.Add(button);
  }
  void ShowDirectRoutes(){
   var strip=Get<WrapPanel>("directRoutes");
   strip.Children.Clear();strip.Visibility=Visibility.Collapsed;
   if(HasT4Choices){ShowT4Choices(strip);return;}
   var item=queue[current];
   if(Clips(item.Site)){ShowClipOptions(strip);return;}
   if(item.DirectTitles!=null)ShowDirectTitles(strip,item);
   if(live&&item.PlaylistSource!=null){ShowStationRoutes(strip,item);return;}
   if(item.DirectRoutes==null||item.DirectRoutes.Length<2)return;
   strip.Visibility=Visibility.Visible;
   foreach(var ep in item.DirectRoutes){
    var button=new Button{Content=ep.Label,ToolTip=ep.Detail,Tag=ep,IsEnabled=item!=ep,MaxWidth=216,
     Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,0,5,5)};
    if(ep==item)button.Background=tv.selected;
    button.Click+=async(s,e)=>await PickDirectRoute(ep);
    strip.Children.Add(button);
   }
  }
  async Task PickDirectRoute(Entry ep){
   if(changing||closed||queue[current]==ep||queue[current].DirectRoutes==null||!queue[current].DirectRoutes.Contains(ep))return;
   double resume=pos;
   queue=pool=ep.DirectParts;
   current=Array.IndexOf(queue,ep);
   episodes.ItemsSource=queue;episodes.SelectedIndex=current;
   await Next();
   if(!closed&&!live&&resume>4&&resume<length-3)Send("seek",resume,"absolute");
  }
  async Task Switch(int index){
   if(changing||index<0||index>=queue.Length||index==current){episodes.SelectedIndex=current;return;}
   current=index;await Next();
  }
  void Wake(){if(!fullscreen)return;bar.Visibility=Visibility.Visible;hide.Stop();hide.Start();}
  void Toggle(){
   fullscreen=!fullscreen;
   Get<DockPanel>("playerHeader").Visibility=fullscreen?Visibility.Collapsed:Visibility.Visible;
   if(fullscreen){motion.Start();state=win.WindowState;win.WindowState=WindowState.Normal;win.WindowStyle=WindowStyle.None;win.ResizeMode=ResizeMode.NoResize;win.WindowState=WindowState.Maximized;full.Content="\uE73F";full.ToolTip="退出全屏 (F)";Wake();}
   else{motion.Stop();hide.Stop();bar.Visibility=Visibility.Visible;win.WindowState=WindowState.Normal;win.WindowStyle=style;win.ResizeMode=resize;win.WindowState=state;full.Content="\uE740";full.ToolTip="全屏 (F)";}
  }
  void SeekTo(double target){
   if(!closed&&!live&&!drag&&length>0)Send("seek",target,"absolute");
  }
  void Send(params object[] cmd){
   if((string)cmd[0]=="seek"||cmd.Length>1&&Equals(cmd[1],"pause"))watch.Reset();
   if(localLayer!=null){
    if(Equals(cmd[0],"sub-remove")){SetLocalOverlay(null);return;}
    if(cmd.Length>2&&Equals(cmd[1],"sub-visibility")){
     localLayer.Visibility=(bool)cmd[2]?Visibility.Visible:Visibility.Collapsed;DrawLocalComments();return;
    }
   }
   if(preview!=null){CancelPreviewTrial();if(!preview.closed)previewCommands.Add(cmd);return;}
   if(bookPlayer!=null){if(!bookPlayer.closed)audioCommands.Add(cmd);return;}
   if(engine==null)return;
   try{engine.Send(cmd);}
   catch(InvalidOperationException ex){
    if((string)cmd[0]=="loadfile")throw;
    clock.Text=ex.Message;
   }
  }
  void Stop(bool keepAlbum=false){
   watch.Reset();
   CancelPreviewTrial();systemVideo=false;stationWinner=null;
   ClearComments();
   if(opened!=null)opened.TrySetCanceled();
   if(preview!=null){preview.Close();preview=null;previewCommands.Clear();Get<WindowsFormsHost>("surface").Visibility=Visibility.Visible;}
   if(bookPlayer!=null){
    audioCommands.Clear();
    if(!keepAlbum){bookPlayer.Close();bookPlayer=null;}
   }
   playingAlbum=null;
   if(engine!=null){engine.Dispose();engine=null;}
  }
  static string Stamp(double value){return TimeSpan.FromSeconds(Math.Max(0,value)).ToString(@"hh\:mm\:ss");}
  // Only count continuous samples from a responsive UI. Sleep and debugger stops are not buffering.
  sealed class ProgressWatch {
   long previous=-1,since;
   double last;
   public long Stalled{get;private set;}
   public WarmRoute Standby;
   public Task Pending;
   public System.Threading.CancellationTokenSource Probe;
   public void Reset(){
    previous=-1;Stalled=0;Standby=null;Pending=null;
    var old=Probe;Probe=null;
    if(old!=null){old.Cancel();old.Dispose();}
   }
   public bool Tick(long now,double position,bool enabled,bool live){
    if(!enabled){Reset();return false;}
    if(previous<0||now-previous>2500||now<previous||Math.Abs(last-position)>.05){
     if(Probe!=null)Reset();
     since=now;last=position;
    }
    previous=now;
    Stalled=now-since;
    if(Stalled<(live?15000:22000))return false;
    previous=-1;return true;
   }
  }
  readonly ProgressWatch watch=new ProgressWatch();
  bool canSwitchSeries;
  bool CanRecover(){
   var ep=queue[current];
   if(Replay(ep.Site))return !changing&&!closed&&tv.autoSwitch&&recoveries<2&&CanRetryReplay(ep);
   if(ep.Cid!=null||ep.EP!=null)return !changing&&!closed&&tv.autoSwitch&&recoveries<2&&biliHost!=null;
   if(ep.DirectInput)return !changing&&!closed&&tv.autoSwitch&&recoveries<2&&(ep.Room==LiveGzLabel||ep.DirectRoutes!=null&&ep.DirectRoutes.Length>1);
   return !changing&&!closed&&tv.autoSwitch&&recoveries<2&&ep.LocalFile==null&&
    (live||!String.IsNullOrWhiteSpace(ep.Series)&&!Listening(ep.Site)&&!Music(ep.Site)&&canSwitchSeries&&!IsMdd(ep.Site));
  }
  bool CheckProgress(ProgressWatch state,long now,double position){
   return state.Tick(now,position,!paused&&!drag&&opened.Task.Status==TaskStatus.RanToCompletion&&
    (live||length>position+3)&&CanRecover(),live);
  }
  async Task ProbeStall(ProgressWatch state,Entry first){
   state.Standby=new WarmRoute{Trace=testingDeck};
   // Use the gap between preflight (14s) and recovery (22s), leaving a dispatch margin.
   state.Probe=new System.Threading.CancellationTokenSource(7500);
   try{await tv.PrimeRoute(first,pool,state.Standby,state.Probe.Token,state.Standby.Probe);}
   catch(Exception){/* A failed preflight leaves the regular recovery path available. */}
  }
  WarmRoute SampleStandby(ProgressWatch state,long elapsed,double position,out bool due){
   due=CheckProgress(state,elapsed,position);
   if(!due){
    if(!live&&state.Stalled>=14000&&state.Probe==null&&ProbeHls(queue[current]))
     state.Pending=ProbeStall(state,queue[current]);
    return null;
   }
   var ready=state.Standby;
   state.Reset();
   return ready!=null&&ready.Selected!=null?ready:null;
  }
  Task CheckStallSample(Task pending,int run,long elapsed,bool simulate=false){
   if(testingDeck&&!simulate||pending!=null&&!pending.IsCompleted)return pending;
   bool due;
   var ready=SampleStandby(watch,elapsed,pos,out due);
   if(!due)return pending;
   // Keep reading the current player until a replacement starts. It may resume on its own.
   double stalledAt=pos;
   clock.Text="播放停滞，正在换源…";
   return Recover(simulate,()=>run==generation&&(paused||drag||Math.Abs(pos-stalledAt)>.05),ready);
  }
  async Task ReadEvents(IPlayerEngine player,int run){
   watch.Reset();
   var time=Stopwatch.StartNew();
   Task pendingRecovery=null;
   try{while(run==generation&&!closed&&engine==player){
    object val;
    var name=player.Poll(out val);
    if(name==null){
     pendingRecovery=CheckStallSample(pendingRecovery,run,time.ElapsedMilliseconds);
     await Task.Delay(32);continue;
    }
    if(name=="comments-ready"||name=="comments-error"){
     if(!commentTrack)continue;
     commentSources.IsEnabled=true;
    }
    if(name=="comments-error"){CommentsUnavailable("无法加载弹幕轨道");continue;}
    if(name=="comments-ready"){
     if(wantComments)CommentState("弹幕 开","隐藏弹幕");
     else Send("set","sub-visibility",false);
     continue;
    }
    if(name=="log"){
     int code=HttpFailure(val as string);
     if(code!=0)streamError=StreamFailure(code);
    }
    // The decoder can enqueue the HTTP warning just after its terminal event.
    if((name=="error"||name=="eof"&&!opened.Task.IsCompleted)&&HasMpv&&streamError==null){
     var grace=Stopwatch.StartNew();
     while(grace.ElapsedMilliseconds<250&&streamError==null){
      if(closed||generation!=run||engine!=player)return;
      object detail;
      var next=player.Poll(out detail);
      if(next==null){await Task.Delay(20);continue;}
      if(next=="log"){
       int code=HttpFailure(detail as string);
       if(code!=0)streamError=StreamFailure(code);
      }
     }
     if(closed||generation!=run||engine!=player)return;
    }
    if(name=="error"){clock.Text=streamError??"线路不可用";if(!opened.TrySetException(new Exception(streamError??"打开媒体失败，请切换线路。")))await Recover();return;}
    if(name=="eof"&&!opened.Task.IsCompleted){opened.TrySetException(new Exception(streamError??"媒体在开始播放前已结束"));return;}
    if(name=="eof"){
     if(live||length>0&&pos+10<length)await Recover();
     else if(!changing&&current+1<queue.Length){current++;await Next();}
     else if(!changing&&autoClipPage&&nextClipPage>0)await AdvanceClipPage();
     else if(!changing)clock.Text="播放结束";
     return;
    }
    switch(name){
     case "duration":length=Convert.ToDouble(val);seek.Maximum=length;break;
     case "time-pos":if(Convert.ToDouble(val)>pos)streamError=null;pos=Convert.ToDouble(val);if(localLayer!=null)DrawLocalComments();if(!drag)seek.Value=pos;break;
     case "pause":paused=Convert.ToBoolean(val);play.Content=paused?"\uE768":"\uE769";break;
     case "mute":muted=Convert.ToBoolean(val);mute.Content=muted?"\uE74F":"\uE767";break;
     case "width":width=Convert.ToInt32(val);break;
     case "height":height=Convert.ToInt32(val);break;
    }
    if(!live&&length>0)clock.Text=Stamp(pos)+"  /  "+Stamp(length);
    if(width>0&&height>0)resolution.Text=width+" × "+height;
    if(pos>0.7&&(audioOnly||width>0)&&(live||length>0)){opened.TrySetResult(true);}
   }}catch(Exception ex){if(run!=generation||closed||opened.TrySetException(ex))return;}
   if(run==generation&&!closed&&engine==player)await Recover();
  }
  int recoveries;
  double recoveryPosition;
  async Task Recover(bool simulated=false,Func<bool> restored=null,WarmRoute ready=null){
   if(!CanRecover()||testingDeck&&!simulated)return;
   recoveries++;double resume=pos;
   try{
    recoveryPosition=!live&&resume>4&&resume<length-3?resume:0;
    await Start(false,false,true,restored,ready);
    var native=engine as FramePlayer;
    if(!closed&&!live&&resume>4&&resume<length-3&&(native==null||!native.ResumedOnOpen||Math.Abs(pos-resume)>3))
     Send("seek",resume,"absolute");
   }catch(OperationCanceledException){
    if(closed)return;
    if(restored==null||!restored()){clock.Text="播放中断";return;}
    recoveries--;
    clock.Text=live?"LIVE":Stamp(pos)+"  /  "+Stamp(length);
   }catch(Exception ex){if(!closed){clock.Text="播放中断";tv.status.Text=win.Title=ex.Message;}}
   finally{recoveryPosition=0;}
  }
  public async Task VerifyWarmStall(string alternate){
   if(!testingDeck||live||pos<20||paused||changing)throw new Exception("多线测试起点不正确");
   var sample=new ProgressWatch();
   var first=queue[current];bool due;
   try{
    for(int pass=0;pass<2;pass++){
     for(int n=0;n<=14;n++){
      SampleStandby(sample,n*1000,25,out due);
      if(due||(sample.Pending!=null)!=(n==14))throw new Exception("预检时机错误 "+n);
     }
     if(pass==0){
      var token=sample.Probe.Token;
      SampleStandby(sample,15000,26,out due);
      if(!token.IsCancellationRequested||sample.Standby!=null||due)throw new Exception("进度恢复后未取消预检");
     }
    }
    await sample.Pending;
    WarmRoute ready=null;
    for(int n=15;n<=22;n++){
     ready=SampleStandby(sample,n*1000,25,out due);
     if(due!=(n==22))throw new Exception("停滞切换时机错误");
    }
    if(ready==null||Origin(ready.Selected)!=alternate||!MatchEpisode(first,ready.Selected))
     throw new Exception("停滞预检未找到同集");
    double before=pos;
    await Recover(true,null,ready);
    if(queue[current]!=ready.Selected||queue.Length<2)throw new Exception("未使用预检线路和分集");
    await WaitFor(()=>pos>=before-2&&pos<before+6,15000,"预检换源续播");
    double resumed=pos;
    var native=engine as FramePlayer;
    int initialFrames=native==null?0:native.Frames;
    await WaitFor(()=>pos>resumed+.7&&(native==null||native.Frames>initialFrames+2),6000,"预检换源后出画");
    AssertEmbedded();
    Log("PASS 模拟停滞 14 秒预检、恢复取消、22 秒切换，实播 "+Origin(first)+" -> "+Actual+" "+Stamp(before)+" -> "+Stamp(pos));
   }finally{sample.Reset();}
  }
  public async Task VerifyStall(){
   if(!testingDeck||live||pos<20||paused||changing)throw new Exception("测试起点不正确");
   var sample=new ProgressWatch();
   var first=queue[current];double before=pos;
   for(int n=0;n<=30;n++)
    if(sample.Tick(n*1000,n,true,false))throw new Exception("播放中误切");
   for(int n=0;n<=14;n++)
    if(sample.Tick(40000+n*1000,30,true,true))throw new Exception("休眠或短暂缓冲误切");
   if(!sample.Tick(55000,30,true,true))throw new Exception("直播停滞未触发");
   for(int phase=0;phase<4;phase++){
    paused=phase==0;drag=phase==1;tv.autoSwitch=phase!=2;
    for(int n=0;n<=(phase==3?21:30);n++)
     if(CheckProgress(sample,phase*31000+n*1000,before))throw new Exception("误触发换源 "+phase);
   }
   if(!CheckProgress(sample,115000,before))throw new Exception("点播停滞未触发");
   await Recover(true,()=>true);
   if(recoveries!=0||queue[current]!=first||!DecoderActive)throw new Exception("原线路已恢复，仍在切换");
   await Recover(true);
   if(queue[current]==first||!MatchEpisode(first,queue[current]))throw new Exception("切换失败 "+clock.Text);
   await WaitFor(()=>pos>=before-2&&pos<before+6,15000,"恢复进度");
   double resumed=pos;
   await WaitFor(()=>pos>resumed+.7,6000,"换源后继续播放");
   AssertEmbedded();
   Log("PASS 模拟停滞及暂停、拖动、关闭换源保护，实际换源 "+Origin(first)+" -> "+Actual+" "+first.Title+" "+Stamp(before)+" -> "+Stamp(pos));
  }
  async Task Next(){
   try{await Start(false);}catch(OperationCanceledException){}catch(Exception ex){
    if(!closed){clock.Text="加载失败";tv.status.Text=win.Title=ex.Message;}
   }
  }
  public async Task Start(bool test,bool verifySwitch=false,bool recovering=false,Func<bool> restored=null,WarmRoute prepared=null){
   if(closed||changing)return;
   changing=true;
   try{
    if(!recovering){recoveries=0;lastGimy=null;biliHost=null;biliHosts.Clear();biliLinks=null;biliPart=null;t4Owner=null;t4Tracks=null;}
    var switching=test?System.Diagnostics.Stopwatch.StartNew():null;
    var initial=queue[current];
    canSwitchSeries=SwitchableSeries(initial,pool);
    var standby=recovering?prepared:tv.autoSwitch&&(!test||verifySwitch)&&ProbeHls(initial)?new WarmRoute():null;
    var batch=standby??prepared??new WarmRoute();
    var active=await tv.TryRoutes(initial,pool,async e=>{
     bool t4=e.PlayId!=null&&e.Site!=null&&e.Site.Format=="4"&&e.Site.Api!=null;
     var previousGimy=recovering&&e==initial&&Gimy(e.Site)?lastGimy:null;
     bool bili=e.Cid!=null||e.EP!=null;
     if(recovering&&e==initial&&e.Room==null&&!t4&&previousGimy==null&&!bili)throw new Exception("当前线路已中断");
     if(test)Log("尝试 "+Origin(e)+" "+e.Title+" "+e.Label);
     try{
      if(bili)await PlayBili(e,restored);
      else if(Gimy(e.Site))await PlayGimy(e,()=>closed||restored!=null&&restored(),test,async (url,playlist)=>{
       try{await LoadTrack(e,url,vodPlaylist:playlist);lastGimy=GimyPath(url);}
       catch{generation++;Stop();throw;}
      },previousGimy);
      else if(Pd(e.Site))await PlayPd(e);
      else if(t4)await PlayT4(e,recovering&&e==initial,restored,e==initial&&!recovering?(bool?)null:initial.FeedSound);
      else if(e.Room==null)await LoadTrack(e,null,null,e==initial?standby:null,batch:batch);
      else await PlayRoom(e,recovering);
     }catch(Exception err){
      if(restored!=null&&restored())throw new OperationCanceledException();
      if(test)Log("线路失败 "+Origin(e)+" "+err.Message);
      generation++;Stop();clock.Text="正在换源…";throw;
     }
    },()=>closed||restored!=null&&restored(),tv.autoSwitch&&!initial.RabbitVideo&&!Clips(initial.Site)&&canSwitchSeries&&!IsMdd(initial.Site)&&initial.LocalFile==null&&(!initial.DirectInput||initial.DirectRoutes!=null)&&!Listening(initial.Site)&&!Music(initial.Site)&&(!test||verifySwitch),data=>pool=data,batch,live&&!HasMpv?(Func<Entry[],Task<Entry>>)RaceStations:null);
    if(closed)return;
    Actual=active.Room==LiveGzLabel&&lastRoomStream!=active.Url?BallLabel+" · 吃瓜同场":Origin(active);
    if(active!=initial){
     if(test)Log("从首次尝试到换源就绪（含查找） "+switching.ElapsedMilliseconds+"ms");
     if(active.DirectRoutes!=null)queue=active.DirectParts;
     else if((live||Replay(active.Site))&&!queue.Contains(active)){
      queue=(Entry[])queue.Clone();
      queue[current]=active;
     }
     else if(!live)queue=CompleteSeriesQueue(active,pool.Where(x=>x.Site==active.Site&&x.Label==active.Label).ToArray(),pool,tv.autoSwitch);
     current=Array.IndexOf(queue,active);
     episodes.ItemsSource=queue;episodes.SelectedIndex=current;episodes.ScrollIntoView(active);
     Get<TextBlock>("queueTitle").Text=(live?"频道":"播放列表")+"  ·  "+queue.Length;
    }
    if(test)await VerifyControls(active);
    else tv.status.Text=(initial==active?"正在播放   ":"已从 "+Origin(initial)+" 切换到 ")+Actual+"   ·   "+active.Detail+"   "+active.Title;
   }
   finally{
    changing=false;
    if(!closed){skip.IsEnabled=current+1<queue.Length;previous.IsEnabled=current>0;ShowDirectRoutes();}
   }
  }
  string lastRoomStream;
  public void VerifyRelay(Entry entry,bool original=false){
   if(!testingDeck||queue[current]!=entry||Actual!=entry.Room||lastRoomStream==null||original&&lastRoomStream!=entry.RelayUrl)
    throw new Exception("房间或轮播线路发生变化");
   if(!episodes.Items.Cast<Entry>().SequenceEqual(tv.liveQueue))throw new Exception("直播队列发生变化");
   Log("重连 "+Actual+" 房间 "+entry.Id+(lastRoomStream==entry.RelayUrl?" 订阅线路":" 平台线路"));
  }
  GzStandby gzStandby;
  async Task PlayRoom(Entry room,bool recovering){
   generation++;Stop();
   clock.Text=recovering?"正在重连…":"正在连接…";
   Get<TextBlock>("nowPlaying").Text=room.Title;
   Get<TextBlock>("trackTitle").Text=room.Title;
   Get<TextBlock>("trackInfo").Text=room.Detail;
   if(room.Room==LiveGzLabel){
    bool plugin=room.MatchStart!=default(DateTime);
    Func<bool> cancelled=()=>closed||!tv.autoSwitch;
    using(var standby=new GzStandby(token=>tv.ResolveLiveGz(room,cancelled,token),cancelled,plugin)){
     gzStandby=standby;
     try{await PlayGz(room,recovering,plugin,standby);}
     finally{gzStandby=null;}
    }
    return;
   }
   await PlayRelay(room,recovering);
  }
  async Task PlayGz(Entry room,bool recovering,bool plugin,GzStandby standby){
    var timing=Stopwatch.StartNew();
    var signals=new List<GzLine>();
    if(plugin){
     clock.Text="正在获取吃瓜信号…";
     room.Url=null;room.UA=null;
     try{signals=GzLines(await GzRequest(room.Id,()=>closed),room.Id,recovering?lastRoomStream:null);}
     catch(Exception){if(closed||!tv.autoSwitch)throw;}
     if(closed)throw new OperationCanceledException();
     if(signals.Count==0&&!tv.autoSwitch)throw new System.IO.IOException("吃瓜暂未提供本场信号");
    }else if(room.Url!=null&&(!recovering||!tv.autoSwitch||lastRoomStream!=room.Url)){
     signals.Add(new GzLine{Url=room.Url,UA=room.UA,Name="赛事直链"});
    }
    foreach(var signal in signals){
     room.Url=signal.Url;room.UA=signal.UA;
     clock.Text="正在连接"+signal.Name+"…";
     if(testingDeck)Log("吃瓜尝试 "+signal.Name);
     try{
      await LoadTrack(room,room.Url);lastRoomStream=room.Url;
      if(plugin&&!closed)Get<TextBlock>("sourceName").Text=LiveGzLabel+" · "+signal.Name;
      return;
     }
     catch(Exception){if(closed||!tv.autoSwitch)throw;}
     generation++;Stop();
    }
    clock.Text="正在核对同场赛事…";
    long elapsed=timing.ElapsedMilliseconds;
    var match=await standby.Take();
    if(testingDeck)Log("吃瓜原站处理 "+elapsed+"ms，同场核对额外等待 "+(timing.ElapsedMilliseconds-elapsed)+"ms");
    if(match==null)throw new System.IO.IOException("吃瓜线路不可用，未找到编号和项目一致的公开备线");
    if(testingDeck)Log("吃瓜同场核对成功 "+match.Item1.ChannelGroup+"，公开信号 "+match.Item2.Count+" 条");
    await PlayPlatform(match.Item1,recovering,match.Item2);
    if(!closed)Get<TextBlock>("sourceName").Text=BallLabel+" · 吃瓜同场";
  }
  static async Task DrainRelay(Task pending){
   try{await pending;}catch{ /* The expired generation cannot update the player. */ }
  }
  public async Task CheckRelayDeadline(Entry room){
   if(!testingDeck||room.RelayUrl==null)throw new InvalidOperationException();
   try{await LoadRelay(room,1);}
   catch(TimeoutException){
    if(engine!=null||preview!=null)throw new Exception("超时后轮播组件未释放");
    Log("PASS 轮播启动超时释放");
    return;
   }
   throw new Exception("轮播启动未遵守超时设置");
  }
  async Task LoadRelay(Entry room,int timeout){
   var pending=LoadTrack(room,room.RelayUrl);
   if(timeout>0&&await Task.WhenAny(pending,Task.Delay(timeout))!=pending&&!pending.IsCompleted){
    var drain=DrainRelay(pending);
    if(closed)throw new OperationCanceledException();
    generation++;Stop();
    throw new TimeoutException("轮播线路超过订阅等待时间");
   }
   await pending;
  }
  async Task PlayRelay(Entry room,bool recovering){
   if(room.RelayUrl!=null){
    bool alternateFirst=recovering&&tv.autoSwitch&&lastRoomStream==room.RelayUrl;
    if(alternateFirst){
     try{await PlayPlatform(room,true);return;}
     catch(OperationCanceledException){if(closed)throw;}
     catch(Exception){if(closed)throw new OperationCanceledException();}
     generation++;Stop();
    }
    try{
     await LoadRelay(room,room.PlaylistSource==null?0:room.PlaylistSource.RelayTimeoutMs);
     lastRoomStream=room.RelayUrl;
     if(testingDeck)Log(room.Room+" 轮播原线路 "+room.Id);
     return;
    }catch(Exception){
     if(closed||!tv.autoSwitch||alternateFirst)throw;
     generation++;Stop();clock.Text="正在连接同一直播间…";
    }
   }
   await PlayPlatform(room,recovering);
  }
  public async Task CheckRoomSwitch(Entry match){
   if(!testingDeck||!live||(match.Room!=BallLabel&&match.Room!=BiliLive)||lastRoomStream==null)throw new Exception("未播放直播间");
   var host=new Uri(lastRoomStream).Host;
   await Recover(true);
   if(current<0||queue[current]!=match||!DecoderActive||width<=0||new Uri(lastRoomStream).Host==host)
    throw new Exception("未切换到同一直播间的不同信号站点");
   double start=pos;
   await WaitFor(()=>pos>start+4,13000,"换线后继续播放");
   AssertEmbedded();
   if(match.Room==BiliLive)AssertFrames();
   Log("PASS "+match.Room+" 同一直播间模拟中断 "+match.Title+" "+host+" -> "+new Uri(lastRoomStream).Host+" "+width+"x"+height);
  }
  public void AssertLiveFlv(){
   var frames=engine as FramePlayer;
   if(frames==null||!frames.UsingFlv)throw new Exception("未通过 FLV 直连出画");
   Log("PASS 主窗口 Windows FLV 直连");
  }
  async Task<bool> NativeRoomFlv(Entry room,bool recovering){
   int run=generation;
   List<string> urls;
   using(var timeout=new System.Threading.CancellationTokenSource(3000)){
    try{urls=room.Room==BiliLive?await BiliLiveStreams(room,true,timeout.Token):await HuyaStreams(room,timeout.Token);}
    catch(Exception){if(closed||run!=generation)throw new OperationCanceledException();return false;}
   }
   if(closed||run!=generation)throw new OperationCanceledException();
   var lines=urls.Select(x=>PlatformFlv(room.Room,x)).Where(x=>x!=null&&FramesReady(x)).Distinct().ToList();
   if(recovering&&room.Room==BiliLive&&lastRoomStream!=null){
    var prior=new Uri(lastRoomStream);
    lines.RemoveAll(x=>new Uri(x).IdnHost==prior.IdnHost);
   }
   foreach(var link in RoomOrder(lines,recovering?lastRoomStream:null).Take(tv.autoSwitch&&room.Room==Huya?2:1)){
    try{
     if(testingDeck)Log(room.Room+"原生试播 "+room.Id+" "+new Uri(link).IdnHost);
     await LoadTrack(room,link);
     if(closed)throw new OperationCanceledException();
     lastRoomStream=link;return true;
    }catch(Exception){
     if(closed)throw new OperationCanceledException();
     generation++;Stop();
    }
   }
   return false;
  }
  async Task PlayPlatform(Entry room,bool recovering,List<string> verified=null){
#if SYSTEM_MEDIA
   if(!HasMpv&&room.Room==BiliLive){
    if(recovering&&PlatformFlv(BiliLive,lastRoomStream)!=null)DelayFrames(lastRoomStream);
    if(await NativeRoomFlv(room,recovering))return;
   }
   bool embedded=!HasMpv&&(room.Room==Huya||room.Room==YY);
   if(embedded){
    if(room.Room==Huya&&(!recovering||PlatformFlv(Huya,lastRoomStream)==null)&&await NativeRoomFlv(room,recovering))return;
    try{
     await LoadTrack(room,officialRoom:true);
     lastRoomStream=(room.Room==Huya?HuyaOrigin:YyOrigin)+"/"+room.Id;
     return;
    }catch(OperationCanceledException){throw;}
    catch(Exception ex){
     if(closed||!tv.autoSwitch||room.Room==YY)throw;
     if(testingDeck)Log(room.Room+" 官网直播失败 "+ex.Message);
    }
   }
#endif
   var links=verified??(room.Room==BallLabel?await BallStreams(room):room.Room==BiliLive?await BiliLiveStreams(room):room.Room==Huya?await HuyaStreams(room):await tv.WebRoomStreams(room,()=>closed,testingDeck));
   if(closed)throw new OperationCanceledException();
#if SYSTEM_MEDIA
   if(embedded)links.RemoveAll(u=>new Uri(u).AbsolutePath.EndsWith(".flv",StringComparison.OrdinalIgnoreCase));
#endif
   if(links.Count==0)throw new Exception("该房间暂未返回可播放的直播流");
   Exception failure=null;
   var ordered=room.Room==BallLabel||room.Room==BiliLive?RoomOrder(links,recovering?lastRoomStream:null):links.OrderBy(url=>recovering&&url==lastRoomStream).ToList();
   int limit=tv.autoSwitch?4:1;
   var tried=new System.Collections.Generic.HashSet<string>();
   Func<string,Task<bool>> play=async link=>{
    if(closed)throw new OperationCanceledException();
    if(tried.Count>=limit||!tried.Add(link))return false;
    try{
     if(testingDeck)Log(room.Room+" 直播线路 "+new Uri(link).Host);
     await LoadTrack(room,link);
     lastRoomStream=link;
     return true;
    }catch(OperationCanceledException){throw;}
    catch(Exception ex){if(closed)throw new OperationCanceledException();failure=ex;generation++;Stop();return false;}
   };
   if(room.Room==BallLabel&&limit>1&&ordered.Count>1){
    if(!recovering&&await play(ordered[0]))return;
    var previous=recovering&&lastRoomStream!=null?new Uri(lastRoomStream):null;
    var fresh=ordered.Where(x=>!tried.Contains(x)&&(previous==null||new Uri(x).Host!=previous.Host)).ToList();
    if(fresh.Count>1){
     clock.Text="正在检查同场备线…";
     var timer=Stopwatch.StartNew();
     bool ready=await ProbeBall(fresh,(link,token)=>TV.Get(link,room.UA,token,room.Url),async link=>{
      if(await play(link))return true;
      if(tried.Count>=limit)throw failure;
      return false;
     },()=>closed);
     if(testingDeck)Log("赛事并行验线"+(ready?"及出画":"未命中")+" "+timer.ElapsedMilliseconds+"ms，候选 "+Math.Min(8,fresh.Count)+" 条");
     if(ready)return;
    }
   }
   // A manifest probe can fail on a healthy stream. Keep the original decoder fallback.
   foreach(var link in ordered){
    if(tried.Count>=limit)break;
    if(await play(link))return;
   }
   throw failure;
  }
  sealed class NoStationFrame:Exception{}
  Entry stationWinner;
  async Task<Entry> RaceStations(Entry[] candidates){
   try{
    if(testingDeck)Log("直播并行试播 "+String.Join(" / ",candidates.Select(Origin)));
    await LoadTrack(candidates[0],stations:candidates);
    if(closed||stationWinner==null)throw new OperationCanceledException();
    var selected=stationWinner;
    Get<TextBlock>("sourceName").Text=engine is FramePlayer?Origin(selected)+" · Windows":"系统视频 · "+Origin(selected);
    Get<TextBlock>("nowPlaying").Text=Get<TextBlock>("trackTitle").Text=selected.Title;
    Get<TextBlock>("trackInfo").Text=selected.Detail;
    win.Title=selected.Title+"   ·   WinTVBox";
    if(testingDeck)Log("直播并行出画 "+Origin(selected));
    return selected;
   }catch(NoStationFrame){
    if(!closed){generation++;Stop();}
    return null;
   }catch(Exception ex){
    if(testingDeck)Log("直播并行初始化失败 "+ex.Message);
    if(!closed){generation++;Stop();}
    throw;
   }
  }
#if WITH_MPV
  MediaEngine CreateEmbeddedPlayer(string agent,string referer,bool silent,bool audio,Action<string> trace=null,string bd5=null){
   var host=Get<WindowsFormsHost>("surface");
   if(closed||panel.IsDisposed||host.Child!=panel||Window.GetWindow(host)!=tv.w||tv.activeDeck!=this)
    throw new InvalidOperationException("主窗口播放区域未就绪");
   return new MediaEngine(panel.Handle,agent,referer,(int)volume.Value,silent,audio,trace,bd5);
  }
#endif
  async Task LoadTrack(Entry ep,string resolvedUrl=null,T4Option option=null,WarmRoute standby=null,bool officialRoom=false,Entry[] stations=null,byte[] vodPlaylist=null,WarmRoute batch=null){
   bool test=testingDeck;int run=++generation;trackGeneration=run;
   var album=Listening(ep.Site)&&playingAlbum!=null&&playingAlbum==ep.PlayId&&playingChapter!=ep.ListenNumber?bookPlayer:null;
   Stop(album!=null);
   audioOnly=Music(ep.Site)||Listening(ep.Site)||ep.FeedSound||ep.DirectInput&&AudioUrl(ep.Url);
   var music=Get<Grid>("musicPanel");
   music.Visibility=audioOnly?Visibility.Visible:Visibility.Collapsed;
   Get<WindowsFormsHost>("surface").Visibility=audioOnly?Visibility.Collapsed:Visibility.Visible;
   if(audioOnly){
    music.DataContext=ep;
    Get<TextBlock>("audioSource").Text=Music(ep.Site)?"一听音乐网   /   在线试听":Listening(ep.Site)?"听友 FM   /   有声小说":ep.FeedSound?"订阅音频   /   "+Origin(ep):"网络音频   /   "+new Uri(ep.Url).IdnHost;
    var titleText=ep.Title;
    if(!String.IsNullOrEmpty(ep.ListenCredit)&&titleText.EndsWith(" - "+ep.ListenCredit))
     titleText=titleText.Substring(0,titleText.Length-ep.ListenCredit.Length-3);
    Get<TextBlock>("songTitle").Text=titleText;
    Get<TextBlock>("songArtist").Text=ep.FeedSound?ep.Label+"   ·   "+(current+1)+" / "+queue.Length:ep.DirectInput?System.IO.Path.GetExtension(new Uri(ep.Url).AbsolutePath).TrimStart('.').ToUpperInvariant()+"   ·   "+(current+1)+" / "+queue.Length:ep.ListenCredit;
    Get<TextBlock>("songAlbum").Text=ep.DirectInput?ep.Label:ep.Series;
   }
   streamError=null;pos=length=width=height=0;seek.Value=0;seek.Maximum=1;clock.Text=live?"LIVE":"正在加载…";resolution.Text=audioOnly?"音频":"";
   Get<TextBlock>("sourceName").Text=Origin(ep)+(ep.RelayUrl==null?"":resolvedUrl==ep.RelayUrl?" · 轮播":" · 直播间");
   var title=Music(ep.Site)||String.IsNullOrWhiteSpace(ep.Series)?ep.Title:ep.Series+"   "+ep.Title;
   Get<TextBlock>("nowPlaying").Text=title;
   win.Title=title+"   ·   WinTVBox";
   Get<TextBlock>("trackTitle").Text=Music(ep.Site)?Get<TextBlock>("songTitle").Text:title;
   Get<TextBlock>("trackInfo").Text=Music(ep.Site)?ep.Detail:ep.Series==""?ep.Detail:Origin(ep)+"   ·   "+ep.Label;
   episodes.SelectedIndex=current;episodes.ScrollIntoView(ep);
   skip.IsEnabled=previous.IsEnabled=false;
   var elapsed=System.Diagnostics.Stopwatch.StartNew();
   Action<string> trace=null;
   if(test&&ep.LibPath!=null){
    var seen=new System.Collections.Generic.HashSet<string>();
    trace=step=>{if(seen.Add(step))Log("立播计时 "+elapsed.ElapsedMilliseconds+"ms "+step);};
   }
#if SYSTEM_MEDIA
   if(officialRoom){await StartRoomVideo(ep,run);return;}
#endif
   if(Pd(ep.Site)||Wencai(ep.Site)||Gz(ep.Site)||IsMdd(ep.Site)||Wasu(ep.Site)){await StartPreview(ep,run);return;}
   if(Listening(ep.Site)||Music(ep.Site)){
    string name=Music(ep.Site)?"一听音乐网":"听友 FM";
    bool reused=album!=null&&await ReuseListening(ep,run);
    if(closed||run!=generation)return;
    if(!reused){
     if(album!=null)album.Close();
     bookPlayer=new SiteParser(tv);
     if(Music(ep.Site))await StartMusic(bookPlayer,ep,()=>closed||generation!=run);
     else await StartListening(bookPlayer,ep,()=>closed||generation!=run);
    }
    if(closed||run!=generation)return;
    opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var audio=opened.Task;
    var monitor=ReadAudio(bookPlayer,run);
    await Task.WhenAny(audio,monitor,Task.Delay(20000));
    if(closed||run!=generation)return;
    if(!audio.IsCompleted)throw new Exception(name+" 音频加载超时");
    await audio;
    if(Listening(ep.Site)){playingAlbum=ep.PlayId;playingChapter=ep.ListenNumber;}
    if(test)Log(name+(reused?" 复用专辑页":"")+" 音频就绪 "+elapsed.ElapsedMilliseconds+"ms");
    return;
   }
   var headers=option==null?new PlaybackHeaders{Agent=ep.UA,Referer=ep.Referer}:option.Headers;
   if(option!=null&&option.Name!="")Get<TextBlock>("sourceName").Text=Origin(ep)+" · "+option.Name;
   WebMedia webMedia=null;
   if(ep.LocalFile==null&&resolvedUrl==null&&ep.PlayId!=null&&IsWebVod(ep.Site)){
    webMedia=await tv.WebVideo(ep,()=>closed||generation!=run,test);
    resolvedUrl=webMedia.Url;
    vodPlaylist=webMedia.Playlist;
   }
   string url=ep.LocalFile!=null?ep.LocalFile:resolvedUrl!=null?resolvedUrl:Lessons(ep.Site)?await LessonVideo(ep):ep.PlayId!=null?(ep.Site.Api!=null?FeedStream(ep,headers):DirectStream(ep)):ep.LibPath!=null?await tv.StreamFor(ep,()=>closed||generation!=run,test,trace):await Resolve(ep);
   if(trace!=null)trace("播放地址就绪");
   if(closed||generation!=run)return;
   opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   string referer=ep.Room==LiveGzLabel?headers.Referer:ep.Room!=null?ep.Url:ep.LibPath!=null?"https://www.libvio.pw/":ep.EP!=null||ep.Cid!=null?"https://www.bilibili.com/":headers.Referer;
   string agent=headers.Agent;
   if(ep.RelayUrl!=null){
    if(resolvedUrl==ep.RelayUrl)referer=null;
    else{
     referer=(ep.Room==Huya?"https://www.huya.com/":ep.Room==YY?YyOrigin+"/":DyOrigin+"/")+ep.Id;
     agent=ep.Room==Douyu?dyMobile:desktop;
    }
   }
#if SYSTEM_MEDIA
   bool verifiedGateway=false;
#endif
   bool standardGateway=FeedGateway(ep);
   if(standardGateway||option!=null&&(option.HlsHint||HlsHint(ep.Label))&&HlsGatewayPath(url)){
    var gateway=await VodGateway(testingDeck&&gatewayFixture!=null?gatewayFixture:feedProbe,url,agent,referer);
    if(closed||generation!=run)return;
    if(url!=gateway.Item1){url=gateway.Item1;agent=referer=null;}
    vodPlaylist=gateway.Item2;
#if SYSTEM_MEDIA
    verifiedGateway=true;
#endif
    if(test)Log("点播入口定位 HLS "+new Uri(url).IdnHost);
   }
   var playbackAgent=agent??(ep.PlaylistSource==null?null:"Mozilla/5.0");
#if WITH_MPV
   bool bd5=LibBd5(ep,url);
   engine=CreateEmbeddedPlayer(playbackAgent,referer,test||muted,audioOnly,trace,bd5?url:null);
   if(trace!=null)trace("libmpv 初始化");
#else
   var target=url;
   var checkedTrack=batch!=null&&!HasMpv&&ProbeHls(ep)&&Hls(url)?batch.Take(url,agent,referer):null;
   if(checkedTrack!=null){
    target=checkedTrack.Url;vodPlaylist=checkedTrack.Playlist;
    if(test)Log("复用同集预检 "+Origin(ep)+(vodPlaylist==null?" 单画质地址":" 完整清单"));
   }
   else if(NativeHls(ep)&&String.IsNullOrEmpty(agent)&&String.IsNullOrEmpty(referer)&&
      (ep.Site.Key=="糯米"||ep.Site.Key=="热播"&&ep.Label=="lz")){
    target=await PlaylistTarget(url);
    if(closed||generation!=run)return;
    if(test&&target!=null&&target!=url)Log("已定位 HLS 播放清单 "+new Uri(target).IdnHost);
   }
   if(ep.LocalFile==null||Webm(ep)){
    int remaining=15000;
    if(live&&stations!=null){
     var stationTime=Stopwatch.StartNew();
     try{
      var winner=await NativeStation(stations,run);
      if(closed||generation!=run)return;
      if(winner!=null){
       var rendering=ReadEvents(engine,run);
       var start=opened.Task;
       await Task.WhenAny(start,rendering,Task.Delay(1000));
       if(closed||generation!=run)return;
       if(!start.IsCompleted)throw new TimeoutException();
       await start;
       stationWinner=winner;return;
      }
     }catch(Exception ex){
      if(closed||generation!=run)return;
      if(test)Log("Windows 直播试播回退 "+ex.GetType().Name+" "+ex.HResult.ToString("X"));
      run=++generation;Stop();
      opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      streamError=null;pos=length=width=height=0;seek.Value=0;seek.Maximum=1;
     }
     remaining-=Math.Min(4000,(int)stationTime.ElapsedMilliseconds);
    }
    // Keep one preflight alive while switching from the native decoder to the embedded fallback.
    using(var stop=new System.Threading.CancellationTokenSource()){
     var warm=standby==null?null:tv.WarmDeadline(ep,pool,standby,stop.Token);
     try{
      bool directMp4=DirectMp4(ep,option,target,agent,referer);
      bool mp4=directMp4||BiliMp4(ep,target,agent,referer);
      bool replayHls=ReplayHls(ep,target,agent,referer);
      bool feedHls=!verifiedGateway&&HeaderFeed(ep,option,checkedTrack==null?target:url,agent,referer);
      bool readPlaylist=replayHls||feedHls&&option!=null&&ExtraEndpoint(target);
      bool customHls=verifiedGateway&&CanShareHlsHeaders(target,agent,referer)||HeaderStation(ep,target,agent,referer)||feedHls||replayHls||
       Gimy(ep.Site)&&resolvedUrl==target&&agent==desktop&&referer==GimyRoot+"/"&&AdaptiveHeaders(target,agent,referer);
      string relayFlv=null;
      if(ep.RelayUrl!=null&&target==ep.RelayUrl){
       try{relayFlv=await RelayFlv(ep);}
       catch(System.Net.Http.HttpRequestException){}catch(OperationCanceledException){}catch(FormatException){}
       if(closed||generation!=run)return;
       if(relayFlv!=null&&!FramesReady(relayFlv))relayFlv=null;
       if(test&&relayFlv!=null)Log(ep.Room+" 轮播 FLV "+new Uri(relayFlv).IdnHost);
      }
      bool flv=relayFlv!=null||RoomFlv(ep,target,agent,referer);
      bool plainFeed=!live&&!audioOnly&&!customHls&&StandardFeed(ep.Site)&&ProbeHls(ep)&&
       TryFrames(ep,target,agent,referer)&&ExtraEndpoint(target);
      bool adaptive=customHls||plainFeed||vodPlaylist!=null&&TryFrames(ep,target,agent,referer)||RoomHls(ep,target,agent,referer)||webMedia!=null&&webMedia.Manifest&&webMedia.Url==target&&
       new Uri(target).IsDefaultPort&&new Uri(target).Fragment==""&&FramesReady(target);
      var audioUri=audioOnly&&!live&&(ep.DirectInput&&target==ep.Url&&agent==null&&referer==null||
       ep.FeedSound&&AudioUrl(target)&&FeedRequest(ep,option,target,agent,referer))?new Uri(target):null;
      bool nativeAudio=audioUri!=null&&audioUri.Scheme=="https"&&audioUri.IsDefaultPort&&audioUri.Fragment=="";
      bool mp3=nativeAudio&&audioUri.AbsolutePath.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase);
      if(!mp3&&(agent!=null||referer!=null))nativeAudio=false;
      if(stations==null&&target!=null&&(nativeAudio||!audioOnly&&(flv||mp4||adaptive||TryFrames(ep,target,agent,referer)))){
       int nativeLimit=adaptive&&(live||Gimy(ep.Site)||readPlaylist||plainFeed)?8500:5500;
       bool nativeVod=plainFeed||!live&&!audioOnly&&!customHls&&Hls(target)&&NativeHls(ep);
       var nativeTime=Stopwatch.StartNew();
       Get<WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
       try{
        var mediaTarget=relayFlv??target;
        if(StationGateway(ep,target)){
         mediaTarget=await GatewayTarget(ep);
         if(closed||generation!=run)return;
         if(mediaTarget==null)throw new System.IO.IOException("频道入口未返回 HLS 清单");
         adaptive=StationAdaptive(ep,mediaTarget);
         if(test)Log("直播入口定位 HLS "+new Uri(mediaTarget).IdnHost);
        }
        var frames=new FramePlayer(Get<Grid>("mediaHost"),volume.Value,test||muted,audio:nativeAudio);
        if(plainFeed)frames.ResumeFrom=recoveryPosition;
        engine=frames;
        if(flv){
         await frames.PrepareFlv(mediaTarget,relayFlv==null?referer:null,test);
         if(closed||generation!=run)return;
        }else if(mp4||adaptive||mp3){
         if(adaptive){
          if(readPlaylist){
           using(var limit=new System.Threading.CancellationTokenSource(2500)){
            try{
             var bytes=await ReadVodPlaylist(target,referer,limit.Token,agent);
             if(bytes!=null&&CompleteVodPlaylist(bytes))vodPlaylist=bytes;
             else if(bytes!=null&&feedHls){
              var child=SingleHlsVariant(target,bytes);
              if(child!=null&&child!=target&&ExtraEndpoint(child)){
               mediaTarget=child;
               if(test)Log("T4 已定位同站单画质播放清单");
              }
             }
            }catch(System.Net.Http.HttpRequestException){}catch(OperationCanceledException){}
           }
           if(closed||generation!=run)return;
          }
          await frames.PrepareHls(mediaTarget,agent,referer,test,live,vodPlaylist,webMedia!=null);
          if(test)Log("Windows HLS 清单就绪 "+nativeTime.ElapsedMilliseconds+"ms");
         }
         else await frames.PrepareStream(directMp4||mp3?new MediaRangeStream(target,agent,referer,mp3):new MediaRangeStream(target,false));
         if(closed||generation!=run)return;
        }
        if(rate!=0)Send("set","speed",rates[rate]);
        Send("loadfile",mediaTarget,"replace");
        var events=ReadEvents(engine,run);
        var start=opened.Task;
        await WaitForDecoder(start,events,Math.Max(100,nativeLimit-(int)nativeTime.ElapsedMilliseconds),warm);
        if(closed||generation!=run)return;
        if(nativeVod&&!start.IsCompleted&&!events.IsCompleted&&(warm==null||!warm.IsCompleted)){
         bool received=plainFeed&&(frames.StartupSegments>0||frames.Frames>0);
         int extra=VodStartupGrace(nativeTime.ElapsedMilliseconds,frames.StartupProgress(),received);
         if(test)Log("原生点播首帧检查 "+nativeTime.ElapsedMilliseconds+"ms "+frames.PlaybackDiagnostic+" 分片 "+frames.StartupSegments+" 追加 "+extra+"ms");
         if(extra>0){
          nativeLimit=received?11000:8000;
          await WaitForDecoder(start,events,extra,warm);
          if(closed||generation!=run)return;
         }
        }
        if(!start.IsCompleted)throw new TimeoutException();
        await start;
        if(test&&frames.ResumedOnOpen)Log("标准片库启动时直接续播 "+Stamp(pos)+" 帧 "+frames.Frames);
       }catch(Exception ex){
        if(closed||generation!=run)return;
        // A verified alternative can end the race before the decoder's own
        // timeout. Do not cool down this URL or start a second player for it.
        if(ex is TimeoutException&&warm!=null&&warm.IsCompleted&&standby.Selected!=null&&tv.autoSwitch){
         if(test)Log("同集备线已就绪，直接切换到 "+Origin(standby.Selected));
         throw new System.IO.IOException("首选线路加载较慢，已找到同集备用线路");
        }
        if(test&&ex is System.Net.WebException)Log(((System.Net.WebException)ex).Status.ToString());
        if(test)Log("Windows 原生播放回退 "+ex.GetType().Name+" "+ex.HResult.ToString("X"));
        if(test&&mp4&&engine is FramePlayer){
         var stream=(FramePlayer)engine;
         Log("MP4 原生读取 "+stream.Received+" / "+stream.FileSize+" 字节 HTTP "+stream.HttpError+" "+stream.PlaybackDiagnostic);
        }
        if(test&&adaptive)Log("Windows HLS 尝试 "+nativeTime.ElapsedMilliseconds+"ms 画面 "+width+"x"+height);
        if(!customHls&&!directMp4&&!nativeAudio)DelayFrames(relayFlv??target,nativeVod&&ex is TimeoutException);
        remaining-=Math.Min(nativeLimit,(int)nativeTime.ElapsedMilliseconds);
        run=++generation;Stop();
        opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        streamError=null;pos=length=width=height=0;seek.Value=0;seek.Maximum=1;
       }
       if(engine!=null){
        Get<TextBlock>("sourceName").Text+=" · Windows";
        if(test)Log("Windows MediaPlayer 就绪 "+elapsed.ElapsedMilliseconds+"ms"+(audioOnly?" 音频":" 帧 "+((FramePlayer)engine).Frames+(plainFeed?" 首帧前分片 "+((FramePlayer)engine).StartupSegments:"")));
        if(!live&&!audioOnly)EnableComments(ep);
        return;
       }
      }
      if(PlatformFlv(ep.Room,resolvedUrl)!=null&&resolvedUrl!=ep.RelayUrl)
       throw new System.IO.IOException(ep.Room+"线路未能原生出画");
      systemVideo=true;
      if(ep.LocalFile!=null)url="https://media.invalid/"+Guid.NewGuid().ToString("N")+".webm";
      await StartSystemVideo(ep,url,run,playbackAgent,referer,stations,remaining,warm);
      if(closed||generation!=run)return;
      if(!live&&!audioOnly)EnableComments(ep);
      if(test)Log("WebView2 系统视频就绪 "+elapsed.ElapsedMilliseconds+"ms");
      return;
     }finally{stop.Cancel();}
    }
   }else{
    Get<WindowsFormsHost>("surface").Visibility=Visibility.Collapsed;
    engine=new SystemPlayer(Get<Grid>("mediaHost"),volume.Value,test||muted,ep.LocalFile);
    streamError="Windows 未能播放此格式或地址，可尝试完整版";
    Get<TextBlock>("sourceName").Text+=" · Windows";
   }
#endif
   var reading=ReadEvents(engine,run);
   if(rate!=0)Send("set","speed",rates[rate]);
   Send("loadfile",url,"replace");
   var playback=opened.Task;
   int timeout=tv.autoSwitch&&ep.DirectRoutes!=null&&ep.DirectRoutes.Length>1?(live?10000:16000):Gimy(ep.Site)?10500:ep.Room!=null?9000:audioOnly?30000:tv.autoSwitch&&live&&!ep.DirectInput?10000:tv.autoSwitch&&ep.PlayId!=null?16000:30000;
   var finished=await tv.WaitForMedia(ep,pool,standby,playback,reading,timeout);
   if(test&&standby!=null&&standby.Selected!=null)Log("已检查同集备用清单 "+Origin(standby.Selected));
   if(closed||run!=generation)return;
   // The event reader and its completion source can finish on the same dispatcher turn.
   if(!playback.IsCompleted)throw new Exception(streamError??(finished==reading?"媒体在播放前已结束":audioOnly?"音频加载超时，请重试":"视频加载超时，请尝试其他线路"));
   await playback;if(test)Log((engine is SystemPlayer?"Windows 媒体":"libmpv")+" 就绪 "+elapsed.ElapsedMilliseconds+"ms");if(closed||run!=generation)return;
   EnableComments(ep);
  }
  async Task VerifyControls(Entry ep){
   if(live){
    var station=engine as FramePlayer;
    if(station!=null){
     AssertFrames();
     int frames=station.Frames;
     double start=pos;
     Send("set","mute",true);Send("set","volume",25);
     await WaitFor(()=>width>0&&height>0&&station.Frames>=frames+20&&pos>=start+(station.UsingFlv?20:5),station.UsingFlv?32000:14000,"Windows 直播连续出画");
     if(!station.LiveControlsReady||clock.Text!="LIVE")throw new Exception("直播时钟或音量控制异常");
     if(Get<Grid>("mediaHost").Children.OfType<Image>().Count()!=1)throw new Exception("直播备线未释放");
     Log("PASS Windows 原生直播 "+ep.Title+" 持续出画 "+(station.Frames-frames)+" 帧、静音与音量");
    }
    if(ep.Room==BallLabel||systemVideo&&(ep.Room!=null||ep==stationWinner)){
     double start=pos;
     if(systemVideo){
      if(!DecoderActive)throw new Exception("直播组件未嵌入");
      Send("set","volume",25);Send("set","mute",false);
     }
     await WaitFor(()=>width>0&&height>0&&pos>=start+5,14000,"直播连续播放");
     if(systemVideo){
      var ok=await preview.web.ExecuteScriptAsync(@"[...document.querySelectorAll('video')].some(v=>{
       const r=v.getBoundingClientRect();
       return !v.paused&&v.videoWidth>0&&!v.muted&&v.volume===.25&&Math.abs(r.x)<2&&Math.abs(r.y)<2&&
        Math.abs(r.width-innerWidth)<2&&Math.abs(r.height-innerHeight)<2;})");
      if(ok!="true"||!preview.web.CoreWebView2.IsMuted)throw new Exception("直播画面或音量控制异常 "+await preview.web.ExecuteScriptAsync("[...document.querySelectorAll('video')].map(v=>[v.paused,v.muted,v.volume,innerWidth,innerHeight,v.getBoundingClientRect().toJSON()])"));
      if(ep==stationWinner&&await preview.web.ExecuteScriptAsync("document.querySelectorAll('video').length===1&&probes.every(v=>v===video||(v.retired&&!v.isConnected&&!v.hasAttribute('src')))")!="true")
       throw new Exception("未释放直播备线");
      Log("PASS "+(ep.Room??ep.Title)+" 连续播放、画面铺满和音量控制");
     }
    }
    AssertEmbedded();Log("PASS 直播 "+ep.Title+" "+width+"x"+height+" position="+pos);return;}
   {
    AssertEmbedded();
    if(Clips(ep.Site)&&!queue.SequenceEqual(tv.rows.Items.Cast<Entry>()))throw new Exception("短视频队列未遵循筛选");
    if(!Clips(ep.Site)&&(ep.Cid!=null||ep.EP!=null)){
     var expected=ep.DirectParts??tv.list.Where(x=>x.Label==ep.Label).ToArray();
     if(!queue.SequenceEqual(expected)||queue.Any(x=>x.IsBiliCollection!=ep.IsBiliCollection))
      throw new Exception("B 站队列与所选分组不符");
    }
    if(audioOnly){
     if(!Get<Grid>("musicPanel").IsVisible||Get<WindowsFormsHost>("surface").IsVisible)throw new Exception("音乐播放页未显示");
     Capture(win,"music-player.png");
    }
    ShowQueue();await Task.Delay(180);
    if(Replay(ep.Site)&&episodes.Items.Count!=tv.rows.Items.Count)throw new Exception("回放队列未遵循筛选");
    if(Lessons(ep.Site)&&episodes.Items.Count!=tv.rows.Items.Count)throw new Exception("课程筛选和队列不一致");
    if(Music(ep.Site)&&!episodes.Items.Cast<Entry>().SequenceEqual(tv.rows.Items.Cast<Entry>()))throw new Exception("音乐筛选与播放队列不一致");
    if(ep.LocalFile!=null&&episodes.Items.Count!=(ep.DirectParts==null?tv.rows.Items.Cast<Entry>().Count(x=>x.LocalFile!=null):ep.DirectParts.Length))
     throw new Exception("目录筛选结果与播放队列不一致");
    if(!drawer.IsVisible||episodes.SelectedItem!=ep)throw new Exception("播放列表选择不一致");
    Capture(win,"controls.png");ShowQueue();
    Log((preview!=null?(systemVideo?"系统视频 ":Pd(ep.Site)?"片帝官网 ":Wencai(ep.Site)?"文采官网 ":Gz(ep.Site)?"瓜子官网 ":Wasu(ep.Site)?"华数官网 ":"官网试看 ")+width+"x"+height:bookPlayer!=null?"音频 "+ep.Label:(engine is FramePlayer?"Windows MediaPlayer ":engine is SystemPlayer?"Windows ":"mpv ")+ep.Label+" "+width+"x"+height)+" "+Stamp(length)+" position="+pos);
    if(systemVideo||engine is SystemPlayer||engine is FramePlayer){
     if(!DecoderActive||Get<WindowsFormsHost>("surface").IsVisible)throw new Exception("系统视频未绑定到主窗口");
     Send("set","mute",true);await WaitFor(()=>muted,3500,"mute");
     Send("set","speed",1.5);Send("set","volume",25);
     await Task.Delay(500);
     var frames=engine as FramePlayer;
     if(frames!=null){
      if(!frames.ControlsReady||!audioOnly&&frames.Frames<2)throw new Exception("原生播放控制或画面未就绪");
      Log(audioOnly?"PASS Windows 原生音频、静音、音量和倍速":"PASS Windows 原生画面、静音、音量和倍速 "+frames.Frames+" 帧");
     }
     if(systemVideo&&await preview.web.ExecuteScriptAsync("document.querySelector('video').playbackRate===1.5&&document.querySelector('video').volume===.25")!="true")
      throw new Exception("系统视频倍速或音量未同步");
     Send("set","speed",1.0);Send("set","volume",volume.Value);
     if(systemVideo)Log("PASS 系统视频静音、音量和倍速");
    }
    if(bookPlayer!=null){
     Send("set","mute",true);await WaitFor(()=>muted,3000,"mute");
     Send("set","mute",false);await WaitFor(()=>!muted,3000,"unmute");
     Send("set","speed",1.5);Send("set","volume",35);
     await WaitFor(()=>Math.Abs(bookSpeed-1.5)<.01&&Math.Abs(bookVolume-.35)<.01,4000,"speed/volume");
     Send("set","speed",1.0);Send("set","volume",volume.Value);
     Log("PASS 音频静音、音量和倍速");
    }
    Send("set","pause",true);
    await WaitFor(()=>paused,4000,"pause");
    double target=Clips(ep.Site)||Webm(ep)?Math.Min(25,length/2):25;
    seek.UpdateLayout();
    var track=(Track)seek.Template.FindName("PART_Track",seek);
    if(seek.IsMoveToPointEnabled||track.ActualWidth<=track.Thumb.ActualWidth)throw new Exception("进度条布局错误");
    double thumb=track.Thumb.ActualWidth;
    var native=engine as FramePlayer;
    foreach(double seconds in length>120?new[]{length*.4,target}:new[]{target}){
     int prior=native==null?0:native.Frames;
     double x=thumb/2+(track.ActualWidth-thumb)*seconds/length;
     SetTimelinePoint(seek,track,new Point(x,track.ActualHeight/2),SeekTo);
     var stable=new Stopwatch();
     await WaitFor(()=>{
      if(Math.Abs(pos-seconds)>=(length<15?.5:3)||native!=null&&!audioOnly&&native.Frames<=prior)stable.Reset();
      else stable.Start();
      return stable.ElapsedMilliseconds>=600;
     },22000,"click seek");
     if(!paused||drag)throw new Exception("进度条定位改变了暂停或拖动状态");
     Log("PASS 进度条按坐标定位 "+pos+" 秒并保持暂停");
    }
    Toggle();await Task.Delay(250);if(win.WindowState!=WindowState.Maximized)throw new Exception("fullscreen failed");Toggle();
    var priorFrames=native==null?0:native.Frames;
    var before=pos;Send("set","pause",false);
    await WaitFor(()=>!paused&&pos>before+1.2&&pos<target+10,18000,"resume");
    if(native!=null&&!audioOnly&&native.Frames<=priorFrames+1)throw new Exception("恢复后画面未更新");
    Log("PASS pause, seek, fullscreen, resume "+pos);
   }
  }
  async Task WaitFor(Func<bool> ok,int timeout,string action){
   var timer=Stopwatch.StartNew();
   while(!ok()){
    if(closed||timer.ElapsedMilliseconds>timeout){
     var native=engine as FramePlayer;
     throw new Exception(action+" failed at "+pos+(closed||native==null?"":" "+native.PlaybackDiagnostic));
    }
    await Task.Delay(150);
   }
  }
  public async Task VerifyClipEnd(){
   if(!testingDeck||queue.Length<3||!Clips(queue[current].Site)||current!=1||length<=3)throw new Exception("未找到短视频后续节目");
   int prior=generation;
   Send("seek",length-2,"absolute");
   await WaitFor(()=>generation>prior&&current==2&&!changing&&width>0&&pos>.5,24000,"短视频片尾连播");
   if(episodes.SelectedItem!=queue[2]||commentId!=queue[2].Cid)throw new Exception("自动连播队列或弹幕未更新");
   AssertEmbedded();
   Log("PASS 短视频片尾自动连播 "+width+"x"+height);
  }
  public bool OfferDirectRoutes(){
   var routes=queue[current].DirectRoutes;
   if(closed||!HasT4Choices&&queue[current].DirectTitles==null&&(routes==null||routes.Length<2)&&StationRoutes(queue[current]).Length<2)return false;
   clock.Text="加载失败";
   Get<TextBlock>("nowPlaying").Text="播放失败，请选择其他节目、线路或分集";
   if(!drawer.IsVisible)ShowQueue();
   return true;
  }
  public void VerifyRefreshedStation(Entry old){
   if(current!=1||queue.Length!=3||!SameStation(old,queue[current])||old.Url==queue[current].Url||
     episodes.SelectedItem!=queue[current]||!old.PlaylistSource.Channels.Contains(queue[current]))
    throw new Exception("更新直播地址后丢失选中频道或队列位置");
   AssertEmbedded();
  }
  public void VerifyGroupedStation(Entry backup){
   if(queue.Length!=3||current!=1||queue[current]!=backup||episodes.SelectedItem!=backup||
      StationRoutes(backup).Length<2)throw new Exception("合并频道换源丢失线路或位置");
   AssertEmbedded();Log("PASS 模拟首线中断，河南卫视隐藏线路主窗口实播，保留换台位置和手动选线");
  }
  public async Task VerifyManualStation(){
   var target=queue[current];
   var failed=target.CopyWebRow();failed.Url="https://example.invalid/interrupted.m3u8";
   int index=current;
   queue=(Entry[])queue.Clone();queue[index]=failed;episodes.ItemsSource=queue;
   pool=new[]{target}.Concat(pool).ToArray();
   try{await Start(false,false,true);}
   catch(Exception){if(!OfferDirectRoutes())throw;}
   if(!drawer.IsVisible)throw new Exception("未显示直播备线");
   var menu=Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single().ContextMenu;
   var choice=menu.Items.OfType<MenuItem>().Single(x=>x.Tag==target);
   choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
   await WaitFor(()=>!changing&&engine is FramePlayer&&((FramePlayer)engine).Frames>20,18000,"手选直播线路");
   if(tv.autoSwitch||current!=index||episodes.SelectedItem!=target||queue[index]!=target)throw new Exception("手动直播换线队列错误");
   AssertFrames();
   Log("PASS 关闭自动换源后，手动选择同台线路，原位置主窗口出画");
  }
  public async Task VerifyManualDirect(){
   if(!testingDeck||queue.Length!=2)throw new Exception("缺少手动换线样本");
   try{await Start(false,false,true);}
   catch(Exception){if(!OfferDirectRoutes())throw;}
   if(!drawer.IsVisible)throw new Exception("首线失败未显示备选线路");
   var button=Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single(x=>x.IsEnabled&&x.Tag is Entry);
   button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   await WaitFor(()=>!changing&&pos>.5,20000,"手动换线");
   if(queue[0]!=button.Tag||current!=0||episodes.SelectedItem!=queue[0]||queue[1].Label!=queue[0].Label||width<=0)throw new Exception("手动换线队列异常");
   AssertEmbedded();Log("PASS 关闭自动换源后手动选择线路 2 原窗口实播，保留后续分集");
  }
  public async Task VerifyTitleSwitch(){
   if(!drawer.IsVisible)ShowQueue();
   var button=Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single(x=>x.ContextMenu!=null);
   var choice=button.ContextMenu.Items.OfType<MenuItem>().Single(x=>x.IsEnabled);
   int before=generation;
   choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
   await WaitFor(()=>!changing&&generation>before&&pos>.7&&width>0,22000,"切换节目");
   if(queue.Length!=1||current!=0||queue[0]!=choice.Tag||queue[0].DirectTitleIndex!=1||
      episodes.SelectedItem!=queue[0]||queue[0].DirectRoutes!=null)throw new Exception("切片后队列异常");
   AssertEmbedded();Log("PASS 同名集号分片隔离，切换节目主窗口实播");
  }
  public async Task VerifyDirectNext(){
   if(!testingDeck||queue.Length!=2||!episodes.Items.Cast<Entry>().SequenceEqual(queue)||queue[0].DirectParts!=queue)
    throw new Exception("推送片单队列错误");
   int before=generation;
   await Switch(1);
   await VerifySecondEpisode(before,"片单");
  }
  public async Task VerifyBiliNext(){
   if(!testingDeck||queue.Length<2||queue[0].Cid==queue[1].Cid)throw new Exception("缺少第二集");
   int before=generation;
   ToggleComments();
   var previousRequest=pendingComments;
   await Switch(1);
   if(biliPart!=queue[1]||HasBiliBackup(queue[0]))throw new Exception("切集后仍保留上一集备线");
   if(commentId!=queue[1].Cid||previousRequest!=null&&previousRequest==pendingComments)throw new Exception("切集后仍使用上一集弹幕");
   Log("PASS 切集后绑定新弹幕 ID");
   await VerifySecondEpisode(before,"B 站");
  }
  async Task VerifySecondEpisode(int before,string kind){
   // A native-to-WebView fallback starts another decoder for the same track.
   if(current!=1||trackGeneration!=before+1||!DecoderActive||episodes.SelectedItem!=queue[1]||width<=0)throw new Exception("第二集切换失败 "+clock.Text);
   double start=pos;
   await WaitFor(()=>pos>start+.8,8000,"第二集播放");
   AssertEmbedded();
   Log("PASS "+kind+"切到 "+queue[1].Title+" "+width+"x"+height+" "+Stamp(pos));
  }
  public void TestReturn(){Get<Button>("returnToLibrary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
  void AssertEmbedded(){
#if WITH_MPV
   if(engine!=null&&(!(engine is MediaEngine)||systemVideo||!panel.IsHandleCreated||
      Get<WindowsFormsHost>("surface").Child!=panel||Window.GetWindow(Get<WindowsFormsHost>("surface"))!=tv.w))
    throw new Exception("libmpv 未绑定主窗口");
#endif
   if(Window.GetWindow(view)!=tv.w||!view.IsVisible||library.IsVisible||tv.activeDeck!=this||
      Application.Current.Windows.Cast<Window>().Any(x=>x!=win&&x.IsVisible))
    throw new Exception("播放未嵌入主界面");
   Log("PASS 主窗口内播放 "+Origin(queue[current]));
  }
  public void Close(bool exiting=false){
   if(closed)return;
   closed=true;generation++;
   biliLinks=null;biliPart=null;
   if(gzStandby!=null)gzStandby.Dispose();
   if(fullscreen&&!exiting)Toggle();
   motion.Stop();hide.Stop();Stop();
   tv.activeDeck=null;
   if(exiting)return;
   tv.Find<Grid>("shell").Children.Remove(view);
   Get<WindowsFormsHost>("surface").Dispose();
   library.Visibility=Visibility.Visible;
   win.Title=previousTitle;
   tv.status.Text=previousStatus;
   if(previousFocus!=null)Keyboard.Focus(previousFocus);
   else tv.rows.Focus();
   if(testingDeck&&(!library.IsVisible||Window.GetWindow(library)!=win||view.Parent!=null))throw new Exception("未恢复主窗口");
  }
 }
 async Task VerifyEmbeddedReturn(){
  var original=list;
  bool paged=IsLive&&!InRooms,originalCompact=compactLive;
  int originalPage=livePage;
  string originalGroup=channelGroup;
  try{
   var source=sources.First(s=>s.Category==null);
   var stream=(await Load(source,1)).First();
   list=Enumerable.Range(1,90).Select(n=>new Entry{Title="节目 "+n,Detail="窗口返回测试",Label="选集"}).ToList();
   list[60]=stream;
   if(paged){compactLive=true;livePage=60/batch;channelGroup=null;}
   Filter();rows.SelectedItem=stream;rows.ScrollIntoView(stream);rows.UpdateLayout();
   await Task.Delay(250);
   var scroll=ResultsScroll(rows);var offset=scroll.VerticalOffset;
   if(offset<=0||rows.SelectedItem!=stream)throw new Exception("测试列表未滚动");
   var before=w.Title;
   var deck=new Deck(this,stream,true);
   try{
    await deck.Start(true);
    deck.TestReturn();
    await Task.Delay(180);
    if(activeDeck!=null||rows.SelectedItem!=stream||Math.Abs(scroll.VerticalOffset-offset)>.1||w.Title!=before||paged&&(livePage!=60/batch||rows.SelectedIndex!=60%batch))
     throw new Exception("返回未还原原列表");
    Log("PASS 原窗口播放并返回，保留第 61 项和滚动位置 "+offset);
   }finally{deck.Close();}
  }finally{list=original;compactLive=originalCompact;livePage=originalPage;channelGroup=originalGroup;Filter();}
 }
 async Task Watch(Entry ep,bool test){
  var deck=new Deck(this,ep,test);
  try{await deck.Start(test);}catch(OperationCanceledException){if(test)throw;}catch{if(test||!deck.OfferDirectRoutes()){deck.Close();throw;}}finally{if(test)deck.Close();}
 }
}
