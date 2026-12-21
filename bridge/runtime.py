import sys,os,subprocess,fcntl,uuid,time,json,hashlib
from pathlib import Path
root=Path.home()/'.local/share/wintvbox'
sdk=root/'sdk'
avd=root/'avd'
name='WinTVBox35'
serial='emulator-5584'
package='local.wintvbox.bridge'
os.environ.update(ANDROID_HOME=str(sdk),ANDROID_SDK_ROOT=str(sdk),ANDROID_AVD_HOME=str(avd),ANDROID_USER_HOME=str(root/'android'),ANDROID_EMULATOR_HOME=str(root/'android'))
def adb(*args,stdin=None,check=True,timeout=15):
 p=subprocess.run([sdk/'platform-tools/adb','-s',serial,*args],input=stdin,stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=timeout)
 if check and p.returncode:raise RuntimeError((p.stderr or p.stdout).decode(errors='replace')[:250])
 return p.stdout.decode(errors='replace').strip()
def boot():
 if not (sdk/'emulator/emulator').exists():raise RuntimeError('尚未安装 Android 模拟器和镜像')
 if not (root/'host.apk').exists():raise RuntimeError('尚未构建 Android 宿主')
 if adb('get-state',check=False)!='device':
  if not os.access('/dev/kvm',os.W_OK):raise RuntimeError('当前 WSL 进程没有 KVM 权限')
  folder=avd/(name+'.avd')
  folder.mkdir(parents=True,exist_ok=True)
  (avd/(name+'.ini')).write_text('avd.ini.encoding=UTF-8\npath='+str(folder)+'\ntarget=android-35\n')
  (folder/'config.ini').write_text('''AvdId=WinTVBox35
avd.ini.displayname=WinTVBox35
abi.type=x86_64
hw.cpu.arch=x86_64
hw.cpu.ncore=2
hw.ramSize=2048
hw.lcd.width=720
hw.lcd.height=1280
hw.lcd.density=320
hw.keyboard=yes
hw.gpu.enabled=yes
hw.gpu.mode=swiftshader_indirect
disk.dataPartition.size=3G
image.sysdir.1=system-images/android-35/google_apis/x86_64/
tag.id=google_apis
tag.display=Google APIs
''')
  with open(root/'emulator35.log','wb') as log:
   p=subprocess.Popen([sdk/'emulator/emulator','-avd',name,'-port','5584','-accel','on','-no-window','-no-audio','-no-boot-anim','-no-snapshot','-camera-back','none','-camera-front','none','-no-metrics'],stdout=log,stderr=log,stdin=subprocess.DEVNULL,start_new_session=True)
   for _ in range(150):
    time.sleep(1)
    if p.poll()!=None:raise RuntimeError('Android 后台启动失败，请检查 emulator35.log')
    if adb('shell','getprop','sys.boot_completed',check=False)=='1':break
   else:raise RuntimeError('Android 启动超时')
 if name not in adb('emu','avd','name'):raise RuntimeError('指定端口已被其他模拟器占用')
 if 'arm64-v8a' not in adb('shell','getprop','ro.product.cpu.abilist'):raise RuntimeError('当前镜像不支持 ARM64')
 stamp=root/'installed35'
 digest=hashlib.sha256((root/'host.apk').read_bytes()).hexdigest()
 if not stamp.exists() or stamp.read_text()!=digest or not adb('shell','pm','path',package,check=False):
  result=adb('install','-r',str(root/'host.apk'),timeout=45)
  if 'Success' not in result:raise RuntimeError(result)
  stamp.write_text(digest)
 if not adb('shell','pidof',package,check=False):
  # Never replay a stale job after a plugin process exits.
  adb('shell','run-as',package,'rm','-f','files/request.json','files/in.tmp',check=False)
  adb('shell','am','start','-W','-n',package+'/.Host')
def request(job):
 boot()
 token=uuid.uuid4().hex
 job['token']=token
 path='files/'+token+'.json'
 adb('shell','-T',"run-as "+package+" sh -c 'mkdir -p files && cat >files/in.tmp && mv files/in.tmp files/request.json'",stdin=json.dumps(job).encode())
 for i in range(150):
  time.sleep(.065 if i<5 else .22)

  text=adb('exec-out','run-as',package,'cat',path,check=False)
  if text.startswith('{'):
   adb('shell','run-as',package,'rm','-f',path)
   return json.loads(text)
  if i%6==0 and not adb('shell','pidof',package,check=False):
   # A native worker may exit after atomically publishing a valid reply.
   text=adb('exec-out','run-as',package,'cat',path,check=False)
   if text.startswith('{'):
    adb('shell','run-as',package,'rm','-f',path)
    return json.loads(text)
   if not job.get('_retry'):
    time.sleep(.4)
    job['_retry']=True
    return request(job)
   raise RuntimeError('Android 插件进程已退出')
 raise RuntimeError('插件请求超时')
def stream(token):
 # Ignore incomplete UTF-8/JSON at the end of a concurrent append.
 path='files/'+token+'.stream'
 received=0
 deadline=time.monotonic()+11
 try:
  while time.monotonic()<deadline:
   rows=adb('exec-out','run-as',package,'cat',path,check=False).splitlines()
   for line in rows[received:]:
    if not line.startswith('{'):break
    try:obj=json.loads(line)
    except ValueError:break
    if obj.get('done'):return
    print(json.dumps(obj,ensure_ascii=False),flush=True)
    received+=1
   time.sleep(.15)
 finally:adb('shell','run-as',package,'rm','-f',path,check=False)
if __name__=='__main__':
 try:
  with (root/'runtime.lock').open('a') as lock:
   fcntl.flock(lock,fcntl.LOCK_EX)
   if sys.argv[1:]==['stop']:
    if name in adb('emu','avd','name',check=False):adb('emu','kill')
   else:
    job=json.load(sys.stdin)
    reply=request(job)
    if job.get('op')=='stream' and reply.get('data',{}).get('accepted'):
     fcntl.flock(lock,fcntl.LOCK_UN)
     stream(job['token'])
    else:print(json.dumps(reply))
 except Exception as e:print(json.dumps({'error':str(e)}))
