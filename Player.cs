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
  Window win; TV tv; Entry[] queue; int current; bool closed,paused,drag,fullscreen,muted; int rate;
  double pos,length; int width,height; int generation;
  Button play,skip,mute,speed,full; Slider seek,volume; StackPanel bar;
  TextBlock clock,resolution;
  Process mpv; StreamWriter writer; NamedPipeClientStream pipe;
  System.Windows.Forms.Panel panel;
  DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
  DispatcherTimer hide=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
  TaskCompletionSource<bool> opened;
  WindowState state;
  T Get<T>(string id)where T:class{return (T)win.FindName(id);}
  public Deck(TV owner,Entry ep,bool test){
   tv=owner;queue=owner.list.Where(x=>x.Site==ep.Site&&x.Label==ep.Label&&(x.PlayId!=null||(x.LibPath!=null&&x.LibPath.StartsWith("/w/")))).ToArray();
   if(!queue.Contains(ep))queue=new[]{ep};current=Array.IndexOf(queue,ep);
   win=(Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Player.xaml"));
   win.Resources=owner.w.Resources;
   if(test){win.WindowStartupLocation=WindowStartupLocation.Manual;win.Left=-5000;win.ShowActivated=false;win.ShowInTaskbar=false;}
   bar=Get<StackPanel>("bar");seek=Get<Slider>("position");volume=Get<Slider>("volume");
   clock=Get<TextBlock>("clock");resolution=Get<TextBlock>("resolution");
   play=Get<Button>("play");mute=Get<Button>("mute");skip=Get<Button>("skip");speed=Get<Button>("speed");full=Get<Button>("full");
   panel=new System.Windows.Forms.Panel{BackColor=System.Drawing.Color.Black,TabStop=false};
   Get<WindowsFormsHost>("surface").Child=panel;
   play.Click+=(s,e)=>Send("cycle","pause");mute.Click+=(s,e)=>Send("cycle","mute");
   volume.ValueChanged+=(s,e)=>{Send("set_property","volume",volume.Value);if(muted&&!test)Send("set_property","mute",false);};
   double[] rates={1,1.25,1.5,2,.75};
   speed.Click+=(s,e)=>{rate=(rate+1)%rates.Length;Send("set_property","speed",rates[rate]);speed.Content=rates[rate]+" ×";};
   full.Click+=(s,e)=>Toggle();
   skip.Click+=async(s,e)=>{if(current+1<queue.Length){current++;await Next();}};
   seek.PreviewMouseLeftButtonDown+=(s,e)=>drag=true;
   seek.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((s,e)=>{if(drag){drag=false;Send("seek",seek.Value,"absolute");}}),true);
   var last=System.Windows.Forms.Cursor.Position;motion.Tick+=(s,e)=>{var point=System.Windows.Forms.Cursor.Position;if(point!=last){last=point;Wake();}};
   hide.Tick+=(s,e)=>{hide.Stop();if(fullscreen&&!drag&&!bar.IsMouseOver)bar.Visibility=Visibility.Collapsed;};
   win.PreviewMouseMove+=(s,e)=>Wake();panel.MouseMove+=(s,e)=>Wake();
   win.PreviewKeyDown+=(s,e)=>{switch(e.Key){
    case Key.Space: Send("cycle","pause");break;
    case Key.Left:Send("seek",-10,"relative");break;
    case Key.Right:Send("seek",10,"relative");break;
    case Key.F:Toggle();break;
    case Key.Escape:if(fullscreen)Toggle();else win.Close();break;
    default:return;}e.Handled=true;Wake();};
   win.Closed+=(s,e)=>{closed=true;motion.Stop();hide.Stop();generation++;Stop();};
   win.Show();
  }
  void Wake(){if(!fullscreen)return;bar.Visibility=Visibility.Visible;hide.Stop();hide.Start();}
  void Toggle(){
   fullscreen=!fullscreen;
   if(fullscreen){motion.Start();state=win.WindowState;win.WindowState=WindowState.Normal;win.WindowStyle=WindowStyle.None;win.ResizeMode=ResizeMode.NoResize;win.WindowState=WindowState.Maximized;full.Content="退出全屏";Wake();}
   else{motion.Stop();hide.Stop();bar.Visibility=Visibility.Visible;win.WindowState=WindowState.Normal;win.WindowStyle=WindowStyle.SingleBorderWindow;win.ResizeMode=ResizeMode.CanResize;win.WindowState=state;full.Content="全屏  F";}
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
    if(kind=="end-file"){
     string reason=Read(msg,"reason");
     if(reason=="error"){clock.Text="线路不可用";opened.TrySetException(new Exception("mpv 打开视频失败，请切换线路。"));}
     if(reason=="eof"){if(current+1<queue.Length){current++;await Next();}else clock.Text="播放结束";}
    }
    if(kind!="property-change"||!msg.ContainsKey("data")||msg["data"]==null)continue;
    object val=msg["data"];
    switch(Read(msg,"name")){
     case "duration":length=Convert.ToDouble(val);seek.Maximum=length;break;
     case "time-pos":pos=Convert.ToDouble(val);if(!drag)seek.Value=pos;break;
     case "pause":paused=Convert.ToBoolean(val);play.Content=paused?"播放":"暂停";break;
     case "mute":muted=Convert.ToBoolean(val);mute.Content=muted?"静音":"音量";break;
     case "width":width=Convert.ToInt32(val);break;
     case "height":height=Convert.ToInt32(val);break;
    }
    if(length>0)clock.Text=Stamp(pos)+"  /  "+Stamp(length);
    if(width>0&&height>0)resolution.Text=width+" × "+height;
    if(pos>0.7&&width>0&&length>0){opened.TrySetResult(true);}
   }}catch(Exception ex){if(run==generation&&!closed)opened.TrySetException(ex);}
  }
  async Task Next(){
   try{await Start(false);}catch(Exception ex){if(!closed){clock.Text="加载失败";win.Title=ex.Message;}}
  }
  public async Task Start(bool test){
   var ep=queue[current];int run=++generation;Stop();
   rate=0;pos=length=width=height=0;clock.Text="正在加载…";resolution.Text="";speed.Content="1.0 ×";
   win.Title=ep.Detail+"   "+ep.Title+"    ·    WinTVBox";skip.IsEnabled=false;
   string url=ep.PlayId!=null?await PluginStream(ep):await tv.StreamFor(ep);
   if(closed||generation!=run)return;
   string name="WinTVBox-"+Guid.NewGuid().ToString("N");
   opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   string args="--no-config --load-scripts=no --no-ytdl --no-osc --no-input-default-bindings --no-input-vo-keyboard --no-input-cursor --no-load-unsafe-playlists --autoload-files=no --idle=yes --network-timeout=15 "+(ep.PlayId==null?"--referrer=https://www.libvio.pw/ ":ep.Ref!=null?"--referrer="+ep.Ref+" ":"")+(ep.UA==null?"":"--user-agent=\""+ep.UA+"\" ")+"--wid="+panel.Handle.ToInt64()+" --input-ipc-server=\\\\.\\pipe\\"+name+" --volume="+(int)volume.Value+(test?" --mute=yes ":" ")+"-- \""+url+"\"";
   mpv=Process.Start(new ProcessStartInfo(Path.Combine(root,"mpv.exe"),args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root});
   var client=pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
   await Task.Run(()=>client.Connect(10000));if(closed||run!=generation)return;
   writer=new StreamWriter(client,new UTF8Encoding(false)){AutoFlush=true};
   var reading=ReadEvents(new StreamReader(client),run);
   int id=0;foreach(var key in new[]{"duration","width","height","pause","mute","time-pos"})Send("observe_property",++id,key);
   var playback=opened.Task;
   if(await Task.WhenAny(playback,reading,Task.Delay(30000))!=playback){if(closed||run!=generation)return;throw new Exception("无法加载视频，请尝试其他线路");}
   await playback;skip.IsEnabled=current+1<queue.Length;
   if(test){
    Log("mpv "+ep.Label+" "+width+"x"+height+" "+Stamp(length)+" position="+pos);
    Send("set_property","pause",true);
    await WaitFor(()=>paused,4000,"pause");
    Send("seek",25,"absolute");
    await WaitFor(()=>Math.Abs(pos-25)<3,18000,"seek");
    Toggle();await Task.Delay(250);if(win.WindowState!=WindowState.Maximized)throw new Exception("fullscreen failed");Toggle();
    var before=pos;Send("set_property","pause",false);
    await WaitFor(()=>!paused&&pos>before+1.2,18000,"resume");
    Log("PASS pause, seek, fullscreen, resume "+pos);
   }else tv.status.Text="正在播放   "+ep.Detail+"   "+ep.Title;
  }
  async Task WaitFor(Func<bool> ok,int timeout,string action){
   var timer=Stopwatch.StartNew();
   while(!ok()){
    if(closed||timer.ElapsedMilliseconds>timeout)throw new Exception(action+" failed at "+pos);
    await Task.Delay(150);
   }
  }
  public async Task VerifyNext(){
   if(current+1>=queue.Length)return;
   current++;
   await Start(true);
   Log("PASS next "+queue[current].Title);
  }
  public void Close(){if(!closed)win.Close();}
 }
 async Task Watch(Entry ep,bool test){
  var deck=new Deck(this,ep,test);
  try{await deck.Start(test);if(test&&ep.Site!=null&&ep.Site.Name=="糯米")await deck.VerifyNext();}catch(OperationCanceledException){if(test)throw;}catch{deck.Close();throw;}finally{if(test)deck.Close();}
 }
}
