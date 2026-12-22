param([switch]$LiveGz,[switch]$NoPlugins,[switch]$Diagnostics,[switch]$SystemMedia,[switch]$WithMpv, [switch]$Portable)
if ($SystemMedia -and $WithMpv) { throw 'SystemMedia cannot be combined with WithMpv.' }
if ($Diagnostics -and $NoPlugins) { throw 'Diagnostics requires the optional plugin tools.' }
$SystemMedia = !$WithMpv
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
if ($LiveGz -and ($NoPlugins -or $WithMpv)) { throw 'LiveGz requires the system player and optional plugin support.' }
$dest = if ($env:WINTVBOX_TEST) {
    if ($SystemMedia) {"out/test-system"} else {"out/test"}
} elseif ($NoPlugins) {
    if ($SystemMedia) {"out/standalone-system"} else {"out/standalone"}
} elseif ($SystemMedia) {"out/system-media"} else {"out/native"}
$backend = if ($SystemMedia) {"/define:SYSTEM_MEDIA"} else {"/define:WITH_MPV"}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Copy-Item WinTVBox.ico,deps\Microsoft.Web.WebView2.Core.dll,deps\Microsoft.Web.WebView2.Wpf.dll,deps\WebView2Loader.dll -Destination $dest -Force
if ($SystemMedia) {
    if (Test-Path "$dest/libmpv-2.dll") { throw "SystemMedia output directory already contains libmpv" }
} else {
    Copy-Item deps\libmpv-2.dll -Destination $dest -Force
}
function Copy-VerifiedPluginFiles($Folder,$Rows) {
    New-Item -ItemType Directory -Path $Folder -Force | Out-Null
    foreach ($row in $Rows) {
        $hash,$file=$row.Split(' ')
        if ((Get-FileHash -LiteralPath "deps/plugins/$file" -Algorithm SHA256).Hash -ne $hash) { throw "Invalid plugin dependency $file" }
        Copy-Item -LiteralPath "deps/plugins/$file" -Destination $Folder -Force
    }
}
$manifest = @(Get-Content plugins.sha256)
if ($LiveGz) {
    Copy-VerifiedPluginFiles "$dest/plugins" $manifest
    Copy-Item PluginHost.cjs,LiveGz.cjs -Destination "$dest/plugins" -Force
}
if ($Diagnostics) {
    Copy-VerifiedPluginFiles "out/diagnostics/plugins" ($manifest + @(Get-Content diagnostics.sha256))
    Copy-Item PluginCheck.cjs -Destination out/diagnostics -Force
    Copy-Item PluginHost.cjs -Destination out/diagnostics/plugins -Force
}
if ($NoPlugins) { $backend += ",NO_PLUGINS" }
# The expected hashes are part of the client, never read from the installed package.
foreach ($file in 'PluginHost.cjs','LiveGz.cjs') {
    $manifest += (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash + " " + $file
}
$manifest | Set-Content "$dest/runtime.sha256" -Encoding ascii
$mediaRefs = "/lib:$env:windir\System32\WinMetadata","/r:System.Runtime.WindowsRuntime.dll,System.Runtime.dll,System.Runtime.InteropServices.WindowsRuntime.dll,Windows.Media.winmd,Windows.Foundation.winmd,Windows.Graphics.winmd,Windows.Storage.winmd,Windows.Networking.winmd,Windows.Web.winmd,Windows.System.winmd"
& "$framework\csc.exe" /nologo /resource:diagnostics.sha256,diagnostics.sha256 "/resource:$dest/runtime.sha256,runtime.sha256" @mediaRefs $backend /target:winexe /win32icon:WinTVBox.ico /resource:WinTVBox.ico,WinTVBox.ico /optimize+ /platform:x64 /codepage:65001 /lib:"$framework\WPF" /resource:Player.xaml,Player.xaml /lib:deps /r:System.Xml.Linq.dll,WindowsFormsIntegration.dll,System.Windows.Forms.dll,System.Drawing.dll,Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Wpf.dll,PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll /resource:Settings.xaml,Settings.xaml /resource:Main.xaml,Main.xaml /out:"$dest\WinTVBox.exe" Rabbit.cs ShortDrama.cs FeedLines.cs Clips.cs PluginPackage.cs LiveGz.cs Ball.cs PianDi.cs Wencai.cs Gimy.cs Gz360.cs SportsReplay.cs SearchScope.cs FeedCategories.cs ChannelSearch.cs CommentImport.cs Danmaku.cs BiliTopics.cs Library.cs Jianpian.cs Wasu.cs Music.cs Cantonese.cs Drive.cs DriveSearch.cs TitleIndex.cs Lessons.cs Discovery.cs Listen.cs WebVod.cs Rooms.cs AllLive.cs PhoneReceiver.cs SixV.cs PanSou.cs PlaybackHeaders.cs LocalVideo.cs MacShares.cs ManualShares.cs SeedHub.cs SharePreview.cs Shares.cs MediaEngine.cs FramePlayer.cs LiveFlv.cs Mp4Stream.cs Subscriptions.cs T4Playback.cs DeclaredFeeds.cs Supplements.cs ConfigMirrors.cs Settings.cs CatalogCache.cs NativeVod.cs Nuomi.cs NuomiIndex.cs Aggregate.cs App.cs Vod.cs Libvio.cs Player.cs Catalog.cs
if ($LASTEXITCODE) {exit $LASTEXITCODE}
if ($Portable) {
    $files = @("WinTVBox.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll", "WebView2Loader.dll")
    if (!$SystemMedia) { $files += "libmpv-2.dll" }
    $paths = $files | ForEach-Object { Join-Path $dest $_ }
    $archive = if ($SystemMedia) {"out/WinTVBox-SystemMedia.zip"} else {"out/WinTVBox-WithMpv.zip"}
    Compress-Archive -LiteralPath $paths -DestinationPath $archive -Force
    Write-Host "Archive: $archive"
    if ($LiveGz) {
        # Only package the pinned files, even when building into a used desktop directory.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $bundle = Join-Path $PSScriptRoot 'out/WinTVBox-SystemMedia-LiveGz.zip'
        Copy-Item -LiteralPath $archive -Destination $bundle -Force
        $zip = [System.IO.Compression.ZipFile]::Open($bundle, 'Update')
        try {
            foreach ($row in $manifest) {
                $file = $row.Substring(65)
                $source = Join-Path $PSScriptRoot "$dest/plugins/$file"
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, "plugins/$file") | Out-Null
            }
        } finally { $zip.Dispose() }
        Write-Host "Archive: $bundle"
    }
}
Write-Host "Built: $dest/WinTVBox.exe"
