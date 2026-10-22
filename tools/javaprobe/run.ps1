<#
.SYNOPSIS
    重新生成 Java 侧对拍基线（排版 / 注释 / 水印 / 签名 / 加密）。

.DESCRIPTION
    1) 用 Maven 构建 ofdrw 的 layout / archive / sign 及其依赖
    2) 生成探针所需的 classpath
    3) 编译并运行 Probe.java，产出 out/java-probe.txt
    4) 按段落拆分并写回 ofdrwNet/tests/Ofd.Tests/TestData/java-*-golden.txt

.EXAMPLE
    pwsh tools/javaprobe/run.ps1
    pwsh tools/javaprobe/run.ps1 -Mvn "C:\apache-maven-3.10.0\bin\mvn.cmd"
#>
param(
    [string]$Mvn = "",
    [string]$JavaHome = $env:JAVA_HOME
)

$ErrorActionPreference = "Stop"

$probeDir = $PSScriptRoot
$repoRoot = Split-Path (Split-Path $probeDir -Parent) -Parent
$javaProject = Join-Path $repoRoot "ofdrwJava"
$testData = Join-Path $repoRoot "ofdrwNet\tests\Ofd.Tests\TestData"
$outDir = Join-Path $probeDir "out"
$classesDir = Join-Path $probeDir "classes"

if (-not $Mvn) {
    $candidate = "D:\apache-maven-3.10.0\bin\mvn.cmd"
    $Mvn = if (Test-Path $candidate) { $candidate } else { "mvn" }
}

if (-not $JavaHome) { throw "请设置 JAVA_HOME 或传入 -JavaHome" }
$javac = Join-Path $JavaHome "bin\javac.exe"
$java = Join-Path $JavaHome "bin\java.exe"

$env:MAVEN_OPTS = "-Xmx768m"
$skipArgs = @("-B", "-ntp", "-DskipTests", "-Dmaven.test.skip=true", "-Dgpg.skip=true")

Push-Location $javaProject
Write-Host "[1/4] 构建 ofdrw-layout / ofdrw-archive / ofdrw-sign ..." -ForegroundColor Cyan
& $Mvn @skipArgs -pl ofdrw-archive,ofdrw-sign -am install
if ($LASTEXITCODE -ne 0) { throw "Maven 构建失败" }

Write-Host "[2/4] 生成 classpath ..." -ForegroundColor Cyan
$cpArchive = Join-Path $env:TEMP "probe-cp-archive.txt"
$cpSign = Join-Path $env:TEMP "probe-cp-sign.txt"
& $Mvn -B -ntp -q -pl ofdrw-archive dependency:build-classpath "-Dmdep.outputFile=$cpArchive"
& $Mvn -B -ntp -q -pl ofdrw-sign dependency:build-classpath "-Dmdep.outputFile=$cpSign"

Pop-Location

$cp = (Get-Content $cpArchive -Raw).Trim() + ";" +
      (Get-Content $cpSign -Raw).Trim() + ";" +
      (Join-Path $javaProject "ofdrw-archive\target\classes") + ";" +
      (Join-Path $javaProject "ofdrw-sign\target\classes")

Write-Host "[3/4] 编译并运行探针 ..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force $classesDir, $outDir | Out-Null

& $javac -encoding UTF-8 -cp $cp -d $classesDir (Join-Path $probeDir "Probe.java")
if ($LASTEXITCODE -ne 0) { throw "javac 编译失败" }

$sealDer = Join-Path $javaProject "ofdrw-sign\src\test\resources\SESealData.DER"
$userP12 = Join-Path $javaProject "ofdrw-sign\src\test\resources\USER.p12"

& $java -cp "$cp;$classesDir" Probe $outDir $sealDer $userP12
if ($LASTEXITCODE -ne 0) { throw "Probe 运行失败" }

Write-Host "[4/4] 拆分段落并写回基线 ..." -ForegroundColor Cyan
$report = Get-Content (Join-Path $outDir "java-probe.txt") -Raw -Encoding UTF8
$report = $report.Replace("`r`n", "`n")

$sections = @{}
$current = "layout"
$buffer = New-Object System.Text.StringBuilder

foreach ($line in ($report -split "`n")) {
    if ($line -match '^###\s+(.+)$') {
        $sections[$current] = $buffer.ToString().Trim()
        $current = $Matches[1].Trim()
        $buffer.Clear() | Out-Null
        continue
    }
    $buffer.AppendLine($line) | Out-Null
}
$sections[$current] = $buffer.ToString().Trim()

$headers = @{
    "layout"     = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：排版结构签名"
    "annotation" = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：注释产物签名"
    "watermark"  = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：水印产物签名"
    "signature"  = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：签名包结构摘要"
    "encryption" = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：加密包结构摘要"
    "seal"       = "# 由 tools/javaprobe/run.ps1 生成（Java 侧 ofdrw + JDK）：SES V4 签章包结构摘要"
}

$written = 0
foreach ($name in $headers.Keys) {
    if (-not $sections.ContainsKey($name)) { continue }

    $body = $sections[$name]
    if ([string]::IsNullOrWhiteSpace($body) -or $body.StartsWith("FAILED")) {
        Write-Warning "跳过 $name（无有效内容）"
        continue
    }

    $file = Join-Path $testData "java-$name-golden.txt"
    [System.IO.File]::WriteAllText($file, $headers[$name] + "`n" + $body + "`n",
        (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "  写入 $(Split-Path $file -Leaf)" -ForegroundColor Green
    $written++
}

Write-Host "完成：$written 个基线已更新" -ForegroundColor Cyan
