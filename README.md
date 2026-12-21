# Win11TVBox

Windows 11 x64 上的 WPF 客户端。立播使用 WebView2 读取站内列表，播放窗口由 WPF 和 mpv 提供。光影、糯米、韩迷、瓜子、文采和厂长使用独立的 Android 15 模拟器进程和原版插件，不需要显示 Android 桌面。

## 当前验证情况

| 项目 | 结果 |
| --- | --- |
| 立播 | 已验证搜索、选集、两条线路的 1080p 视频和原生播放控制 |
| 光影 | T4Guard，首页、搜索、详情和 mpv 实播通过 |
| 糯米 | NmyswvGuard，首页、详情、两条线路列表及 mpv 切集通过，部分搜索为空 |
| 韩迷 | HanquanGuard，配置键为韩剧。分类、详情和 mpv 云播线路通过，搜索结果不稳定 |
| 瓜子 | AppgzGuard，推荐、分类、搜索和分集可读。实测播放服务器返回 HTTP 403，尚未验证到可播放的影片 |
| 文采 | JpysGuard 初始化成功，首页、分类和搜索返回 HTML，无法作为节目数据读取 |
| 厂长 | NewCzGuard 可搜索，实测《信号》《求救信号》详情为空，三个站点的详情请求均返回 HTTP 403 |

## 使用

在左侧切换点播和直播。光影、糯米等带海报的片源可以在右上角切换海报和列表，使用顶部的分类或「全部分类」浏览。按 Ctrl+F 输入片名，输入时筛选当前页，在支持站内搜索的片源按回车提交。打开影片后可选择播放线路，再按集号或日期筛选。按 Esc 可清空筛选或返回，Alt+左方向键也可以返回。

直播页支持频道卡片和列表视图。按分组和关键词筛选后，每页显示 48 条线路，播放器的频道列表保留筛选结果。没有台标时显示频道简称。同名频道可能有不同线路。

默认情况下，直播和点播共用 WPF 播放窗口，底部显示进度、音量、倍速和分辨率。按 L 展开播放列表，可切换同一线路的分集或直播频道。播放地址返回后由 mpv 独立播放，不能保证每部影片的每条线路都可用。

插件返回的本地 HLS 地址由客户端解析，只将其中标明的 HTTP(S) 播放列表和受支持的请求头交给 mpv。Android 内的插件代理只监听模拟器回环地址。需要额外解析、登录或依赖持续代理的线路暂不支持。在 x86 模拟器上，ARM 弹幕组件曾引发 SIGILL。宿主在初始化和播放前隔离自身缓存中的 danMugo_v8.so，保留原版插件文件并以无弹幕模式播放。更新旧环境需重新运行 bridge/build.py，新版 APK 在下次请求时自动安装。

| 快捷键 | 操作 |
| --- | --- |
| 空格或媒体播放键 | 播放、暂停 |
| 左右方向键 | 点播后退、前进 10 秒 |
| 上下方向键 | 音量调节，列表展开时可用于选集 |
| M | 切换静音 |
| L | 展开或收起播放列表 |
| F | 切换全屏 |
| Esc | 依次收起列表、退出全屏或关闭播放窗口 |

### Android 系统播放模式

在饭太硬 Android 点播源中点击搜索框左侧的「mpv ⇄」切换到 Android，再选集。该模式由模拟器里的 VideoView 和 MediaPlayer 读取插件原始地址，scrcpy 将模拟器的画面和声音转到 Windows 独立窗口。点画面显示系统控制栏，关闭投屏窗口停止播放。此模式不使用 mpv，仅适用于专用模拟器，需保证 Windows 可以通过本机 5037 端口访问 WSL 的 ADB，且没有其他 Android 工具的 ADB 占用该端口。请勿在此模拟器上打开私人应用。

本机已验证光影、糯米的 Android 视频首帧，瓜子的原版代理仍报告上游 403，系统播放器返回 -1004。更换播放器无法保证上游接受请求。

## 构建 Windows 程序

需要 Windows 11 x64、.NET Framework 4.8、Edge WebView2 Runtime、curl 和支持 7z 的 tar。仓库不包含媒体、第三方插件、运行库、Android 镜像或签名密钥。在仓库根目录使用 PowerShell 执行以下命令。

```powershell
.\dependencies.ps1
# 可选，安装已固定版本并校验 SHA-256 的 scrcpy Windows 显示组件
.\android-display.ps1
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

该检查依次测试光影、糯米、瓜子、韩迷、文采和厂长。也可以把启动参数改为 '--test 直播 光影 糯米' 等指定来源。检查读取真实片单和分集，使用 mpv 静音解码并测试暂停、跳转、全屏、恢复，糯米还会尝试下一集。日志追加写入，done 只表示结束，请查看对应来源的 PASS 或 FAIL。直播只验证解码与播放进度。运行测试可能短暂显示播放窗口。传入 --preview 可以生成片库界面的本地截图。--preview live 检查直播界面，--test Android-光影 打开静音的系统播放测试并检查 Windows 显示窗口。上游配置和可用性会变化。
