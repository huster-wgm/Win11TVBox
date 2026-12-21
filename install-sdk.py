import xml.etree.ElementTree as ET
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import os, zipfile, subprocess, hashlib, shutil
root=Path.home()/'.local/share/wintvbox'
sdk=root/'sdk'
sdk.mkdir(parents=True,exist_ok=True)
packages={'emulator':'emulator','platform-tools':'platform-tools','build-tools;34.0.0':'build-tools/34.0.0','platforms;android-30':'platforms/android-30','system-images;android-35;google_apis;x86_64':'system-images/android-35/google_apis/x86_64'}
def install(item):
 name,archive=item
 dest=sdk/packages[name]
 if dest.exists():return
 url=archive.findtext('url')
 base='https://dl.google.com/android/repository/'+('sys-img/google_apis/' if name.startswith('system-images') else '')
 file=root/url
 print('download',url,flush=True)
 subprocess.run(['curl','-fLsS','--retry','3','-C','-','-o',str(file),base+url],check=True)
 checksum=archive.find('checksum')
 with file.open('rb') as r: assert hashlib.file_digest(r,checksum.get('type','sha1').replace('-','')).hexdigest()==checksum.text.strip(),url
 tmp=root/(url+'.dir')
 with zipfile.ZipFile(file) as z:
  for member in z.infolist():
   output=Path(z.extract(member,tmp))
   if member.external_attr>>16 & 0o111: output.chmod(0o755)
 dest.parent.mkdir(parents=True,exist_ok=True)
 top=next(x for x in tmp.iterdir() if x.is_dir())
 top.rename(dest)
 print('installed',dest,flush=True)
tasks=[]
for doc in ['images.xml','sdk.xml']:
 for pkg in ET.parse(doc).findall('remotePackage'):
  if pkg.get('path') in packages and pkg.find('channelRef').get('ref')=='channel-0':
   for a in pkg.findall('archives/archive'):
    if a.findtext('host-os') in ['linux',None]:tasks.append((pkg.get('path'),a.find('complete')))
with ThreadPoolExecutor(4) as pool:list(pool.map(install,tasks))
