param(
    [string]$OutFile = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw '未找到 .NET Framework 4.x 的 csc.exe，请先启用 .NET Framework 4.x。'
}

$src = Join-Path $root 'src\Program.cs'
$ico = Join-Path $root 'assets\SANC便携屏控制.ico'
if (-not $OutFile) {
    $outDir = Join-Path $root 'SANC便携屏控制'
    if (-not (Test-Path -LiteralPath $outDir)) {
        New-Item -ItemType Directory -Path $outDir | Out-Null
    }
    $OutFile = Join-Path $outDir 'SANC便携屏控制.exe'
}

& $csc /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ `
    "/out:$OutFile" `
    "/win32icon:$ico" `
    "/resource:$ico,SancScreenControl.app.ico" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $src
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码 $LASTEXITCODE"
}
Write-Host "已生成: $OutFile"
