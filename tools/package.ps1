param(
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'

. (Join-Path $PSScriptRoot 'version.ps1')
$version = Get-AvMuxerVersion -Root $root
$exeName = "音视频合成器-v$version.exe"
$zipName = "音视频合成器-v$version.zip"

if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1')
}

Copy-Item (Join-Path $PSScriptRoot '首次运行-解除安全警告.cmd') (Join-Path $dist '首次运行-解除安全警告.cmd') -Force

$zip = Join-Path $dist $zipName
if (Test-Path $zip) {
    Remove-Item $zip -Force
}

$items = @(
    (Join-Path $dist $exeName),
    (Join-Path $dist '使用说明.txt'),
    (Join-Path $dist '首次运行-解除安全警告.cmd')
)

Compress-Archive -Path $items -DestinationPath $zip -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    Write-Host ('已打包：{0}（{1:N0} 字节）' -f $zip, (Get-Item $zip).Length)
    $archive.Entries | ForEach-Object { Write-Host ('  - ' + $_.FullName + '（' + $_.Length + ' 字节）') }
} finally {
    $archive.Dispose()
}
