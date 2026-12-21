using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class TV {
 static Entry CommentLink(string link){
  link=(link??"").Trim();
  Uri uri;
  if(link.Length>2048||!Uri.TryCreate(link,UriKind.Absolute,out uri)||uri.Scheme!="https"||
     !uri.IsDefaultPort||uri.UserInfo!=""||!Regex.IsMatch(uri.Host,@"^(www\.|m\.)?bilibili\.com$"))return null;
  var ep=AddressEntry(link,false);
  return ep!=null&&ep.BV!=null?ep:null;
 }
 static async Task<byte[]> LinkedComments(Entry ep,CancellationToken token){
  var data=Json(Encoding.UTF8.GetString(await TV.Get(api+"x/web-interface/view?bvid="+ep.BV,desktop,token)));
  var video=Field(data,"data");
  if(Read(data,"code")!="0"||video==null||Read(video,"bvid")!=ep.BV)throw new IOException();
  var page=Items(video,"pages").Single(p=>Read(p,"page")==ep.Part);
  var cid=Read(page,"cid");
  if(!Regex.IsMatch(cid??"",@"\A[1-9][0-9]{0,18}\z"))throw new IOException();
  return await TV.Get(api+"x/v1/dm/list.so?oid="+cid,desktop,token);
 }
 static Task<byte[]> LocalComments(string path,CancellationToken token){
  return Task.Run(()=>{
   if(!Regex.IsMatch(path,@"^[A-Za-z]:\\")||!path.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)||
      (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
   using(var file=File.OpenRead(path)){
    if(file.Length<1||file.Length>3000000)throw new IOException();
    var bytes=new byte[(int)file.Length];
    for(int offset=0;offset<bytes.Length;){
     token.ThrowIfCancellationRequested();
     int n=file.Read(bytes,offset,bytes.Length-offset);
     if(n==0)throw new EndOfStreamException();
     offset+=n;
    }
    return bytes;
   }
  },token);
 }
 partial class Deck {
  Button commentSources;
  ContextMenu imports;
  MenuItem removeComments;
  void SetupCommentSources(){
   commentSources=Get<Button>("commentSources");
   imports=new ContextMenu{PlacementTarget=commentSources,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
   var file=new MenuItem{Header="导入本地弹幕 XML…"};
   var link=new MenuItem{Header="使用剪贴板中的 B 站视频链接"};
   removeComments=new MenuItem{Header="移除本集弹幕"};
   imports.Items.Add(file);imports.Items.Add(link);imports.Items.Add(removeComments);
   commentSources.Click+=(s,e)=>ShowImports();
   file.Click+=async(s,e)=>{
    int run=generation;
    try{
     var picker=new Microsoft.Win32.OpenFileDialog{Filter="B 站弹幕 XML|*.xml",CheckFileExists=true,Multiselect=false};
     if(picker.ShowDialog(win)==true&&!closed&&run==generation)
      await ImportComments(t=>LocalComments(picker.FileName,t),"本地 XML");
    }catch{if(!closed&&run==generation)ImportError("文件读取失败");}
   };
   link.Click+=async(s,e)=>{
    try{
     var ep=CommentLink(Clipboard.GetText());
     if(ep==null){ImportError("请复制 B 站 BV 视频的完整 HTTPS 链接");return;}
     await ImportComments(t=>LinkedComments(ep,t),"B 站 P"+ep.Part);
    }catch{ImportError("剪贴板不可用");}
   };
   removeComments.Click+=(s,e)=>{
    if(!closed&&commentId==null&&commentTrack&&commentSources.IsEnabled){
     Send("sub-remove");ClearComments();commentSources.Visibility=Visibility.Visible;
    }
   };
   ResetImport();
  }
  void ResetImport(){
   imports.IsOpen=false;commentSources.Visibility=Visibility.Collapsed;
   commentSources.IsEnabled=true;commentSources.Content="弹幕源 ▾";
   commentSources.ToolTip="导入本集弹幕，切集或换源后清除 (D)";
  }
  void ShowImports(){
   if(closed||commentSources.Visibility!=Visibility.Visible||!commentSources.IsEnabled)return;
   removeComments.IsEnabled=commentTrack;
   imports.IsOpen=true;
  }
  void ImportError(string message){
   if(!commentTrack)comments.Visibility=Visibility.Collapsed;
   commentSources.Content="导入失败 ▾";commentSources.ToolTip=message;
  }
  async Task ImportComments(Func<CancellationToken,Task<byte[]>> read,string label){
   if(closed||commentSources.Visibility!=Visibility.Visible||!commentSources.IsEnabled||!DecoderActive)return;
   int run=generation;
   commentSources.IsEnabled=false;commentSources.Content="加载中…";
   using(var cancel=new CancellationTokenSource(12000)){
    pendingComments=cancel;
    try{
     var bytes=await read(cancel.Token);
     var overlay=systemVideo||engine is SystemPlayer||engine is FramePlayer?new System.Collections.Generic.List<Comment>():null;
     var ass=await Task.Run(()=>BiliComments(bytes,cancel.Token,overlay),cancel.Token);
     cancel.Token.ThrowIfCancellationRequested();
     if(closed||generation!=run||pendingComments!=cancel)return;
     if(ass==null)throw new InvalidDataException();
     if(commentTrack)Send("sub-remove");
     commentTrack=false;
     comments.Visibility=Visibility.Visible;CommentState("弹幕 …","加载中");
     SetTrack(ass,overlay,"导入弹幕");
     wantComments=true;
     Send("set","sub-visibility",true);
     commentSources.Content=label+" ▾";commentSources.ToolTip="仅本集有效，点击更换或移除";
    }catch{
     if(!closed&&generation==run&&pendingComments==cancel){
      commentSources.IsEnabled=true;
      ImportError("请检查 XML 格式和大小（最多 3 MB），或确认 B 站分集有公开弹幕");
     }
    }finally{if(pendingComments==cancel)pendingComments=null;}
   }
  }
  public async Task VerifyLocalOverlay(){
   Send("set","pause",true);await WaitFor(()=>paused,3000,"暂停样片");
   var bytes=Encoding.UTF8.GetBytes("<i><d p='23,1,25,16777215'>滚动</d><d p='25,5,25,16711680'>上方</d><d p='5,4,25,65535'>下方</d></i>");
   await ImportComments(t=>Task.FromResult(bytes),"样片 XML");
   await WaitFor(()=>localBlocks.Count==2&&localBlocks.Values.All(x=>x.IsVisible&&x.ActualWidth>0),3000,"本地弹幕布局");
   var block=localBlocks.Values.Single(x=>x.Text=="滚动");
   double x0=Canvas.GetLeft(block);
   await Task.Delay(350);
   if(Math.Abs(Canvas.GetLeft(block)-x0)>1)throw new IOException("暂停期间弹幕移动");
   ToggleComments();
   if(localLayer.IsVisible)throw new IOException("本地弹幕未隐藏");
   ToggleComments();Send("seek",6,"absolute");
   await WaitFor(()=>localBlocks.Count==1&&localBlocks.Values.Single().Text=="下方",4000,"弹幕定位");
   removeComments.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
   if(localLayer!=null||localBlocks.Count!=0||commentTrack)throw new IOException("本地弹幕未移除");
   Log("PASS "+(engine is FramePlayer?"原生 HLS":"本地 AVI")+" 弹幕滚动、顶底布局、暂停、显隐、定位与移除");
  }
  public async Task VerifyImported(){
   string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N")+".xml");
   var bytes=Encoding.UTF8.GetBytes("<i>"+String.Concat(Enumerable.Range(0,150).Select(i=>"<d p=\""+i+",1,25,16777215\">测试弹幕</d>"))+"</i>");
   try{
    File.WriteAllBytes(path,bytes);
    await ImportComments(t=>LocalComments(path,t),"本地 XML");
    await WaitFor(()=>Equals(comments.Content,"弹幕 开")&&CommentProperty("sub-text").Contains("测试弹幕"),8000,"本地弹幕");
    AssertEmbedded();
    if(systemVideo){
     var pixels=await preview.web.ExecuteScriptAsync(@"(()=>{
      const c=document.querySelector('#direct canvas');
      return !!c&&!c.hidden&&c.getContext('2d').getImageData(0,0,c.width,c.height).data.some(x=>x>0);
     })()");
     if(pixels!="true")throw new IOException("弹幕层没有实际像素");
     Log("PASS 系统视频可见弹幕层已绘制像素");
    }
    ToggleComments();await WaitFor(()=>CommentProperty("sub-visibility")=="no",3000,"隐藏");
    ToggleComments();
    var before=pos;
    await ImportComments(t=>Task.FromResult(Encoding.UTF8.GetBytes("<!DOCTYPE i><i/>")),"异常");
    await WaitFor(()=>commentSources.IsEnabled&&commentTrack&&pos>before+.3&&CommentProperty("sub-text").Contains("测试弹幕"),5000,"损坏文件隔离");
    Log("PASS 本地弹幕、开关、损坏导入保留原弹幕");
    var ep=CommentLink("https://www.bilibili.com/video/BV1GJ411x7h7/?p=1");
    await ImportComments(t=>LinkedComments(ep,t),"B 站 P1");
    await WaitFor(()=>Equals(comments.Content,"弹幕 开")&&commentSources.IsEnabled&&CommentProperty("sub-text")!=""&&!CommentProperty("sub-text").Contains("测试弹幕"),15000,"指定分集弹幕");
    Log("PASS 指定 BV 分集替换弹幕");
    var late=new TaskCompletionSource<byte[]>();
    var request=ImportComments(t=>late.Task,"过期");
    await Switch(1);late.SetResult(bytes);await request;
    if(current!=1||!DecoderActive||commentTrack||wantComments||pendingComments!=null||comments.IsVisible||!commentSources.IsEnabled)throw new IOException("切集状态错误");
    AssertEmbedded();Log("PASS 原窗切集清除弹幕并丢弃迟到请求");
    await ImportComments(t=>LocalComments(path,t),"本地 XML");
    await WaitFor(()=>commentSources.IsEnabled&&CommentProperty("sub-text").Contains("测试弹幕"),5000,"重新导入");
    removeComments.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    await WaitFor(()=>!commentTrack&&CommentProperty("sub-text")=="",4000,"移除");
    late=new TaskCompletionSource<byte[]>();
    request=ImportComments(t=>late.Task,"过期");
    Close();late.SetResult(bytes);await request;
    if(engine!=null||pendingComments!=null||commentTrack)throw new IOException("关闭后弹幕未释放");
    Log("PASS 移除与关闭时取消弹幕");
   }finally{File.Delete(path);}
  }
 }
 async Task CheckImportedComments(){
  if(CommentLink("https://example.org/video/BV1GJ411x7h7")!=null||CommentLink("https://www.bilibili.com/video/BV1GJ411x7h7?p=2").Part!="2")throw new IOException("链接检查失败");
  var saved=list;
  try{
   var src=sources.Single(x=>ShortDrama(x.Site)&&x.Site.Key=="short-nl");
   var films=await NativePage(src,1);
   list=await ReadFilm(films.First(x=>x.Detail.Contains("集可选")));
   var deck=new Deck(this,list[0],true);
   try{await deck.Start(true);await deck.VerifyImported();}finally{deck.Close();}
  }finally{list=saved;}
 }
}
