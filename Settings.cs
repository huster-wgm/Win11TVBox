using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Reflection;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class TV {
 const string DefaultAddress="https://www.xn--sss604efuw.cc/tv";
 static readonly string[] presetUrls={DefaultAddress,"http://www.饭太硬.net/tv","http://www.饭太硬.com/tv/","http://www.饭太硬.com/tv","http://饭太硬.top/tv","http://fty.xxooo.cf/tv","http://肥猫.com","http://tv.nxog.top/m/","https://fm.t4tv.hz.cz/json/config.json","https://raw.githubusercontent.com/FongMi/TV/refs/heads/release/json/config.json"};
 static readonly string[] presetNames={"饭太硬 · 默认 HTTPS","饭太硬 · .net","饭太硬 · .com /tv/","饭太硬 · .com /tv","饭太硬 · .top","饭太硬 · xxooo","肥猫","讴歌多线","FongMi","FongMi · GitHub"};
 static string ConfigName(string url){
  int i=Array.IndexOf(presetUrls,url);
  return i<0?"自定义":i<6?"饭太硬":i<8?presetNames[i]:"FongMi";
 }
 static string FileKey(string url){
  if(url==DefaultAddress)return "sources.json";
  using(var hash=System.Security.Cryptography.SHA256.Create())
   return "cfg-"+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-","")+".json";
 }
 string configUrl=CachedText("selected.txt",5256000)??DefaultAddress;
 static string AbsoluteUrl(string address,string value){
  Uri u;
  return !String.IsNullOrWhiteSpace(value)&&Uri.TryCreate(new Uri(address),value,out u)&&Media(u.AbsoluteUri)?u.AbsoluteUri:"";
 }
 class ConfigData{
  public string Url,JsonText,Summary;
  public List<D> Lines;
  public string Report;
  public bool Usable;
 }
 static ConfigData ParseConfig(string url,byte[] bytes){
  var raw=Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF',' ','\n','\r','\t');
  if(raw.StartsWith("<"))throw new IOException("返回了网页，无法读取片源配置。");
  if(!raw.StartsWith("{")){
   int offset=raw.LastIndexOf("**",StringComparison.Ordinal);
   if(offset<0)throw new IOException("未识别的配置格式。");
   raw=Encoding.UTF8.GetString(Convert.FromBase64String(raw.Substring(offset+2)));
  }
  raw=Regex.Replace(raw,@"(?m)^\s*//.*$","");
  var obj=Json(raw);
  var sites=Items(obj,"sites").ToList();
  var lives=Items(obj,"lives").Count(x=>AbsoluteUrl(url,Read(x,"url"))!="");
  var lines=Items(obj,"urls").Where(x=>AbsoluteUrl(url,Read(x,"url"))!="").Take(100).ToList();
  var plan=Scan(url,sites);
  if(sites.Count+lives+lines.Count==0)throw new IOException("没有找到站点、直播列表或子线路。");
  string summary=sites.Count+" 个条目  ·  原生映射 "+plan.Mapped+"  ·  标准接口 "+plan.Feeds.Count+(plan.FeedRows<plan.Feeds.Count?"（来自 "+plan.FeedRows+" 项）":"")+
   (plan.Previews>0?"  ·  试看 "+plan.Previews:"")+(plan.Mounted>0?"  ·  Windows 目录 "+plan.Mounted:"")+(plan.Indexes>0?"  ·  仅检索 "+plan.Indexes:"")+(plan.Alternatives>0?"  ·  公开替代 "+plan.Alternatives:"")+(plan.Notices>0?"  ·  提示 "+plan.Notices:"")+
   (plan.Pending>0?"  ·  待验证 "+plan.Pending:"")+"  ·  其他 "+(sites.Count-plan.Pending-plan.Mapped-plan.FeedRows-plan.Previews-plan.Mounted-plan.Indexes-plan.Alternatives-plan.Notices)+"  ·  直播列表 "+lives;
  return new ConfigData{Url=url,JsonText=raw,Lines=lines,Summary=summary,Report=String.Join(Environment.NewLine,plan.Details),
   Usable=plan.Pending+plan.Mapped+plan.Feeds.Count+plan.Alternatives+plan.Indexes+plan.Mounted+plan.Previews+lives>0};
 }
 static async Task<ConfigData> DownloadConfig(string url){
  if(!Media(url))throw new IOException("请输入有效的 HTTP 或 HTTPS 地址。");
  var uri=new Uri(url);
  var wire=new UriBuilder(uri){Host=uri.IdnHost};
  return ParseConfig(url,await Get(wire.Uri.AbsoluteUri,"curl/8.12.1"));
 }
 async Task CheckSettings(){
  var lines=ParseConfig(DefaultAddress,Encoding.UTF8.GetBytes("{\"urls\":[{\"name\":\"样例\",\"url\":\"./sub.json\"}]}"));
  if(lines.Lines.Count!=1)throw new Exception("解析多线失败");
  try{ParseConfig(DefaultAddress,Encoding.UTF8.GetBytes("<html>"));throw new Exception("未拒绝网页");}catch(IOException){}
  var before=configUrl; // Detection must never persist a selection.
  var task=CheckDialog();
  Settings();await task;
  if(before!=configUrl)throw new Exception("取消后地址改变");
  Log("PASS 多线、拒绝网页、检测与取消");
 }
 async Task CheckDialog(){
  await Task.Delay(300);
  var dialog=w.OwnedWindows.Cast<Window>().First();
  try{
   var presets=(ComboBox)dialog.FindName("presets");
   var check=(Button)dialog.FindName("probe");
   var apply=(Button)dialog.FindName("apply");
   var result=(TextBlock)dialog.FindName("result");
   foreach(int i in new[]{0,1}){
    presets.SelectedIndex=i;
    if(i==1&&apply.IsEnabled)throw new Exception("切换未重置");
    check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    while(!check.IsEnabled)await Task.Delay(100);
    Log(presetUrls[i]+" "+result.Text);
    if(!apply.IsEnabled)throw new Exception("检测未通过");
   }
   Capture(dialog,"settings.png");
   ((TextBox)dialog.FindName("address")).Text="invalid";
   check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(apply.IsEnabled)throw new Exception("接受错误配置");
  }finally{dialog.Close();}
 }
 async void Settings(){
  var dialog=(Window)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"));
  dialog.MaxHeight=SystemParameters.WorkArea.Height;dialog.Owner=w;dialog.Icon=w.Icon;dialog.Resources=w.Resources;DarkTitle(dialog);
  var current=(TextBlock)dialog.FindName("current");
  current.Text="使用中    "+configUrl;current.ToolTip=configUrl;
  var presets=(ComboBox)dialog.FindName("presets");
  var lines=(ComboBox)dialog.FindName("lines");
  var box=(TextBox)dialog.FindName("address");
  var result=(TextBlock)dialog.FindName("result");
  var report=(TextBox)dialog.FindName("report");
  var check=(Button)dialog.FindName("probe");
  var apply=(Button)dialog.FindName("apply");
  ConfigData ready=null;
  int versionId=0;
  Action reset=()=>{report.Clear();versionId++;ready=null;apply.IsEnabled=false;result.Text="检测通过后才能应用，取消将保留原配置。";};
  var labels=presetNames.Concat(new[]{"自定义地址"}).ToArray();
  presets.ItemsSource=labels;
  presets.SelectionChanged+=(s,e)=>{
   if(presets.SelectedIndex<0)return;
   if(presets.SelectedIndex<presetUrls.Length)box.Text=presetUrls[presets.SelectedIndex];
   else{box.Focus();box.SelectAll();}
  };
  box.TextChanged+=(s,e)=>{
   reset();lines.Visibility=Visibility.Collapsed;lines.Items.Clear();
   int i=Array.IndexOf(presetUrls,box.Text);presets.SelectedIndex=i<0?presetUrls.Length:i;
  };
  lines.SelectionChanged+=(s,e)=>{reset();if(lines.SelectedIndex>=0)result.Text="请检测选中的线路。";};
  box.Text=configUrl;
  var cached=LastConfig(configUrl);
  if(cached!=null)try{var data=ParseConfig(configUrl,Encoding.UTF8.GetBytes(cached));result.Text="本地配置  ·  "+data.Summary;report.Text=data.Report;}catch(Exception){}
  check.Click+=async(s,e)=>{
   reset();int id=versionId;
   string address=lines.SelectedItem==null?box.Text.Trim():(string)((ComboBoxItem)lines.SelectedItem).Tag;
   result.Text="正在检测…";check.IsEnabled=false;
   try{
    var data=await DownloadConfig(address);
    if(id!=versionId)return;
    if(data.Lines.Count>0){
     lines.Items.Clear();
     foreach(var line in data.Lines){
      var target=AbsoluteUrl(address,Read(line,"url"));
      lines.Items.Add(new ComboBoxItem{Content=Read(line,"name")+"   "+target,Tag=target});
     }
     lines.Visibility=Visibility.Visible;lines.SelectedIndex=0;return;
    }
    ready=data;result.Text=data.Summary;report.Text=data.Report;report.ScrollToHome();apply.IsEnabled=data.Usable;
   }catch(Exception ex){if(id==versionId)result.Text="检测失败    "+ex.Message;}
   finally{check.IsEnabled=true;}
  };
  apply.Click+=(s,e)=>{
   if(ready==null)return;
   if(!SaveText(FileKey(ready.Url),ready.JsonText)||!SaveText("selected.txt",ready.Url)){
    result.Text="无法写入本地配置。";return;
   }
   configUrl=ready.Url;dialog.DialogResult=true;
  };
  dialog.Closed+=(s,e)=>versionId++;
  if(dialog.ShowDialog()==true)await Refresh();
 }
}
