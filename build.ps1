param([switch]$Diagnostics,[switch]$Portable)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$dest = if ($env:WINTVBOX_TEST) {"dist/test"} else {"dist/native"}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Copy-Item assets/WinTVBox.ico,deps\Microsoft.Web.WebView2.Core.dll,deps\Microsoft.Web.WebView2.Wpf.dll,deps\WebView2Loader.dll -Destination $dest -Force
Copy-Item deps\libmpv-2.dll -Destination $dest -Force
function Copy-VerifiedPluginFiles($Folder,$Rows) {
    New-Item -ItemType Directory -Path $Folder -Force | Out-Null
    foreach ($row in $Rows) {
        $hash,$file=$row.Split(' ')
        if ((Get-FileHash -LiteralPath "deps/plugins/$file" -Algorithm SHA256).Hash -ne $hash) { throw "Invalid plugin dependency $file" }
        Copy-Item -LiteralPath "deps/plugins/$file" -Destination $Folder -Force
    }
}
$manifest = @(Get-Content src/Plugins/plugins.sha256)
Copy-VerifiedPluginFiles "$dest/plugins" $manifest
Copy-Item src/Plugins/PluginHost.cjs,src/Plugins/LiveGz.cjs -Destination "$dest/plugins" -Force
if ($Diagnostics) {
    Copy-VerifiedPluginFiles "dist/diagnostics/plugins" ($manifest + @(Get-Content src/Plugins/diagnostics.sha256))
    Copy-Item tests/PluginCheck.cjs -Destination dist/diagnostics -Force
    Copy-Item src/Plugins/PluginHost.cjs -Destination dist/diagnostics/plugins -Force
}
# The expected hashes are part of the client, never read from the installed package.
foreach ($file in 'PluginHost.cjs','LiveGz.cjs') {
    $manifest += (Get-FileHash -LiteralPath "src/Plugins/$file" -Algorithm SHA256).Hash + " " + $file
}
$manifest | Set-Content "$dest/runtime.sha256" -Encoding ascii
$references = @(
    'System.Xml.Linq.dll', 'System.Xaml.dll', 'System.Drawing.dll',
    'System.Net.Http.dll', 'System.Web.dll', 'System.Web.Extensions.dll',
    'Microsoft.CSharp.dll', 'WindowsBase.dll', 'PresentationCore.dll',
    'PresentationFramework.dll', 'WindowsFormsIntegration.dll', 'System.Windows.Forms.dll',
    'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll'
)
$compilerArgs = @(
    '/nologo', '/target:winexe', '/optimize+', '/platform:x64', '/codepage:65001',
    "/out:$dest\WinTVBox.exe", "/lib:$framework\WPF", '/lib:deps',
    ('/r:' + ($references -join ',')),
    '/win32icon:assets/WinTVBox.ico', '/resource:assets/WinTVBox.ico,WinTVBox.ico',
    "/resource:$dest/runtime.sha256,runtime.sha256"
)
foreach ($view in Get-ChildItem -LiteralPath src/Views -File -Filter *.xaml) {
    $compilerArgs += "/resource:src/Views/$($view.Name),$($view.Name)"
}

# The built-in --test command shares the same application and playback code.
$sources = Get-ChildItem -LiteralPath src,tests -Recurse -File -Filter *.cs |
    Sort-Object FullName |
    ForEach-Object { $_.FullName.Substring($PSScriptRoot.Length + 1) }
& "$framework\csc.exe" @compilerArgs @sources
$result = $LASTEXITCODE
Remove-Item -LiteralPath "$dest/runtime.sha256"
if ($result) {exit $result}
if ($Portable) {
    $files = @("WinTVBox.exe", "WinTVBox.ico", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll", "WebView2Loader.dll")
    $files += "libmpv-2.dll"
    $paths = $files | ForEach-Object { Join-Path $dest $_ }
    $archive = "dist/WinTVBox.zip"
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
