# 构建与测试

[返回首页](../README.md) · [饭太硬实播报告与复测方法](fty-audit.md)

## 构建 Windows 程序

需要 Windows 11 x64、.NET Framework 4.8、Edge WebView2 Runtime、curl 和 tar。仓库不包含媒体和第三方运行库。在仓库根目录使用 PowerShell 执行以下命令。

```powershell
.\dependencies.ps1
.\build.ps1 -Portable
.\dist\native\WinTVBox.exe
```

默认输出在 `dist/native`，便携包为 `dist/WinTVBox.zip`，包含 libmpv、WebView2 接口、图标和固定版本的直播组件，不含用户配置和日志。依赖准备需要 tar 支持 7z。

开发批测需要在依赖和构建脚本中同时使用 `-Diagnostics`。日常构建只准备 4 个 DLL 和直播组件。校验并提取所需文件后会清理下载的压缩包。

桌面图标、主窗口和播放器使用 WinTVBox.ico。修改 assets/Logo.xaml 后运行 .\make-icon.ps1 重新生成 16 至 256 像素的多尺寸图标，再运行构建脚本。

依赖脚本使用固定版本的 [libmpv Windows 开发包](https://github.com/shinchiro/mpv-winbuild-cmake/releases) 和 [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2)，下载后校验 SHA-256。

## 运行环境与可选批测

默认发布包内置 libmpv 和直播组件。[播放入口](../src/Parsing/MediaResolver.cs) 优先使用已有地址和 C# 接口。需要网页解析时，WebView2 在后台提取媒体地址。视频和音频都由主窗口 libmpv 播放，音乐和听书不参与影视换源。详见[饭太硬实测](fty-audit.md)。

用 `./tests/RunAudit.ps1 -Group films -CompareStartup` 记录影视源起播结果，并用同一批《仙逆》候选对比旧排序和动态排序。跨源测试模拟首选来源整体中断，排除本站其他线路，验证同集切换。测试使用独立历史，不覆盖个人数据。运行 `--test 动态排序 并行换源` 可验证排序、失败降权、历史窗口和并发选择。

比特会从片库卡片读取上映年份，从分类页读取总页数。巴士动漫的检索列表没有年份。统一搜索时若只有一个片名完全匹配的结果，先展示片目，再用最多 3 秒读取详情页的年份，选集时可复用分集列表。超时会保留原搜索结果。分组与换源时，已知年份不同的同名影片保持独立。运行 `--test 网页片库 全源耗时 网页换源` 验证。

比特和巴士动漫播放页收到 HTTP 200 的 HLS 响应后，客户端最多等待 400 毫秒读取现有清单。滚动清单、主清单、带密钥标签的清单及读取超时的响应继续按原网址加载。清单仅供本次播放使用，不写入片库缓存。运行 `--test 网页片库 比特=仙逆 巴士动漫=仙逆` 检查清单过滤、片目、分集和实际播放。

开发者批测和吃瓜赛程组件使用 [MarcoMovie 的 CatPaw 工作进程和适配器](https://github.com/Pilipala9919/MarcoMovie/tree/36217989b80e7b3398a03cfcc95b1c288cd3604e/shared/catpaw)（Pilipala，GPL-3.0-only）、[Node.js 24.24.0 x64](https://nodejs.org/dist/v24.24.0/) 和对应饭太硬插件数据快照。运行依赖按 `plugins.sha256` 校验，批测附加脚本按 `diagnostics.sha256` 校验。诊断工具与许可位于 dist/diagnostics，客户端不加载该目录。

开发用的直链检测通过标准输入向客户端传递地址，在后台静音解码，不打开播放窗口。视频需要实际收到至少 3 帧且播放进度超过 0.9 秒，音频需确认时长和播放进度。支持 HLS、按需读取的 MP4 和 MP3。检测不会调用网页播放器，结果只代表此条线路在该内核下的表现。

首次加载默认配置后在仓库根目录运行以下命令。批测读取默认配置缓存，固定排除最初的 14 项原生条目，对其余条目执行相应的原生或插件检查。默认使用 libmpv，输出在 dist/native/plugin-report.md。没有匹配适配器的条目只做登记。批测不自动改写启用清单。

```powershell
.\dependencies.ps1 -Diagnostics
.\build.ps1 -Diagnostics
.\dist\diagnostics\plugins\node.exe .\dist\diagnostics\PluginCheck.cjs
Start-Process .\dist\native\WinTVBox.exe -ArgumentList '--test 网页片库 比特=仙逆 巴士动漫=仙逆 网页换源 有声小说 听书检查' -WindowStyle Hidden -Wait
```

单独复测可在命令末尾加一个或多个站点 key，例如 `PluginCheck.cjs 多多`。结果写入 `dist/native/plugin-selected.md`，保留整份批测报告。多多的原插件检查足球和篮球两类回放的首项，暴风替代线路单独检查。

批测会另行验证爱刷、九五和风云的公开替代线路，以及聚剧公开频道。仅在命令中明确指定 `玩偶` 或 `seed` 时测试相应公开搜索网页，检查是否显示匹配片目，不打开网盘文件。客户端 `--test` 会逐项继续，任一测试失败时最终退出码为 1，全部通过为 0。批测报告中的替代线路通过不代表原插件已通过。

## 播放验证

运行 `--test 本地视频 单击定位 弹幕导入 立播补集MPV` 检查主窗口播放、切集、定位和弹幕。弹幕测试使用本地样片，指定 BV 分集的弹幕仍需联网。

## 实播验证

运行 `--test 媒体错误 直播换源` 通过本机测试响应验证内嵌播放器识别 HTTP 403、404、410、429、500、503，再模拟 Kimentanm 河南卫视中断，从 Supprise 匹配同名频道并在主窗口实播。开发批测对吃瓜按足球、篮球各抽最多五场，去重后最多试播 20 条，成功后停止。报告仅记录错误码和次数，不显示媒体地址。

运行 `--test 并行换源` 用本地样例验证并发上限、慢源、补位、取消、聚合复用及分集队列。运行 `--test 豆瓣片单` 检查电影、剧集、分页、全源找片、主窗口播放和返回。运行 `--test 一直播` 依次检查三个平台的推荐直播间、哔哩翻页筛选和返回。运行 `--test 虎牙 斗鱼 直播间导航` 检查直播间出画和导航。运行 `--test 糯米=心诉 糯米=胜意昭华 糯米换源` 检查糯米两条线路、分类、统一搜索和光影同集切换。运行 `--test 立播` 检查检索、播放和页面资源释放。运行 `--test 原窗返回` 检查主窗口内播放以及返回后的选中项和滚动位置。运行 `--test 导航` 检查侧栏、分类、翻页、返回和直播切换。可在应用目录下的 check.log 查看结果。单源测试禁止跨源切换，记录搜索、分集和播放器就绪耗时，验证暂停、跳转、全屏和恢复。双向换源测试主动让首选地址失效，然后用另一个来源实播同集。聚合测试使用《吞噬星空》，检查关闭自动换源时只尝试一次，并验证开启后能切换来源。

```powershell
Start-Process .\dist\native\WinTVBox.exe -ArgumentList '--test 奶酪=信号 韩迷=爱情来了2026 双向换源 聚合' -WindowStyle Hidden -Wait
Get-Content .\dist\native\check.log -Encoding utf8 -Tail 60
```

## 代码目录

| 路径 | 内容 |
| --- | --- |
| [src/App](../src/App) | 程序入口、窗口导航和媒体库 |
| [src/Views](../src/Views) | 主窗口、设置和播放器的 WPF 布局 |
| [src/Models](../src/Models) · [src/Core](../src/Core) | 片源和节目模型、网络请求 |
| [src/Catalog](../src/Catalog) | 片单、跨源搜索、缓存和自动换源 |
| [src/Providers](../src/Providers) · [src/Live](../src/Live) | [点播适配](providers.md)和[直播频道](live.md) |
| [src/Playback](../src/Playback) | 播放控制、libmpv、媒体输入和弹幕 |
| [src/Subscriptions](../src/Subscriptions) · [src/Sharing](../src/Sharing) | [订阅配置](settings.md)、[分享链接](sharing.md)和手机推送 |
| [src/Plugins](../src/Plugins) | 组件校验、运行脚本和依赖清单 |
| [tests](../tests) | 内置自测入口和批测脚本 |
| [assets](../assets) | 应用图标和图标源文件 |
| `deps/` · `dist/` | 本地依赖、构建产物，均由脚本生成 |

构建脚本递归编译 `src/` 和 `tests/` 中的 C# 文件。主窗口逻辑分布在 `partial class TV` 中，播放器使用嵌套的 `partial class Deck`。新增窗口布局放在 `src/Views/`，加载时使用文件名作为资源名。
