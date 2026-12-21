# Win11TVBox

Windows 11 x64 上的 WPF 客户端。立播使用 WebView2 读取站内列表，播放窗口由 WPF 和 mpv 提供。光影、糯米、韩迷、瓜子、文采和厂长使用独立的 Android 15 模拟器进程和原版插件，不需要显示 Android 桌面。

## 当前验证情况

| 项目 | 结果 |
| --- | --- |
| 立播 | 已验证搜索、选集、两条线路的 1080p 视频和原生播放控制 |
| 光影 | T4Guard，首页、搜索、详情和 mpv 实播通过 |
| 糯米 | NmyswvGuard，首页、详情、两条线路列表及 mpv 切集通过，部分搜索为空 |
| 韩迷 | HanquanGuard，配置键为韩剧。分类、详情和 mpv 云播线路通过，搜索结果不稳定 |
| 瓜子 | AppgzGuard，分类、搜索和分集可读。测试播放时宿主退出或 mpv 打开失败 |
| 文采 | JpysGuard 初始化成功，首页和搜索返回 HTML，无法作为节目数据读取 |
| 厂长 | NewCzGuard 可搜索，实测部分详情为空 |

打开「点播」，选择光影或糯米后可以直接点击推荐影片。左下方「分类」可展开更多分类。韩迷需要先选分类。输入片名后按回车在当前源搜索。选择分集后，Windows 会启动独立的原生播放器窗口。各源的分集与播放请求始终使用同一个插件和原配置。地址返回后由 mpv 独立播放，不能保证每部影片的每条线路都可用。

插件返回的本地 HLS 地址由客户端解析，只将其中标明的 HTTP(S) 播放列表和受支持的请求头交给 mpv。Android 内的插件代理只监听模拟器回环地址。需要额外解析、登录或依赖持续代理的线路暂不支持。部分弹幕组件在 ARM 转译时会引发 Android 宿主退出，宿主在下一次请求时自动重启，请求中断时最多重试一次。播放器不提供弹幕。

原生播放器支持空格暂停、左右键跳转、F 全屏和 Esc 退出全屏。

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

环境位于 WSL 用户目录 ~/.local/share/wintvbox。首次选择 Android 插件源时，Windows 程序会启动无窗口模拟器 WinTVBox35 并安装本地签名的测试 APK。如果当前用户没有 KVM 权限，启动器会通过 WSL 的 setpriv 先切回当前用户并给该进程附加 KVM 组，再执行 Python。不会修改系统组成员。Android 宿主使用 ADB run-as 读写应用私有文件，不对外提供 HTTP 服务。模拟器会保留在后台，方便连续搜索。以下命令可停止该专用实例。

```powershell
wsl.exe -e python3 bridge/runtime.py stop
```

## 验证

```powershell
Start-Process .\out\WinTVBox.exe -ArgumentList '--test' -WindowStyle Hidden -Wait
Get-Content .\out\check.log -Encoding utf8
```

该检查依次测试光影、糯米、瓜子、韩迷和文采。也可以把启动参数改为 '--test 光影 糯米' 等指定来源。检查读取真实片单和分集，使用 mpv 静音解码并测试暂停、跳转、全屏、恢复，糯米还会尝试下一集。日志追加写入，done 只表示结束，请查看对应来源的 PASS 或 FAIL。运行测试可能短暂显示播放窗口。上游配置和可用性会变化。
