using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Forms.Integration;
using System.Windows.Markup;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 class Deck {
  bool testingDeck;
  Entry[] pool;public string Actual{get;private set;}
  Window win; TV tv; Entry[] queue; int current; bool closed,paused,drag,fullscreen,muted; int rate;
  double pos,length; int width,height; int generation;
  static readonly double[] rates={1,1.25,1.5,2,.75};
  Button play,skip,previous,mute,speed,full;
  ListBox episodes; Border drawer;
  bool audioOnly;
  string streamError; bool live,changing; Slider seek,volume; StackPanel bar;
  TextBlock clock,resolution;
  Process mpv; StreamWriter writer; NamedPipeClientStream pipe;
  System.Windows.Forms.Panel panel;
  DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
  DispatcherTimer hide=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
  TaskCompletionSource<bool> opened;
  WindowState state;
  T Get<T>(string id)where T:class{return (T)win.FindName(id);}
  public Deck(TV owner,Entry ep,bool test){
   testingDeck=test;tv=owner;queue=owner.list.Where(x=>x.Site==ep.Site&&x.Label==ep.Label&&(x.PlayId!=null||(x.LibPath!=null&&x.LibPath.StartsWith("/w/")))).ToArray();
   live=ep.Label=="LIVE";
   if(live)queue=(owner.liveQueue??owner.list).Where(x=>x.Label=="LIVE").ToArray();
   pool=live?owner.list.ToArray():owner.list.Where(x=>x.PlayId!=null||x.LibPath!=null&&x.LibPath.StartsWith("/w/")).ToArray();
   if(!queue.Contains(ep))queue=new[]{ep};current=Array.IndexOf(queue,ep);
   win=(Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Player.xaml"));
   win.Resources=owner.w.Resources;DarkTitle(win);
   win.Width=Math.Min(win.Width,SystemParameters.WorkArea.Width);
   win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height);
   if(test){win.WindowStartupLocation=WindowStartupLocation.Manual;win.Left=-5000;win.ShowActivated=false;win.ShowInTaskbar=false;}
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
   volume.ValueChanged+=(s,e)=>{Send("set_property","volume",volume.Value);if(muted&&!test)Send("set_property","mute",false);};
   speed.Click+=(s,e)=>{rate=(rate+1)%rates.Length;Send("set_property","speed",rates[rate]);speed.Content=rates[rate]+" ×";};
   full.Click+=(s,e)=>Toggle();
   skip.Click+=async(s,e)=>await Switch(current+1);
   seek.PreviewMouseLeftButtonDown+=(s,e)=>drag=true;
   seek.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((s,e)=>{if(drag){drag=false;Send("seek",seek.Value,"absolute");}}),true);
   var last=System.Windows.Forms.Cursor.Position;motion.Tick+=(s,e)=>{var point=System.Windows.Forms.Cursor.Position;if(point!=last){last=point;Wake();}};
   hide.Tick+=(s,e)=>{hide.Stop();if(fullscreen&&!drag&&!bar.IsMouseOver&&!drawer.IsVisible)bar.Visibility=Visibility.Collapsed;};
   win.PreviewMouseMove+=(s,e)=>Wake();panel.MouseMove+=(s,e)=>Wake();
   win.PreviewKeyDown+=(s,e)=>{switch(e.Key){
    case Key.MediaPlayPause:
    case Key.Space: Send("cycle","pause");break;
    case Key.Left:if(!live)Send("seek",-10,"relative");break;
    case Key.Right:if(!live)Send("seek",10,"relative");break;
    case Key.Up:if(drawer.IsVisible)return;volume.Value+=5;break;
    case Key.Down:if(drawer.IsVisible)return;volume.Value-=5;break;
    case Key.M:Send("cycle","mute");break;
    case Key.L:ShowQueue();break;
    case Key.F:Toggle();break;
    case Key.Escape:if(drawer.IsVisible)ShowQueue();else if(fullscreen)Toggle();else win.Close();break;
    default:return;}e.Handled=true;Wake();};
   win.Closed+=(s,e)=>{if(!test&&tv.status.Text.StartsWith("正在播放"))tv.status.Text="已关闭播放窗口。";closed=true;motion.Stop();hide.Stop();generation++;Stop();};
   win.Show();
  }
  void ShowQueue(){
   drawer.Visibility=drawer.IsVisible?Visibility.Collapsed:Visibility.Visible;
   episodes.SelectedIndex=current;episodes.ScrollIntoView(queue[current]);Wake();
  }
  async Task Switch(int index){
   if(changing||index<0||index>=queue.Length||index==current){episodes.SelectedIndex=current;return;}
   current=index;await Next();
  }
  void Wake(){if(!fullscreen)return;bar.Visibility=Visibility.Visible;hide.Stop();hide.Start();}
  void Toggle(){
   fullscreen=!fullscreen;
   if(fullscreen){motion.Start();state=win.WindowState;win.WindowState=WindowState.Normal;win.WindowStyle=WindowStyle.None;win.ResizeMode=ResizeMode.NoResize;win.WindowState=WindowState.Maximized;full.Content="\uE73F";full.ToolTip="退出全屏 (F)";Wake();}
   else{motion.Stop();hide.Stop();bar.Visibility=Visibility.Visible;win.WindowState=WindowState.Normal;win.WindowStyle=WindowStyle.SingleBorderWindow;win.ResizeMode=ResizeMode.CanResize;win.WindowState=state;full.Content="\uE740";full.ToolTip="全屏 (F)";}
  }
  void Send(params object[] cmd){
   if(writer==null)return;
   try{writer.WriteLine(new JavaScriptSerializer().Serialize(new{command=cmd}));}catch(IOException){}catch(ObjectDisposedException){}
  }
  void Stop(){
   Send("quit");writer=null;if(pipe!=null){pipe.Dispose();pipe=null;}
   if(opened!=null)opened.TrySetCanceled();
   var proc=mpv;mpv=null;
   if(proc!=null)Task.Run(()=>{try{if(!proc.WaitForExit(2000))proc.Kill();}catch(InvalidOperationException){}finally{proc.Dispose();}});
  }
  static string Stamp(double value){return TimeSpan.FromSeconds(Math.Max(0,value)).ToString(@"hh\:mm\:ss");}
  async Task ReadEvents(StreamReader reader,int run){
   try{while(run==generation&&!closed){
    var line=await reader.ReadLineAsync();if(line==null||run!=generation)break;
    var msg=Json(line);string kind=Read(msg,"event");
    if(kind=="log-message"&&System.Text.RegularExpressions.Regex.IsMatch(Read(msg,"text"),@"(?i)\b(?:HTTP (?:error )?403|403 forbidden)\b"))streamError="播放服务器拒绝了请求 (HTTP 403)。";
    if(kind=="end-file"){
     string reason=Read(msg,"reason");
     if(reason=="error"){clock.Text="线路不可用";if(!opened.TrySetException(new Exception(streamError??"mpv 打开视频失败，请切换线路。")))await Recover();}
     if(reason=="eof"){if(live||length>0&&pos+10<length){await Recover();}else if(!changing&&current+1<queue.Length){current++;await Next();}else clock.Text="播放结束";}
    }
    if(kind!="property-change"||!msg.ContainsKey("data")||msg["data"]==null)continue;
    object val=msg["data"];
    switch(Read(msg,"name")){
     case "duration":length=Convert.ToDouble(val);seek.Maximum=length;break;
     case "time-pos":pos=Convert.ToDouble(val);if(!drag)seek.Value=pos;break;
     case "pause":paused=Convert.ToBoolean(val);play.Content=paused?"\uE768":"\uE769";break;
     case "mute":muted=Convert.ToBoolean(val);mute.Content=muted?"\uE74F":"\uE767";break;
     case "width":width=Convert.ToInt32(val);break;
     case "height":height=Convert.ToInt32(val);break;
    }
    if(length>0)clock.Text=Stamp(pos)+"  /  "+Stamp(length);
    if(width>0&&height>0)resolution.Text=width+" × "+height;
    if(pos>0.7&&(audioOnly||width>0)&&(live||length>0)){opened.TrySetResult(true);}
   }}catch(Exception ex){if(run==generation&&!closed)opened.TrySetException(ex);}
  }
  int recoveries;
  async Task Recover(){
   if(changing||closed||testingDeck||!tv.autoSwitch||recoveries>=2)return;
   if(!live&&queue[current].Series=="")return;
   recoveries++;double resume=pos;
   try{
    await Start(false,false,true);
    if(!closed&&!live&&resume>4&&resume<length-3)Send("seek",resume,"absolute");
   }catch(Exception ex){if(!closed){clock.Text="播放中断";tv.status.Text=win.Title=ex.Message;}}
  }
  async Task Next(){
   try{await Start(false);}catch(OperationCanceledException){}catch(Exception ex){
    if(!closed){clock.Text="加载失败";tv.status.Text=win.Title=ex.Message;}
   }
  }
  public async Task Start(bool test,bool verifySwitch=false,bool recovering=false){
   if(closed||changing)return;
   changing=true;
   try{
    if(!recovering)recoveries=0;
    var initial=queue[current];
    var active=await tv.TryRoutes(initial,pool,async e=>{
     if(recovering&&e==initial)throw new Exception("当前线路已中断");
     if(test)Log("尝试 "+Origin(e)+" "+e.Title+" "+e.Label);
     try{await LoadTrack(e);}catch(Exception err){
      if(test)Log("线路失败 "+Origin(e)+" "+err.Message);
      generation++;Stop();clock.Text="正在换源…";throw;
     }
    },()=>closed,tv.autoSwitch&&(initial.Site==null||initial.Site.Plugin!="yueting")&&(!test||verifySwitch),data=>pool=data);
    if(closed)return;
    Actual=Origin(active);
    if(active!=initial){
     queue=live?(queue.Contains(active)?queue:queue.Concat(new[]{active}).ToArray()):pool.Where(x=>x.Site==active.Site&&x.Label==active.Label).ToArray();
     current=Array.IndexOf(queue,active);
     episodes.ItemsSource=queue;episodes.SelectedIndex=current;episodes.ScrollIntoView(active);
     Get<TextBlock>("queueTitle").Text=(live?"频道":"播放列表")+"  ·  "+queue.Length;
    }
    if(test)await VerifyControls(active);
    else tv.status.Text=(initial==active?"正在播放   ":"已从 "+Origin(initial)+" 切换到 ")+Actual+"   ·   "+active.Detail+"   "+active.Title;
   }
   finally{
    changing=false;
    if(!closed){skip.IsEnabled=current+1<queue.Length;previous.IsEnabled=current>0;}
   }
  }
  async Task LoadTrack(Entry ep){
   bool test=testingDeck;int run=++generation;Stop();
   audioOnly=ep.Site!=null&&ep.Site.Plugin=="yueting";
   if(audioOnly){
    if(panel.Controls.Count==0)panel.Controls.Add(new System.Windows.Forms.Label{
     Dock=System.Windows.Forms.DockStyle.Fill,TextAlign=System.Drawing.ContentAlignment.MiddleCenter,
     ForeColor=System.Drawing.Color.White,Font=new System.Drawing.Font("Microsoft YaHei UI",16),UseMnemonic=false});
    panel.Controls[0].Text="♫   "+ep.Series+"\n\n"+ep.Title;
   }
   streamError=null;pos=length=width=height=0;seek.Value=0;seek.Maximum=1;clock.Text=live?"LIVE":"正在加载…";resolution.Text=audioOnly?"音频":"";
   win.Title=Origin(ep)+"   ·   "+ep.Detail+"   "+ep.Title+"    ·    WinTVBox";
   Get<TextBlock>("trackTitle").Text=ep.Series==""?ep.Title:ep.Series+"   "+ep.Title;
   Get<TextBlock>("trackInfo").Text=ep.Series==""?ep.Detail:Origin(ep)+"   ·   "+ep.Label;
   episodes.SelectedIndex=current;episodes.ScrollIntoView(ep);
   skip.IsEnabled=previous.IsEnabled=false;
   var elapsed=System.Diagnostics.Stopwatch.StartNew();
   string url=ep.PlayId!=null?(ep.Site.Plugin!=null?await PluginStream(ep):ep.Site.Api!=null?await FeedStream(ep):DirectStream(ep)):ep.LibPath!=null?await tv.StreamFor(ep):await Resolve(ep);
   if(closed||generation!=run)return;
   string name="WinTVBox-"+Guid.NewGuid().ToString("N");
   opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   string args="--no-config --load-scripts=no --no-ytdl --no-osc --no-input-default-bindings --no-input-vo-keyboard --no-input-cursor --no-load-unsafe-playlists --autoload-files=no --idle=yes --network-timeout=15 "+(ep.LibPath!=null?"--referrer=https://www.libvio.pw/ ":ep.EP!=null||ep.Cid!=null?"--referrer=https://www.bilibili.com/ ":"")+(ep.UA==null?"":"--user-agent=\""+ep.UA+"\" ")+"--wid="+panel.Handle.ToInt64()+" --input-ipc-server=\\\\.\\pipe\\"+name+" --volume="+(int)volume.Value+(test||muted?" --mute=yes ":" ");
   mpv=Process.Start(new ProcessStartInfo(Path.Combine(root,"mpv.exe"),args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root});
   var client=pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
   await Task.Run(()=>client.Connect(10000));if(closed||run!=generation)return;
   writer=new StreamWriter(client,new UTF8Encoding(false)){AutoFlush=true};
   var reading=ReadEvents(new StreamReader(client),run);
   Send("request_log_messages","warn");
   if(rate!=0)Send("set_property","speed",rates[rate]);
   int id=0;foreach(var key in new[]{"duration","width","height","pause","mute","time-pos"})Send("observe_property",++id,key);
   Send("loadfile",url,"replace");
   var playback=opened.Task;
   if(await Task.WhenAny(playback,reading,Task.Delay(tv.autoSwitch&&ep.PlayId!=null?16000:30000))!=playback){if(closed||run!=generation)return;throw new Exception(streamError??"无法加载视频，请尝试其他线路");}
   await playback;if(test)Log("mpv 就绪 "+elapsed.ElapsedMilliseconds+"ms");if(closed||run!=generation)return;
  }
  async Task VerifyControls(Entry ep){
   if(live){Log("PASS 直播 "+ep.Title+" "+width+"x"+height+" position="+pos);return;}
   {
    win.Width=win.MinWidth;win.Height=win.MinHeight;
    ShowQueue();await Task.Delay(180);
    if(!drawer.IsVisible||episodes.SelectedItem!=ep)throw new Exception("播放列表选择不一致");
    Capture(win,"controls.png");ShowQueue();win.Width=Math.Min(1152,SystemParameters.WorkArea.Width);win.Height=Math.Min(792,SystemParameters.WorkArea.Height);
    Log("mpv "+ep.Label+" "+width+"x"+height+" "+Stamp(length)+" position="+pos);
    Send("set_property","pause",true);
    await WaitFor(()=>paused,4000,"pause");
    Send("seek",25,"absolute");
    await WaitFor(()=>Math.Abs(pos-25)<3,18000,"seek");
    Toggle();await Task.Delay(250);if(win.WindowState!=WindowState.Maximized)throw new Exception("fullscreen failed");Toggle();
    var before=pos;Send("set_property","pause",false);
    await WaitFor(()=>!paused&&pos>before+1.2,18000,"resume");
    Log("PASS pause, seek, fullscreen, resume "+pos);
   }
  }
  async Task WaitFor(Func<bool> ok,int timeout,string action){
   var timer=Stopwatch.StartNew();
   while(!ok()){
    if(closed||timer.ElapsedMilliseconds>timeout)throw new Exception(action+" failed at "+pos);
    await Task.Delay(150);
   }
  }
  public void Close(){if(!closed)win.Close();}
 }
 async Task Watch(Entry ep,bool test){
  var deck=new Deck(this,ep,test);
  try{await deck.Start(test);}catch(OperationCanceledException){if(test)throw;}catch{deck.Close();throw;}finally{if(test)deck.Close();}
 }
}
