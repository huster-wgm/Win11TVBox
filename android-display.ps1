$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot 'deps'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$file=Join-Path $folder 'scrcpy-win64-v5.1.zip'
curl.exe -fsSL https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip -o $file
if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $file).Hash -ne 'c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4') {throw 'scrcpy checksum failed'}
Expand-Archive -LiteralPath $file -DestinationPath $folder -Force
