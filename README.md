# Win11TVBox

Win11TVBox 是一款面向 Windows 11 x64 的播放器，支持跨片源搜索、观看直播和播放本地视频。默认跳过网盘资源。

本项目仅供个人使用，无任何商业目的。在线内容主要来自互联网上的第三方聚合源，播放器本身不提供或托管这些内容。

## 启动

**[下载最新版 WinTVBox.zip](https://github.com/huster-wgm/Win11TVBox/releases/latest/download/WinTVBox.zip)** · [发布说明](https://github.com/huster-wgm/Win11TVBox/releases/latest) · [从源码构建](docs/development.md)

1. 将压缩包**完整解压**到一个文件夹，保留旁边的 DLL 和 `plugins` 目录。
2. 双击 `WinTVBox.exe`。首次打开会自动加载饭太硬片源。

## 开始播放

- **点播**　按 `Ctrl + F` 输入片名，按 `Enter` 搜索全部可用片源。点开任一结果，选集播放。只输入文字会筛选当前页。
- **直播**　点击左上角「直播」，选分组，再点频道。
- **本地视频或网址**　按 `Ctrl + O` 选择文件或粘贴播放地址。
- **跳转和返回**　单击进度条跳到指定位置。按 `Esc` 清除筛选或返回。

## 界面预览

### 点播

![点播首页，左侧选择片源，右侧按分类浏览影片海报](docs/screenshots/vod.png)

### 直播

![直播频道页，按分组浏览频道和可用线路](docs/screenshots/live.png)

### 播放器

![主窗口播放视频，底部可调节进度、音量和倍速](docs/screenshots/player.png)

## 播放不了？

- **列表为空**　点击「刷新片源」。仍为空时，打开「设置」，选备用配置，依次点击「检测地址」和「应用配置」。
- **某一集打不开**　开启「自动换源」，或在选集页手动换一条线路。

[片源设置](docs/settings.md) · [播放与弹幕](docs/playback.md) · [直播与赛事](docs/live.md) · [构建与测试](docs/development.md)
