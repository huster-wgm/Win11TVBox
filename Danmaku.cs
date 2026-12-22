using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using System.Xml.Linq;

partial class TV {
 sealed class Comment {
  public int At,Mode,Color,End,Lane,Width;
  public string Text;
 }
 static string AssTime(int t){
  return (t/360000)+":"+(t/6000%60).ToString("00")+":"+(t/100%60).ToString("00")+"."+(t%100).ToString("00");
 }
 static string BiliComments(byte[] bytes,CancellationToken token,List<Comment> overlay=null){
  var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=3000000};
  var rows=new List<Comment>();
  using(var xml=XmlReader.Create(new MemoryStream(bytes),settings)){
   while(xml.Read()){
    token.ThrowIfCancellationRequested();
    if(xml.NodeType!=XmlNodeType.Element||xml.Name!="d")continue;
    var fields=(xml.GetAttribute("p")??"").Split(',');
    double time;int mode,color;
    if(fields.Length<4||!Double.TryParse(fields[0],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out time)||
       !(time>=0&&time<35000)||!Int32.TryParse(fields[1],out mode)||mode<1||mode>5||
       !Int32.TryParse(fields[3],out color)||color<0||color>0xffffff)continue;
    string text;
    using(var part=xml.ReadSubtree())text=XElement.Load(part).Value;
    if(text.Length>72)continue;
    text=Regex.Replace(text,@"[\s\p{Cf}\p{Cc}]+"," ").Trim().Replace('{','｛').Replace('}','｝').Replace('\\','＼');
    if(text.Length==0)continue;
    rows.Add(new Comment{At=(int)(time*100),Mode=mode,Color=color,Text=text});
    if(rows.Count==5000)break;
   }
  }
  var output=new StringBuilder(@"[Script Info]
ScriptType: v4.00+
PlayResX: 1280
PlayResY: 720
WrapStyle: 2
ScaledBorderAndShadow: yes

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Default,Microsoft YaHei UI,31,&H20FFFFFF,&H20FFFFFF,&H45000000,&H99000000,0,0,0,0,100,100,0,0,1,1.5,0,7,0,0,0,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
");
  int[] lanes=new int[9];
  int count=0;
  foreach(var row in rows.OrderBy(x=>x.At)){
   token.ThrowIfCancellationRequested();
   bool moving=row.Mode<4;
   int lane=moving?Array.FindIndex(lanes,0,7,t=>t<=row.At):row.Mode==4?8:7;
   if(lane<0||lanes[lane]>row.At)continue;
   int width=36*row.Text.Length+16;
   int end=row.At+(moving?(1280+width)*100/215:400);
   lanes[lane]=moving?row.At+width*100/215+25:end;
   if(overlay!=null){
    row.Lane=lane;row.End=end;row.Width=width;
    overlay.Add(row);count++;continue;
   }
   string place=moving?@"\move(1280,"+(66+lane*42)+",-"+width+","+(66+lane*42)+")":
    row.Mode==4?@"\an2\pos(640,585)":@"\an8\pos(640,18)";
   int rgb=row.Color,bgr=(rgb&255)<<16|(rgb&65280)|(rgb>>16);
   output.Append("Dialogue: 0,").Append(AssTime(row.At)).Append(',').Append(AssTime(end))
    .Append(@",Default,,0,0,0,,{").Append(place).Append(@"\c&H").Append(bgr.ToString("X6")).Append("&}")
    .AppendLine(row.Text);
   count++;
  }
  return count==0?null:overlay==null?output.ToString():"";
 }
 partial class Deck {
  Button comments;
  string screenText="",screenVisible="no";
  Viewbox localLayer;
  List<Comment> localRows;
  readonly Dictionary<Comment,TextBlock> localBlocks=new Dictionary<Comment,TextBlock>();
  void SetLocalOverlay(List<Comment> rows){
   localRows=rows;localBlocks.Clear();
   if(localLayer!=null){
    Get<Grid>("mediaHost").Children.Remove(localLayer);localLayer=null;
   }
   if(rows==null){screenText="";screenVisible="no";return;}
   localLayer=new Viewbox{IsHitTestVisible=false,Child=new Canvas{Width=1280,Height=720,ClipToBounds=true}};
   Get<Grid>("mediaHost").Children.Add(localLayer);
   DrawLocalComments();
  }
  void DrawLocalComments(){
   if(localLayer==null)return;
   screenVisible=localLayer.Visibility==Visibility.Visible?"yes":"no";screenText="";
   if(screenVisible=="no")return;
   var canvas=(Canvas)localLayer.Child;
   double now=pos*100;
   foreach(var item in localBlocks.Keys.Where(x=>x.At>now||x.End<=now).ToArray()){
    canvas.Children.Remove(localBlocks[item]);localBlocks.Remove(item);
   }
   int lo=0,hi=localRows.Count;
   while(lo<hi){int m=(lo+hi)/2;if(localRows[m].At<now-1900)lo=m+1;else hi=m;}
   for(int i=lo;i<localRows.Count&&localRows[i].At<=now;i++){
    Comment row=localRows[i];
    if(row.End<=now)continue;
    TextBlock label;
    bool moving=row.Mode<4;
    if(!localBlocks.TryGetValue(row,out label)){
     var rgb=System.Windows.Media.Color.FromRgb((byte)(row.Color>>16),(byte)(row.Color>>8),(byte)row.Color);
     label=new TextBlock{Text=row.Text,FontSize=31,Foreground=new System.Windows.Media.SolidColorBrush(rgb),
      Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=1,BlurRadius=3}};
     if(!moving){label.Width=1280;label.TextAlignment=TextAlignment.Center;}
     localBlocks.Add(row,label);canvas.Children.Add(label);
     Canvas.SetTop(label,moving?66+row.Lane*42:row.Mode==4?549:18);
    }
    Canvas.SetLeft(label,moving?1280-(now-row.At)*(1280+row.Width)/(row.End-row.At):0);
    if(testingDeck&&screenText=="")screenText=label.Text;
   }
  }
  string CommentProperty(string key){
   if(systemVideo||engine is SystemPlayer||engine is FramePlayer)return key=="sub-text"?screenText:screenVisible;
   return engine.ReadProperty(key);
  }
  void SetTrack(string ass,List<Comment> overlay,string name){
   if(systemVideo)previewCommands.Add(new object[]{"overlay",overlay});
   else if(engine is SystemPlayer||engine is FramePlayer)SetLocalOverlay(overlay);
   else engine.Send("sub-add","memory://"+ass,"select",name,"zh");
   commentTrack=true;
   if(overlay!=null){
    commentSources.IsEnabled=true;
    CommentState("弹幕 开","隐藏弹幕");
   }
  }
  string commentId;
  bool wantComments,commentTrack;
  CancellationTokenSource pendingComments;
  void CancelComments(){
   var request=pendingComments;pendingComments=null;
   if(request!=null)request.Cancel();
  }
  void ClearComments(){
   CancelComments();
   SetLocalOverlay(null);screenText="";screenVisible="no";
   if(commentId==null)wantComments=false;
   ResetImport();
   commentTrack=false;commentId=null;comments.Visibility=Visibility.Collapsed;
  }
  void CommentState(string caption,string hint){
   comments.Content=caption;
   comments.ToolTip=hint+" (D)";
  }
  void EnableComments(Entry ep){
   if(!Regex.IsMatch(ep.Cid??"",@"\A[1-9][0-9]{0,18}\z")){
    if(!live&&!audioOnly)commentSources.Visibility=Visibility.Visible;
    return;
   }
   commentId=ep.Cid;comments.Visibility=Visibility.Visible;
   CommentState("弹幕 关","加载本集 B 站公开弹幕");
   if(wantComments)LoadComments();
  }
  void ToggleComments(){
   if(closed)return;
   if(commentId==null&&!commentTrack){ShowImports();return;}
   wantComments=!wantComments;
   if(wantComments&&!commentTrack){LoadComments();return;}
   if(commentId==null&&pendingComments!=null){
    commentSources.IsEnabled=true;commentSources.Content="弹幕源 ▾";
   }
   CancelComments();
   if(commentTrack)Send("set","sub-visibility",wantComments);
   CommentState(wantComments?"弹幕 开":"弹幕 关",wantComments?"隐藏弹幕":"显示弹幕");
  }
  void CommentsUnavailable(string reason){
   commentTrack=wantComments=false;
   if(commentId==null)ImportError(reason);
   else CommentState("弹幕 重试",reason);
   if(testingDeck)Log("弹幕 "+reason);
  }
  async void LoadComments(byte[] sample=null){
   int run=generation;
   CommentState("弹幕 …","取消加载");
   using(var cancel=new CancellationTokenSource(8000)){
    pendingComments=cancel;
    try{
     var bytes=sample??await TV.Get(api+"x/v1/dm/list.so?oid="+commentId,desktop,cancel.Token);
     var overlay=systemVideo||engine is SystemPlayer||engine is FramePlayer?new List<Comment>():null;
     var ass=await Task.Run(()=>BiliComments(bytes,cancel.Token,overlay),cancel.Token);
     if(closed||generation!=run||pendingComments!=cancel||!wantComments)return;
     if(ass==null){CommentsUnavailable("本集暂无普通弹幕");return;}
     SetTrack(ass,overlay,"B 站弹幕");
    }catch(Exception ex){
     if(pendingComments==cancel&&generation==run&&!closed){
      if(testingDeck)Log("弹幕加载 "+ex.GetType().Name);
      CommentsUnavailable("弹幕暂不可用，点击重试");
     }
    }finally{if(pendingComments==cancel)pendingComments=null;}
   }
  }
  public async Task VerifyComments(){
   if(!testingDeck||comments.Visibility!=Visibility.Visible||wantComments||commentTrack)throw new Exception("弹幕初始状态错误");
   comments.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   ToggleComments();
   if(pendingComments!=null||wantComments||!Equals(comments.Content,"弹幕 关"))throw new Exception("弹幕请求未取消");
   var before=pos;
   wantComments=true;LoadComments(Encoding.UTF8.GetBytes("<i><d>"));
   await WaitFor(()=>!wantComments&&Equals(comments.Content,"弹幕 重试")&&pos>before+.5,5000,"异常弹幕隔离");
   Log("PASS 模拟损坏 XML，正片继续播放");
   ToggleComments();
   await WaitFor(()=>Equals(comments.Content,"弹幕 开")&&CommentProperty("sub-text")!="",15000,"加载弹幕");
   AssertEmbedded();
   Send("set","pause",true);await WaitFor(()=>paused,4000,"暂停");
   var at=pos;
   ToggleComments();
   await WaitFor(()=>CommentProperty("sub-visibility")=="no",3000,"隐藏弹幕");
   ToggleComments();
   await WaitFor(()=>CommentProperty("sub-visibility")=="yes",3000,"显示弹幕");
   if(Math.Abs(pos-at)>.2)throw new Exception("弹幕操作改变进度");
   Send("seek",10,"absolute");
   await WaitFor(()=>Math.Abs(pos-10)<2&&CommentProperty("sub-text")!="",10000,"定位弹幕");
   Send("set","pause",false);
   await WaitFor(()=>pos>11,6000,"继续播放");
   Log("PASS 主窗弹幕加载、取消、隐藏、重开、暂停、定位后有弹幕且正片继续");
  }
 }
 async Task CheckComments(bool native=false){
  var raw=Encoding.UTF8.GetBytes(@"<i><d p=""0,1,25,16711680"">{\an5}测试</d><d p=""1,8,25,0"">ignored</d><d p=""1,5,25,0"">上方</d></i>");
  var sample=BiliComments(raw,CancellationToken.None);
  if(sample.Contains("ignored")||sample.Contains(@"\an5")||!sample.Contains("上方")||!sample.Contains("0000FF"))throw new IOException("弹幕过滤失败");
  try{BiliComments(Encoding.UTF8.GetBytes("<!DOCTYPE i><i/>"),CancellationToken.None);throw new IOException("未拒绝 DTD");}catch(XmlException){}
  var saved=list;
  try{
   list=await Episodes(new Entry{BV="BV1GJ411x7h7",Title="B 站弹幕测试"});
   var deck=new Deck(this,list.First(),true);
   try{await deck.Start(true);if(native)deck.AssertMp4();await deck.VerifyComments();}finally{deck.Close();}
  }finally{list=saved;}
 }
}
