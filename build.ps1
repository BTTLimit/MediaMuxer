param(
    [string]$OutputName = ''
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $root) {
    $root = (Get-Location).Path
}

. (Join-Path $root 'tools\version.ps1')
$version = Get-AvMuxerVersion -Root $root
if (-not $OutputName) {
    $OutputName = "音视频合成器-v$version.exe"
}

$cscCandidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw '找不到 .NET Framework 4.x 的 csc.exe，无法编译。'
}

$frameworkDir = Split-Path -Parent $csc
$references = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Web.Extensions.dll'
) | ForEach-Object { '/r:' + (Join-Path $frameworkDir $_) }

$sources = Get-ChildItem (Join-Path $root 'src\*.cs') | Sort-Object Name | ForEach-Object { $_.FullName }

$outputDir = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$output = Join-Path $outputDir $OutputName

$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/warn:4',
    '/codepage:65001',
    ('/win32icon:' + (Join-Path $root 'assets\app.ico')),
    ('/win32manifest:' + (Join-Path $root 'app.manifest')),
    ('/out:' + $output)
) + $references + $sources

& $csc $arguments
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码 $LASTEXITCODE"
}

$item = Get-Item $output
Write-Host ("已生成：{0}（{1:N0} 字节，v{2}）" -f $item.FullName, $item.Length, $version)
