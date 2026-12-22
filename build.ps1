param([switch]$Diagnostics,[switch]$Portable)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$dest = if ($env:WINTVBOX_TEST) {"out/test"} else {"out/native"}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Copy-Item WinTVBox.ico,deps\Microsoft.Web.WebView2.Core.dll,deps\Microsoft.Web.WebView2.Wpf.dll,deps\WebView2Loader.dll -Destination $dest -Force
Copy-Item deps\libmpv-2.dll -Destination $dest -Force
function Copy-VerifiedPluginFiles($Folder,$Rows) {
    New-Item -ItemType Directory -Path $Folder -Force | Out-Null
    foreach ($row in $Rows) {
        $hash,$file=$row.Split(' ')
        if ((Get-FileHash -LiteralPath "deps/plugins/$file" -Algorithm SHA256).Hash -ne $hash) { throw "Invalid plugin dependency $file" }
        Copy-Item -LiteralPath "deps/plugins/$file" -Destination $Folder -Force
    }
}
$manifest = @(Get-Content plugins.sha256)
Copy-VerifiedPluginFiles "$dest/plugins" $manifest
Copy-Item PluginHost.cjs,LiveGz.cjs -Destination "$dest/plugins" -Force
if ($Diagnostics) {
    Copy-VerifiedPluginFiles "out/diagnostics/plugins" ($manifest + @(Get-Content diagnostics.sha256))
    Copy-Item PluginCheck.cjs -Destination out/diagnostics -Force
    Copy-Item PluginHost.cjs -Destination out/diagnostics/plugins -Force
}
# The expected hashes are part of the client, never read from the installed package.
foreach ($file in 'PluginHost.cjs','LiveGz.cjs') {
    $manifest += (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash + " " + $file
}
$manifest | Set-Content "$dest/runtime.sha256" -Encoding ascii
& "$framework\csc.exe" /nologo "/resource:$dest/runtime.sha256,runtime.sha256" /target:winexe /win32icon:WinTVBox.ico /resource:WinTVBox.ico,WinTVBox.ico /optimize+ /platform:x64 /codepage:65001 /lib:"$framework\WPF" /resource:Player.xaml,Player.xaml /lib:deps /r:System.Xml.Linq.dll,WindowsFormsIntegration.dll,System.Windows.Forms.dll,System.Drawing.dll,Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Wpf.dll,PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll /resource:Settings.xaml,Settings.xaml /resource:Main.xaml,Main.xaml /out:"$dest\WinTVBox.exe" Rabbit.cs ShortDrama.cs FeedLines.cs Clips.cs PluginPackage.cs LiveGz.cs Ball.cs PianDi.cs Wencai.cs Gimy.cs Gz360.cs SportsReplay.cs SearchScope.cs FeedCategories.cs ChannelSearch.cs CommentImport.cs Danmaku.cs BiliTopics.cs Library.cs Jianpian.cs Wasu.cs Music.cs Cantonese.cs Drive.cs DriveSearch.cs TitleIndex.cs Lessons.cs Discovery.cs Listen.cs WebVod.cs Rooms.cs AllLive.cs PhoneReceiver.cs SixV.cs PanSou.cs PlaybackHeaders.cs LocalVideo.cs MacShares.cs ManualShares.cs SeedHub.cs SharePreview.cs Shares.cs MediaEngine.cs LibMpvStream.cs PlaybackChecks.cs Mp4Stream.cs Subscriptions.cs T4Playback.cs DeclaredFeeds.cs Supplements.cs ConfigMirrors.cs Settings.cs CatalogCache.cs NativeVod.cs Nuomi.cs NuomiIndex.cs Aggregate.cs App.cs Vod.cs Libvio.cs Player.cs Catalog.cs
$result = $LASTEXITCODE
Remove-Item -LiteralPath "$dest/runtime.sha256"
if ($result) {exit $result}
if ($Portable) {
    $files = @("WinTVBox.exe", "WinTVBox.ico", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll", "WebView2Loader.dll")
    $files += "libmpv-2.dll"
    $paths = $files | ForEach-Object { Join-Path $dest $_ }
    $archive = "out/WinTVBox.zip"
    Compress-Archive -LiteralPath $paths -DestinationPath $archive -Force
    # Only package the pinned files, even when building into a used desktop directory.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $bundle = Join-Path $PSScriptRoot $archive
    $zip = [System.IO.Compression.ZipFile]::Open($bundle, 'Update')
    try {
        foreach ($row in $manifest) {
            $file = $row.Substring(65)
            $source = Join-Path $PSScriptRoot "$dest/plugins/$file"
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, "plugins/$file") | Out-Null
        }
    } finally { $zip.Dispose() }
    Write-Host "Archive: $archive"
}
Write-Host "Built: $dest/WinTVBox.exe"
