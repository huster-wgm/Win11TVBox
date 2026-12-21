from pathlib import Path
import subprocess,hashlib,concurrent.futures
root=Path.home()/'.local/share/wintvbox/deps'
root.mkdir(exist_ok=True)
def get(coord):
 group,name,ver=coord.split(':')
 file=root/(name+'-'+ver+'.jar')
 url='https://repo.maven.apache.org/maven2/'+group.replace('.','/')+'/'+name+'/'+ver+'/'+file.name
 if not file.exists():subprocess.run(['curl','-fsSL',url,'-o',file],check=True)
 assert hashlib.sha1(file.read_bytes()).hexdigest()==subprocess.check_output(['curl','-fsSL',url+'.sha1']).decode().strip().split()[0]
with concurrent.futures.ThreadPoolExecutor(6) as pool:
 list(pool.map(get,['org.nanohttpd:nanohttpd:2.3.1','com.squareup.okhttp3:okhttp:4.12.0','com.squareup.okio:okio-jvm:3.6.0','org.jetbrains.kotlin:kotlin-stdlib:1.9.22','org.jsoup:jsoup:1.17.2','com.google.code.gson:gson:2.10.1']))
