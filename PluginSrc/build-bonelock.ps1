# Build BoneLock and deploy to BepInEx\plugins
# 用法：把仓库放在游戏根目录下任意一层，或把本脚本复制到游戏根目录的 PluginSrc 里运行。
$ErrorActionPreference = 'Stop'

function Find-GameRoot([string] $start) {
    $dir = $start
    for ($i = 0; $i -lt 8 -and $dir; $i++) {
        if (Test-Path (Join-Path $dir 'COM3D2x64_Data\Managed')) { return $dir }
        $parent = Split-Path -Parent $dir
        if (-not $parent -or $parent -eq $dir) { break }
        $dir = $parent
    }
    return $null
}

$root = Find-GameRoot $PSScriptRoot
if (-not $root) { throw "找不到游戏根目录（需要向上能找到 COM3D2x64_Data\Managed）" }

$managed = Join-Path $root 'COM3D2x64_Data\Managed'
$bepinex = Join-Path $root 'BepinEx\core'
$pluginsDir = Join-Path $root 'BepinEx\plugins'
$src = Join-Path $PSScriptRoot 'BoneLock\BoneLock.cs'
$outDir = Join-Path $PSScriptRoot 'build'
$out = Join-Path $outDir 'COM3D2.BoneLock.dll'
$deploy = Join-Path $pluginsDir 'COM3D2.BoneLock.dll'

if (-not (Test-Path $managed)) { throw "missing managed dir: $managed" }
if (-not (Test-Path $src)) { throw "missing source: $src" }

$csc = $null
$sdkRoot = 'C:\Program Files\dotnet\sdk'
if (Test-Path $sdkRoot) {
    $sdk = Get-ChildItem $sdkRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
    if ($sdk) {
        $cand = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
        if (Test-Path $cand) { $csc = $cand }
    }
}
if (-not $csc) { throw "Roslyn csc.dll not found (需要 .NET SDK)" }

# 游戏是 Unity 5.6 / CLR 2.0，必须引用游戏自带的 mscorlib 2.0。
New-Item -ItemType Directory -Force $outDir | Out-Null

$cscArgs = @(
    'exec', $csc,
    '/noconfig', '/nostdlib+', '/target:library', '/platform:anycpu',
    '/langversion:7.3', '/codepage:65001', '/optimize+', '/deterministic',
    ('/out:' + $out),
    ('/r:' + $managed + '\mscorlib.dll'),
    ('/r:' + $managed + '\System.dll'),
    ('/r:' + $managed + '\System.Core.dll'),
    ('/r:' + $managed + '\System.Xml.dll'),
    ('/r:' + $managed + '\UnityEngine.dll'),
    ('/r:' + $managed + '\UnityEngine.UI.dll'),
    ('/r:' + $managed + '\Assembly-CSharp.dll'),
    ('/r:' + $bepinex + '\BepInEx.dll'),
    ('/r:' + $bepinex + '\0Harmony.dll'),
    $src
)

& dotnet @cscArgs
if ($LASTEXITCODE -ne 0) { throw "compile failed (exit $LASTEXITCODE)" }

if (Test-Path (Split-Path -Parent $deploy)) {
    Copy-Item $out $deploy -Force
    Write-Host "DEPLOYED: $deploy"
} else {
    Write-Host "注意：未找到 BepInEx\plugins，只生成 DLL：$out"
}
Write-Host "BUILD OK: $out"
