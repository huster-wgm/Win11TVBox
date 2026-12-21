# Win11TVBox

Windows 11 x64 上的 WPF 客户端。立播使用 WebView2 读取站内列表，播放窗口由 WPF 和 mpv 提供。默认「仅原生」下，光影、热播使用 C# 直连，统一检索还包含立播和 B 站。此模式不需要 WSL、Android SDK 或模拟器。点击搜索框旁的「仅原生」可切换到「全源兼容」，重新启动应用时恢复原生模式。兼容模式下，光影、热播、糯米、韩迷、奶酪、花生、荐片、皮蛋、瓜子、文采和厂长使用独立的 Android 15 模拟器进程和原版插件，不需要显示 Android 桌面。

## 原生模式

光影使用暴风资源公开片库。热播使用非凡 ff 和量子 lz 两条公开线路，以 ff 为首选。原生版不复刻热播 AppTTGuard 的私有目录、专用解析和 bf 线路，片名、排序和覆盖范围可能不同。各片库 ID、缓存和原版插件隔离，跨线路按片名和年份匹配。原生模式自动换源限于光影、热播和立播。搜索结果含分集时直接读取其中的 HLS 地址，忽略非 HLS 网页链接。个别线路可能返回错误页或超时。

以下命令在 Windows 端逐条实播，并将搜索、分集和 mpv 就绪时间写入 out/check.log。测试时关闭跨源切换。

```powershell
Start-Process .\out\WinTVBox.exe -ArgumentList '--test --native 光影=吞噬星空 热播=吞噬星空' -WindowStyle Hidden -Wait
```

## 当前验证情况

| 项目 | 结果 |
| --- | --- |
| 立播 | 已验证搜索、选集、两条线路的 1080p 视频和原生播放控制 |
| 光影 | 原生专线实播通过。兼容模式 T4Guard，首页、搜索、详情和 mpv 实播通过 |
| 热播 | 原生 ff 实播通过，lz 本次未能播放。兼容模式 AppTTGuard，搜索、详情和《吞噬星空》第 1 集自动换源实播通过 |
| 糯米 | NmyswvGuard，首页、详情、两条线路列表及 mpv 切集通过，部分搜索为空 |
| 韩迷 | HanquanGuard，配置键为韩剧。分类、详情和 mpv 云播线路通过，搜索结果不稳定 |
| 奶酪 | T4Guard，独立配置，实播《信号》通过 |
| 花生 | HuashuGuard，实播《我们仅有一次的人生》通过 |
| 荐片 | JPJGuard，实播《信号》第 1 集通过 |
| 皮蛋 | PianDiGuard，实播《新聊斋》第 1 集通过，已验证瓜子失败后切到皮蛋 |
| 瓜子 | AppgzGuard，推荐、分类、搜索和分集可读。实测播放服务器返回 HTTP 403，尚未验证到可播放的影片 |
| 文采 | JpysGuard 初始化成功，首页、分类和搜索返回 HTML，无法作为节目数据读取 |
| 厂长 | NewCzGuard 可搜索，实测《信号》《求救信号》详情为空，三个站点的详情请求均返回 HTTP 403 |

## 使用

在左侧切换点播和直播。光影、糯米等带海报的片源可以在右上角切换海报和列表，使用顶部的分类或「全部分类」浏览。按 Ctrl+F 输入片名，输入时筛选当前页，按回车检索当前模式下的来源。全源兼容模式包含十一个插件、立播和 B 站。Windows 同时发起立播、B 站和插件检索。插件端最多五个查询并行执行，按完成顺序返回，搜索时仍可打开详情或播放。Android 查询窗口为 8 秒，部分站点可能超时。模拟器首次启动可能额外花费时间。相同片名且已知年份不冲突的多个来源可以合并，点击进入分集后可以手动选择来源和线路。打开影片后可选择播放线路，再按集号或日期筛选。按 Esc 可清空筛选或返回，Alt+左方向键也可以返回。

直播页支持频道卡片和列表视图。按分组和关键词筛选后，每页显示 48 条线路，播放器的频道列表保留筛选结果。没有台标时显示频道简称。同名频道可能有不同线路。

直播和点播共用 WPF 播放窗口，底部显示进度、音量、倍速和分辨率。按 L 展开播放列表，可切换同一线路的分集或直播频道。播放地址返回后由 mpv 独立播放，不能保证每部影片的每条线路都可用。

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

### 缓存和响应速度

Windows 在本地应用数据目录 WinTVBox/Catalog-v1 保存公共配置和首页片单。首页片单 10 分钟内直接使用，之后至 24 小时内先显示缓存并在后台更新。配置 30 分钟后尝试后台更新，最长复用 24 小时。点击「刷新片源」会重新请求配置和默认首页，并清空本次运行的搜索缓存。搜索结果在内存中最多保留 20 页、每页 3 分钟，原生片库附带的分集地址只在内存中使用，不写入磁盘。更新旧版时要同时运行 bridge/build.py 和 build.ps1，让两端使用相同的检索协议。

### 自动换源

默认开启，可通过搜索框左侧的按钮关闭。原来源无法读取详情时查询同名片单，播放失败优先试同来源其他线路，再查询当前模式下其他可换源的来源。瓜子、文采和厂长仍可手动访问，不作为自动换源目标。匹配时核对片名、已知年份和集号，拒绝已知年份冲突的结果。缺少年份时仍有同名误配风险。B 站搜索结果单独列出，不用于自动替换正片。直播只尝试当前直播源中的同名频道。播放中途遇到明确错误会有限次重试，点播在时长允许时尝试恢复进度。

播放窗口显示实际来源。瓜子请求返回 403 后由其他来源接替，不能据此判定瓜子恢复。Android 只作为后台插件宿主。Win11 应用不依赖 scrcpy，也不需要另装 TVBox 客户端。手动做对照测试时，避免两个宿主同时占用模拟器的 9978 端口。

## 构建 Windows 程序

需要 Windows 11 x64、.NET Framework 4.8、Edge WebView2 Runtime、curl 和支持 7z 的 tar。仓库不包含媒体、第三方插件、运行库、Android 镜像或签名密钥。在仓库根目录使用 PowerShell 执行以下命令。

```powershell
.\dependencies.ps1
.\build.ps1
.\out\WinTVBox.exe
```

桌面图标、主窗口和播放器使用 WinTVBox.ico。修改 Logo.xaml 后运行 .\make-icon.ps1 重新生成 16 至 256 像素的多尺寸图标，再运行构建脚本。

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

该检查依次测试已启用自动换源的 Android 插件，单源测试关闭换源。可用 --test 奶酪=信号 皮蛋=新聊斋 指定搜索关键词，用 --test 新增换源 在仅保留瓜子和皮蛋的情况下测试跨源播放。也可以把启动参数改为 '--test 直播 光影 糯米' 等指定来源。检查读取真实片单和分集，使用 mpv 静音解码并测试暂停、跳转、全屏、恢复，糯米还会尝试下一集。日志追加写入，done 只表示结束，请查看对应来源的 PASS 或 FAIL。直播只验证解码与播放进度。运行测试可能短暂显示播放窗口。传入 --preview 可以生成片库界面的本地截图。--preview live 检查直播界面，--test 聚合 搜索《吞噬星空》并测试从瓜子第 1 集自动切换，记录实际播放来源。上游配置和可用性会变化。
