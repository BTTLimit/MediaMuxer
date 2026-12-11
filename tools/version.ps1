# 统一读取 src\AssemblyInfo.cs 里的 AssemblyVersion，供构建与打包给成品命名。
# 返回形如 1.3.0 的三段版本号（忽略 Revision）。

function Get-AvMuxerVersion {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $assemblyInfo = Join-Path $Root 'src\AssemblyInfo.cs'
    if (-not (Test-Path -LiteralPath $assemblyInfo)) {
        throw "找不到版本信息文件：$assemblyInfo"
    }

    $text = [System.IO.File]::ReadAllText($assemblyInfo)
    $match = [regex]::Match($text, 'AssemblyVersion\("(\d+)\.(\d+)\.(\d+)')
    if (-not $match.Success) {
        throw '无法从 src\AssemblyInfo.cs 读取 AssemblyVersion（应形如 1.3.0.0）。'
    }

    return ('{0}.{1}.{2}' -f $match.Groups[1].Value, $match.Groups[2].Value, $match.Groups[3].Value)
}
