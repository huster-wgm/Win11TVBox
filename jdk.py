from pathlib import Path
import os,subprocess,json,hashlib,tarfile
root=Path.home()/'.local/share/wintvbox'
root.mkdir(parents=True,exist_ok=True)
os.chdir(root)
url='https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jdk&os=linux'
p=json.loads(subprocess.check_output(['curl','-fsSL',url]))[0]['binary']['package']
subprocess.run(['curl','-fsSL','--retry','2',p['link'],'-o','jdk.tar.gz'],check=True)
assert hashlib.sha256(Path('jdk.tar.gz').read_bytes()).hexdigest()==p['checksum']
with tarfile.open('jdk.tar.gz') as t:
 top=t.next().name.split('/')[0]; t.extractall(filter='data')
Path('jdk').symlink_to(top)
print('JDK installed')
