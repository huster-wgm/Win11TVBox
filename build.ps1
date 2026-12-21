param([switch]$NoPlugins,[switch]$Diagnostics,[switch]$SystemMedia)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$dest = if ($SystemMedia) {"out/system-media"} elseif ($NoPlugins) {"out/standalone"} elseif ($env:WINTVBOX_TEST) {"out/test"} else {"out/native"}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Copy-Item WinTVBox.ico,deps\Microsoft.Web.WebView2.Core.dll,deps\Microsoft.Web.WebView2.Wpf.dll,deps\WebView2Loader.dll -Destination $dest -Force
if ($SystemMedia) {
    if (Test-Path "$dest/libmpv-2.dll") { throw "SystemMedia output directory already contains libmpv" }
} else {
    Copy-Item deps\libmpv-2.dll -Destination $dest -Force
}
if ($Diagnostics) {
    New-Item -ItemType Directory -Path "out/diagnostics/plugins" -Force | Out-Null
    Copy-Item PluginCheck.cjs -Destination out/diagnostics -Force
    Copy-Item deps/plugins/*,PluginHost.cjs -Destination out/diagnostics/plugins -Force
}
& "$framework\csc.exe" /nologo /target:winexe /win32icon:WinTVBox.ico /resource:WinTVBox.ico,WinTVBox.ico /optimize+ /platform:x64 /codepage:65001 /lib:"$framework\WPF" /resource:Player.xaml,Player.xaml /lib:deps /r:System.Xml.Linq.dll,WindowsFormsIntegration.dll,System.Windows.Forms.dll,System.Drawing.dll,Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Wpf.dll,PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll /resource:Settings.xaml,Settings.xaml /resource:Main.xaml,Main.xaml /out:"$dest\WinTVBox.exe" Rabbit.cs ShortDrama.cs FeedLines.cs Clips.cs Ball.cs PianDi.cs Wencai.cs Gimy.cs Gz360.cs SportsReplay.cs SearchScope.cs FeedCategories.cs ChannelSearch.cs CommentImport.cs Danmaku.cs BiliTopics.cs Library.cs Jianpian.cs Wasu.cs Music.cs Cantonese.cs Drive.cs DriveSearch.cs TitleIndex.cs Lessons.cs Discovery.cs Listen.cs WebVod.cs Rooms.cs AllLive.cs PhoneReceiver.cs SixV.cs PanSou.cs PlaybackHeaders.cs LocalVideo.cs MacShares.cs ManualShares.cs SeedHub.cs SharePreview.cs Shares.cs MediaEngine.cs Subscriptions.cs T4Playback.cs DeclaredFeeds.cs Supplements.cs ConfigMirrors.cs Settings.cs CatalogCache.cs NativeVod.cs Nuomi.cs NuomiIndex.cs Aggregate.cs App.cs Vod.cs Libvio.cs Player.cs Catalog.cs
if ($LASTEXITCODE) {exit $LASTEXITCODE}
