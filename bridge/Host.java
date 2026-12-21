package local.wintvbox.bridge;
import android.app.Activity;
import android.content.Context;
import android.os.Bundle;
import dalvik.system.DexClassLoader;
import com.github.catvod.crawler.Spider;
import java.io.*;
import java.nio.file.*;
import java.util.*;
import org.json.*;
public final class Host extends Activity {
 private volatile boolean done;
 private Spider spider; private Spider control;
 private void startPlugin() throws Exception {
  File file=new File(getFilesDir(),"source.jar");
  try(InputStream in=getAssets().open("source.jar")) {
   Files.copy(in,file.toPath(),StandardCopyOption.REPLACE_EXISTING);
  }
  file.setReadOnly();
  String cache=getCodeCacheDir().getPath();
  ClassLoader loader=new DexClassLoader(file.getPath(),cache,cache,getClassLoader());
  Context app=getApplicationContext();
  try(android.database.sqlite.SQLiteDatabase db=app.openOrCreateDatabase("tv",Context.MODE_PRIVATE,null)){
   db.execSQL("CREATE TABLE IF NOT EXISTS Config (type INTEGER PRIMARY KEY,url TEXT,time INTEGER)");
   db.execSQL("INSERT OR REPLACE INTO Config(type,url,time) VALUES (0,?,?)",new Object[]{"https://www.xn--sss604efuw.cc/tv",System.currentTimeMillis()});
  }
  loader.loadClass("com.github.catvod.spider.Init").getMethod("init",Context.class).invoke(null,app);
  Spider instance=(Spider)loader.loadClass("com.github.catvod.spider.NewCzGuard").getDeclaredConstructor().newInstance();
  instance.siteKey="厂长";
  instance.init(app,"");
  spider=instance;
 }
 private String call(JSONObject job)throws Exception{
  if(spider==null)startPlugin();
  Spider target=spider;
  if(job.optBoolean("control")){if(control==null){control=(Spider)spider.getClass().getClassLoader().loadClass("com.github.catvod.spider.LibvioGuard").getDeclaredConstructor().newInstance();control.siteKey="立播";control.init(getApplicationContext(),new JSONObject().put("siteUrl","https://www.libvio.pw/").toString());}target=control;}
  String id=job.optString("id"),pg=job.optString("page","1");
  switch(job.getString("op")){
   case "status":{JSONObject status=new JSONObject();for(String host:new String[]{"www.4kcz.com","www.cz4k.com","czzy.top"}){java.net.HttpURLConnection c=(java.net.HttpURLConnection)new java.net.URL("https://"+host+"/movie/3825.html").openConnection();c.setConnectTimeout(4500);c.setReadTimeout(4500);try{status.put(host,c.getResponseCode());}catch(Exception ex){status.put(host,ex.getClass().getSimpleName());}finally{c.disconnect();}}return status.toString();}
   case "init":return new JSONObject().put("className",spider.getClass().getName()).put("arch",System.getProperty("os.arch")).toString();
   case "home":return target.homeContent(true);
   case "recommend":return target.homeVideoContent();
   case "category":return target.categoryContent(id,pg,false,new HashMap<>());
   case "search":return "1".equals(pg)?target.searchContent(id,false):target.searchContent(id,false,pg);
   case "detail":return target.detailContent(new ArrayList<>(Collections.singletonList(id)));
   case "play":return target.playerContent(job.getString("flag"),id,new ArrayList<>());
   default:throw new IllegalArgumentException("Unknown request");
  }
 }
 protected void onCreate(Bundle saved){
  super.onCreate(saved);
  new Thread(()->{
   File dir=getFilesDir(),req=new File(dir,"request.json"),out=new File(dir,"result.tmp");
   while(!done){
    try{
     if(!req.exists()){Thread.sleep(150);continue;}
     JSONObject job=new JSONObject(new String(Files.readAllBytes(req.toPath()),"UTF-8"));
     req.delete();
     String token=job.getString("token");
     if(!token.matches("[a-f0-9]{32}"))continue;
     JSONObject result=new JSONObject();
     try{String value=call(job);result.put("data",value==null||value.trim().isEmpty()?new JSONObject():new JSONObject(value));}
     catch(Throwable ex){while(ex.getCause()!=null&&ex!=ex.getCause())ex=ex.getCause();result.put("error",ex.toString());android.util.Log.e("WinTVBox","Plugin exception",ex);}
     Files.write(out.toPath(),result.toString().getBytes("UTF-8"));
     out.renameTo(new File(dir,token+".json"));
    }catch(Exception ex){android.util.Log.e("WinTVBox","IO",ex);break;}
   }
  },"WinTVBox").start();
 }
 protected void onDestroy(){done=true;super.onDestroy();}
}
