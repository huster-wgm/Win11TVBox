using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

partial class TV {
 // A subscription never chooses a directory, script, executable or command line.
 sealed class PluginPackage:IDisposable {
  public static string Folder{get{return Path.Combine(root,"plugins");}}
  static readonly Dictionary<string,string> files=InstalledLayout();
  static Dictionary<string,string> InstalledLayout(){
   var required=Manifest("runtime.sha256");
   // Older installations include the complete diagnostic set. Accept only
   // the exact old or new layout and verify every installed file in either.
   var legacy=Manifest("diagnostics.sha256");
   if(legacy.Keys.Any(name=>File.Exists(Path.Combine(Folder,name))))
    foreach(var pair in legacy)required.Add(pair.Key,pair.Value);
   return required;
  }
  static Dictionary<string,string> Manifest(string resource){
   var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   using(var input=typeof(TV).Assembly.GetManifestResourceStream(resource))
   using(var reader=new StreamReader(input)){
    string line;
    while((line=reader.ReadLine())!=null){
     if(line.Length==0)continue;
     string name=line.Substring(65);
     if(name!=Path.GetFileName(name))throw new InvalidDataException();
     result.Add(name,line.Substring(0,64));
    }
   }
   return result;
  }
  public static bool Available{get{
#if NO_PLUGINS
   return false;
#else
   return Directory.Exists(Folder)&&files.Keys.All(file=>File.Exists(Path.Combine(Folder,file)));
#endif
  }}
  readonly List<FileStream> locked=new List<FileStream>();
  public void Dispose(){
   foreach(var stream in locked)stream.Dispose();
   locked.Clear();
  }
  static bool Linked(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
  // The process holds read handles, so switching tabs never hashes the runtime again.
  static readonly Lazy<Task<PluginPackage>> verified=new Lazy<Task<PluginPackage>>(()=>Task.Run(()=>Verify()));
  public static async Task Require(){
   var package=await verified.Value;
   if(package.locked.Count!=files.Count||!Available||Linked(Folder)||
      Directory.EnumerateFileSystemEntries(Folder).Any(path=>!files.ContainsKey(Path.GetFileName(path))))
    throw new IOException("组件目录已改变，请检查后重启客户端。");
  }
  public static void Release(){
   if(verified.IsValueCreated)verified.Value.ContinueWith(t=>t.Result.Dispose(),
    TaskContinuationOptions.OnlyOnRanToCompletion|TaskContinuationOptions.ExecuteSynchronously);
  }
  static PluginPackage Verify(){
   string folder=Folder;
   const string error="兼容组件不完整或与客户端版本不一致，请重新安装配套组件。";
   var package=new PluginPackage();
   try{
    if(!Available||Linked(folder)||Directory.EnumerateFileSystemEntries(folder).Any(path=>!files.ContainsKey(Path.GetFileName(path))))
     throw new InvalidDataException();
    // Keep exact inputs open read-only until this worker has exited.
    using(var sha=new SHA256Cng()){
     foreach(var file in files){
      var path=Path.Combine(folder,file.Key);
      if(Linked(path))throw new InvalidDataException();
      var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
      package.locked.Add(stream);
      if(stream.Length>128*1024*1024||BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=file.Value)
       throw new InvalidDataException();
     }
    }
    return package;
   }catch(Exception ex){
    package.Dispose();
    throw new IOException(error,ex);
   }
  }
 }
 static async Task CheckRejectedPackage(){
  if(!PluginPackage.Available)throw new IOException("测试目录没有完整组件样本");
  try{await PluginPackage.Require();}
  catch(IOException ex){
   if(!(ex.InnerException is InvalidDataException))throw;
   Log("PASS 组件校验失败时拒绝启动后台进程");return;
  }
  throw new IOException("未拒绝异常组件");
 }
 async Task CheckPackage(bool installed){
  if(PluginPackage.Available!=installed||sources.Any(x=>x.Room==LiveGzLabel)!=installed)
   throw new IOException("组件识别与直播入口不一致");
  if(!sources.Any(x=>x.Room==BallLabel))throw new IOException("基础赛程入口丢失");
  if(!installed){Log("PASS 不带组件使用基础直播列表，未启用原插件入口");return;}
  var timer=System.Diagnostics.Stopwatch.StartNew();
  await PluginPackage.Require();
  long first=timer.ElapsedMilliseconds;
  timer.Restart();
  await PluginPackage.Require();
  Log("PASS 主客户端校验本地兼容组件 "+first+"ms，复用 "+timer.ElapsedMilliseconds+"ms");
 }
}
