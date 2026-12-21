package local.wintvbox.bridge;
import fi.iki.elonen.NanoHTTPD;
import java.io.InputStream;

import java.util.HashMap;
import java.util.Map;

// CatVod uses a loopback-only HTTP listener inside the emulator.
final class PluginProxy extends NanoHTTPD {
 private final java.lang.reflect.Method dispatch;
 PluginProxy(ClassLoader loader) throws Exception {
  super("127.0.0.1",9978);
  dispatch=loader.loadClass("com.github.catvod.spider.Proxy").getMethod("proxy",Map.class);
 }
 @Override public Response serve(IHTTPSession session){
  if(session.getMethod()!=NanoHTTPD.Method.GET)return newFixedLengthResponse(Response.Status.METHOD_NOT_ALLOWED,"text/plain","");
  if("/".equals(session.getUri()))return newFixedLengthResponse("WinTVBox");
  if(!"/proxy".equals(session.getUri()))return newFixedLengthResponse(Response.Status.NOT_FOUND,"text/plain","");
  try {
   Map<String,String> args=new HashMap<>(session.getParms());
   args.putAll(session.getHeaders());
   Object[] out=(Object[])dispatch.invoke(null,args);
   if(out!=null&&out.length>=3&&out[2] instanceof InputStream){
    Response.Status code=Response.Status.lookup((Integer)out[0]);
    if(code==null)code=Response.Status.INTERNAL_ERROR;
    Response result=newChunkedResponse(code,(String)out[1],(InputStream)out[2]);
    if(out.length>3&&out[3] instanceof Map)for(Map.Entry<?,?> h:((Map<?,?>)out[3]).entrySet()){
     String name=h.getKey().toString();
     if(!"Content-Length".equalsIgnoreCase(name)&&!"Transfer-Encoding".equalsIgnoreCase(name))
      result.addHeader(name,String.valueOf(h.getValue()));
    }
    return result;
   }
  }catch(Exception e){android.util.Log.w("WinTVBox","Proxy unavailable",e);}
  return newFixedLengthResponse(Response.Status.INTERNAL_ERROR,"text/plain","");
 }
}
