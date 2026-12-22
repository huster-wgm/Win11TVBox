param([switch]$Diagnostics)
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
function Test-DependencyFile($Name,$Hash) {
    $path = Join-Path deps $Name
    (Test-Path -LiteralPath $path -PathType Leaf) -and (Get-FileHash -LiteralPath $path).Hash -eq $Hash
}
$mpvHash = '0CDEA144D82472C0FA7B74E6184D30CBEA123D2BCAD9F4F8DEC9BDED4FCCB62A'
if (!(Test-DependencyFile 'libmpv-2.dll' $mpvHash) -or (Test-Path deps/mpv-dev.7z)) {
    Get-VerifiedArchive 'https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/mpv-dev-x86_64-20261210-git-afd386480c.7z' 'deps/mpv-dev.7z' '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5'
    tar.exe -xf deps/mpv-dev.7z -C deps libmpv-2.dll
    if ($LASTEXITCODE -or !(Test-DependencyFile 'libmpv-2.dll' $mpvHash)) {throw 'mpv extraction failed'}
    Remove-Item -LiteralPath deps/mpv-dev.7z
}
$web = @{
    'lib/net462/Microsoft.Web.WebView2.Core.dll' = 'E0D7CE1A7CD11F5BA3CA15986EEF8FEE405B40B72AA69D0FA98030BAA910B9E7'
    'lib/net462/Microsoft.Web.WebView2.Wpf.dll' = 'DA9582C0B67B8B787AC66717C7D795BD36553F42BC0B76CE3E8D339A519A69F5'
    'runtimes/win-x64/native/WebView2Loader.dll' = 'AAB9CEDC175F7C4173A864E4D8B5708CCDE7A2BD5FD07EA7365E85944E6AAFF3'
}
if ((Test-Path deps/wv.zip) -or ($web.Keys | Where-Object {!(Test-DependencyFile (Split-Path $_ -Leaf) $web[$_])})) {
    Get-VerifiedArchive 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.4402.50/microsoft.web.webview2.1.0.4402.50.nupkg' 'deps/wv.zip' 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path deps/wv.zip).Path)
    try {
        foreach ($entry in $web.Keys) {
            $name = Split-Path $entry -Leaf
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($entry),(Join-Path $PSScriptRoot "deps/$name"),$true)
            if (!(Test-DependencyFile $name $web[$entry])) {throw "Invalid dependency $name"}
        }
    } finally { $zip.Dispose() }
    Remove-Item -LiteralPath deps/wv.zip
}
# LiveGz needs only the runtime. Batch diagnostics also use the other adapters.
$marco='https://raw.githubusercontent.com/Pilipala9919/MarcoMovie/36217989b80e7b3398a03cfcc95b1c288cd3604e/'
New-Item -ItemType Directory -Force deps/plugins | Out-Null
$required = @(Get-Content src/Plugins/plugins.sha256)
if ($Diagnostics) { $required += Get-Content src/Plugins/diagnostics.sha256 }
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
