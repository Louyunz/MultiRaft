param(
    [string]$RaftDir = 'D:\Program Files (x86)\Steam\steamapps\common\Raft',
    [switch]$NoDeploy
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $repoRoot 'src\MultiRaftCore'
$buildDir = Join-Path $repoRoot 'build\MultiRaftCore'
$outDll = Join-Path $buildDir 'MultiRaftCore.dll'

function Find-RoslynCsc {
    $sdkLines = & dotnet --list-sdks 2>$null
    if ($sdkLines) {
        $parsed = @()
        foreach ($line in $sdkLines) {
            if ($line -match '^([^\s]+)\s+\[(.+)\]$') {
                $ver = $Matches[1]
                $baseDir = $Matches[2]
                $candidate = Join-Path (Join-Path $baseDir $ver) 'Roslyn\bincore\csc.dll'
                if (Test-Path -LiteralPath $candidate) {
                    $parsed += [PSCustomObject]@{ Version = $ver; Path = $candidate }
                }
            }
        }
        if ($parsed.Count -gt 0) {
            return ($parsed | Sort-Object Version -Descending | Select-Object -First 1).Path
        }
    }

    $fallback = 'C:\Program Files\dotnet\sdk\10.0.405\Roslyn\bincore\csc.dll'
    if (Test-Path -LiteralPath $fallback) {
        return $fallback
    }
    throw 'Could not locate Roslyn csc.dll via dotnet --list-sdks.'
}

$cscDll = Find-RoslynCsc
$managed = Join-Path $RaftDir 'Raft_Data\Managed'
$bepCore = Join-Path $RaftDir 'BepInEx\core'
$pluginsDir = Join-Path $RaftDir 'BepInEx\plugins'

$refs = @(
    (Join-Path $managed 'mscorlib.dll'),
    (Join-Path $managed 'netstandard.dll'),
    (Join-Path $managed 'System.dll'),
    (Join-Path $managed 'System.Core.dll'),
    (Join-Path $managed 'Assembly-CSharp.dll'),
    (Join-Path $managed 'com.rlabrecque.steamworks.net.dll'),
    (Join-Path $managed 'Unity.Netcode.Runtime.dll'),
    (Join-Path $managed 'UnityEngine.dll'),
    (Join-Path $managed 'UnityEngine.CoreModule.dll'),
    (Join-Path $managed 'UnityEngine.PhysicsModule.dll'),
    (Join-Path $managed 'UnityEngine.InputLegacyModule.dll'),
    (Join-Path $managed 'UnityEngine.IMGUIModule.dll'),
    (Join-Path $managed 'UnityEngine.TextRenderingModule.dll'),
    (Join-Path $managed 'UnityEngine.UI.dll'),
    (Join-Path $managed 'UnityEngine.AudioModule.dll'),
    (Join-Path $managed 'FMODUnity.dll'),
    (Join-Path $bepCore 'BepInEx.dll'),
    (Join-Path $bepCore '0Harmony.dll')
)

foreach ($r in $refs) {
    if (-not (Test-Path -LiteralPath $r)) {
        throw "Missing reference assembly: $r"
    }
}

$sourceFiles = Get-ChildItem -Path $srcDir -Filter '*.cs' -Recurse |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' } |
    Sort-Object FullName |
    Select-Object -ExpandProperty FullName

if (-not $sourceFiles -or $sourceFiles.Count -eq 0) {
    throw "No C# source files found under: $srcDir"
}

New-Item -ItemType Directory -Force -Path $buildDir | Out-Null

$rspLines = New-Object 'System.Collections.Generic.List[string]'
$rspLines.Add('/nologo')
$rspLines.Add('/target:library')
$rspLines.Add('/langversion:7.3')
$rspLines.Add('/optimize+')
$rspLines.Add('/nostdlib+')
$rspLines.Add('/utf8output')
$rspLines.Add('/nowarn:1701,1702')
$rspLines.Add("/out:`"$outDll`"")

foreach ($r in $refs) {
    $rspLines.Add("/reference:`"$r`"")
}
foreach ($s in $sourceFiles) {
    $rspLines.Add("`"$s`"")
}

$rspPath = Join-Path $buildDir 'compile.rsp'
[System.IO.File]::WriteAllLines($rspPath, $rspLines, [System.Text.Encoding]::UTF8)

$sw = [System.Diagnostics.Stopwatch]::StartNew()
Write-Host "Compiling $($sourceFiles.Count) source files with Roslyn ($cscDll)..."
$output = & dotnet exec $cscDll "@$rspPath" 2>&1
$exitCode = $LASTEXITCODE
$sw.Stop()

if ($output) {
    $output | Select-Object -First 100
}
if ($exitCode -ne 0) {
    throw "Roslyn compilation failed with exit code $exitCode"
}

$dllSizeKB = [math]::Round((Get-Item -LiteralPath $outDll).Length / 1KB, 1)
Write-Host ("Build succeeded in {0:F2}s: {1} ({2} KB)" -f $sw.Elapsed.TotalSeconds, $outDll, $dllSizeKB)

if (-not $NoDeploy) {
    if (-not (Test-Path -LiteralPath $pluginsDir)) {
        throw "BepInEx plugins directory not found: $pluginsDir"
    }
    $legacyFlatDll = Join-Path $pluginsDir 'MultiRaftCore.dll'
    if (Test-Path -LiteralPath $legacyFlatDll) {
        Remove-Item -LiteralPath $legacyFlatDll -Force
        Write-Host "Removed legacy flat plugin: $legacyFlatDll"
    }
    $destModDir = Join-Path $pluginsDir 'MultiRaftCore'
    New-Item -ItemType Directory -Force -Path $destModDir | Out-Null
    $destDll = Join-Path $destModDir 'MultiRaftCore.dll'
    Copy-Item -LiteralPath $outDll -Destination $destDll -Force
    Write-Host "Deployed DLL -> $destDll"
}
