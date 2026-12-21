package com.github.catvod.crawler;
import android.content.Context;
import java.util.*;
public abstract class Spider {
 public String siteKey;
 public void init(Context context) throws Exception {}
 public void init(Context context,String extend)throws Exception {init(context);}
 public String homeContent(boolean filter)throws Exception{return "{}";}
 public String homeVideoContent()throws Exception{return "{}";}
 public String categoryContent(String type,String page,boolean filter,HashMap<String,String> ext)throws Exception{return "{}";}
 public String searchContent(String query,boolean quick)throws Exception{return searchContent(query,quick,"1");}
 public String searchContent(String query,boolean quick,String page)throws Exception{return "{}";}
 public String detailContent(List<String> ids)throws Exception{return "{}";}
 public String playerContent(String flag,String id,List<String> flags)throws Exception{return "{}";}
 public boolean manualVideoCheck(){return false;}
 public boolean isVideoFormat(String url){return false;}
 public void destroy(){}
}
