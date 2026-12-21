using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

partial class TV {
 // Called only for paths returned by the Windows file picker.
 static Entry LocalSelection(string[] files){
  var entries=files.Distinct(StringComparer.OrdinalIgnoreCase).Select(path=>{
   if(!Path.IsPathRooted(path)||!videoTypes.Contains(Path.GetExtension(path))||
      path.StartsWith(@"\\?\",StringComparison.Ordinal)||path.StartsWith(@"\\.\",StringComparison.Ordinal))
    throw new IOException("请选择视频文件");
   return new Entry{Title=Path.GetFileName(path),Label="本地视频",LocalFile=Path.GetFullPath(path),
    Detail=Path.GetExtension(path).Substring(1).ToUpperInvariant()+"   ·   本地视频"};
  }).ToArray();
  foreach(var entry in entries)entry.DirectParts=entries;
  return entries.FirstOrDefault();
 }
 static Entry PickVideoFiles(System.Windows.Window owner){
  var picker=new Microsoft.Win32.OpenFileDialog{
   Title="选择一个或多个视频",Multiselect=true,CheckFileExists=true,RestoreDirectory=true,
   Filter="视频文件|"+String.Join(";",videoTypes.OrderBy(ext=>ext).Select(ext=>"*"+ext))
  };
  return picker.ShowDialog(owner)==true?LocalSelection(picker.FileNames):null;
 }
 const int LocalBlock=1024*1024;
 static bool Webm(Entry e){
  return e.LocalFile!=null&&String.Equals(Path.GetExtension(e.LocalFile),".webm",StringComparison.OrdinalIgnoreCase);
 }
 static bool LocalRange(string range,long size,out long start,out int count){
  start=count=0;
  if(size<=0)return false;
  long end=size-1;
  if(range!=null){
   var m=Regex.Match(range,@"\Abytes=([0-9]{0,19})-([0-9]{0,19})\z",RegexOptions.IgnoreCase);
   if(!m.Success)return false;
   string left=m.Groups[1].Value,right=m.Groups[2].Value;
   if(left==""){
    long suffix;
    if(!Int64.TryParse(right,out suffix)||suffix==0)return false;
    start=Math.Max(0,size-suffix);
   }else{
    if(!Int64.TryParse(left,out start)||start>=size)return false;
    if(right!=""&&(!Int64.TryParse(right,out end)||end<start))return false;
    end=Math.Min(end,size-1);
   }
  }
  count=(int)Math.Min(LocalBlock,end-start+1);
  return true;
 }
 partial class Deck {
  // A private blank document can request only the exact, randomly named media item.
  // Never publish the file path or grant a browser access to its parent directory.
  void BindLocalWebm(SiteParser page,string url,string file,int run){
   var core=page.web.CoreWebView2;
   var env=core.Environment;
   core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
   core.WebResourceRequested+=async(s,e)=>{
    var req=e.Request;
    if(page.closed||closed||generation!=run)return;
    if(req.Uri!=url||req.Method!="GET"){
     e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");return;
    }
    string range=req.Headers.Contains("Range")?req.Headers.GetHeader("Range"):null;
    var deferral=e.GetDeferral();
    long size=0,start=0;
    try{
     var data=await Task.Run(()=>{
      using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
       size=input.Length;
       int count;
       if(!LocalRange(range,size,out start,out count))return null;
       input.Position=start;
       byte[] buffer=new byte[count];
       int n=0;
       while(n<count){
        int read=input.Read(buffer,n,count-n);
        if(read==0)throw new EndOfStreamException();
        n+=read;
       }
       return buffer;
      }
     });
     if(closed||page.closed||generation!=run)return;
     if(data==null){
      e.Response=env.CreateWebResourceResponse(null,416,"Range Not Satisfiable","Content-Range: bytes */"+size);
      return;
     }
     bool partial=range!=null||data.Length<size;
     string headers="Content-Type: video/webm\r\nCache-Control: no-store\r\nAccept-Ranges: bytes\r\nContent-Length: "+data.Length;
     if(partial)headers+="\r\nContent-Range: bytes "+start+"-"+(start+data.Length-1)+"/"+size;
     e.Response=env.CreateWebResourceResponse(new MemoryStream(data,false),partial?206:200,partial?"Partial Content":"OK",headers);
     if(testingDeck)Log("本地 WebM 分段 "+start+"+"+data.Length+"/"+size);
    }catch(Exception){
     if(!page.closed&&!closed&&generation==run){
      streamError="无法读取选中的 WebM 文件，请检查目录连接和读取权限";
      try{e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");}
      catch(Exception){/* Request invalidated by a seek or page shutdown. */}
     }
    }finally{
     try{deferral.Complete();}catch(Exception){if(!page.closed&&!closed&&generation==run)streamError="读取本地媒体失败";}
    }
   };
  }
 }
 async Task CheckLocalWebm(){
  long offset;int count;
  if(!LocalRange("bytes=4294967296-",6000000000L,out offset,out count)||offset!=4294967296L||count!=LocalBlock||
     !LocalRange("bytes=-5",32,out offset,out count)||offset!=27||count!=5||
     !LocalRange("bytes=2-5",32,out offset,out count)||offset!=2||count!=4||
     new[]{"bytes=-","bytes=32-","bytes=-0","bytes=9-1","bytes=0-1,3-4","bytes=9999999999999999999-"}.Any(r=>LocalRange(r,32,out offset,out count)))
   throw new IOException("WebM 分段范围检查失败");
  Log("PASS 本机视频大文件、尾段和无效范围");
  var root=Path.Combine(Path.GetTempPath(),"WinTVBox-"+Guid.NewGuid().ToString("N"));
  var file=Path.Combine(root,"样片 # 01.WebM");
  var oldRoot=driveRoot;var oldFolder=driveFolder;
  Directory.CreateDirectory(root);
  try{
   File.WriteAllBytes(file,await HeaderSample(true));
   if(new FileInfo(file).Length<LocalBlock*2)throw new IOException("测试视频过短，无法验证多段读取");
   ChangeTab(true);driveRoot=driveFolder=root;
   nav.SelectedItem=nav.Items.Cast<Source>().Single(s=>s.Category=="mounted");
   await WaitShelf();
   var item=list.Single();
   if(LocalSelection(new[]{file}).LocalFile!=file||AddressEntry(file,false)!=null)
    throw new IOException("本地文件选择与外部推送未隔离");
   if(item.LocalFile!=file)throw new IOException("本机 WebM 文件不匹配");
   await Watch(item,true);
   if(!InDrive||activeDeck!=null)throw new IOException("未返回本机目录");
   Log("PASS 本地 WebM 主窗口播放与目录返回");
   var second=Path.Combine(root,"另一段.avi");
   try{
    WriteSystemSample(second);
    var first=LocalSelection(new[]{file,file,second});
    if(first.DirectParts.Length!=2||first.DirectParts[1].LocalFile!=second||first.DirectInput||first.Url!=null)
     throw new IOException("本地文件队列错误");
    var deck=new Deck(this,first,true);
    try{await deck.Start(true);await deck.VerifyDirectNext();}
    finally{deck.Close();}
    if(!InDrive||list.Single()!=item||activeDeck!=null)throw new IOException("本地片单污染目录");
    Log("PASS 本地多选去重、WebM 切换 AVI 和原窗返回");
   }finally{File.Delete(second);}
  }finally{
   driveRoot=oldRoot;driveFolder=oldFolder;
   File.Delete(file);Directory.Delete(root);
  }
 }
}
