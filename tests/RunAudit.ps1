param(
    [ValidateSet('all', 'films', 'topics', 'other', 'catalog', 'routes', 'priority', 'native')]
    [string]$Group = 'all',
    [ValidateRange(10, 600)][int]$TimeoutSeconds = 120,
    [string[]]$Only,
    [switch]$CompareStartup,
    [switch]$UseBuild
)
$ErrorActionPreference = 'Stop'
if ($CompareStartup -and $Group -ne 'films') { throw 'Use -Group films with -CompareStartup' }
Set-Location (Split-Path $PSScriptRoot -Parent)

# The fixture is keyed by subscription ID, not by the display name of an alternative.
$cases = @{
    native = @(
        '皮蛋|实测=片帝 · 推荐/仙逆','瓜子|实测=瓜子/仙逆','文采|实测=文采/仙逆',
        '皮蛋|片帝原生','瓜子|瓜子网页','文采|文采网页'
    )
    priority = @(
        '厂长|厂长官网','厂长|厂长回退','厂长|厂长片目',
        '皮蛋|实测=片帝 · 推荐/仙逆','皮蛋|片帝原生',
        '风云|实测=豪华资源/仙逆','风云|实测=虎牙资源/仙逆','风云|风云首播',
        '花生|华数','花生|实测=花生 · 华数/天幕夜的光',
        'AiDj|实测=短剧 · 360','AiDj|短剧分集','AiDj|短剧换源',
        '粤迷|实测=粤迷','粤迷|粤迷'
    )
    films = @(
        '光影|实测=光影/心诉','韩剧|实测=韩迷/爱情来了2026','奶酪|实测=奶酪/信号',
        '立播|实测=立播/第二个信号','热播|实测=热播/信号','糯米|实测=糯米/仙逆',
        '瓜子|实测=瓜子/仙逆','比特|实测=比特/仙逆','花生|实测=花生 · 华数/蓝猫',
        '文采|实测=文采/仙逆','剧迷|实测=橘猫/仙逆','荐片|实测=荐片/仙逆',
        '皮蛋|实测=片帝 · 推荐/仙逆','Dm84|实测=巴士动漫/仙逆',
        '风云|实测=豪华资源/仙逆','风云|实测=虎牙资源/仙逆'
    )
    topics = @(
        'MTV|实测=专题/明星 MV','Bili|实测=专题/精选合集','Biliych|实测=专题/演唱会',
        '少儿教育|实测=专题/少儿教育','小学课堂|实测=专题/小学课堂',
        '初中课堂|实测=专题/初中课堂','高中教育|实测=专题/高中教育',
        'dr_兔小贝|实测=兔小贝/小兔子','dr_兔小贝|兔小贝','爱刷|热门短视频','MTV1|歌曲搜索','MTV1|音乐',
        'Aid|急救教学','push_agent|推送','push_agent|MP4推送','cc|实测=提示'
    )
    other = @(
        '虎牙js|虎牙','斗鱼js|斗鱼','alllive|一直播','九五|体育直播','吃瓜|吃瓜播放',
        '多多|赛事回放','多多|回放检索','粤迷|实测=粤迷','粤迷|粤迷',
        'AiDj|实测=短剧 · 360','AiDj|短剧分集','有声小说|听书检查',
        '厂长|厂长片目','点我切源|豆瓣片单'
    )
    catalog = @(
        '虎牙js','斗鱼js','alllive','九五','吃瓜','MTV1','多多','有声小说','Aid','爱刷','点我切源'
    ) | ForEach-Object { "$_|实测=目录/$_" }
    routes = @(
        '联搜|全源耗时','换源|搜索范围','换源|并行换源','换源|双向换源','换源|网页换源',
        '换源|糯米换源','换源|瓜子换源','换源|文采换源','换源|短剧换源',
        '换源|立播换源','换源|荐片换源','换源|橘猫换源','换源|华数换源',
        '接替|实测=接替/光影','接替|实测=接替/豪华资源','接替|实测=接替/虎牙资源','接替|实测=接替/片帝 · 推荐'
    )
}

$groups = if ($Group -eq 'all') { 'films','topics','other','catalog','routes' } else { $Group }
$queue = @($groups | ForEach-Object { $cases[$_] } | Where-Object { !$Only -or $_.Split('|')[0] -in $Only })
if (!$queue.Count) { throw 'No matching cases' }

