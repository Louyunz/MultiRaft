param(
    [string]$RaftDir = 'D:\Program Files (x86)\Steam\steamapps\common\Raft'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $repoRoot 'build\tests'
$outExe = Join-Path $outDir 'MultiRaftCore.Tests.exe'
$outConfig = Join-Path $outDir 'MultiRaftCore.Tests.runtimeconfig.json'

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
    throw 'Could not locate Roslyn csc.dll.'
}

$cscDll = Find-RoslynCsc
$cscNetFx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

$sources = @(
    (Join-Path $repoRoot 'src\MultiRaftCore\Core\ShipScopeStack.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\Core\ShipIndexMap.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\Core\ChunkDistanceMath.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\Networking\MrNetCodec.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\Persistence\SidecarModels.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\Persistence\SidecarSerializer.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\CrossWorld\ShipBlueprintCodec.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\CrossWorld\ShipSpawnPlacement.cs'),
    (Join-Path $repoRoot 'src\MultiRaftCore\CrossWorld\TcpServerListCodec.cs'),
    (Join-Path $repoRoot 'tests\MultiRaftCore.Tests\Program.cs')
)

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Prefer netfx csc for runnable .exe on Windows without needing net10 ref packs; fallback to Roslyn + mscorlib.
if (Test-Path -LiteralPath $cscNetFx) {
    $rsp = New-Object 'System.Collections.Generic.List[string]'
    $rsp.Add('/nologo')
    $rsp.Add('/target:exe')
    $rsp.Add('/optimize+')
    $rsp.Add('/utf8output')
    $rsp.Add("/out:`"$outExe`"")
    foreach ($s in $sources) { $rsp.Add("`"$s`"") }
    $rspPath = Join-Path $outDir 'test_compile.rsp'
    [System.IO.File]::WriteAllLines($rspPath, $rsp, [System.Text.Encoding]::UTF8)

    # Use Roslyn with netfx reference assemblies so C# 7.3 features work identically to main build.
    $netFxRefDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
    $rspRoslyn = New-Object 'System.Collections.Generic.List[string]'
    $rspRoslyn.Add('/nologo')
    $rspRoslyn.Add('/target:exe')
    $rspRoslyn.Add('/langversion:7.3')
    $rspRoslyn.Add('/optimize+')
    $rspRoslyn.Add('/nostdlib+')
    $rspRoslyn.Add('/utf8output')
    $rspRoslyn.Add("/out:`"$outExe`"")
    $rspRoslyn.Add("/reference:`"$(Join-Path $netFxRefDir 'mscorlib.dll')`"")
    $rspRoslyn.Add("/reference:`"$(Join-Path $netFxRefDir 'System.dll')`"")
    $rspRoslyn.Add("/reference:`"$(Join-Path $netFxRefDir 'System.Core.dll')`"")
    foreach ($s in $sources) { $rspRoslyn.Add("`"$s`"") }
    [System.IO.File]::WriteAllLines($rspPath, $rspRoslyn, [System.Text.Encoding]::UTF8)

    $compileOut = & dotnet exec $cscDll "@$rspPath" 2>&1
    if ($compileOut) { $compileOut | Select-Object -First 100 }
    if ($LASTEXITCODE -ne 0) {
        throw "Test compilation failed with exit code $LASTEXITCODE"
    }
} else {
    throw 'Framework64 v4.0.30319 directory not found for test execution.'
}

& $outExe | Select-Object -First 100
if ($LASTEXITCODE -ne 0) {
    throw "Unit tests failed with exit code $LASTEXITCODE"
}
