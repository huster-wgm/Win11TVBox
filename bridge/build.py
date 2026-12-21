from pathlib import Path
import os,subprocess,tempfile,hashlib,zipfile,shutil
here=Path(__file__).resolve().parent
root=Path.home()/'.local/share/wintvbox'
sdk=root/'sdk'
bt=sdk/'build-tools/34.0.0'
jar=sdk/'platforms/android-30/android.jar'
os.environ['JAVA_HOME']=str(root/'jdk')
os.environ['PATH']=str(root/'jdk/bin')+':'+str(bt)+':'+os.environ['PATH']
plugin=here.parent/'plugin.dat'
if hashlib.sha256(plugin.read_bytes()).hexdigest()!='d42b5410353f3543c75ff5cbe71b8d44d462c0aa3370beac94a28504d41ea169':raise RuntimeError('插件版本不匹配，请先检查来源')
def run(*args):subprocess.run(args,check=True)
with tempfile.TemporaryDirectory(dir=root) as tmp:
 os.chdir(tmp)
 run('javac','-encoding','UTF-8','--release','8','-cp',str(jar)+os.pathsep+str(root/'deps'/'nanohttpd-2.3.1.jar'),'-d','classes',*here.glob('*.java'))
 run('d8','--lib',jar,'--min-api','28','--output','.',*Path('classes').rglob('*.class'),*(root/'deps').glob('*.jar'))
 run('aapt2','link','--manifest',here/'AndroidManifest.xml','-I',jar,'-o','unsigned.apk')
 with zipfile.ZipFile('unsigned.apk','a') as apk:
  apk.write('classes.dex')
  apk.write(plugin,'assets/source.jar')
  # Package the original ARM64 library so Android selects its ARM64 native bridge.
  with zipfile.ZipFile(plugin) as src:
   apk.writestr('lib/arm64-v8a/libftyguard_v8.so',src.read('assets/ftyguard_v8.so'))
 key=root/'test.p12'
 if not key.exists():run('keytool','-genkeypair','-alias','local','-keyalg','RSA','-keystore',key,'-storepass','android','-dname','CN=WinTVBox Local Test','-validity','3650')
 run('zipalign','4','unsigned.apk','aligned.apk')
 run('apksigner','sign','--ks',key,'--ks-pass','pass:android','--out',root/'host.apk','aligned.apk')
 run('apksigner','verify',root/'host.apk')
