package com.github.catvod.crawler;
public class SpiderDebug {
 public static void log(Throwable th){android.util.Log.w("Spider",th.getClass().getName(),th);}
 public static void log(String message){}
 public static void log(String tag,String message,Object... args){}
}
