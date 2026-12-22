param([switch]$NoPlugins,[switch]$Diagnostics,[switch]$SystemMedia,[switch]$WithMpv,[switch]$LiveGz)
if ($SystemMedia -and $WithMpv) { throw 'SystemMedia cannot be combined with WithMpv.' }
if (($Diagnostics -or $LiveGz) -and $NoPlugins) { throw 'Diagnostics and LiveGz require the optional plugin tools.' }
if (!$NoPlugins -and !$SystemMedia) { $LiveGz = $true }
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force deps | Out-Null
function Get-VerifiedArchive($Url,$Path,$Expected) {
    if (!(Test-Path $Path)) {
        curl.exe -fLsS --retry 2 --output $Path $Url
        if ($LASTEXITCODE) {throw "Download failed: $Path"}
    }
    if ((Get-FileHash $Path).Hash -ne $Expected) {throw "Checksum mismatch: $Path"}
}
if (!$SystemMedia) {
    Get-VerifiedArchive 'https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/mpv-dev-x86_64-20261210-git-afd386480c.7z' 'deps/mpv-dev.7z' '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5'
}
Get-VerifiedArchive 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.4402.50/microsoft.web.webview2.1.0.4402.50.nupkg' 'deps/wv.zip' 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B'
if (!$SystemMedia) {
    tar.exe -xf deps/mpv-dev.7z -C deps libmpv-2.dll
    if ($LASTEXITCODE) {throw 'mpv extraction failed'}
}
tar.exe -xf deps/wv.zip -C deps lib/net462 runtimes/win-x64/native/WebView2Loader.dll
if ($LASTEXITCODE) {throw 'WebView2 extraction failed'}
Copy-Item deps/lib/net462/Microsoft.Web.WebView2.Core.dll,deps/lib/net462/Microsoft.Web.WebView2.Wpf.dll,deps/runtimes/win-x64/native/WebView2Loader.dll -Destination deps -Force

if (!$Diagnostics -and !$LiveGz) {return}
# LiveGz needs only the runtime. Batch diagnostics also use the other adapters.
$marco='https://raw.githubusercontent.com/Pilipala9919/MarcoMovie/36217989b80e7b3398a03cfcc95b1c288cd3604e/'
New-Item -ItemType Directory -Force deps/plugins | Out-Null
$required = @(Get-Content plugins.sha256)
if ($Diagnostics) { $required += Get-Content diagnostics.sha256 }
foreach ($row in $required) {
    $hash,$name=$row.Split(' ')
    $url=switch ($name) {
        'node.exe' {'https://nodejs.org/dist/v24.24.0/win-x64/node.exe'}
        'Node-LICENSE.txt' {'https://raw.githubusercontent.com/nodejs/node/v24.24.0/LICENSE'}
        'Marco-LICENSE.txt' {$marco+'LICENSE'}
        'source.jpg' {'https://xiuxiu-pro-new.meitudata.com/posters/5312ec01c85c9bf9c6c4f39260520c5d.jpg'}
        default {$marco+'shared/catpaw/'+$name}
    }
    Get-VerifiedArchive $url "deps/plugins/$name" $hash
}
