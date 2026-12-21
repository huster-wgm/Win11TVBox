using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// The launcher runs in the default WSL distribution. Drop privileges before Python
// starts. Only this process group receives access to /dev/kvm.
internal static class KvmLaunch {
 internal static string Arguments {
  get {
   const string runner="/usr/bin/python3 runtime.py";
   var p=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe"),
     "-e /bin/sh -c \"id -u; id -g; stat -c %g /dev/kvm; test -w /dev/kvm && echo writable\""){
     UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
   using(var check=Process.Start(p)){
    var lines=check.StandardOutput.ReadToEnd().Trim().Split('\n').Select(x=>x.Trim()).ToArray();
    check.WaitForExit();
    if(lines.Length<3||!lines.Take(3).All(x=>Regex.IsMatch(x,@"^[1-9][0-9]*$")))
      throw new Exception("默认 WSL 发行版需要普通用户和 /dev/kvm。");
    if(lines.Length>3&&lines[3]=="writable")return "-e "+runner;
    return "-u root -e /usr/bin/setpriv --reuid="+lines[0]+" --regid="+lines[1]+" --groups="+lines[2]+" --reset-env "+runner;
   }
  }
 }
}
