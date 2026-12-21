using System;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class TV {
 bool OnCz{get{return nav.SelectedItem is Source&&((Source)nav.SelectedItem).Category=="cz";}}
 static async Task<D> AndroidCall(string op,string id="",int page=1,string flag=""){
  string msg=new JavaScriptSerializer().Serialize(new{op,id,page=page.ToString(),flag});
  var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe"),KvmLaunch.Arguments){
   WorkingDirectory=root,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
  using(var proc=Process.Start(start)){
   byte[] payload=Encoding.UTF8.GetBytes(msg);proc.StandardInput.BaseStream.Write(payload,0,payload.Length);proc.StandardInput.Close();
   var output=proc.StandardOutput.ReadToEndAsync();var err=proc.StandardError.ReadToEndAsync();
   if(!await Task.Run(()=>proc.WaitForExit(230000))){proc.Kill();throw new Exception("Android 请求超时");}
   var text=(await output).Trim();var reason=await err;
   if(!text.StartsWith("{"))throw new Exception("Android 宿主未就绪。"+reason.Substring(0,Math.Min(120,reason.Length)));
   var obj=Json(text);
   if(obj.ContainsKey("error"))throw new Exception(Read(obj,"error"));
   return (D)obj["data"];
  }
 }
 static List<Entry> CzFilms(D data){
  return Items(data,"list").Where(x=>Read(x,"vod_id")!="").Select(x=>new Entry{CzId=Read(x,"vod_id"),Title=Read(x,"vod_name"),Label="厂长",Detail=Read(x,"vod_remarks")+"   "+Read(x,"vod_year"),Image=Read(x,"vod_pic").StartsWith("https://")?Read(x,"vod_pic"):null}).ToList();
 }
 static async Task<List<Entry>> CzLoad(Source src,int p){
  if(src.Category=="czsearch")return CzFilms(await AndroidCall("search",src.Url,p));
  if(src.Category=="czcategory")return CzFilms(await AndroidCall("category",src.Url,p));
  var data=await AndroidCall("home");
  var entries=Items(data,"class").Select(x=>new Entry{Title=Read(x,"type_name"),Label="分类",CzType=Read(x,"type_id"),Detail="饭太硬   /   厂长"}).ToList();
  var films=CzFilms(data);
  if(films.Count==0&&entries.Count==0)films=CzFilms(await AndroidCall("recommend"));
  entries.AddRange(films);return entries;
 }
 static async Task<List<Entry>> CzEpisodes(Entry film){
  var detail=Items(await AndroidCall("detail",film.CzId),"list").FirstOrDefault();
  if(detail==null)throw new Exception("厂长未返回详情，当前没有可供 mpv 播放的分集。");
  var split=new[]{"$$$"};
  var flags=Read(detail,"vod_play_from").Split(split,StringSplitOptions.None);
  var lines=Read(detail,"vod_play_url").Split(split,StringSplitOptions.None);
  var entries=new List<Entry>();
  for(int i=0;i<lines.Length;i++){
   var flag=i<flags.Length?flags[i]:"";
   foreach(var pair in lines[i].Split('#')){
    if(pair.Length==0)continue;
    int cut=pair.IndexOf('$');entries.Add(new Entry{Title=cut>0?pair.Substring(0,cut):"正片",Detail=film.Title+"   ·   "+flag,Label=flag,CzPlay=pair.Substring(cut+1)});
   }
  }
  return entries;
 }
 static async Task<string> CzStream(Entry ep){
  var result=await AndroidCall("play",ep.CzPlay,1,ep.Label);
  var url=Read(result,"url");
  if(!Media(url)||Read(result,"parse","0")=="1"||Read(result,"jx","0")=="1")throw new Exception("厂长返回的线路需要额外解析，暂不能交给 mpv。");
  D headers=null;if(result.ContainsKey("header")){headers=result["header"] as D;if(headers==null&&Read(result,"header").TrimStart().StartsWith("{"))headers=Json(Read(result,"header"));}
  if(headers!=null)foreach(var item in headers){
   if(item.Key.Equals("Referer",StringComparison.OrdinalIgnoreCase)&&Media(Convert.ToString(item.Value)))ep.Ref=Convert.ToString(item.Value);
  }
  return url;
 }

 async Task VerifyCz(){
  var init=await AndroidCall("init");Log("init "+Read(init,"className")+" "+Read(init,"arch"));
  await Refresh();
  var cz=sources.First(x=>x.Category=="cz");
  nav.SelectedItem=cz;
  query.Text="信号";
  Find<System.Windows.Controls.Button>("search").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
  for(int n=0;n<350&&list.Count==0;n++)await Task.Delay(200);
  var hits=list;
  if(hits.Count==0)throw new Exception(status.Text);
  await Task.Delay(1000);
  var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1020,730,96,96,System.Windows.Media.PixelFormats.Pbgra32);
  bmp.Render((System.Windows.Media.Visual)w.Content);
  var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
  encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
  using(var file=File.Create(Path.Combine(root,"cz-preview.png")))encoder.Save(file);
  Log("search "+hits.Count+" "+String.Join(", ",hits.Select(x=>x.Title)));
  foreach(var film in hits.Take(2)){
   try{var eps=await CzEpisodes(film);Log("episodes "+film.Title+" "+eps.Count);if(eps.Count>0){list=eps;await Watch(eps[0],true);break;}}
   catch(Exception ex){Log(film.Title+" "+ex.Message);}
  }
 }
}
