using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

partial class TV {
 // libmpv client.h, x64. The deck owns the handle on the dispatcher thread.
 sealed class MediaEngine : IDisposable {
  const string dll="libmpv-2.dll";
  const int Flag=3,Integer=4,Number=5;
  [StructLayout(LayoutKind.Sequential)]
  struct Event {public int Kind,Error;public ulong Token;public IntPtr Data;}
  [StructLayout(LayoutKind.Sequential)]
  struct Property {public IntPtr Name;public int Format;public IntPtr Data;}
  [DllImport(dll)] static extern IntPtr mpv_create();
  [DllImport(dll)] static extern int mpv_initialize(IntPtr ctx);
  [DllImport(dll)] static extern void mpv_terminate_destroy(IntPtr ctx);
  [DllImport(dll)] static extern int mpv_set_option_string(IntPtr ctx,string name,byte[] value);
  [DllImport(dll)] static extern int mpv_command_async(IntPtr ctx,ulong token,IntPtr[] args);
  [DllImport(dll)] static extern int mpv_observe_property(IntPtr ctx,ulong id,string name,int format);
  [DllImport(dll)] static extern int mpv_request_log_messages(IntPtr ctx,string level);
  [DllImport(dll)] static extern IntPtr mpv_wait_event(IntPtr ctx,double timeout);
  [DllImport(dll)] static extern IntPtr mpv_error_string(int code);
  static void Check(int code,string action){
   if(code<0)throw new InvalidOperationException(action+" · "+Marshal.PtrToStringAnsi(mpv_error_string(code)));
  }
  IntPtr handle;
  static byte[] Bytes(object value){
   var s=value is bool?((bool)value?"yes":"no"):Convert.ToString(value,CultureInfo.InvariantCulture);
   if(s.IndexOf('\0')>=0)throw new ArgumentException("参数含空字符");
   return Encoding.UTF8.GetBytes(s+"\0");
  }
  void Option(string key,object value){Check(mpv_set_option_string(handle,key,Bytes(value)),key);}
  public MediaEngine(IntPtr window,string ua,string referer,int volume,bool mute,bool audio){
   handle=mpv_create();
   if(handle==IntPtr.Zero)throw new InvalidOperationException("无法创建 libmpv");
   try{
    foreach(var key in new[]{"config","load-scripts","ytdl","osc","input-default-bindings","input-vo-keyboard","input-cursor","load-unsafe-playlists","autoload-files","terminal"})
     Option(key,false);
    Option("idle",true);Option("network-timeout",window==IntPtr.Zero?8:15);
    if(!String.IsNullOrEmpty(ua))Option("user-agent",ua);
    if(referer!=null)Option("referrer",referer);
    if(window==IntPtr.Zero){
     Option("vo","null");Option("ao","null");
     Option(audio?"video":"audio",false);
    }else{
     Option("wid",window.ToInt64());Option("volume",volume);Option("mute",mute);
     if(audio)Option("video",false);
    }
    Check(mpv_initialize(handle),"初始化 libmpv");
    Check(mpv_request_log_messages(handle,"warn"),"日志");
    ulong id=0;
    foreach(var name in new[]{"duration","width","height","pause","mute","time-pos"}){
     int format=name=="pause"||name=="mute"?Flag:name=="width"||name=="height"?Integer:Number;
     Check(mpv_observe_property(handle,++id,name,format),name);
    }
   }catch{Dispose();throw;}
  }
  public void Send(params object[] command){
   var args=new IntPtr[command.Length+1];
   try{
    for(int i=0;i<command.Length;i++){
     var data=Bytes(command[i]);
     args[i]=Marshal.AllocHGlobal(data.Length);
     Marshal.Copy(data,0,args[i],data.Length);
    }
    Check(mpv_command_async(handle,(string)command[0]=="loadfile"?1UL:0UL,args),"播放指令");
   }finally{foreach(var p in args)if(p!=IntPtr.Zero)Marshal.FreeHGlobal(p);}
  }
  // Copy event data before the next wait. Never block the window's message pump.
  public string Poll(out object value,double timeout=0){
   value=null;
   var e=Marshal.PtrToStructure<Event>(mpv_wait_event(handle,timeout));
   switch(e.Kind){
    case 0:return null;
    case 1:throw new InvalidOperationException("播放内核已退出");
    case 2:
     value=Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(e.Data,2*IntPtr.Size));return "log";
    case 5:if(e.Token==1)Check(e.Error,"打开媒体");break;
    case 7:
     int reason=Marshal.ReadInt32(e.Data);
     if(reason==4)return "error";
     if(reason==0)return "eof";
     break;
    case 22:
     var prop=Marshal.PtrToStructure<Property>(e.Data);
     if(prop.Data==IntPtr.Zero)break;
     switch(prop.Format){
      case Number:value=BitConverter.Int64BitsToDouble(Marshal.ReadInt64(prop.Data));break;
      case Integer:value=Marshal.ReadInt64(prop.Data);break;
      case Flag:value=Marshal.ReadInt32(prop.Data)!=0;break;
      default:return "";
     }
     return Marshal.PtrToStringAnsi(prop.Name);
   }
   return "";
  }
  public void Dispose(){
   var old=handle;handle=IntPtr.Zero;
   // Destroying an embedded output can wait for messages on the owning HWND.
   if(old!=IntPtr.Zero)Task.Run(()=>mpv_terminate_destroy(old));
  }
 }
 static int ProbeMedia(bool audio){
  try{
   var input=Json(Encoding.UTF8.GetString(Convert.FromBase64String(Console.ReadLine())));
   var url=Read(input,"url");if(!Media(url))return 2;
   using(var player=new MediaEngine(IntPtr.Zero,Read(input,"ua"),null,0,true,audio)){
    player.Send("loadfile",url,"replace");
    var timer=Stopwatch.StartNew();bool video=false;
    while(timer.ElapsedMilliseconds<15000){
     object data;
     switch(player.Poll(out data,.1)){
      case "error":case "eof":return 3;
      case "width":video=Convert.ToInt32(data)>0;break;
      case "time-pos":if((audio||video)&&Convert.ToDouble(data)>.9)return 0;break;
     }
    }
   }
  }catch(Exception){return 4;}
  return 5;
 }
}
