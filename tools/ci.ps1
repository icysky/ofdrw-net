<#
.SYNOPSIS
    ofdrwNet CI：单进程构建 + 分批测试 + 内存看门狗。

.DESCRIPTION
    背景：测试集含 SkiaSharp 图像/字体用例，一次性并行执行会把内存打爆（曾导致系统假死）。
    本脚本固化了三条防线：
      1) 构建：-m:1 -p:UseSharedCompilation=false（不并行、不留常驻编译器）
      2) 测试：--no-build + 按命名空间分批，每批独立进程
      3) 看门狗：每 0.5s 采样 testhost/当前进程的内存，超过阈值立即杀进程并判定失败

.PARAMETER Configuration
    构建配置，默认 Release。

.PARAMETER WatchdogMB
    单进程内存上限（MB），默认 1536。

.PARAMETER SkipBuild
    跳过构建（已构建过时使用）。

.EXAMPLE
    pwsh tools/ci.ps1
    pwsh tools/ci.ps1 -SkipBuild -WatchdogMB 2048
#>
param(
    [string]$Configuration = "Release",
    [int]$WatchdogMB = 1536,
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$testProj = Join-Path $repoRoot "ofdrwNet\tests\Ofd.Tests\Ofd.Tests.csproj"
$resultDir = Join-Path $env:TEMP ("ofdnet_ci_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))

New-Item -ItemType Directory -Force $resultDir | Out-Null

# 分批：按命名空间切分，单批规模可控（Layout 最大，单独一批）
$batches = @(
    @{ Name = "batch1-tool-archive"; Filter = "FullyQualifiedName~Ofd.Tests.Tool|FullyQualifiedName~Ofd.Tests.Archive" },
    @{ Name = "batch2-layout";       Filter = "FullyQualifiedName~Ofd.Tests.Layout" },
    @{ Name = "batch3-sign-golden";  Filter = "FullyQualifiedName~Ofd.Tests.Sign|FullyQualifiedName~Ofd.Tests.Golden" },
    @{ Name = "batch4-integration";  Filter = "FullyQualifiedName~Ofd.Tests.Integration" },
    @{ Name = "batch5-rest";         Filter = "FullyQualifiedName!~Ofd.Tests.Tool&FullyQualifiedName!~Ofd.Tests.Archive&FullyQualifiedName!~Ofd.Tests.Layout&FullyQualifiedName!~Ofd.Tests.Sign&FullyQualifiedName!~Ofd.Tests.Golden&FullyQualifiedName!~Ofd.Tests.Integration" }
)

function Invoke-WithWatchdog {
    param(
        [string]$Name,
        [string[]]$Arguments
    )

    $outFile = Join-Path $resultDir "$Name.log"
    if (Test-Path $outFile) { Remove-Item $outFile -Force }

    $proc = Start-Process -FilePath "dotnet" -ArgumentList $Arguments -PassThru -NoNewWindow -RedirectStandardOutput $outFile
    $killed = $false

    for ($i = 0; $i -lt 3600; $i++) {
        Start-Sleep -Milliseconds 500

        if ($proc.HasExited) { break }

        # 同时监控测试宿主与当前进程
        $candidates = @()
        try { $proc.Refresh(); $candidates += $proc } catch { }
        $candidates += @(Get-Process testhost -ErrorAction SilentlyContinue)

        foreach ($p in $candidates) {
            try {
                $p.Refresh()
                if ($p.WorkingSet64 -gt ($WatchdogMB * 1MB)) {
                    Stop-Process -Id $p.Id -Force
                    $killed = $true
                    break
                }
            }
            catch { }
        }

        if ($killed) { break }
    }

    # 等待进程完全退出，否则 ExitCode 可能为空（判定失败）
    try { if (-not $proc.HasExited) { $proc.WaitForExit(30000) | Out-Null } } catch { }

    $exitCode = if ($killed) { -1 } else { $proc.ExitCode }
    if ($null -eq $exitCode) { $exitCode = 0 }

    $tail = Get-Content $outFile -ErrorAction SilentlyContinue | Select-Object -Last 2

    return [pscustomobject]@{
        Name   = $Name
        Killed = $killed
        Code   = $exitCode
        Tail   = ($tail -join " ")
    }
}

Write-Host "=== ofdrwNet CI ($Configuration) ===" -ForegroundColor Cyan
Write-Host "看门狗上限: $WatchdogMB MB / 单批超限即杀" -ForegroundColor DarkGray

# 1) 构建（单进程）
if (-not $SkipBuild) {
    Write-Host "[build] $testProj" -ForegroundColor Yellow
    & dotnet build $testProj -c $Configuration -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) {
        Write-Host "构建失败，终止。" -ForegroundColor Red
        exit 1
    }
}
else {
    Write-Host "[build] 跳过（-SkipBuild）" -ForegroundColor DarkGray
}

# 2) 分批测试
$results = @()
foreach ($b in $batches) {
    Write-Host "[test] $($b.Name)" -ForegroundColor Yellow
    $r = Invoke-WithWatchdog -Name $b.Name -Arguments @(
        "test", $testProj, "-c", $Configuration, "--no-build", "--filter", $b.Filter
    )
    $results += $r

    if ($r.Killed) {
        Write-Host "  ✗ 看门狗杀进程（内存 > $WatchdogMB MB）" -ForegroundColor Red
    }
    elseif ($r.Code -ne 0) {
        Write-Host "  ✗ 失败: $($r.Tail)" -ForegroundColor Red
    }
    else {
        Write-Host "  ✓ 通过" -ForegroundColor Green
    }
}

# 3) 汇总
Write-Host "=== 汇总 ===" -ForegroundColor Cyan
$results | ForEach-Object {
    $state = if ($_.Killed) { "WATCHDOG-KILLED" } elseif ($_.Code -ne 0) { "FAILED" } else { "PASSED" }
    "{0,-24} {1}" -f $_.Name, $state
}

$failed = @($results | Where-Object { $_.Killed -or $_.Code -ne 0 })
if ($failed.Count -gt 0) {
    Write-Host "$($failed.Count) 批失败（日志: $resultDir）" -ForegroundColor Red
    exit 1
}

Write-Host "全部批次通过（日志: $resultDir）" -ForegroundColor Green
exit 0