$dir = "dist/audit/$(Get-Date -Format yyyyMMdd-HHmmss-fff)-$Group"
New-Item -ItemType Directory $dir | Out-Null
$bin = 'dist/test'
if ($UseBuild) {
    # Keep worker logs, screenshots and loaded DLLs independent of subsequent builds.
    $bin = "$dir/bin"
    New-Item -ItemType Directory -Path $bin | Out-Null
    Copy-Item dist/test/WinTVBox.exe,dist/test/WinTVBox.ico,dist/test/*.dll $bin
    Copy-Item dist/test/plugins $bin -Recurse
}
$log = "$bin/check.log"
$csvOptions = @{}
if ($PSVersionTable.PSVersion.Major -lt 6) { $csvOptions.NoTypeInformation = $true }
if (Test-Path $log) { Move-Item -LiteralPath $log -Destination "$dir/previous.log" }
function Read-Metric($lines, $name) {
    foreach ($line in $lines) {
        if ($line -match "^AUDIT $name (\d+)") { return [int]$Matches[1] }
    }
}
function Invoke-AuditCase($case) {
    $key, $arg = $case.Split('|')
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process "$bin/WinTVBox.exe" -ArgumentList "--test `"$arg`"" -WindowStyle Hidden -PassThru
    $timeout = !$p.WaitForExit($TimeoutSeconds * 1000)
    if ($timeout) {
        $p.Kill()
        $p.WaitForExit()
    }
    $timer.Stop()
    $lines = @()
    if (Test-Path $log) {
        $lines = @(Get-Content -LiteralPath $log -Encoding UTF8)
        $id = "$key-$($arg.Replace('/','_'))"
        Move-Item -LiteralPath $log -Destination "$dir/$id.log"
    }
    $ok = !$timeout -and $p.ExitCode -eq 0 -and $lines -contains 'done'
    $state = if ($timeout) { 'timeout' } elseif ($ok) { 'pass' } else { 'fail' }
    # Only split the first successful open; a web player may expose a single combined timing.
    $ready = Read-Metric $lines ready
    $resolved = $null
    foreach ($line in $lines) {
        if ($line -match '^AUDIT ready ') { break }
        if ($line -match '^尝试 ') { $resolved = $null }
        if ($line -match '^AUDIT resolved (\d+)') { $resolved = [int]$Matches[1] }
    }
    if ($null -eq $ready) { $resolved = $null }
    [pscustomobject]@{
        Key = $key
        Case = $arg
        Result = $state
        FirstEngine = $lines | ForEach-Object { if ($_ -match '^AUDIT engine (\S+)') { $Matches[1] } } | Select-Object -First 1
        CategoryMs = Read-Metric $lines category
        SearchMs = Read-Metric $lines search
        DetailMs = Read-Metric $lines detail
        ResolveMs = $resolved
        PlayerMs = if ($null -ne $resolved) { $ready - $resolved }
        ReadyMs = $ready
        ProcessMs = $timer.ElapsedMilliseconds
    } | Export-Csv "$dir/results.csv" -Append -Encoding UTF8 @csvOptions
    Write-Host "$state  $key  $arg  $($timer.ElapsedMilliseconds) ms"
    return $ok
}

$oldTest = $env:WINTVBOX_TEST
try {
    $env:WINTVBOX_TEST = '1'
    if (!$UseBuild) {
        & .\build.ps1
        if ($LASTEXITCODE) { throw 'Test build failed' }
    }
    if (!(Invoke-AuditCase '清单|实测=清单')) { throw 'Cannot read subscription' }
    $keys = Get-Content "$dir/清单-实测=清单.log" -Encoding UTF8 |
        Where-Object { $_ -like 'AUDIT key *' } | ForEach-Object { $_.Substring(10) }
    $expected = 'films','topics','other' | ForEach-Object { $cases[$_] } |
        ForEach-Object { $_.Split('|')[0] } | Sort-Object -Unique
    $changed = Compare-Object $expected $keys
    if ($changed) { throw "Subscription changed. Review cases for $($changed.InputObject -join ', ')" }
    $failures = 0
    foreach ($case in $queue) {
        if (!(Invoke-AuditCase $case)) { $failures++ }
    }
    if ($CompareStartup) {
        # Replay only actual playback outcomes. Missing titles and catalogue timeouts are not playback failures.
        $samples = foreach ($row in Import-Csv "$dir/results.csv") {
            if ($row.Case -notmatch '^实测=([^/]+)/') { continue }
            $name = $Matches[1]
            if ($row.Result -eq 'pass' -and $row.FirstEngine -eq 'libmpv' -and $row.ReadyMs) {
                "$name`t$($row.ReadyMs)"
            } elseif (Select-String -LiteralPath "$dir/$($row.Key)-$($row.Case.Replace('/','_')).log" -Pattern '^线路失败 ' -Quiet -ErrorAction SilentlyContinue) {
                "$name`t-1"
            }
        }
        if (!$samples) { throw 'No startup samples' }
        Set-Content "$bin/startup.tsv" -Value $samples -Encoding UTF8
        if (!(Invoke-AuditCase '动态排序|排序实播')) { $failures++ }
    }
    Write-Host "Report: $dir/results.csv"
    if ($failures) { throw "$failures checks did not pass. See individual logs." }
} finally {
    $env:WINTVBOX_TEST = $oldTest
}
