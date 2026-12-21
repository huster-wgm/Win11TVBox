# Win11TVBox

Windows 11 x64 上的 WPF 客户端。立播使用 WebView2 读取站内列表，播放窗口由 WPF 和 mpv 提供。厂长使用独立的 Android 11 模拟器进程和原版插件，不需要显示 Android 桌面。

## 当前验证情况

| 项目 | 结果 |
| --- | --- |
| 立播 | 已验证搜索、选集、两条线路的 1080p 视频和原生播放控制 |
| 厂长 | 已在 ARM64 兼容环境加载 NewCzGuard，已验证关键词搜索。首页与详情可能为空，尚未验证播放 |
| Android 宿主 | 支持初始化、首页、推荐、分类、搜索、详情和播放地址请求。未实现需要额外解析、登录或本地代理的线路 |

打开「点播 → 厂长 · 测试」，在右上角输入片名，按回车或者点击「搜厂长」。厂长未返回分集时客户端会提示，不会切换到其他内容来源。原生播放器支持空格暂停、左右键跳转、F 全屏和 Esc 退出全屏。

## 构建 Windows 程序

需要 Windows 11 x64、.NET Framework 4.8、Edge WebView2 Runtime、curl 和支持 7z 的 tar。仓库不包含媒体、第三方插件、运行库、Android 镜像或签名密钥。在仓库根目录使用 PowerShell 执行以下命令。

```powershell
.\dependencies.ps1
.\build.ps1
.\out\WinTVBox.exe
```

依赖脚本使用固定版本的 [mpv Windows 构建](https://github.com/shinchiro/mpv-winbuild-cmake/releases) 和 [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2)，下载后校验 SHA-256。立播和直播无需安装 Android 宿主。

## 配置 Android 测试环境

使用默认 WSL2 发行版和非 root 用户，需支持嵌套虚拟化及 /dev/kvm。已测试 Ubuntu 26.04。需要 Python 3.12 以上、curl、setpriv 和常规 Linux 图形运行库。先阅读并接受 [Android SDK 许可](https://developer.android.com/studio/terms)，仅在许可范围内开发和测试。脚本不会代表你接受协议。

请自行提供经过信任检查且有权使用的插件，放在仓库根目录 plugin.dat。bridge/build.py 将核对已测试版本的 SHA-256。插件有网络权限，运行在独立测试镜像，勿在该镜像内登录私人账户。不要关闭校验或使用来源不明的二进制包。

```powershell
curl.exe -fsSL https://dl.google.com/android/repository/repository2-3.xml -o sdk.xml
curl.exe -fsSL https://dl.google.com/android/repository/sys-img/google_apis/sys-img2-3.xml -o images.xml
wsl.exe -e python3 jdk.py
wsl.exe -e python3 install-sdk.py
wsl.exe -e python3 bridge/deps.py
wsl.exe -e python3 bridge/build.py
```

环境位于 WSL 用户目录 ~/.local/share/wintvbox。首次选择厂长时，Windows 程序会启动无窗口模拟器 WinTVBox30 并安装本地签名的测试 APK。如果当前用户没有 KVM 权限，启动器会通过 WSL 的 setpriv 先切回当前用户并给该进程附加 KVM 组，再执行 Python。不会修改系统组成员。Android 宿主使用 ADB run-as 读写应用私有文件，不对外提供 HTTP 服务。模拟器会保留在后台，方便连续搜索。以下命令可停止该专用实例。

```powershell
wsl.exe -e python3 bridge/runtime.py stop
```

## 验证

```powershell
Start-Process .\out\WinTVBox.exe -ArgumentList '--test' -WindowStyle Hidden -Wait
Get-Content .\out\check.log -Encoding utf8
```

该检查使用厂长原版插件搜索「信号」，读取前两项的详情。如有分集，则尝试用 mpv 静音播放。done 仅表示检查结束。必须看到真实分辨率、播放进度和控制检查通过，才能确认视频可播。上游配置和站点可用性会变化。
